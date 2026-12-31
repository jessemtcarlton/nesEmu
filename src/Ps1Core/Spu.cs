using System.Runtime.CompilerServices;
using NesCore.Audio;

namespace Ps1Core;

/// <summary>
/// The SPU: 512 KB of sound RAM, 24 voices of SPU-ADPCM (16-byte blocks of 28 samples, five filters, loop flags) with the
/// pitch counter, pitch modulation and 4-point Gaussian interpolation, the ADSR envelope and the volume sweeps (one
/// envelope routine, psx-spx "Envelope Operation"), the noise generator, the reverb unit (the psx-spx formula at 22050 Hz,
/// without its 39-tap resampling filter), the CD input with its volume and the four capture buffers, transfers by I/O and
/// DMA 4, and the SPU IRQ on the IRQ address (voice reads, transfers, capture writes). The main mix may read between samples
/// another way (an output-only choice, Spu.Interp.cs); everything else is the console's Gaussian result.
/// <para>The SPU makes one stereo sample per 768 CPU cycles (44100 Hz); it runs in catch-up steps when its registers are
/// touched and at the end of every line, so a register write lands on the right sample.</para>
/// </summary>
public sealed partial class Spu
{
    public const int RamSize = 512 * 1024, Voices = 24, SampleCycles = 768;

    readonly Psx _m;
    public readonly byte[] Ram = new byte[RamSize];
    /// <summary>The register file as written (1F801C00h-1F801FFFh), for reading back.</summary>
    public readonly ushort[] Regs = new ushort[0x200];
    public long LastCycles;

    // voices
    public readonly int[] Addr = new int[Voices], Repeat = new int[Voices], Counter = new int[Voices];
    public readonly int[] Level = new int[Voices], EnvCounter = new int[Voices], Phase = new int[Voices];
    public readonly int[] Prev1 = new int[Voices], Prev2 = new int[Voices], Out = new int[Voices];
    public readonly int[] VolX = new int[Voices * 2], VolCounter = new int[Voices * 2];
    /// <summary>Per voice: three samples of history then the 28 samples of the current block.</summary>
    public readonly short[] Decoded = new short[Voices * 31];
    public readonly byte[] BlockFlags = new byte[Voices];
    public uint Endx;
    public int MainL, MainR, MainCounterL, MainCounterR;
    public int NoiseLevel = 1, NoiseTimer;
    public int TransferAddr;
    public int ReverbAddr;
    public bool ReverbOdd;
    public int ReverbOutL, ReverbOutR, ReverbInL, ReverbInR;
    public int CaptureIndex;
    public bool IrqFlag;

    const int PhaseOff = 0, PhaseAttack = 1, PhaseDecay = 2, PhaseSustain = 3, PhaseRelease = 4;

    /// <summary>The output for the host: interleaved stereo samples since the last drain.</summary>
    [NonState] public readonly short[] Output = new short[8192 * 2];
    [NonState] public int OutputCount;
    /// <summary>When false the samples are made (the state moves on) but not kept (a run-ahead frame).</summary>
    [NonState] public bool KeepOutput = true;

    /// <summary>Voices the audio viewer muted (bit n: voice n): they run on, but are left out of the mix.</summary>
    [NonState] public int MuteMask;
    /// <summary>The audio viewer's waveforms (null until it asks for them).</summary>
    [NonState] public NesCore.Inspect.SoundHistory? History;

    static readonly string[] PhaseNames = ["off", "attack", "decay", "sustain", "release"];

    /// <summary>Voice <paramref name="v"/> as the audio viewer shows it: its envelope phase and level, pitch, volumes and
    /// sample address, and whether it is keyed on.</summary>
    public string VoiceState(int v)
    {
        int b = 0xC00 + v * 16;
        int step = Reg(b + 4);
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{PhaseNames[Phase[v]]} level {Level[v]:X4} pitch {step:X4} ({step * 44100 / 4096} Hz) vol {(short)VolX[v * 2]}/{(short)VolX[v * 2 + 1]} at {Addr[v]:X5}{((Endx >> v & 1) != 0 ? " end" : "")}");
    }

    /// <summary>The whole SPU as the audio viewer describes it: the control bits, the main and CD volumes, reverb.</summary>
    public string Description()
    {
        ushort attr = Attr;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"SPUCNT {attr:X4} ({((attr & 0x8000) != 0 ? "on" : "off")}, {((attr & 0x4000) != 0 ? "unmuted" : "muted")}, reverb {((attr & 0x80) != 0 ? "on" : "off")}, CD {((attr & 1) != 0 ? "on" : "off")}); main volume {(short)MainL}/{(short)MainR}; CD volume {(short)Reg(0xDB0)}/{(short)Reg(0xDB2)}; reverb base {Reg(0xDA2) * 8:X5}; IRQ at {Reg(0xDA4) * 8:X5}{(IrqFlag ? " (raised)" : "")}\r\n");
    }

    static readonly int[] PosTable = [0, 60, 115, 98, 122];
    static readonly int[] NegTable = [0, 0, -52, -55, -60];

    internal Spu(Psx m) => _m = m;

    internal void Reset()
    {
        Array.Clear(Ram); Array.Clear(Regs);
        LastCycles = 0;
        Array.Clear(Addr); Array.Clear(Repeat); Array.Clear(Counter); Array.Clear(Level); Array.Clear(EnvCounter); Array.Clear(Phase);
        Array.Clear(Prev1); Array.Clear(Prev2); Array.Clear(Out); Array.Clear(VolX); Array.Clear(VolCounter); Array.Clear(Decoded);
        Array.Clear(BlockFlags);
        Endx = 0; MainL = MainR = MainCounterL = MainCounterR = 0; NoiseLevel = 1; NoiseTimer = 0; TransferAddr = 0;
        ReverbAddr = 0; ReverbOdd = false; ReverbOutL = ReverbOutR = ReverbInL = ReverbInR = 0; CaptureIndex = 0; IrqFlag = false;
        OutputCount = 0;
    }

    ushort Reg(int a) => Regs[(a - 0xC00) >> 1];
    ushort Attr => Reg(0xDAA);

    // ------------------------------------------------------------------ registers

    /// <summary>Reads the 16-bit port at 1F801000h + <paramref name="o"/>.</summary>
    public uint Read(uint o)
    {
        CatchUp();
        int a = (int)o;
        if (a < 0xD80 && (a & 0xF) == 0xC) return (ushort)Level[(a - 0xC00) >> 4];
        if (a < 0xD80 && (a & 0xF) == 0xE) return (ushort)(Repeat[(a - 0xC00) >> 4] >> 3);
        switch (a)
        {
            case 0xD9C: return Endx & 0xFFFF;
            case 0xD9E: return Endx >> 16;
            case 0xDAE:
                return (uint)((Attr & 0x3F) | (IrqFlag ? 0x40 : 0) | ((Attr & 0x20) != 0 ? 0x80 : 0) | (CaptureIndex >= 0x100 ? 0x800 : 0));
            case 0xDB8: return (ushort)MainL;
            case 0xDBA: return (ushort)MainR;
        }
        if (a >= 0xE00 && a < 0xE60) { int v = (a - 0xE00) >> 2; return (ushort)VolX[v * 2 + ((a >> 1) & 1)]; }
        return a < 0x1000 ? Reg(a) : 0u;
    }

    /// <summary>Writes the 16-bit port at 1F801000h + <paramref name="o"/>.</summary>
    public void Write(uint o, ushort v)
    {
        CatchUp();
        int a = (int)o;
        if (a >= 0x1000) return;
        Regs[(a - 0xC00) >> 1] = v;
        if (a < 0xD80)
        {
            int voice = (a - 0xC00) >> 4;
            switch (a & 0xF)
            {
                case 0x0: if ((v & 0x8000) == 0) VolX[voice * 2] = (short)(v << 1); break;
                case 0x2: if ((v & 0x8000) == 0) VolX[voice * 2 + 1] = (short)(v << 1); break;
                case 0xC: Level[voice] = (short)v; break;
                case 0xE: Repeat[voice] = v << 3; break;
            }
            return;
        }
        switch (a)
        {
            case 0xD80: if ((v & 0x8000) == 0) MainL = (short)(v << 1); break;
            case 0xD82: if ((v & 0x8000) == 0) MainR = (short)(v << 1); break;
            case 0xD88: KeyOn(v); break;
            case 0xD8A: KeyOn((uint)v << 16); break;
            case 0xD8C: KeyOff(v); break;
            case 0xD8E: KeyOff((uint)v << 16); break;
            case 0xDA2: ReverbAddr = v << 3; break;
            case 0xDA6: TransferAddr = v << 3; break;
            case 0xDA8: WriteRam(v); break;
            case 0xDAA:
                if ((v & 0x40) == 0) IrqFlag = false; // IRQ enable off acknowledges
                break;
        }
    }

    void KeyOn(uint bits)
    {
        for (int i = 0; i < Voices; i++)
        {
            if ((bits & (1u << i)) == 0) continue;
            Addr[i] = Reg(0xC06 + i * 16) << 3;
            Counter[i] = 0;
            Level[i] = 0;
            EnvCounter[i] = 0;
            Phase[i] = PhaseAttack;
            Prev1[i] = Prev2[i] = 0;
            Array.Clear(Decoded, i * 31, 31);
            Endx &= ~(1u << i);
            DecodeBlock(i);
        }
    }

    void KeyOff(uint bits)
    {
        for (int i = 0; i < Voices; i++)
            if ((bits & (1u << i)) != 0 && Phase[i] != PhaseOff) { Phase[i] = PhaseRelease; EnvCounter[i] = 0; }
    }

    void WriteRam(ushort v)
    {
        CheckIrq(TransferAddr);
        Ram[TransferAddr] = (byte)v;
        Ram[TransferAddr + 1] = (byte)(v >> 8);
        TransferAddr = (TransferAddr + 2) & (RamSize - 1);
    }

    /// <summary>A DMA 4 word to sound RAM.</summary>
    public void DmaWrite(uint v)
    {
        CatchUp();
        WriteRam((ushort)v);
        WriteRam((ushort)(v >> 16));
    }

    /// <summary>A DMA 4 word from sound RAM.</summary>
    public uint DmaRead()
    {
        CatchUp();
        uint v = 0;
        for (int i = 0; i < 2; i++)
        {
            CheckIrq(TransferAddr);
            v |= (uint)(Ram[TransferAddr] | Ram[TransferAddr + 1] << 8) << (16 * i);
            TransferAddr = (TransferAddr + 2) & (RamSize - 1);
        }
        return v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void CheckIrq(int addr)
    {
        if ((Attr & 0x8040) == 0x8040 && !IrqFlag && (addr & ~7) == Reg(0xDA4) << 3)
        {
            IrqFlag = true;
            _m.Irq(Psx.IrqSpu);
        }
    }

    // ------------------------------------------------------------------ sample generation

    /// <summary>Makes the samples due up to now.</summary>
    public void CatchUp()
    {
        long now = _m.Cycles;
        while (now - LastCycles >= SampleCycles)
        {
            LastCycles += SampleCycles;
            Tick();
        }
    }

    /// <summary>Takes the samples made so far (interleaved stereo); returns how many shorts were copied.</summary>
    public int Drain(Span<short> dest)
    {
        int n = Math.Min(dest.Length, OutputCount);
        Output.AsSpan(0, n).CopyTo(dest);
        OutputCount = 0;
        return n;
    }

    void DecodeBlock(int v)
    {
        int a = Addr[v] & (RamSize - 16);
        CheckIrq(a);
        BlockFlags[v] = Ram[a + 1];
        var d = Decoded.AsSpan(v * 31, 31);
        d.Slice(3, 28).CopyTo(_prevBlock.AsSpan(v * 28, 28)); // for the sinc's earlier taps (Spu.Interp.cs)
        _aheadValid &= ~(1u << v);
        d[0] = d[28]; d[1] = d[29]; d[2] = d[30];
        (Prev1[v], Prev2[v]) = DecodeAdpcm(a, Prev1[v], Prev2[v], d[3..]);
        if ((BlockFlags[v] & 4) != 0) Repeat[v] = a;
    }

    /// <summary>Decodes the 28 samples of the block at <paramref name="a"/> (a multiple of 16) into <paramref name="dest"/>, the
    /// two samples before it being <paramref name="p1"/> and <paramref name="p2"/>; returns the last two. Reads sound RAM only.</summary>
    (int, int) DecodeAdpcm(int a, int p1, int p2, Span<short> dest)
    {
        byte hdr = Ram[a];
        int shift = hdr & 0xF;
        if (shift > 12) shift = 9;
        int filter = Math.Min((hdr >> 4) & 7, 4);
        int f0 = PosTable[filter], f1 = NegTable[filter];
        for (int j = 0; j < 28; j++)
        {
            int nib = (Ram[a + 2 + (j >> 1)] >> ((j & 1) * 4)) & 0xF;
            int t = (short)(nib << 12) >> shift;
            int s = t + ((p1 * f0 + p2 * f1 + 32) >> 6);
            s = Math.Clamp(s, -32768, 32767);
            dest[j] = (short)s;
            p2 = p1; p1 = s;
        }
        return (p1, p2);
    }

    void Tick()
    {
        ushort attr = Attr;
        uint pmon = (uint)(Reg(0xD90) | Reg(0xD92) << 16), non = (uint)(Reg(0xD94) | Reg(0xD96) << 16);
        uint eon = (uint)(Reg(0xD98) | Reg(0xD9A) << 16);
        Noise(attr);
        int sumL = 0, sumR = 0, revL = 0, revR = 0;
        var mode = Interpolation ?? DefaultInterpolation;
        bool other = mode != SampleInterpolation.Gaussian;
        for (int v = 0; v < Voices; v++)
        {
            int baseReg = 0xC00 + v * 16;
            int step = Reg(baseReg + 4);
            if (v > 0 && (pmon & (1u << v)) != 0)
            {
                int factor = Out[v - 1] + 0x8000;
                step = (((short)step * factor) >> 15) & 0xFFFF;
            }
            if (step > 0x3FFF) step = 0x4000;
            int c = Counter[v];
            int idx = c >> 12;
            int i = (c >> 4) & 0xFF;
            var d = Decoded.AsSpan(v * 31, 31);
            int sample, dry = 0;
            if ((non & (1u << v)) != 0) dry = sample = (short)NoiseLevel;
            else
            {
                sample = (Gauss[0xFF - i] * d[idx] >> 15) + (Gauss[0x1FF - i] * d[idx + 1] >> 15)
                    + (Gauss[0x100 + i] * d[idx + 2] >> 15) + (Gauss[i] * d[idx + 3] >> 15);
                if (other && (Phase[v] != PhaseOff || Level[v] != 0)) dry = OtherSample(mode, v, c); // the main mix only (Spu.Interp.cs); a silent voice stays 0
            }
            c += step;
            while ((c >> 12) >= 28)
            {
                c -= 28 << 12;
                NextBlock(v);
            }
            Counter[v] = c;
            Envelope(v);
            int o = sample * Level[v] >> 15;
            Out[v] = o;
            if (v == 1) Capture(0x800, o);
            else if (v == 3) Capture(0xC00, o);
            Sweep(ref VolX[v * 2], ref VolCounter[v * 2], Reg(baseReg));
            Sweep(ref VolX[v * 2 + 1], ref VolCounter[v * 2 + 1], Reg(baseReg + 2));
            if (History is { On: true } h) h.Put(v, o / 32768f); // the audio viewer (Playstation.Inspect.cs)
            int l = o * VolX[v * 2] >> 15, r = o * VolX[v * 2 + 1] >> 15;
            bool muted = (MuteMask >> v & 1) != 0;
            if (muted) l = r = 0; // muted in the audio viewer (not the console's state: the voice runs on)
            if (other && !muted)
            {
                int od = dry * Level[v] >> 15;
                sumL += od * VolX[v * 2] >> 15; sumR += od * VolX[v * 2 + 1] >> 15;
            }
            else { sumL += l; sumR += r; }
            if ((eon & (1u << v)) != 0) { revL += l; revR += r; }
        }
        // the CD input
        _m.Cd.NextSample(out int cdL, out int cdR);
        Capture(0x000, cdL);
        Capture(0x400, cdR);
        CaptureIndex = (CaptureIndex + 1) & 0x1FF;
        if ((attr & 1) != 0)
        {
            int l = cdL * (short)Reg(0xDB0) >> 15, r = cdR * (short)Reg(0xDB2) >> 15;
            sumL += l; sumR += r;
            if ((attr & 4) != 0) { revL += l; revR += r; }
        }
        if ((attr & 0x4000) == 0) { sumL = sumR = 0; } // muted (the CD input is muted too: (unverified))
        Reverb(attr, revL, revR);
        sumL += ReverbOutL; sumR += ReverbOutR;
        Sweep(ref MainL, ref MainCounterL, Reg(0xD80));
        Sweep(ref MainR, ref MainCounterR, Reg(0xD82));
        int outL = Math.Clamp(Math.Clamp(sumL, -32768, 32767) * MainL >> 15, -32768, 32767);
        int outR = Math.Clamp(Math.Clamp(sumR, -32768, 32767) * MainR >> 15, -32768, 32767);
        if ((attr & 0x8000) == 0) outL = outR = 0;
        if (History is { On: true } hm) { hm.Put(Voices, (outL + outR) / 65536f); hm.Next(); }
        if (KeepOutput && OutputCount + 2 <= Output.Length)
        {
            Output[OutputCount++] = (short)outL;
            Output[OutputCount++] = (short)outR;
        }
    }

    void Capture(int area, int sample)
    {
        int a = area + CaptureIndex * 2;
        short s = (short)Math.Clamp(sample, -32768, 32767);
        Ram[a] = (byte)s;
        Ram[a + 1] = (byte)(s >> 8);
        CheckIrq(a);
    }

    void NextBlock(int v)
    {
        byte flags = BlockFlags[v];
        if ((flags & 1) != 0)
        {
            Endx |= 1u << v;
            Addr[v] = Repeat[v];
            if ((flags & 2) == 0)
            {
                Phase[v] = PhaseOff;
                Level[v] = 0;
            }
        }
        else Addr[v] = (Addr[v] + 16) & (RamSize - 1);
        DecodeBlock(v);
    }

    void Noise(ushort attr)
    {
        int shift = (attr >> 10) & 0xF, step = ((attr >> 8) & 3) + 4;
        NoiseTimer -= step;
        int parity = ((NoiseLevel >> 15) ^ (NoiseLevel >> 12) ^ (NoiseLevel >> 11) ^ (NoiseLevel >> 10) ^ 1) & 1;
        if (NoiseTimer < 0) NoiseLevel = (NoiseLevel * 2 + parity) & 0xFFFF;
        if (NoiseTimer < 0) NoiseTimer += 0x20000 >> shift;
        if (NoiseTimer < 0) NoiseTimer += 0x20000 >> shift;
    }

    void Envelope(int v)
    {
        uint adsr = (uint)(Reg(0xC08 + v * 16) | Reg(0xC0A + v * 16) << 16);
        switch (Phase[v])
        {
            case PhaseAttack:
                Env(ref Level[v], ref EnvCounter[v], (adsr & 0x8000) != 0, false, false, (int)(adsr >> 10) & 0x1F, (int)(adsr >> 8) & 3);
                if (Level[v] >= 0x7FFF) { Phase[v] = PhaseDecay; EnvCounter[v] = 0; }
                break;
            case PhaseDecay:
                {
                    Env(ref Level[v], ref EnvCounter[v], true, true, false, (int)(adsr >> 4) & 0xF, 0);
                    int sustain = (int)((adsr & 0xF) + 1) * 0x800;
                    if (Level[v] <= sustain) { Phase[v] = PhaseSustain; EnvCounter[v] = 0; }
                    break;
                }
            case PhaseSustain:
                Env(ref Level[v], ref EnvCounter[v], (adsr & 0x80000000) != 0, (adsr & 0x40000000) != 0, false, (int)(adsr >> 24) & 0x1F, (int)(adsr >> 22) & 3);
                break;
            case PhaseRelease:
                Env(ref Level[v], ref EnvCounter[v], (adsr & 0x200000) != 0, true, false, (int)(adsr >> 16) & 0x1F, 0);
                if (Level[v] <= 0) { Level[v] = 0; Phase[v] = PhaseOff; }
                break;
        }
    }

    /// <summary>One 44100 Hz step of an envelope (psx-spx "Envelope Operation depending on Shift/Step/Mode/Direction").</summary>
    static void Env(ref int level, ref int counter, bool exponential, bool decrease, bool negative, int shift, int stepValue)
    {
        int step = 7 - stepValue;
        if (decrease ^ negative) step = ~step;
        step <<= Math.Max(0, 11 - shift);
        int inc = 0x8000 >> Math.Max(0, shift - 11);
        if (exponential && !decrease && level > 0x6000)
        {
            if (shift < 10) step >>= 2;
            else if (shift >= 11) inc >>= 2;
            else { step >>= 1; inc >>= 1; }
        }
        else if (exponential && decrease) step = step * level >> 15;
        if ((stepValue | shift << 2) != 0x7F) inc = Math.Max(inc, 1);
        counter += inc;
        if ((counter & 0x8000) == 0) return;
        counter = 0;
        level += step;
        if (!decrease) level = Math.Clamp(level, -0x8000, 0x7FFF);
        else if (negative) level = Math.Clamp(level, -0x8000, 0);
        else level = Math.Max(level, 0);
    }

    /// <summary>A volume register's sweep: direct mode leaves the level as written; sweep mode moves it.</summary>
    static void Sweep(ref int level, ref int counter, ushort reg)
    {
        if ((reg & 0x8000) == 0) return;
        bool exp = (reg & 0x4000) != 0, dec = (reg & 0x2000) != 0, neg = (reg & 0x1000) != 0;
        Env(ref level, ref counter, exp, dec, neg, (reg >> 2) & 0x1F, reg & 3);
    }

    // ------------------------------------------------------------------ reverb

    int RevAddr(int offset)
    {
        int start = Reg(0xDA2) << 3;
        int a = ReverbAddr + offset;
        int size = RamSize - start;
        if (size <= 0) return start;
        a = start + (((a - start) % size) + size) % size;
        return a & ~1;
    }

    short RevRead(int offset)
    {
        int a = RevAddr(offset);
        return (short)(Ram[a] | Ram[a + 1] << 8);
    }

    void RevWrite(int offset, int v, bool enabled)
    {
        if (!enabled) return;
        int a = RevAddr(offset);
        short s = (short)Math.Clamp(v, -32768, 32767);
        Ram[a] = (byte)s;
        Ram[a + 1] = (byte)(s >> 8);
        CheckIrq(a);
    }

    int R(int reg) => Reg(reg) << 3;
    int V(int reg) => (short)Reg(reg);

    void Reverb(ushort attr, int inL, int inR)
    {
        ReverbInL += inL; ReverbInR += inR;
        ReverbOdd = !ReverbOdd;
        if (ReverbOdd) return; // the reverb unit runs at 22050 Hz
        int lIn = Math.Clamp(ReverbInL / 2, -32768, 32767) * V(0xDFC) >> 15;
        int rIn = Math.Clamp(ReverbInR / 2, -32768, 32767) * V(0xDFE) >> 15;
        ReverbInL = ReverbInR = 0;
        bool w = (attr & 0x80) != 0;
        int vIir = V(0xDC4), vWall = V(0xDCE);
        if (w)
        {
            int mlSame = R(0xDD4), mrSame = R(0xDD6), mlDiff = R(0xDE4), mrDiff = R(0xDE6);
            RevWrite(mlSame, ((lIn + (RevRead(R(0xDE0)) * vWall >> 15) - RevRead(mlSame - 2)) * vIir >> 15) + RevRead(mlSame - 2), true);
            RevWrite(mrSame, ((rIn + (RevRead(R(0xDE2)) * vWall >> 15) - RevRead(mrSame - 2)) * vIir >> 15) + RevRead(mrSame - 2), true);
            RevWrite(mlDiff, ((lIn + (RevRead(R(0xDF2)) * vWall >> 15) - RevRead(mlDiff - 2)) * vIir >> 15) + RevRead(mlDiff - 2), true);
            RevWrite(mrDiff, ((rIn + (RevRead(R(0xDF0)) * vWall >> 15) - RevRead(mrDiff - 2)) * vIir >> 15) + RevRead(mrDiff - 2), true);
        }
        int lOut = (V(0xDC6) * RevRead(R(0xDD8)) + V(0xDC8) * RevRead(R(0xDDC)) + V(0xDCA) * RevRead(R(0xDE8)) + V(0xDCC) * RevRead(R(0xDEC))) >> 15;
        int rOut = (V(0xDC6) * RevRead(R(0xDDA)) + V(0xDC8) * RevRead(R(0xDDE)) + V(0xDCA) * RevRead(R(0xDEA)) + V(0xDCC) * RevRead(R(0xDEE))) >> 15;
        int dApf1 = R(0xDC0), dApf2 = R(0xDC2), vApf1 = V(0xDD0), vApf2 = V(0xDD2);
        lOut = Apf(lOut, R(0xDF4), dApf1, vApf1, w);
        rOut = Apf(rOut, R(0xDF6), dApf1, vApf1, w);
        lOut = Apf(lOut, R(0xDF8), dApf2, vApf2, w);
        rOut = Apf(rOut, R(0xDFA), dApf2, vApf2, w);
        ReverbOutL = Math.Clamp(lOut, -32768, 32767) * V(0xD84) >> 15;
        ReverbOutR = Math.Clamp(rOut, -32768, 32767) * V(0xD86) >> 15;
        int start = Reg(0xDA2) << 3;
        ReverbAddr = Math.Max(start, (ReverbAddr + 2) & 0x7FFFE);
    }

    int Apf(int x, int m, int d, int vol, bool write)
    {
        int delayed = RevRead(m - d);
        x -= vol * delayed >> 15;
        RevWrite(m, x, write);
        return (Math.Clamp(x, -32768, 32767) * vol >> 15) + delayed;
    }

    /// <summary>The Gaussian interpolation table (psx-spx "4-Point Gaussian Interpolation").</summary>
    static readonly short[] Gauss =
    [
        -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 3, 3,
        3, 4, 4, 5, 5, 6, 7, 7, 8, 9, 9, 10, 11, 12, 13, 14,
        15, 16, 17, 18, 19, 21, 22, 24, 25, 27, 28, 30, 32, 33, 35, 37,
        39, 41, 44, 46, 48, 51, 53, 56, 58, 61, 64, 67, 70, 73, 77, 80,
        84, 87, 91, 95, 99, 103, 107, 111, 116, 120, 125, 130, 135, 140, 145, 150,
        156, 161, 167, 173, 179, 186, 192, 199, 205, 212, 219, 227, 234, 242, 250, 257,
        266, 274, 283, 291, 300, 309, 319, 328, 338, 348, 358, 369, 379, 390, 401, 412,
        424, 436, 448, 460, 473, 485, 498, 512, 525, 539, 553, 567, 582, 597, 612, 627,
        643, 659, 675, 692, 708, 726, 743, 761, 779, 797, 816, 835, 854, 874, 894, 914,
        935, 956, 977, 999, 1020, 1043, 1066, 1089, 1112, 1136, 1160, 1184, 1209, 1234, 1260, 1286,
        1312, 1339, 1366, 1394, 1422, 1450, 1479, 1508, 1537, 1567, 1598, 1628, 1660, 1691, 1723, 1756,
        1789, 1822, 1856, 1890, 1924, 1959, 1995, 2031, 2067, 2104, 2141, 2179, 2217, 2256, 2295, 2334,
        2374, 2415, 2456, 2497, 2539, 2582, 2624, 2668, 2712, 2756, 2801, 2846, 2892, 2938, 2985, 3032,
        3079, 3128, 3176, 3225, 3275, 3325, 3376, 3427, 3479, 3531, 3584, 3637, 3691, 3745, 3799, 3855,
        3910, 3967, 4023, 4081, 4138, 4197, 4255, 4315, 4374, 4435, 4495, 4557, 4619, 4681, 4744, 4807,
        4871, 4935, 5000, 5065, 5131, 5197, 5264, 5332, 5399, 5468, 5536, 5606, 5676, 5746, 5817, 5888,
        5959, 6032, 6104, 6177, 6251, 6325, 6400, 6475, 6550, 6626, 6702, 6779, 6856, 6934, 7012, 7091,
        7170, 7249, 7329, 7409, 7490, 7571, 7653, 7735, 7817, 7900, 7983, 8066, 8150, 8234, 8319, 8404,
        8489, 8575, 8661, 8748, 8834, 8922, 9009, 9097, 9185, 9273, 9362, 9451, 9541, 9630, 9720, 9811,
        9901, 9992, 10083, 10174, 10266, 10358, 10450, 10542, 10635, 10727, 10820, 10913, 11007, 11100, 11194, 11288,
        11382, 11476, 11571, 11665, 11760, 11855, 11950, 12045, 12140, 12236, 12331, 12427, 12522, 12618, 12714, 12809,
        12905, 13001, 13097, 13193, 13289, 13385, 13481, 13577, 13673, 13769, 13865, 13961, 14056, 14152, 14248, 14343,
        14439, 14534, 14630, 14725, 14820, 14915, 15010, 15104, 15199, 15293, 15387, 15481, 15575, 15669, 15762, 15855,
        15948, 16041, 16133, 16226, 16317, 16409, 16500, 16592, 16682, 16773, 16863, 16953, 17042, 17131, 17220, 17308,
        17396, 17484, 17571, 17658, 17744, 17830, 17916, 18001, 18086, 18170, 18254, 18337, 18420, 18502, 18584, 18665,
        18746, 18826, 18905, 18985, 19063, 19141, 19219, 19295, 19372, 19447, 19522, 19597, 19671, 19744, 19816, 19888,
        19959, 20030, 20100, 20169, 20238, 20306, 20373, 20439, 20505, 20570, 20634, 20698, 20760, 20822, 20884, 20944,
        21004, 21063, 21121, 21178, 21235, 21290, 21345, 21399, 21452, 21505, 21556, 21607, 21657, 21706, 21754, 21801,
        21848, 21893, 21938, 21982, 22025, 22066, 22107, 22148, 22187, 22225, 22262, 22299, 22334, 22369, 22402, 22435,
        22467, 22498, 22527, 22556, 22584, 22611, 22637, 22662, 22686, 22709, 22731, 22752, 22772, 22791, 22809, 22826,
        22842, 22857, 22872, 22885, 22897, 22908, 22918, 22927, 22935, 22942, 22948, 22953, 22957, 22960, 22962, 22963,
    ];
}
