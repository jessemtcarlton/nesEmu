using NesCore;
using NesCore.Audio;

namespace SnesCore;

/// <summary>
/// The S-DSP: eight BRR voices with pitch (and pitch modulation), Gaussian interpolation, ADSR/GAIN envelopes, the noise
/// generator, the echo unit with its 8-tap FIR filter, and the mixer. It produces one stereo sample per 32 SPC700 cycles
/// (32000 Hz). Emulated per sample (not per DSP cycle), from the fullsnes "SNES APU DSP" chapters; KON is acted on every
/// second sample as fullsnes describes ("KON/KOFF Notes"). The dry mix may read between samples another way (an output-only
/// choice, SnesDsp.Interp.cs); everything else is the console's Gaussian result.
/// </summary>
public sealed partial class SnesDsp
{
    /// <summary>The 128 DSP registers as the SPC700 reads and writes them through $F2/$F3.</summary>
    public readonly byte[] Regs = new byte[128];
    [NonState] readonly byte[] _ram;

    const int Attack = 0, Decay = 1, Sustain = 2, Release = 3;

    // per voice
    readonly int[] _addr = new int[8];
    readonly int[] _counter = new int[8];
    readonly int[] _env = new int[8];
    readonly int[] _envMode = new int[8];
    readonly int[] _konDelay = new int[8];
    readonly int[] _out = new int[8];
    readonly byte[] _header = new byte[8];
    /// <summary>Per voice 19 decoded samples: the last three of the previous block, then the 16 of the current one.</summary>
    readonly short[] _buf = new short[8 * 19];

    int _noise = 0x4000;
    int _konPending;
    bool _konPhase;
    int _sampleCounter;
    int _echoOffset, _echoLength;
    int _firIndex;
    readonly int[] _firL = new int[8], _firR = new int[8];

    /// <summary>The last stereo sample (16-bit each).</summary>
    internal int OutL, OutR;

    static readonly ushort[] RatePeriod =
    [
        0, 2048, 1536, 1280, 1024, 768, 640, 512, 384, 320, 256, 192, 160, 128, 96, 80,
        64, 48, 40, 32, 24, 20, 16, 12, 10, 8, 6, 5, 4, 3, 2, 1,
    ];

    public SnesDsp(byte[] ram) => _ram = ram;

    public void Reset()
    {
        Array.Clear(Regs);
        Regs[0x6C] = 0xE0;
        for (int v = 0; v < 8; v++)
        {
            _env[v] = 0; _envMode[v] = Release; _konDelay[v] = 0; _out[v] = 0; _counter[v] = 0;
        }
        _noise = 0x4000; _konPending = 0; _konPhase = false; _sampleCounter = 0; OutL = OutR = 0;
        Array.Clear(_addr); Array.Clear(_header); _echoOffset = 0; _echoLength = 0; _firIndex = 0;
        Array.Clear(_firL); Array.Clear(_firR); Array.Clear(_buf);
    }

    public byte Read(int a)
    {
        a &= 0x7F;
        return Regs[a];
    }

    /// <summary>The chip debugger's listener (NesCore.ChipStudio): told every register write while attached. Not state.</summary>
    [NonState] public NesCore.ChipStudio.IChipWriteSink? WriteSink;

    /// <summary>A write to DSP register <paramref name="a"/> (through $F2 / $F3).</summary>
    public void Write(int a, byte v)
    {
        if (a >= 0x80) return;
        WriteSink?.ChipWrite(a, v);
        Regs[a] = v;
        if (a == 0x4C) _konPending = v;
        else if (a == 0x7C) Regs[0x7C] = 0;
    }

    static int Clamp16(int v) => v > 32767 ? 32767 : v < -32768 ? -32768 : v;

    bool RateFires(int rate) => rate != 0 && _sampleCounter % RatePeriod[rate] == 0;

    int DirEntry(int srcn, int offset)
    {
        int a = (Regs[0x5D] << 8) + srcn * 4 + offset;
        return _ram[a & 0xFFFF] | _ram[(a + 1) & 0xFFFF] << 8;
    }

    void DecodeBlock(int v)
    {
        int a = _addr[v];
        _header[v] = _ram[a & 0xFFFF];
        int b = v * 19;
        _buf.AsSpan(b + 3, 16).CopyTo(_prevBlock.AsSpan(v * 16, 16)); // for the sinc's earlier taps (SnesDsp.Interp.cs)
        _aheadValid &= ~(1 << v);
        // keep the previous block's last three samples
        _buf[b] = _buf[b + 16]; _buf[b + 1] = _buf[b + 17]; _buf[b + 2] = _buf[b + 18];
        DecodeBrr(a, _buf[b + 2], _buf[b + 1], _buf.AsSpan(b + 3, 16));
    }

    /// <summary>Decodes the 16 samples of the BRR block at <paramref name="a"/> into <paramref name="dest"/>, the two samples
    /// before it being <paramref name="old"/> and <paramref name="older"/>. Reads audio RAM only.</summary>
    void DecodeBrr(int a, int old, int older, Span<short> dest)
    {
        byte header = _ram[a & 0xFFFF];
        int shift = header >> 4, filter = header >> 2 & 3;
        for (int i = 0; i < 16; i++)
        {
            byte data = _ram[(a + 1 + (i >> 1)) & 0xFFFF];
            int nib = (i & 1) == 0 ? data >> 4 : data & 0xF;
            if (nib >= 8) nib -= 16;
            int s = shift <= 12 ? (nib << shift) >> 1 : (nib >> 3) << 12 >> 1;
            s += filter switch
            {
                1 => old + ((-old) >> 4),
                2 => old * 2 + ((-old * 3) >> 5) - older + (older >> 4),
                3 => old * 2 + ((-old * 13) >> 6) - older + ((older * 3) >> 4),
                _ => 0,
            };
            s = Clamp16(s);
            s = (short)(s << 1) >> 1; // 15-bit wrap
            dest[i] = (short)s;
            older = old; old = s;
        }
    }

    void KeyOn(int v)
    {
        int srcn = Regs[v * 16 + 4];
        _addr[v] = DirEntry(srcn, 0);
        Array.Clear(_buf, v * 19, 19);
        _counter[v] = 0;
        _env[v] = 0;
        _envMode[v] = Attack;
        _konDelay[v] = 5;
        Regs[0x7C] &= (byte)~(1 << v);
        DecodeBlock(v);
    }

    void NextBlock(int v)
    {
        byte h = _header[v];
        if ((h & 1) != 0)
        {
            Regs[0x7C] |= (byte)(1 << v);
            _addr[v] = DirEntry(Regs[v * 16 + 4], 2);
            if ((h & 2) == 0) { _envMode[v] = Release; _env[v] = 0; }
        }
        else _addr[v] = (_addr[v] + 9) & 0xFFFF;
        DecodeBlock(v);
    }

    void Envelope(int v)
    {
        int env = _env[v];
        int b = v * 16;
        byte adsr1 = Regs[b + 5], adsr2 = Regs[b + 6], gain = Regs[b + 7];
        if (_envMode[v] == Release)
        {
            env -= 8;
            _env[v] = env < 0 ? 0 : env;
            return;
        }
        int rate, step;
        if ((adsr1 & 0x80) != 0)
        {
            switch (_envMode[v])
            {
                case Attack:
                    rate = (adsr1 & 0xF) * 2 + 1;
                    step = rate == 31 ? 1024 : 32;
                    break;
                case Decay:
                    rate = (adsr1 >> 4 & 7) * 2 + 16;
                    step = -(((env - 1) >> 8) + 1);
                    break;
                default:
                    rate = adsr2 & 0x1F;
                    step = -(((env - 1) >> 8) + 1);
                    break;
            }
        }
        else if ((gain & 0x80) == 0)
        {
            env = (gain & 0x7F) * 16;
            rate = 0; step = 0;
        }
        else
        {
            rate = gain & 0x1F;
            step = (gain >> 5 & 3) switch
            {
                0 => -32,
                1 => -(((env - 1) >> 8) + 1),
                2 => 32,
                _ => env < 0x600 ? 32 : 8,
            };
        }
        if (RateFires(rate)) env += step;
        if (env < 0) env = 0;
        if (env > 0x7FF) env = 0x7FF;
        if (_envMode[v] == Attack && env >= 0x7E0) _envMode[v] = Decay;
        else if (_envMode[v] == Decay && env <= ((adsr2 >> 5) + 1) * 0x100) _envMode[v] = Sustain;
        _env[v] = env;
    }

    /// <summary>Produces the next 32 kHz sample into <see cref="OutL"/> / <see cref="OutR"/>.</summary>
    public void Sample()
    {
        _sampleCounter = (_sampleCounter + 1) % 30720; // a common multiple of every rate period
        byte flg = Regs[0x6C];
        // KON / KOFF every second sample
        _konPhase = !_konPhase;
        if (_konPhase)
        {
            int koff = Regs[0x5C];
            for (int v = 0; v < 8; v++)
            {
                if ((koff >> v & 1) != 0 && _konDelay[v] == 0) _envMode[v] = Release;
                if ((_konPending >> v & 1) != 0) KeyOn(v);
            }
            _konPending = 0;
        }
        if ((flg & 0x80) != 0)
            for (int v = 0; v < 8; v++) { _envMode[v] = Release; _env[v] = 0; }
        if (RateFires(flg & 0x1F))
            _noise = (_noise >> 1 & 0x3FFF) | ((_noise ^ (_noise >> 1)) & 1) << 14;

        int sumL = 0, sumR = 0, echoL = 0, echoR = 0;
        byte pmon = Regs[0x2D], non = Regs[0x3D], eon = Regs[0x4D];
        var g = GaussTable.Values;
        var mode = Interpolation ?? DefaultInterpolation;
        bool other = mode != SampleInterpolation.Gaussian;
        for (int v = 0; v < 8; v++)
        {
            int b = v * 16;
            if (_konDelay[v] > 0)
            {
                _konDelay[v]--;
                _out[v] = 0;
                Regs[b + 8] = 0; Regs[b + 9] = 0;
                continue;
            }
            int bb = v * 19 + (_counter[v] >> 12);
            int s, dry = 0;
            if ((non >> v & 1) != 0) dry = s = (short)(_noise << 1) >> 1;
            else
            {
                int i = _counter[v] >> 4 & 0xFF;
                s = (g[0xFF - i] * _buf[bb]) >> 10;
                s += (g[0x1FF - i] * _buf[bb + 1]) >> 10;
                s += (g[0x100 + i] * _buf[bb + 2]) >> 10;
                s = (short)s;
                s += (g[i] * _buf[bb + 3]) >> 10;
                s = Clamp16(s) >> 1;
                if (other && (_envMode[v] != Release || _env[v] != 0)) dry = OtherSample(mode, v, _counter[v]); // the dry mix only (SnesDsp.Interp.cs); a silent voice stays 0
            }
            Envelope(v);
            s = (s * _env[v]) >> 11;
            _out[v] = s;
            Regs[b + 8] = (byte)(_env[v] >> 4);
            Regs[b + 9] = (byte)(s >> 7);
            int l = (s * (sbyte)Regs[b]) >> 6, r = (s * (sbyte)Regs[b + 1]) >> 6;
            int dl = l, dr = r;
            if (other)
            {
                dry = (dry * _env[v]) >> 11;
                dl = (dry * (sbyte)Regs[b]) >> 6; dr = (dry * (sbyte)Regs[b + 1]) >> 6;
            }
            if ((MuteMask >> v & 1) == 0) { sumL = Clamp16(sumL + dl); sumR = Clamp16(sumR + dr); } // a debug mute leaves the voice out of the dry mix only (SnesDsp.Inspect.cs)
            if ((eon >> v & 1) != 0) { echoL = Clamp16(echoL + l); echoR = Clamp16(echoR + r); }
            // pitch
            int step = (Regs[b + 2] | Regs[b + 3] << 8) & 0x3FFF;
            if (v > 0 && (pmon >> v & 1) != 0) step = (step * ((_out[v - 1] >> 4) + 0x400)) >> 10;
            int c = _counter[v] + step;
            if (c > 0xFFFF)
            {
                c &= 0xFFFF;
                NextBlock(v);
            }
            _counter[v] = c;
        }
        int mainL = (sumL * (sbyte)Regs[0x0C]) >> 7, mainR = (sumR * (sbyte)Regs[0x1C]) >> 7;

        // echo
        int ea = ((Regs[0x6D] << 8) + _echoOffset) & 0xFFFF;
        _firIndex = (_firIndex + 1) & 7;
        _firL[_firIndex] = (short)(_ram[ea] | _ram[(ea + 1) & 0xFFFF] << 8) >> 1;
        _firR[_firIndex] = (short)(_ram[(ea + 2) & 0xFFFF] | _ram[(ea + 3) & 0xFFFF] << 8) >> 1;
        int firL = 0, firR = 0;
        for (int t = 0; t < 7; t++)
        {
            int k = (_firIndex - 7 + t) & 7;
            firL += (_firL[k] * (sbyte)Regs[t * 16 + 0x0F]) >> 6;
            firR += (_firR[k] * (sbyte)Regs[t * 16 + 0x0F]) >> 6;
        }
        firL = (short)firL; firR = (short)firR;
        firL = Clamp16(firL + ((_firL[_firIndex] * (sbyte)Regs[0x7F]) >> 6));
        firR = Clamp16(firR + ((_firR[_firIndex] * (sbyte)Regs[0x7F]) >> 6));
        int outL = Clamp16(mainL + ((firL * (sbyte)Regs[0x2C]) >> 7));
        int outR = Clamp16(mainR + ((firR * (sbyte)Regs[0x3C]) >> 7));
        if ((flg & 0x20) == 0)
        {
            int inL = Clamp16(echoL + ((firL * (sbyte)Regs[0x0D]) >> 7)) & ~1;
            int inR = Clamp16(echoR + ((firR * (sbyte)Regs[0x0D]) >> 7)) & ~1;
            _ram[ea] = (byte)inL; _ram[(ea + 1) & 0xFFFF] = (byte)(inL >> 8);
            _ram[(ea + 2) & 0xFFFF] = (byte)inR; _ram[(ea + 3) & 0xFFFF] = (byte)(inR >> 8);
        }
        if (_echoOffset == 0) _echoLength = (Regs[0x7D] & 0xF) << 11;
        _echoOffset += 4;
        if (_echoOffset >= _echoLength) _echoOffset = 0;

        if ((flg & 0x40) != 0) outL = outR = 0;
        OutL = outL; OutR = outR;
        if (History.On) RecordHistory();
    }

    internal bool StateIsConsistent()
    {
        for (int v = 0; v < 8; v++)
            if (_counter[v] is < 0 or > 0xFFFF || _env[v] is < 0 or > 0x7FF || _envMode[v] is < 0 or > 3) return false;
        return _echoOffset is >= 0 and < 0x10000;
    }
}
