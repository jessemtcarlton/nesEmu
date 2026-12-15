namespace NesCore.Audio;

/// <summary>
/// VRC7 FM audio: a cut-down Yamaha YM2413 (OPLL) with 6 two-operator channels, 15 built-in patches plus one custom
/// patch, no rhythm mode. Written from the public OPLL documentation (NESdev wiki "VRC7 audio", YM2413 application
/// manual, the structure of emu2413 / Nuked-OPLL); it is an "accurate-enough" integer model, not a die-accurate one:
///  * one output sample every 36 CPU cycles (about 49716 Hz, the OPLL sample rate), held in between;
///  * 10-bit phase index (19-bit accumulator), log-sine + exp tables, attenuation in 0.1875 dB units (48 dB range);
///  * 7-bit envelope (0.375 dB steps) with OPL-style rate/counter timing, damp phase on key-on, KSR/KSL, SL, sustain
///    flag, AM (3.7 Hz) and vibrato (6.4 Hz) LFOs, modulator feedback, half-sine waveforms.
/// Register interface: select ($9010 / $9008) and data ($9030 / $9028).
/// Mix level: sum of the 6 carriers (+-2047 each) * 0.2 / 2047, i.e. one full-volume channel peaks around 0.2 of
/// 2A03 full scale and six at once reach 1.2 (typical music uses 2-4 voices).
/// </summary>
public sealed class Vrc7Audio
{
    static readonly byte[][] Patches =
    {
        new byte[8], // 0 = custom
        new byte[] { 0x03, 0x21, 0x05, 0x06, 0xE8, 0x81, 0x42, 0x27 },
        new byte[] { 0x13, 0x41, 0x14, 0x0D, 0xD8, 0xF6, 0x23, 0x12 },
        new byte[] { 0x11, 0x11, 0x08, 0x08, 0xFA, 0xB2, 0x20, 0x12 },
        new byte[] { 0x31, 0x61, 0x0C, 0x07, 0xA8, 0x64, 0x61, 0x27 },
        new byte[] { 0x32, 0x21, 0x1E, 0x06, 0xE1, 0x76, 0x01, 0x28 },
        new byte[] { 0x02, 0x01, 0x06, 0x00, 0xA3, 0xE2, 0xF4, 0xF4 },
        new byte[] { 0x21, 0x61, 0x1D, 0x07, 0x82, 0x81, 0x11, 0x07 },
        new byte[] { 0x23, 0x21, 0x22, 0x17, 0xA2, 0x72, 0x01, 0x17 },
        new byte[] { 0x35, 0x11, 0x25, 0x00, 0x40, 0x73, 0x72, 0x01 },
        new byte[] { 0xB5, 0x01, 0x0F, 0x0F, 0xA8, 0xA5, 0x51, 0x02 },
        new byte[] { 0x17, 0xC1, 0x24, 0x07, 0xF8, 0xF8, 0x22, 0x12 },
        new byte[] { 0x71, 0x23, 0x11, 0x06, 0x65, 0x74, 0x18, 0x16 },
        new byte[] { 0x01, 0x02, 0xD3, 0x05, 0xC9, 0x95, 0x03, 0x02 },
        new byte[] { 0x61, 0x63, 0x0C, 0x00, 0x94, 0xC0, 0x33, 0xF6 },
        new byte[] { 0x21, 0x72, 0x0D, 0x00, 0xC1, 0xD5, 0x56, 0x06 },
    };

    static readonly int[] MlTab = { 1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30 }; // multiplier * 2
    static readonly int[] KslTab = { 0, 32, 40, 45, 48, 51, 53, 55, 56, 58, 59, 60, 61, 62, 63, 64 }; // 0.75 dB units
    static readonly int[] PmTab =
    {
        0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 1, 0, 0, 0, -1, 0,
        0, 1, 2, 1, 0, -1, -2, -1,
        0, 1, 3, 1, 0, -1, -3, -1,
        0, 2, 4, 2, 0, -2, -4, -2,
        0, 2, 5, 2, 0, -2, -5, -2,
        0, 3, 6, 3, 0, -3, -6, -3,
        0, 3, 7, 3, 0, -3, -7, -3,
    };
    static readonly int[] IncPattern =
    {
        0, 1, 0, 1, 0, 1, 0, 1,
        0, 1, 0, 1, 1, 1, 0, 1,
        0, 1, 1, 1, 0, 1, 1, 1,
        0, 1, 1, 1, 1, 1, 1, 1,
    };
    static readonly int[] LogSin = new int[256]; // attenuation (0.1875 dB units) of a quarter sine
    static readonly int[] ExpTab = new int[256]; // attenuation -> amplitude (max 2047)

    static Vrc7Audio()
    {
        for (int i = 0; i < 256; i++)
        {
            double s = Math.Sin((i + 0.5) * Math.PI / 512.0);
            LogSin[i] = (int)Math.Round(-20.0 * Math.Log10(s) / 0.1875);
            ExpTab[i] = (int)Math.Round(2047.0 * Math.Pow(10.0, -i * 0.1875 / 20.0));
        }
    }

    const int Attack = 0, Decay = 1, Sustain = 2, Release = 3, Damp = 4;

    // register file
    readonly byte[] _custom = new byte[8];
    int _regAddr;
    public bool Muted;

    // per channel
    readonly int[] _fnum = new int[6], _block = new int[6], _inst = new int[6], _vol = new int[6];
    readonly bool[] _key = new bool[6], _sus = new bool[6];
    readonly int[] _fb0 = new int[6], _fb1 = new int[6];
    // per operator (ch*2 + 0 = modulator, +1 = carrier)
    readonly int[] _phase = new int[12], _eg = new int[12], _state = new int[12];

    int _divider, _egCounter, _amSub, _amPos, _pmSub, _pmPos;
    public float Output;

    public Vrc7Audio() { Reset(); }

    public void Reset()
    {
        Array.Clear(_custom); _regAddr = 0; Muted = false;
        Array.Clear(_fnum); Array.Clear(_block); Array.Clear(_inst); Array.Clear(_vol);
        Array.Clear(_key); Array.Clear(_sus); Array.Clear(_fb0); Array.Clear(_fb1);
        Array.Clear(_phase);
        for (int i = 0; i < 12; i++) { _eg[i] = 127; _state[i] = Release; }
        _divider = 0; _egCounter = 0; _amSub = _amPos = _pmSub = _pmPos = 0; Output = 0;
    }

    public void WriteAddress(byte v) => _regAddr = v;

    public void WriteData(byte v)
    {
        int r = _regAddr & 0x3F;
        if (r < 8) { _custom[r] = v; return; }
        int ch = r & 0xF;
        if (ch > 5) return;
        switch (r & 0x30)
        {
            case 0x10: _fnum[ch] = (_fnum[ch] & 0x100) | v; break;
            case 0x20:
                _fnum[ch] = (_fnum[ch] & 0xFF) | ((v & 1) << 8);
                _block[ch] = (v >> 1) & 7;
                _sus[ch] = (v & 0x20) != 0;
                bool key = (v & 0x10) != 0;
                if (key && !_key[ch])
                {
                    for (int o = 0; o < 2; o++) _state[ch * 2 + o] = Damp;
                }
                else if (!key && _key[ch])
                {
                    for (int o = 0; o < 2; o++) _state[ch * 2 + o] = Release;
                }
                _key[ch] = key;
                break;
            case 0x30: _inst[ch] = v >> 4; _vol[ch] = v & 0xF; break;
        }
    }

    public void Clock()
    {
        if (++_divider < 36) return;
        _divider = 0;
        Tick();
    }

    byte[] Patch(int ch) => _inst[ch] == 0 ? _custom : (_patchSet ?? Patches)[_inst[ch]];

    /// <summary>Replacement instrument ROM (NSFe "VRC7" chunk): 16 patches of 8 bytes (patch 0 ignored; extra rhythm bytes ignored). Null = built-in VRC7 set.</summary>
    [NonState] byte[][]? _patchSet;
    public void SetPatchSet(byte[]? data)
    {
        if (data == null || data.Length < 128) { _patchSet = null; return; }
        var t = new byte[16][];
        t[0] = new byte[8];
        for (int i = 1; i < 16; i++) t[i] = data.AsSpan(i * 8, 8).ToArray();
        _patchSet = t;
    }

    int EgInc(int rate)
    {
        int h = rate >> 2, l = rate & 3;
        if (h == 0) return 0;
        if (h >= 13) return (l + 1) << (h - 13);
        int shift = 12 - h;
        if ((_egCounter & ((1 << shift) - 1)) != 0) return 0;
        return IncPattern[l * 8 + ((_egCounter >> shift) & 7)];
    }

    static int Rks(int fnum, int block, bool ksr) { int r = (block << 1) | (fnum >> 8); return ksr ? r : r >> 2; }

    void UpdateEg(int ch, int op, byte[] p)
    {
        int i = ch * 2 + op;
        int b0 = p[op];
        bool egt = (b0 & 0x20) != 0;
        int rks = Rks(_fnum[ch], _block[ch], (b0 & 0x10) != 0);
        int ar = p[4 + op] >> 4, dr = p[4 + op] & 0xF, sl = p[6 + op] >> 4, rr = p[6 + op] & 0xF;
        switch (_state[i])
        {
            case Damp:
                _eg[i] += EgInc(12 * 4);
                if (_eg[i] >= 127)
                {
                    _eg[i] = 127; _phase[i] = 0; _state[i] = Attack;
                }
                break;
            case Attack:
                if (ar == 0) break;
                if (ar == 15) _eg[i] = 0;
                else
                {
                    int inc = EgInc(ar * 4 + rks);
                    if (inc != 0) _eg[i] += ((~_eg[i]) * inc) >> 3;
                }
                if (_eg[i] <= 0) { _eg[i] = 0; _state[i] = Decay; }
                break;
            case Decay:
                if (dr != 0) _eg[i] += EgInc(dr * 4 + rks);
                if (_eg[i] >= sl * 8) { if (_eg[i] > 127) _eg[i] = 127; _state[i] = Sustain; }
                if (_eg[i] > 127) _eg[i] = 127;
                break;
            case Sustain:
                if (!egt && rr != 0) { _eg[i] += EgInc(rr * 4 + rks); if (_eg[i] > 127) _eg[i] = 127; }
                break;
            default: // Release
                int r = _sus[ch] ? 5 : (egt ? rr : 7);
                if (r != 0) { _eg[i] += EgInc(r * 4 + rks); if (_eg[i] > 127) _eg[i] = 127; }
                break;
        }
    }

    static int Wave(int index, int att, bool half)
    {
        index &= 1023;
        bool neg = index >= 512;
        if (neg && half) return 0;
        int q = index & 511;
        if (q >= 256) q = 511 - q;
        int l = LogSin[q] + att;
        if (l >= 255) return 0;
        int a = ExpTab[l];
        return neg ? -a : a;
    }

    void Tick()
    {
        // LFOs: AM triangle of 210 steps advancing every 64 samples, vibrato 8 steps every 1024 samples
        if (++_amSub == 64) { _amSub = 0; if (++_amPos == 210) _amPos = 0; }
        if (++_pmSub == 1024) { _pmSub = 0; _pmPos = (_pmPos + 1) & 7; }
        int am = _amPos < 105 ? _amPos >> 3 : (209 - _amPos) >> 3;
        _egCounter++;

        int mix = 0;
        for (int ch = 0; ch < 6; ch++)
        {
            byte[] p = Patch(ch);
            int fnum = _fnum[ch], blk = _block[ch];
            int pm = PmTab[((fnum >> 6) & 7) * 8 + _pmPos];

            int ksl = KslTab[fnum >> 5] - 8 * (7 - blk);
            if (ksl < 0) ksl = 0;

            // phase generators + envelopes
            for (int op = 0; op < 2; op++)
            {
                int i = ch * 2 + op;
                int b0 = p[op];
                int fm = (fnum << 1) + ((b0 & 0x40) != 0 ? pm : 0);
                _phase[i] = (_phase[i] + (((fm * MlTab[b0 & 0xF]) << blk) >> 2)) & 0x7FFFF;
                UpdateEg(ch, op, p);
            }

            // modulator
            int modAtt = (p[2] & 0x3F) * 4 + _eg[ch * 2] * 2;
            int kl = p[2] >> 6;
            if (kl != 0) modAtt += (ksl >> (3 - kl)) * 4;
            if ((p[0] & 0x80) != 0) modAtt += am * 2;
            int fb = p[3] & 7;
            int fbIn = fb != 0 ? (_fb0[ch] + _fb1[ch]) >> (8 - fb) : 0;
            int mod = Wave((_phase[ch * 2] >> 9) + fbIn, modAtt, (p[3] & 8) != 0);
            _fb1[ch] = _fb0[ch]; _fb0[ch] = mod;

            // carrier
            int carAtt = _vol[ch] * 16 + _eg[ch * 2 + 1] * 2;
            kl = p[3] >> 6;
            if (kl != 0) carAtt += (ksl >> (3 - kl)) * 4;
            if ((p[1] & 0x80) != 0) carAtt += am * 2;
            mix += Wave((_phase[ch * 2 + 1] >> 9) + mod, carAtt, (p[3] & 0x10) != 0);
        }
        Output = Muted ? 0f : mix * (0.2f / 2047f);
    }
}
