namespace SmsCore;

/// <summary>
/// The YM2413 (OPLL) FM sound chip of the Japanese Master System and the Mark III FM unit, from Yamaha's YM2413 Application
/// Manual: 9 two-operator channels (or 6 plus 5 rhythm sounds), the register map, the phase increment (ΔP = 2^BLOCK · F-number ·
/// MULTIPLE, Table III-1 multiples), the envelope (attack, decay to the sustain level, sustain or percussive release, the key-off
/// rates RR / 7 / 5 of Figure III-1), the attack and decay times of Table III-7, the rate key scaling of Table III-2, the level
/// key scaling of Tables III-4 / III-5, total level in 0.75 dB and volume in 3 dB steps, the feedback modulation indexes of
/// Table III-6, half-wave rectified waveforms, 3.7 Hz amplitude modulation and 6.4 Hz vibrato, the rhythm slot assignment of
/// Table III-9 (rhythm output counted twice). Samples at the clock / 72.
/// </summary>
/// <remarks>
/// The manual names the fifteen built-in instruments and the rhythm sounds but does not publish their parameters (they are in
/// the chip's mask ROM). <see cref="Presets"/> are BeamRacer's own voices made for this core from the instrument names and FM
/// principles, not copies of the chip's ROM, so built-in instruments sound like their names but not exactly like the original
/// chip (docs/cleanroom/SMSCORE.md). The user instrument (instrument 0, registers 00h-07h) is exact to the manual.
/// </remarks>
public sealed partial class Ym2413
{
    const double SampleRate = 3579545.0 / 72;

    readonly byte[] _regs = new byte[0x40];
    int _address;

    // per slot (two a channel: modulator 2c, carrier 2c+1)
    readonly uint[] _phase = new uint[18];
    /// <summary>Envelope attenuation in dB (0 = loudest, 48 = silent).</summary>
    readonly float[] _env = new float[18];
    /// <summary>0 = off, 1 = attack, 2 = decay, 3 = sustain, 4 = release.</summary>
    readonly byte[] _stage = new byte[18];
    readonly bool[] _key = new bool[18];
    /// <summary>The modulator's last two outputs (feedback).</summary>
    readonly float[] _fb1 = new float[9], _fb2 = new float[9];
    uint _amPhase, _vibPhase;
    int _noise = 1;

    const byte Off = 0, Attack = 1, Decay = 2, Sustain = 3, Release = 4;
    const float Silent = 48f;

    /// <summary>The IC (reset) line: every register cleared, every slot silent.</summary>
    public void Reset()
    {
        Array.Clear(_regs);
        _address = 0;
        Array.Clear(_phase); Array.Fill(_env, Silent); Array.Clear(_stage); Array.Clear(_key);
        Array.Clear(_fb1); Array.Clear(_fb2);
        _amPhase = _vibPhase = 0;
        _noise = 1;
    }

    public Ym2413() => Reset();

    /// <summary>Port F0h: selects a register.</summary>
    public void WriteAddress(byte v) => _address = v & 0x3F;

    /// <summary>Port F1h: writes the selected register.</summary>
    public void WriteData(byte v) => _regs[_address] = v;

    /// <summary>Values a save state could carry that the chip would index with are in range.</summary>
    public bool IsConsistent()
    {
        if (_address is < 0 or >= 0x40 || _regs.Length != 0x40 || _stage.Length != 18 || _env.Length != 18) return false;
        foreach (byte s in _stage) if (s > Release) return false;
        return true;
    }

    // ---------------------------------------------------------------- tables

    /// <summary>MULTIPLE x 2 (Table III-1: 1/2, 1, 2, ... 10, 10, 12, 12, 15, 15).</summary>
    static readonly int[] Mul2 = [1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30];

    /// <summary>Level key scale at 3 dB / octave for octave 7, by the F-number's top 4 bits (Table III-5; each octave below is
    /// 3 dB less, never below 0).</summary>
    static readonly float[] KslTop = [0f, 9f, 12f, 13.875f, 15f, 16.125f, 16.875f, 17.625f, 18f, 18.75f, 19.125f, 19.5f, 19.875f, 20.25f, 20.625f, 21f];

    /// <summary>dB per sample of decay / release for each rate 0-63: 48 dB in the Table III-7 decay time (10.22 ms at rate 12.0,
    /// times 4 / (4 + RL), doubling per step of RM below 12, 1.27 ms from RM 15).</summary>
    static readonly float[] DecayStep = BuildDecay();
    /// <summary>The fraction of the attenuation the attack removes per sample for each rate (exponential approach, so that 48 dB
    /// falls to the last 0.375 dB step in the Table III-7 attack time: 0.84 ms at rate 12.0); 1 = instant (RM 15).</summary>
    static readonly float[] AttackStep = BuildAttack();

    static float[] BuildDecay()
    {
        var t = new float[64];
        for (int r = 4; r < 64; r++)
        {
            int rm = r >> 2, rl = r & 3;
            double ms = rm >= 15 ? 1.27 : 10.22 * 4 / (4 + rl) * Math.Pow(2, 12 - rm);
            t[r] = (float)(48.0 / (ms / 1000 * SampleRate));
        }
        return t;
    }

    static float[] BuildAttack()
    {
        var t = new float[64];
        for (int r = 4; r < 64; r++)
        {
            int rm = r >> 2, rl = r & 3;
            if (rm >= 15) { t[r] = 1f; continue; }
            double ms = 0.84 * 4 / (4 + rl) * Math.Pow(2, 12 - rm);
            t[r] = (float)(1 - Math.Exp(-Math.Log(128) / (ms / 1000 * SampleRate)));
        }
        return t;
    }

    /// <summary>Linear amplitude for an attenuation in 1/8 dB (0 .. 96 dB).</summary>
    static readonly float[] DbToLinear = BuildDb();

    static float[] BuildDb()
    {
        var t = new float[96 * 8 + 1];
        for (int i = 0; i < t.Length; i++) t[i] = (float)Math.Pow(10, -(i / 8.0) / 20);
        t[^1] = 0;
        return t;
    }

    const int SineBits = 12;
    static readonly float[] Sine = BuildSine();

    static float[] BuildSine()
    {
        var t = new float[1 << SineBits];
        for (int i = 0; i < t.Length; i++) t[i] = (float)Math.Sin(2 * Math.PI * i / t.Length);
        return t;
    }

    /// <summary>
    /// The built-in instruments 1-15 and the rhythm voices (16 = bass drum's two slots, 17 = hi-hat / snare, 18 = tom /
    /// cymbal), in the user instrument's 8-byte register layout: 0/1 AM, VIB, EG-TYP, KSR, MULTIPLE of modulator / carrier; 2 KSL
    /// and TL of the modulator; 3 KSL of the carrier, DC, DM, FB; 4/5 AR, DR; 6/7 SL, RR. BeamRacer's own voices (see remarks):
    /// sustained instruments use EG-TYP 1, plucked and struck ones 0; brightness comes from the modulator's level and feedback;
    /// reed sounds use a 2:1 modulator for odd harmonics.
    /// </summary>
    static readonly byte[][] Presets =
    [
        [],
        //       mod    car    KSL/TL  KSLc/FB AR/DR m AR/DR c SL/RR m SL/RR c
        /* 1 violin      */ [0x61, 0x61, 0x18, 0x06, 0xA4, 0x86, 0x21, 0x26],
        /* 2 guitar      */ [0x03, 0x01, 0x16, 0x05, 0xF6, 0xF4, 0x34, 0x45],
        /* 3 piano       */ [0x11, 0x01, 0x5C, 0x01, 0xF5, 0xE3, 0x43, 0x34],
        /* 4 flute       */ [0x61, 0x61, 0x28, 0x02, 0x83, 0x75, 0x51, 0x18],
        /* 5 clarinet    */ [0x22, 0x61, 0x22, 0x04, 0xC4, 0x95, 0x10, 0x17],
        /* 6 oboe        */ [0x24, 0x61, 0x1C, 0x05, 0xC4, 0xA5, 0x11, 0x17],
        /* 7 trumpet     */ [0x21, 0x21, 0x1A, 0x06, 0x93, 0x94, 0x21, 0x16],
        /* 8 organ       */ [0x22, 0x21, 0x26, 0x01, 0xF0, 0xF0, 0x00, 0x05],
        /* 9 horn        */ [0x21, 0x21, 0x22, 0x04, 0x74, 0x74, 0x21, 0x16],
        /* 10 synthesizer*/ [0x42, 0x21, 0x10, 0x07, 0xD3, 0xE2, 0x12, 0x15],
        /* 11 harpsichord*/ [0x05, 0x01, 0x10, 0x16, 0xF8, 0xF6, 0x56, 0x46],
        /* 12 vibraphone */ [0x87, 0x81, 0x30, 0x02, 0xF5, 0xF4, 0x54, 0x55],
        /* 13 synth bass */ [0x01, 0x00, 0x14, 0x05, 0xF5, 0xF6, 0x33, 0x46],
        /* 14 wood bass  */ [0x00, 0x00, 0x20, 0x02, 0xF4, 0xF5, 0x35, 0x47],
        /* 15 el. guitar */ [0x02, 0x01, 0x18, 0x04, 0xF5, 0xF3, 0x22, 0x35],
        /* 16 bass drum  */ [0x01, 0x00, 0x14, 0x04, 0xFA, 0xF7, 0x66, 0x57],
        /* 17 HH / SD    */ [0x01, 0x01, 0x00, 0x00, 0xF8, 0xF7, 0x67, 0x57],
        /* 18 TOM / CYM  */ [0x02, 0x01, 0x00, 0x00, 0xF7, 0xF8, 0x56, 0x67],
    ];

    // ---------------------------------------------------------------- one sample

    /// <summary>One output sample (every 72 clocks of the 3.58 MHz clock), about -1..1.</summary>
    public float Clock()
    {
        // amplitude modulation: 3.7 Hz triangle of 0..4.8 dB; vibrato: 6.4 Hz triangle of about ±7 cents
        _amPhase += (uint)(3.7 / SampleRate * 4294967296.0);
        _vibPhase += (uint)(6.4 / SampleRate * 4294967296.0);
        float amDb = Triangle(_amPhase) * 0.5f * 4.8f + 2.4f;
        float vib = Triangle(_vibPhase) * 0.004f;
        _noise = (_noise >> 1) | ((((_noise ^ (_noise >> 14)) & 1)) << 22);

        bool rhythm = (_regs[0x0E] & 0x20) != 0;
        float sum = 0;
        int melodic = rhythm ? 6 : 9;
        for (int c = 0; c < melodic; c++)
        {
            byte[] patch = PatchOf(_regs[0x30 + c] >> 4);
            bool key = (_regs[0x20 + c] & 0x10) != 0;
            float v = TwoOperator(c, patch, key, key, _regs[0x30 + c] & 0x0F, amDb, vib);
            _channelOut[c] = v;
            if ((MuteMask >> c & 1) == 0) sum += v;
        }
        if (rhythm)
        {
            byte r = _regs[0x0E];
            // bass drum: channel 7 as a normal two-operator voice, volume in register 36h
            float bd = 2 * TwoOperator(6, Presets[16], (r & 0x10) != 0, (r & 0x10) != 0, _regs[0x36] & 0x0F, amDb, vib);
            _channelOut[6] = bd;
            if ((MuteMask >> 6 & 1) == 0) sum += bd;
            // hi-hat (slot 14) and snare (slot 15) on channel 8, tom (slot 16) and cymbal (slot 17) on channel 9
            sum += 2 * RhythmSlots(amDb, vib);
        }
        else
        {
            // keep the rhythm slots' envelopes released when rhythm mode is off
        }
        return sum * 0.08f;
    }

    static float Triangle(uint phase)
    {
        float x = phase / 4294967296f;
        return x < 0.5f ? x * 4 - 1 : 3 - x * 4;
    }

    byte[] PatchOf(int inst) => inst == 0 ? _regs : Presets[inst];

    int Fnum(int c) => _regs[0x10 + c] | (_regs[0x20 + c] & 1) << 8;
    int Block(int c) => (_regs[0x20 + c] >> 1) & 7;

    /// <summary>A melodic channel (or the bass drum): modulator into carrier, the modulator fed back on itself.</summary>
    float TwoOperator(int c, byte[] p, bool keyMod, bool keyCar, int volume, float amDb, float vib)
    {
        int fnum = Fnum(c), block = Block(c);
        bool sus = (_regs[0x20 + c] & 0x20) != 0;
        int m = 2 * c, k = 2 * c + 1;
        Envelope(m, p[0], p[4], p[6], keyMod, sus, fnum, block);
        Envelope(k, p[1], p[5], p[7], keyCar, sus, fnum, block);
        Advance(m, p[0], fnum, block, vib);
        Advance(k, p[1], fnum, block, vib);

        int fb = p[3] & 7;
        float feedback = fb == 0 ? 0 : (_fb1[c] + _fb2[c]) * 0.5f * (2f * MathF.Pow(2, fb - 7));
        float modDb = _env[m] + (p[2] & 0x3F) * 0.75f + Ksl(p[2] >> 6, fnum, block) + ((p[0] & 0x80) != 0 ? amDb : 0);
        float mod = Operator(m, feedback, modDb, (p[3] & 0x08) != 0);
        _fb2[c] = _fb1[c];
        _fb1[c] = mod;
        float carDb = _env[k] + volume * 3f + Ksl(p[3] >> 6, fnum, block) + ((p[1] & 0x80) != 0 ? amDb : 0);
        // a full-scale modulator moves the carrier's phase by 4π (two cycles), the largest index of Table III-6
        return Operator(k, mod * 2f, carDb, (p[3] & 0x10) != 0);
    }

    float RhythmSlots(float amDb, float vib)
    {
        byte r = _regs[0x0E];
        int f7 = Fnum(7), b7 = Block(7), f8 = Fnum(8), b8 = Block(8);
        byte[] hs = Presets[17], tc = Presets[18];
        Envelope(14, hs[0], hs[4], hs[6], (r & 0x01) != 0, false, f7, b7);
        Envelope(15, hs[1], hs[5], hs[7], (r & 0x08) != 0, false, f7, b7);
        Envelope(16, tc[0], tc[4], tc[6], (r & 0x04) != 0, false, f8, b8);
        Envelope(17, tc[1], tc[5], tc[7], (r & 0x02) != 0, false, f8, b8);
        Advance(14, hs[0], f7, b7, vib);
        Advance(15, hs[1], f7, b7, vib);
        Advance(16, tc[0], f8, b8, vib);
        Advance(17, tc[1], f8, b8, vib);
        float noise = (_noise & 1) != 0 ? 1f : -1f;
        // hi-hat and cymbal: a metallic square from the two high slots' phases, the hi-hat with noise mixed in
        bool sq14 = (_phase[14] >> 31) != 0, sq17 = (_phase[17] >> 30 & 1) != 0;
        float metal = sq14 ^ sq17 ? 1f : -1f;
        float hh = Level(_env[14] + (_regs[0x37] >> 4) * 3f) * (0.5f * metal + 0.5f * noise);
        float sd = Level(_env[15] + (_regs[0x37] & 0x0F) * 3f) * (0.6f * noise + 0.4f * Sine[_phase[15] >> (32 - SineBits)]);
        float tom = Level(_env[16] + (_regs[0x38] >> 4) * 3f) * Sine[_phase[16] >> (32 - SineBits)];
        float cym = Level(_env[17] + (_regs[0x38] & 0x0F) * 3f) * metal;
        _ = amDb;
        // the viewer's channels 8 and 9 (Ym2413.Inspect.cs): hi-hat with snare, tom with cymbal
        _channelOut[7] = 2 * (hh + sd);
        _channelOut[8] = 2 * (tom + cym);
        return ((MuteMask >> 7 & 1) == 0 ? hh + sd : 0) + ((MuteMask >> 8 & 1) == 0 ? tom + cym : 0);
    }

    static float Level(float db) => db >= 96 ? 0 : DbToLinear[(int)(db * 8)];

    float Operator(int slot, float phaseOffset, float db, bool rectify)
    {
        if (_env[slot] >= Silent) return 0;
        uint ph = _phase[slot] + (uint)(int)(phaseOffset * 4294967296f / 2f * 2f);
        float s = Sine[ph >> (32 - SineBits)];
        if (rectify && s < 0) s = 0;
        return s * Level(db);
    }

    static float Ksl(int ksl, int fnum, int block)
    {
        if (ksl == 0) return 0;
        float db = Math.Max(0f, KslTop[fnum >> 5] - 3f * (7 - block));
        // KSL bits D7 D6: 10 = 1.5 dB / octave, 01 = 3, 11 = 6 (Table III-4)
        return ksl switch { 2 => db * 0.5f, 1 => db, _ => db * 2 };
    }

    void Advance(int slot, byte reg, int fnum, int block, float vib)
    {
        // one cycle is 2^32: F-number · 2^BLOCK · MULTIPLE / 2^19 cycles a sample
        double inc = (double)fnum * (1 << block) * Mul2[reg & 0x0F] / 2 * 8192.0 * (1 + ((reg & 0x40) != 0 ? vib : 0));
        _phase[slot] += (uint)(ulong)inc;
    }

    /// <summary>Runs a slot's envelope one sample. Key on starts the attack (and the phase from 0); key off releases at RR for a
    /// sustained voice, at rate 7 for a percussive one, at 5 with SUS on.</summary>
    void Envelope(int slot, byte reg, byte arDr, byte slRr, bool key, bool sus, int fnum, int block)
    {
        bool sustained = (reg & 0x20) != 0;
        int ks = (reg & 0x10) != 0 ? (block << 1) | (fnum >> 8) : block >> 1;
        if (key && !_key[slot]) { _stage[slot] = Attack; _phase[slot] = 0; }
        else if (!key && _key[slot] && _stage[slot] != Off) _stage[slot] = Release;
        _key[slot] = key;
        switch (_stage[slot])
        {
            case Attack:
                {
                    int r = arDr >> 4;
                    if (r == 0) break;
                    float step = AttackStep[Math.Min(63, r * 4 + ks)];
                    _env[slot] -= _env[slot] * step + 0.01f;
                    if (_env[slot] <= 0) { _env[slot] = 0; _stage[slot] = Decay; }
                    break;
                }
            case Decay:
                {
                    float sl = (slRr >> 4) * 3f;
                    int r = arDr & 0x0F;
                    if (r != 0) _env[slot] += DecayStep[Math.Min(63, r * 4 + ks)];
                    if (_env[slot] >= sl) { _env[slot] = Math.Max(_env[slot], sl); _stage[slot] = Sustain; }
                    break;
                }
            case Sustain:
                if (!sustained)
                {
                    // a percussive voice keeps decaying at its release rate while the key is held
                    int r = slRr & 0x0F;
                    if (r != 0) _env[slot] += DecayStep[Math.Min(63, r * 4 + ks)];
                }
                break;
            case Release:
                {
                    int r = sus ? 5 : sustained ? slRr & 0x0F : 7;
                    if (r != 0) _env[slot] += DecayStep[Math.Min(63, r * 4 + ks)];
                    break;
                }
        }
        if (_env[slot] >= Silent) { _env[slot] = Silent; if (_stage[slot] is Release or Sustain) _stage[slot] = Off; }
    }
}
