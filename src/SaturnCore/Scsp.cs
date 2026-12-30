using M68kCore;

namespace SaturnCore;

/// <summary>
/// The SCSP, the Saturn's sound chip (SCSP User's Manual ST-077), with its 512 KB of sound RAM and the 68EC000 sound CPU
/// (<see cref="M68k"/>, 11.2896 MHz: 256 clocks a sample) that runs from it.
/// <list type="bullet">
/// <item>32 slots, a sample each at 44.1 kHz: 16- or 8-bit PCM from sound RAM, noise or silence (SSCTL), the source bit
/// control (SBCTL), the loop modes off / forward / reverse / alternating between LSA and LEA, pitch by OCT and FNS
/// (2^OCT x (1 + FNS / 1024)), the envelope (attack, decay 1 to the decay level, decay 2, release, key rate scaling, EG hold),
/// total level, direct send level and pan, FM by the sound stack (MDL, MDXSL, MDYSL; the stack of the last 64 slot outputs),
/// the amplitude and pitch LFOs (saw, square, triangle, noise) and KYONEX / KYONB.</item>
/// <item>The common registers: master volume, timers A, B and C (counting up at 44.1 kHz over 2^TxCTL), the sound CPU's
/// interrupts (SCIEB / SCIPD / SCIRE and their levels in SCILV0-2) and the main CPU's (MCIEB / MCIPD / MCIRE, to the SCU's
/// sound request), the DMA between sound RAM and the registers, the monitor of a slot's position (MSLC / CA).</item>
/// <item>CD-DA from the CD block mixed in at full level.</item>
/// </list>
/// <para>Not yet: the DSP (its program, coefficients and addresses are stored but it does not run, so the effect sends EFSDL /
/// EFPAN are silent), MIDI, the ring buffer, and the envelope's exact rate tables (the rates follow the manual's doubling per
/// two steps, the curve is an approximation). (Unverified) details are listed in docs/cleanroom/SATURN.md.</para>
/// </summary>
public sealed class Scsp : IM68kBus
{
    public const int RamSize = 512 * 1024, SampleRate = 44100, CpuClocksPerSample = 256;

    [NonState] readonly SaturnBus _m;
    public readonly byte[] Ram = new byte[RamSize];
    /// <summary>The registers by word, 100000h-100EE3h.</summary>
    public readonly ushort[] Regs = new ushort[0x780];
    public M68k Cpu { get; }
    public bool CpuRunning;
    /// <summary>Samples made since power on, and the master-clock position they correspond to.</summary>
    public long Samples;
    long _sampleFrac;
    long _lastCatchUp;

    // the slots' running state
    public readonly bool[] On = new bool[32];
    public readonly long[] Phase = new long[32];     // position in samples, 14 fraction bits
    public readonly int[] Env = new int[32];         // attenuation 0 (loud) - 0x3FF << 16 (silent)
    public readonly byte[] EnvState = new byte[32];  // 0 attack, 1 decay 1, 2 decay 2, 3 release
    public readonly bool[] Backward = new bool[32];
    public readonly int[] LfoPhase = new int[32];
    public readonly short[] Stack = new short[64];
    public int StackPos;
    public uint Noise = 1;
    public int TimerA, TimerB, TimerC;
    int _timerSub;

    /// <summary>Stereo output at 44.1 kHz, a ring the host drains.</summary>
    [NonState] public readonly short[] Out = new short[SampleRate / 10 * 2];
    [NonState] public int OutWrite, OutRead;

    internal Scsp(SaturnBus m)
    {
        _m = m;
        Cpu = new M68k(this);
    }

    public void Reset()
    {
        Array.Clear(Regs);
        Array.Clear(On);
        Array.Clear(Phase);
        Array.Fill(Env, 0x3FF << 16);
        Array.Fill(EnvState, (byte)3);
        Array.Clear(Backward);
        Array.Clear(LfoPhase);
        Array.Clear(Stack);
        StackPos = 0;
        Noise = 1;
        TimerA = TimerB = TimerC = 0;
        _timerSub = 0;
        CpuRunning = false;
        Samples = 0;
        _sampleFrac = 0;
        _lastCatchUp = _m.Now;
        OutWrite = OutRead = 0;
    }

    public bool IsConsistent() => Ram.Length == RamSize && Regs.Length == 0x780 && On.Length == 32 && StackPos is >= 0 and < 64;

    public void AfterStateLoad()
    {
        Cpu.Attach(this);
        Cpu.Refill();
    }

    internal void SetCpuRunning(bool on)
    {
        CatchUp();
        if (on && !CpuRunning)
        {
            Cpu.Reset();
            Cpu.Cycles = 0;
        }
        CpuRunning = on;
    }

    // ------------------------------------------------------------------ the main CPU's access (25A00000h RAM, 25B00000h registers)

    public ushort ReadRam16(uint a) { CatchUp(); int o = (int)(a & (RamSize - 2)); return (ushort)(Ram[o] << 8 | Ram[o + 1]); }
    public void WriteRam16(uint a, ushort v) { CatchUp(); int o = (int)(a & (RamSize - 2)); Ram[o] = (byte)(v >> 8); Ram[o + 1] = (byte)v; }
    public void WriteRam8(uint a, byte v) { CatchUp(); Ram[a & (RamSize - 1)] = v; }
    public ushort ReadReg16(uint a) { CatchUp(); return RegRead((int)(a & 0xFFE)); }
    public void WriteReg16(uint a, ushort v) { CatchUp(); RegWrite((int)(a & 0xFFE), v, 0xFFFF); }
    public void WriteReg8(uint a, byte v)
    {
        CatchUp();
        int r = (int)(a & 0xFFE);
        if ((a & 1) == 0) RegWrite(r, (ushort)(v << 8), 0xFF00);
        else RegWrite(r, v, 0x00FF);
    }

    ushort RegRead(int r)
    {
        if (r >= 0xF00) return 0;
        switch (r)
        {
            case 0x408:
                {
                    int slot = (Regs[0x408 >> 1] >> 11) & 31;
                    int ca = (int)((Phase[slot] >> 14) >> 12) & 15;
                    return (ushort)(slot << 11 | ca << 7);
                }
            case 0x418: return (ushort)(Regs[0x418 >> 1] & 0x700 | TimerA & 0xFF);
            case 0x41A: return (ushort)(Regs[0x41A >> 1] & 0x700 | TimerB & 0xFF);
            case 0x41C: return (ushort)(Regs[0x41C >> 1] & 0x700 | TimerC & 0xFF);
            case 0x422: case 0x42E: return 0;
            default: return Regs[r >> 1];
        }
    }

    void RegWrite(int r, ushort v, ushort mask)
    {
        if (r >= 0xF00) return;
        ref ushort reg = ref Regs[r >> 1];
        ushort nv = (ushort)(reg & ~mask | v & mask);
        switch (r)
        {
            case 0x418: TimerA = nv & 0xFF; reg = nv; return;
            case 0x41A: TimerB = nv & 0xFF; reg = nv; return;
            case 0x41C: TimerC = nv & 0xFF; reg = nv; return;
            case 0x420: // SCIPD: only bit 5 (the CPU manual interrupt) can be written, as a request
                if ((nv & 0x20) != 0) RaiseSound(5);
                return;
            case 0x422: Regs[0x420 >> 1] &= (ushort)~nv; UpdateSoundIrq(); return;
            case 0x42C:
                if ((nv & 0x20) != 0) RaiseMain(5);
                return;
            case 0x42E: Regs[0x42C >> 1] &= (ushort)~nv; return;
            case 0x416:
                reg = nv;
                if ((nv & 0x1000) != 0) Dma();
                return;
        }
        reg = nv;
        if (r < 0x400 && (r & 0x1E) == 0 && (nv & 0x1000) != 0 && (mask & 0xFF00) != 0)
        {
            reg &= unchecked((ushort)~0x1000);
            KeyOnExecute();
        }
        if (r == 0x41E) UpdateSoundIrq();
        if (r == 0x42A) UpdateMainIrq();
    }

    /// <summary>KYONEX: every slot whose KYONB is set and that is not sounding starts; every sounding slot whose KYONB is
    /// clear goes to its release.</summary>
    void KeyOnExecute()
    {
        for (int s = 0; s < 32; s++)
        {
            bool kb = (Regs[s * 16] & 0x800) != 0;
            if (kb && (!On[s] || EnvState[s] == 3))
            {
                On[s] = true;
                Phase[s] = 0;
                Backward[s] = false;
                Env[s] = 0x3FF << 16;
                EnvState[s] = 0;
                if ((Regs[s * 16 + 9] & 0x8000) != 0) LfoPhase[s] = 0;
            }
            else if (!kb && On[s]) EnvState[s] = 3;
        }
    }

    void Dma()
    {
        int mem = (Regs[0x414 >> 1] >> 12 & 0xF) << 16 | (Regs[0x412 >> 1] & 0xFFFE);
        int reg = Regs[0x414 >> 1] & 0xFFE;
        int len = Regs[0x416 >> 1] & 0xFFE;
        bool toMem = (Regs[0x416 >> 1] & 0x2000) != 0;
        bool gate = (Regs[0x416 >> 1] & 0x4000) != 0;
        for (int i = 0; i < len; i += 2)
        {
            int ma = (mem + i) & (RamSize - 2);
            if (toMem)
            {
                ushort w = RegRead((reg + i) & 0xFFE);
                Ram[ma] = (byte)(w >> 8); Ram[ma + 1] = (byte)w;
            }
            else RegWrite((reg + i) & 0xFFE, gate ? (ushort)0 : (ushort)(Ram[ma] << 8 | Ram[ma + 1]), 0xFFFF);
        }
        Regs[0x416 >> 1] &= unchecked((ushort)~0x1000);
        RaiseSound(4);
        RaiseMain(4);
    }

    // ------------------------------------------------------------------ interrupts

    void RaiseSound(int bit)
    {
        Regs[0x420 >> 1] |= (ushort)(1 << bit);
        UpdateSoundIrq();
    }

    void RaiseMain(int bit)
    {
        Regs[0x42C >> 1] |= (ushort)(1 << bit);
        UpdateMainIrq();
    }

    void UpdateSoundIrq()
    {
        int pending = Regs[0x420 >> 1] & Regs[0x41E >> 1] & 0x7FF;
        int level = 0;
        for (int b = 0; b < 11; b++)
        {
            if ((pending & 1 << b) == 0) continue;
            int lb = Math.Min(b, 7);
            int l = (Regs[0x424 >> 1] >> lb & 1) | (Regs[0x426 >> 1] >> lb & 1) << 1 | (Regs[0x428 >> 1] >> lb & 1) << 2;
            level = Math.Max(level, l);
        }
        Cpu.IrqLevel = level;
    }

    void UpdateMainIrq()
    {
        if ((Regs[0x42C >> 1] & Regs[0x42A >> 1] & 0x7FF) != 0) _m.Scu.Raise(Scu.IrqSound);
    }

    // ------------------------------------------------------------------ the 68EC000's bus

    // the sound CPU sees sound RAM at 000000h (mirrored to 0FFFFFh) and the registers at 100000h
    byte IM68kBus.Read8(uint a)
    {
        a &= 0x1FFFFF;
        if (a < 0x100000) return Ram[a & (RamSize - 1)];
        ushort w = RegRead((int)(a & 0xFFE));
        return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w;
    }

    ushort IM68kBus.Read16(uint a)
    {
        a &= 0x1FFFFE;
        if (a < 0x100000) { int o = (int)(a & (RamSize - 2)); return (ushort)(Ram[o] << 8 | Ram[o + 1]); }
        return RegRead((int)(a & 0xFFE));
    }

    void IM68kBus.Write8(uint a, byte v)
    {
        a &= 0x1FFFFF;
        if (a < 0x100000) { Ram[a & (RamSize - 1)] = v; return; }
        int r = (int)(a & 0xFFE);
        if ((a & 1) == 0) RegWrite(r, (ushort)(v << 8), 0xFF00);
        else RegWrite(r, v, 0x00FF);
    }

    void IM68kBus.Write16(uint a, ushort v)
    {
        a &= 0x1FFFFE;
        if (a < 0x100000) { int o = (int)(a & (RamSize - 2)); Ram[o] = (byte)(v >> 8); Ram[o + 1] = (byte)v; return; }
        RegWrite((int)(a & 0xFFE), v, 0xFFFF);
    }

    int IM68kBus.InterruptAck(int level) => -1;
    void IM68kBus.ResetDevices() { }

    // ------------------------------------------------------------------ time

    /// <summary>Makes the samples (and runs the sound CPU) up to the master clock.</summary>
    public void CatchUp()
    {
        long now = _m.Now;
        long elapsed = now - _lastCatchUp;
        if (elapsed <= 0) return;
        _lastCatchUp = now;
        _sampleFrac += elapsed * SampleRate;
        long hz = _m.ClockHz;
        long n = _sampleFrac / hz;
        _sampleFrac -= n * hz;
        for (long i = 0; i < n; i++)
        {
            if (CpuRunning)
            {
                long target = Cpu.Cycles + CpuClocksPerSample;
                while (Cpu.Cycles < target && !Cpu.Halted)
                {
                    if (Cpu.Stopped && Cpu.IrqLevel == 0) { Cpu.Cycles = target; break; }
                    Cpu.Step();
                }
            }
            Sample();
        }
    }

    void Sample()
    {
        Samples++;
        Timers();
        RaiseSound(10);
        long left = 0, right = 0;
        for (int s = 0; s < 32; s++)
        {
            int v = On[s] ? Slot(s) : 0;
            if ((Regs[s * 16 + 6] & 0x200) == 0) Stack[StackPos] = (short)v;
            StackPos = (StackPos + 1) & 63;
            if (!On[s]) continue;
            ushort send = Regs[s * 16 + 11];
            int disdl = send >> 13 & 7;
            if (disdl == 0) continue;
            int pan = send >> 8 & 31;
            int lv = v >> (7 - disdl), rv = lv;
            int att = pan & 15;
            if (att == 15) { if ((pan & 16) != 0) lv = 0; else rv = 0; }
            else if ((pan & 16) != 0) lv = (int)(lv * PanGain[att]);
            else rv = (int)(rv * PanGain[att]);
            left += lv;
            right += rv;
        }
        // CD-DA
        var cd = _m.Cd;
        if (cd.CdDaRead != cd.CdDaWrite)
        {
            left += cd.CdDa[cd.CdDaRead];
            right += cd.CdDa[(cd.CdDaRead + 1) % cd.CdDa.Length];
            cd.CdDaRead = (cd.CdDaRead + 2) % cd.CdDa.Length;
        }
        int mvol = Regs[0x400 >> 1] & 15;
        double g = MasterGain[mvol];
        Out[OutWrite] = (short)Math.Clamp(left * g, short.MinValue, short.MaxValue);
        Out[OutWrite + 1] = (short)Math.Clamp(right * g, short.MinValue, short.MaxValue);
        OutWrite = (OutWrite + 2) % Out.Length;
        if (OutWrite == OutRead) OutRead = (OutRead + 2) % Out.Length;
    }

    /// <summary>3 dB steps of pan attenuation; master volume in 3 dB steps below 15 (unverified: the manual's level tables were
    /// figures).</summary>
    static readonly double[] PanGain = [.. Enumerable.Range(0, 16).Select(i => Math.Pow(10, -3.0 * i / 20))];
    static readonly double[] MasterGain = [.. Enumerable.Range(0, 16).Select(i => i == 0 ? 0 : Math.Pow(10, -3.0 * (15 - i) / 20))];

    void Timers()
    {
        _timerSub++;
        Tick(ref TimerA, 0x418, 6);
        Tick(ref TimerB, 0x41A, 7);
        Tick(ref TimerC, 0x41C, 8);
    }

    void Tick(ref int timer, int reg, int bit)
    {
        int ctl = Regs[reg >> 1] >> 8 & 7;
        if ((_timerSub & ((1 << ctl) - 1)) != 0) return;
        timer++;
        if (timer >= 0x100)
        {
            timer = 0;
            RaiseSound(bit);
            RaiseMain(bit);
        }
    }

    /// <summary>Gain of an attenuation in EG steps (1024 steps over about 96 dB).</summary>
    static readonly float[] AttGain = [.. Enumerable.Range(0, 0x500).Select(i => (float)Math.Pow(2, -i / 64.0))];

    /// <summary>One slot's sample (16-bit range) for this sample period, advancing it.</summary>
    int Slot(int s)
    {
        int b = s * 16;
        ushort r0 = Regs[b], r5 = Regs[b + 5], r6 = Regs[b + 6], r7 = Regs[b + 7], r8 = Regs[b + 8], r9 = Regs[b + 9];
        int sa = (r0 & 15) << 16 | Regs[b + 1];
        int lsa = Regs[b + 2], lea = Regs[b + 3];
        bool pcm8 = (r0 & 0x10) != 0;
        int lpctl = r0 >> 5 & 3;
        int ssctl = r0 >> 7 & 3;
        int sbctl = r0 >> 9 & 3;
        // the pitch LFO and FM
        int oct = (r8 >> 11 & 15) ^ 8;
        oct -= 8;
        int fns = r8 & 0x3FF;
        long step = (long)(1024 + fns) << 4;
        step = oct >= 0 ? step << oct : step >> -oct;
        int lfo = Lfo(s, r9);
        int plfos = r9 >> 5 & 7;
        if (plfos != 0) step += step * (lfo >> (7 - plfos + 3)) >> 10;
        int mdl = r7 >> 12 & 15;
        long mod = 0;
        if (mdl >= 5)
        {
            int x = Stack[(StackPos + (r7 >> 6 & 63)) & 63], y = Stack[(StackPos + (r7 & 63)) & 63];
            mod = (long)(x + y) >> (16 - mdl);
        }
        long pos = (Phase[s] >> 14) + mod;
        int sample;
        if (ssctl == 1) { Noise = Noise * 1103515245 + 12345; sample = (short)(Noise >> 16); }
        else if (ssctl >= 2) sample = 0;
        else
        {
            int idx = (int)Math.Max(0, pos);
            int addr = pcm8 ? (sa + idx) & (RamSize - 1) : (sa + idx * 2) & (RamSize - 2);
            sample = pcm8 ? (sbyte)Ram[addr] << 8 : (short)(Ram[addr] << 8 | Ram[addr + 1]);
        }
        if ((sbctl & 1) != 0) sample ^= 0x7FFF;
        if ((sbctl & 2) != 0) sample ^= unchecked((short)0x8000);
        sample = (short)sample;
        // move on, with the loop
        Phase[s] += Backward[s] ? -step : step;
        long p = Phase[s] >> 14;
        switch (lpctl)
        {
            case 0: if (p >= lea) { On[s] = false; Env[s] = 0x3FF << 16; } break;
            case 1: if (p >= lea) Phase[s] -= (long)(lea - lsa) << 14; break;
            case 2:
                if (!Backward[s] && p >= lsa) { Backward[s] = true; Phase[s] = (long)lea << 14; }
                else if (Backward[s] && p < lsa) Phase[s] += (long)(lea - lsa) << 14;
                break;
            default:
                if (!Backward[s] && p >= lea) { Backward[s] = true; Phase[s] = ((long)lea << 14) - 1; }
                else if (Backward[s] && p <= lsa) { Backward[s] = false; Phase[s] = (long)lsa << 14; }
                break;
        }
        int env = Envelope(s, Regs[b + 4], r5, oct);
        int tl = r6 & 0xFF;
        int alfos = r9 & 7;
        int amAtt = alfos != 0 ? (lfo + 128 & 0xFF) >> (7 - alfos) : 0;
        int att = Math.Min(0x4FF, (env >> 16) + (tl << 2) + amAtt);
        return (int)(sample * AttGain[att]);
    }

    int Lfo(int s, ushort r9)
    {
        int lfof = r9 >> 10 & 31;
        // LFO periods from about 0.17 Hz (31) to 172 Hz (0) (unverified: the manual's table was a figure)
        int inc = 0x10000 >> (lfof / 2) >> 2;
        LfoPhase[s] = (LfoPhase[s] + Math.Max(1, inc)) & 0xFFFFFF;
        int ph = LfoPhase[s] >> 16; // 0-255
        int wave = (r9 >> 8) & 3;
        return wave switch
        {
            0 => ph - 128,                              // saw
            1 => ph < 128 ? 127 : -128,                 // square
            2 => ph < 128 ? ph * 2 - 128 : 383 - ph * 2, // triangle
            _ => (int)(Noise >> 24) - 128,              // noise
        };
    }

    /// <summary>The envelope: attenuation in EG steps (16 fraction bits), 0 loudest.</summary>
    int Envelope(int s, ushort r4, ushort r5, int oct)
    {
        int ar = r4 & 31, d1r = r4 >> 6 & 31, d2r = r4 >> 11 & 31;
        int rr = r5 & 31, dl = r5 >> 5 & 31, krs = r5 >> 10 & 15;
        int scale = krs == 15 ? 0 : Math.Max(0, krs * 2 + oct);
        ref int e = ref Env[s];
        switch (EnvState[s])
        {
            case 0:
                {
                    int rate = Rate(ar, scale);
                    if (ar == 31) e = 0;
                    else e -= (int)((long)(e + (1 << 16)) * rate >> 24);
                    if (e <= 0) { e = 0; EnvState[s] = 1; }
                    break;
                }
            case 1:
                e += Rate(d1r, scale);
                if (e >> 16 >= dl << 5) EnvState[s] = 2;
                break;
            case 2:
                e += Rate(d2r, scale);
                break;
            default:
                e += Rate(rr, scale);
                break;
        }
        if (e >= 0x3FF << 16)
        {
            e = 0x3FF << 16;
            if (EnvState[s] == 3) On[s] = false;
        }
        return (r4 & 0x20) != 0 && EnvState[s] == 0 ? 0 : e;
    }

    /// <summary>EG steps (16 fraction bits) a sample for a rate: doubling every two rate steps, rate 0 none.</summary>
    static int Rate(int r, int scale)
    {
        if (r == 0) return 0;
        int eff = Math.Min(63, r * 2 + scale);
        return (int)(0x10000 * 12.0 * Math.Pow(2, (eff - 60) / 4.0));
    }
}
