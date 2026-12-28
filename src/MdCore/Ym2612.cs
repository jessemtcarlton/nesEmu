namespace MdCore;

/// <summary>
/// The Yamaha YM2612 (OPN2) FM chip of the Mega Drive, written clean-room from the OPN / OPNA application manuals, Sega's
/// sound documentation and published hardware measurements (docs/cleanroom/MDCORE.md, "YM2612"): six 4-operator channels with
/// the eight algorithms, feedback, detune, multiple, key scaling and the documented envelope generator (updated every third
/// sample, increment patterns per rate), SSG-EG, LFO tremolo and vibrato, channel 3's per-operator frequencies and CSM key-on
/// by timer A, the DAC on channel 6, timers A and B and the busy flag. One <see cref="Clock"/> produces one output sample
/// (144 68000 clocks, 53.27 kHz on NTSC); each channel's 14-bit output is cut to the chip's 9-bit DAC, offset by the Model 1
/// ladder step when <see cref="Ladder"/> is on, and summed per side.
/// <para>Scale: <see cref="Left"/> / <see cref="Right"/> are the sum of the six channels' 9-bit DAC values times 32, so one
/// channel at full scale is -8192..8160 (plus the ladder step of 4 x 32 = 128) and all six about +-50000.</para>
/// </summary>
public sealed partial class Ym2612
{
    const int Channels = 6, Operators = 24;
    const byte EgAttack = 0, EgDecay = 1, EgSustain = 2, EgRelease = 3;
    const int MaxAtt = 0x3FF;

    /// <summary>The Model 1 DAC's "ladder effect": every channel's output is pushed 4 DAC steps away from zero, the crossover
    /// gap of the discrete resistor ladder, which makes quiet notes louder and distorted. On by default (the sound of the
    /// first consoles); off gives the clean output of later revisions.</summary>
    public bool Ladder = true;

    /// <summary>The last sample (see the class summary for the scale).</summary>
    public int Left, Right;

    // ---------------------------------------------------------------- global registers
    readonly byte[] _address = new byte[2];
    byte _lfoReg;              // 22h: bit 3 enable, bits 0-2 frequency
    int _lfoCounter;           // 7-bit LFO position
    int _lfoDiv;
    int _timerAValue;          // 10-bit N of timer A (24h, 25h)
    int _timerBValue;          // 8-bit N of timer B (26h)
    int _timerA, _timerB, _timerBSub;
    byte _mode;                // 27h: channel 3 mode bits 6-7, enable bits 2-3, load bits 0-1
    byte _status;              // bit 0 timer A, bit 1 timer B overflowed
    int _busy;                 // Clock() calls until the busy flag drops
    byte _dac = 0x80;
    bool _dacEnable;
    int _egDiv;
    int _egCounter;
    bool _csmKeyed;

    // ---------------------------------------------------------------- channels
    readonly int[] _fnum = new int[Channels];
    readonly byte[] _block = new byte[Channels];
    readonly byte[] _latch = new byte[2];          // A4h-A6h write latch per part
    readonly int[] _fnum3 = new int[3];            // channel 3 special mode, operators 1, 2, 3
    readonly byte[] _block3 = new byte[3];
    byte _latch3;                                  // ACh-AEh write latch
    readonly byte[] _algorithm = new byte[Channels];
    readonly byte[] _feedback = new byte[Channels];
    readonly byte[] _pan = new byte[Channels];      // bit 1 left, bit 0 right
    readonly byte[] _ams = new byte[Channels];
    readonly byte[] _pms = new byte[Channels];
    readonly int[] _fbOut1 = new int[Channels], _fbOut2 = new int[Channels];

    // ---------------------------------------------------------------- operators (channel * 4 + slot, slot 0..3 = operators 1..4)
    readonly byte[] _dt = new byte[Operators], _mul = new byte[Operators], _tl = new byte[Operators], _ks = new byte[Operators];
    readonly byte[] _ar = new byte[Operators], _d1r = new byte[Operators], _d2r = new byte[Operators];
    readonly byte[] _sl = new byte[Operators], _rr = new byte[Operators], _amOn = new byte[Operators], _ssg = new byte[Operators];
    readonly int[] _phase = new int[Operators], _inc = new int[Operators];
    readonly byte[] _kc = new byte[Operators];
    readonly int[] _att = new int[Operators];
    readonly byte[] _egState = new byte[Operators];
    readonly bool[] _key = new bool[Operators], _keyReg = new bool[Operators], _ssgInv = new bool[Operators];

    /// <summary>A chip at power on: every register 0, both sides of every channel on, operators silent.</summary>
    public Ym2612() => Reset();

    /// <summary>The state after the chip's reset line: registers cleared, timers stopped, channels panned centre, silent.</summary>
    public void Reset()
    {
        _address[0] = _address[1] = 0;
        _lfoReg = 0; _lfoCounter = 0; _lfoDiv = 0;
        _timerAValue = _timerBValue = _timerA = _timerB = _timerBSub = 0;
        _mode = 0; _status = 0; _busy = 0; _dac = 0x80; _dacEnable = false;
        _egDiv = 0; _egCounter = 0; _csmKeyed = false;
        _latch[0] = _latch[1] = 0; _latch3 = 0;
        for (int i = 0; i < 3; i++) { _fnum3[i] = 0; _block3[i] = 0; }
        for (int c = 0; c < Channels; c++)
        {
            _fnum[c] = 0; _block[c] = 0; _algorithm[c] = 0; _feedback[c] = 0; _pan[c] = 3; _ams[c] = 0; _pms[c] = 0;
            _fbOut1[c] = _fbOut2[c] = 0;
        }
        for (int o = 0; o < Operators; o++)
        {
            _dt[o] = _mul[o] = _tl[o] = _ks[o] = _ar[o] = _d1r[o] = _d2r[o] = _sl[o] = _rr[o] = _amOn[o] = _ssg[o] = 0;
            _phase[o] = _inc[o] = 0; _kc[o] = 0;
            _att[o] = MaxAtt; _egState[o] = EgRelease;
            _key[o] = _keyReg[o] = _ssgInv[o] = false;
        }
        Left = Right = 0;
    }

    // ---------------------------------------------------------------- register interface

    /// <summary>A write to the address port of part 0 (A04000h) or part 1 (A04002h).</summary>
    /// <summary>The chip debugger's listener (NesCore.ChipStudio): told every register write while attached. Not state.</summary>
    [NesCore.NonState] public NesCore.ChipStudio.IChipWriteSink? WriteSink;

    /// <summary>A write to the address port of part 0 or part 1.</summary>
    public void WriteAddress(int part, byte value) => _address[part & 1] = value;

    /// <summary>A write to the data port of part 0 (A04001h) or part 1 (A04003h); the register is the last address written
    /// to that part. Raises the busy flag (<see cref="ReadStatus"/>).</summary>
    public void WriteData(int part, byte value)
    {
        part &= 1;
        WriteSink?.ChipWrite(part << 8 | _address[part], value);
        int a = _address[part];
        // 32 internal clocks (192 68000 clocks, 1.33 samples): busy until the second sample boundary from now
        _busy = 2;
        if (a < 0x30)
        {
            if (part == 0) WriteGlobal(a, value);
            return;
        }
        int ch = a & 3;
        if (a < 0xA0)
        {
            if (ch == 3) return;
            ch += part * 3;
            WriteOperator(a & 0xF0, ch * 4 + SlotOfOffset[(a >> 2) & 3], ch, value);
            return;
        }
        switch (a & 0xFC)
        {
            case 0xA0:
                if (ch == 3) return;
                ch += part * 3;
                _fnum[ch] = (_latch[part] & 7) << 8 | value;
                _block[ch] = (byte)(_latch[part] >> 3 & 7);
                UpdateFrequency(ch);
                break;
            case 0xA4:
                if (ch != 3) _latch[part] = (byte)(value & 0x3F);
                break;
            case 0xA8:
                if (ch == 3 || part != 0) return;
                {
                    int slot = ch == 0 ? 2 : ch - 1;   // A8h operator 3, A9h operator 1, AAh operator 2
                    _fnum3[slot] = (_latch3 & 7) << 8 | value;
                    _block3[slot] = (byte)(_latch3 >> 3 & 7);
                    UpdateFrequency(2);
                }
                break;
            case 0xAC:
                if (ch != 3 && part == 0) _latch3 = (byte)(value & 0x3F);
                break;
            case 0xB0:
                if (ch == 3) return;
                ch += part * 3;
                _algorithm[ch] = (byte)(value & 7);
                _feedback[ch] = (byte)(value >> 3 & 7);
                break;
            case 0xB4:
                if (ch == 3) return;
                ch += part * 3;
                _pan[ch] = (byte)(value >> 6);
                _ams[ch] = (byte)(value >> 4 & 3);
                _pms[ch] = (byte)(value & 7);
                UpdateFrequency(ch);
                break;
        }
    }

    /// <summary>The status byte: bit 7 busy (a data write less than 32 internal clocks ago), bit 1 timer B and bit 0 timer A
    /// overflowed (while their flag is enabled).</summary>
    public byte ReadStatus() => (byte)(_status | (_busy > 0 ? 0x80 : 0));

    void WriteGlobal(int a, byte v)
    {
        switch (a)
        {
            case 0x22:
                _lfoReg = (byte)(v & 0x0F);
                if ((v & 8) == 0) { _lfoCounter = 0; _lfoDiv = 0; }
                for (int c = 0; c < Channels; c++) UpdateFrequency(c);
                break;
            case 0x24: _timerAValue = (_timerAValue & 3) | v << 2; break;
            case 0x25: _timerAValue = (_timerAValue & 0x3FC) | (v & 3); break;
            case 0x26: _timerBValue = v; break;
            case 0x27:
                {
                    // a load bit going on starts its timer from N
                    if ((v & 1) != 0 && (_mode & 1) == 0) _timerA = _timerAValue;
                    if ((v & 2) != 0 && (_mode & 2) == 0) _timerB = _timerBValue;
                    if ((v & 0x10) != 0) _status &= 0xFE;
                    if ((v & 0x20) != 0) _status &= 0xFD;
                    bool special = (_mode & 0xC0) != 0;
                    _mode = (byte)(v & 0xCF);
                    if (special != ((_mode & 0xC0) != 0)) UpdateFrequency(2);
                }
                break;
            case 0x28:
                {
                    int ch = v & 3;
                    if (ch == 3) return;
                    if ((v & 4) != 0) ch += 3;
                    for (int s = 0; s < 4; s++)
                    {
                        int op = ch * 4 + s;
                        bool on = (v >> (4 + s) & 1) != 0;
                        _keyReg[op] = on;
                        if (on) KeyOn(op);
                        else if (!(_csmKeyed && ch == 2)) KeyOff(op);
                    }
                }
                break;
            case 0x2A: _dac = v; break;
            case 0x2B: _dacEnable = (v & 0x80) != 0; break;
        }
    }

    void WriteOperator(int reg, int op, int ch, byte v)
    {
        switch (reg)
        {
            case 0x30:
                _dt[op] = (byte)(v >> 4 & 7);
                _mul[op] = (byte)(v & 15);
                UpdateFrequency(ch);
                break;
            case 0x40: _tl[op] = (byte)(v & 0x7F); break;
            case 0x50: _ks[op] = (byte)(v >> 6); _ar[op] = (byte)(v & 31); break;
            case 0x60: _amOn[op] = (byte)(v >> 7); _d1r[op] = (byte)(v & 31); break;
            case 0x70: _d2r[op] = (byte)(v & 31); break;
            case 0x80: _sl[op] = (byte)(v >> 4); _rr[op] = (byte)(v & 15); break;
            case 0x90: _ssg[op] = (byte)(v & 15); break;
        }
    }

    // ---------------------------------------------------------------- frequency

    bool Special => (_mode & 0xC0) != 0;

    /// <summary>Recomputes the phase increments and key codes of a channel's operators (after a frequency, detune or multiple
    /// write, and every sample while vibrato moves them).</summary>
    void UpdateFrequency(int ch)
    {
        int pmStep = 0;
        if ((_lfoReg & 8) != 0 && _pms[ch] != 0)
        {
            int c = _lfoCounter >> 2;               // 32 steps per LFO cycle
            int q = c & 7;
            if ((c & 8) != 0) q = 7 - q;
            pmStep = (c & 16) != 0 ? -q : q;
        }
        bool special = ch == 2 && Special;
        for (int s = 0; s < 4; s++)
        {
            int fnum, block;
            if (special && s < 3) { fnum = _fnum3[s]; block = _block3[s]; }
            else { fnum = _fnum[ch]; block = _block[ch]; }
            int op = ch * 4 + s;
            // key code: block and the top bits of the frequency number (OPN manual: N4 = F11, N3 = F11 & (F10|F9|F8) | !F11 & F10 & F9 & F8)
            int f11 = fnum >> 10 & 1, f10 = fnum >> 9 & 1, f9 = fnum >> 8 & 1, f8 = fnum >> 7 & 1;
            int n3 = f11 != 0 ? (f10 | f9 | f8) : (f10 & f9 & f8);
            int kc = block << 2 | f11 << 1 | n3;
            _kc[op] = (byte)kc;
            int f = fnum;
            if (pmStep != 0) f += fnum * PmDepth[_pms[ch]] * pmStep >> 16;
            int basic = (f << block >> 1) & 0x1FFFF;
            int dt = _dt[op];
            if ((dt & 3) != 0)
            {
                int d = DetuneTable[((dt & 3) - 1) * 32 + kc];
                basic = (dt & 4) != 0 ? basic - d : basic + d;
                basic &= 0x1FFFF;
            }
            int mul = _mul[op];
            _inc[op] = (mul == 0 ? basic >> 1 : basic * mul) & 0xFFFFF;
        }
    }

    // ---------------------------------------------------------------- envelope

    void KeyOn(int op)
    {
        if (_key[op]) return;
        _key[op] = true;
        _phase[op] = 0;
        _ssgInv[op] = false;
        if (Rate(op, _ar[op]) >= 62) { _att[op] = 0; EnterDecay(op); }
        else _egState[op] = EgAttack;
    }

    void KeyOff(int op)
    {
        if (!_key[op]) return;
        _key[op] = false;
        // an inverted SSG-EG level becomes the real level the release starts from
        if (SsgInverted(op)) _att[op] = (0x200 - _att[op]) & MaxAtt;
        _egState[op] = EgRelease;
    }

    void EnterDecay(int op)
    {
        _egState[op] = EgDecay;
        if (_att[op] >= SustainLevel(op)) _egState[op] = EgSustain;
    }

    int SustainLevel(int op) => _sl[op] == 15 ? 0x3E0 : _sl[op] << 5;

    /// <summary>The effective rate 0..63 for a 5-bit rate setting: 0 stays 0, else twice the setting plus the key-scale part of
    /// the key code.</summary>
    int Rate(int op, int setting) => setting == 0 ? 0 : Math.Min(63, setting * 2 + (_kc[op] >> (3 - _ks[op])));

    bool SsgInverted(int op)
    {
        int ssg = _ssg[op];
        return (ssg & 8) != 0 && _egState[op] != EgRelease && (_ssgInv[op] ^ ((ssg & 4) != 0));
    }

    /// <summary>SSG-EG at the end of a cycle (level at or past 200h): hold, alternate the inversion and/or restart.</summary>
    void SsgStep(int op)
    {
        int ssg = _ssg[op];
        if ((ssg & 8) == 0 || _att[op] < 0x200 || _egState[op] is EgAttack or EgRelease) return;
        if ((ssg & 1) != 0)
        {
            // hold: alternate flips the inversion once per key-on (it stays set); a held level that is not inverted is silence
            if ((ssg & 2) != 0 && !_ssgInv[op]) _ssgInv[op] = true;
            if (!(_ssgInv[op] ^ ((ssg & 4) != 0))) _att[op] = MaxAtt;
            return;
        }
        if ((ssg & 2) != 0) _ssgInv[op] ^= true;
        else _phase[op] = 0;
        if (Rate(op, _ar[op]) >= 62) { _att[op] = 0; EnterDecay(op); }
        else _egState[op] = EgAttack;
    }

    void EnvelopeStep(int op)
    {
        int state = _egState[op];
        int rate = state switch
        {
            EgAttack => Rate(op, _ar[op]),
            EgDecay => Rate(op, _d1r[op]),
            EgSustain => Rate(op, _d2r[op]),
            _ => Math.Min(63, (_rr[op] * 2 + 1) * 2 + (_kc[op] >> (3 - _ks[op]))),
        };
        int shift = rate < 48 ? 11 - (rate >> 2) : 0;
        if ((_egCounter & ((1 << shift) - 1)) != 0) return;
        int inc = EgIncrement[rate * 8 + ((_egCounter >> shift) & 7)];
        if (inc == 0) return;
        int att = _att[op];
        if (state == EgAttack)
        {
            if (rate >= 62) att = 0;
            else att += (~att * inc) >> 4;
            if (att <= 0) { _att[op] = 0; EnterDecay(op); return; }
            _att[op] = att;
            return;
        }
        if ((_ssg[op] & 8) != 0)
        {
            // SSG-EG runs the decay four times as fast and stops at 200h (the cycle end handles the rest)
            if (state == EgRelease) { att += inc; if (att >= 0x200) att = MaxAtt; }
            else if (att < 0x200) att += inc * 4;
        }
        else att += inc;
        if (att > MaxAtt) att = MaxAtt;
        _att[op] = att;
        if (state == EgDecay && att >= SustainLevel(op)) _egState[op] = EgSustain;
    }

    // ---------------------------------------------------------------- output

    /// <summary>Runs the chip for one output sample: timers, LFO, envelopes (every third sample), the six channels, the DAC.</summary>
    public void Clock()
    {
        if (_busy > 0) _busy--;
        RunTimers();
        bool lfoOn = (_lfoReg & 8) != 0;
        if (lfoOn && ++_lfoDiv >= LfoPeriod[_lfoReg & 7])
        {
            _lfoDiv = 0;
            _lfoCounter = (_lfoCounter + 1) & 127;
            for (int c = 0; c < Channels; c++) if (_pms[c] != 0) UpdateFrequency(c);
        }
        // tremolo level 0..126: a triangle over the 7-bit counter
        int amLevel = lfoOn ? ((_lfoCounter & 0x40) != 0 ? (_lfoCounter & 0x3F) : 0x3F - (_lfoCounter & 0x3F)) << 1 : 0;

        for (int o = 0; o < Operators; o++) SsgStep(o);
        if (++_egDiv == 3)
        {
            _egDiv = 0;
            _egCounter = (_egCounter + 1) & 0xFFF;
            for (int o = 0; o < Operators; o++) EnvelopeStep(o);
        }

        int left = 0, right = 0;
        for (int ch = 0; ch < Channels; ch++)
        {
            int v9;
            if (ch == 5 && _dacEnable)
            {
                v9 = (_dac - 128) << 1;
                AdvancePhases(ch);
            }
            else v9 = ChannelOutput(ch, amLevel) >> 5;
            int pan = _pan[ch];
            LastOutput[ch] = pan == 0 ? 0 : v9; // for the viewers (Ym2612.Inspect.cs)
            if (pan == 0 || (MuteMask >> ch & 1) != 0) continue;
            if (Ladder) v9 += v9 >= 0 ? 4 : -4;
            v9 <<= 5;
            if ((pan & 2) != 0) left += v9;
            if ((pan & 1) != 0) right += v9;
        }
        Left = left;
        Right = right;

        if (_csmKeyed)
        {
            // CSM keys channel 3 on for one sample: release what the key register does not hold
            _csmKeyed = false;
            for (int s = 0; s < 4; s++) if (!_keyReg[8 + s]) KeyOff(8 + s);
        }
    }

    void RunTimers()
    {
        if ((_mode & 1) != 0 && ++_timerA >= 1024)
        {
            _timerA = _timerAValue;
            if ((_mode & 4) != 0) _status |= 1;
            if ((_mode & 0xC0) == 0x80)
            {
                for (int s = 0; s < 4; s++) KeyOn(8 + s);
                _csmKeyed = true;
            }
        }
        if (++_timerBSub == 16)
        {
            _timerBSub = 0;
            if ((_mode & 2) != 0 && ++_timerB >= 256)
            {
                _timerB = _timerBValue;
                if ((_mode & 8) != 0) _status |= 2;
            }
        }
    }

    void AdvancePhases(int ch)
    {
        for (int s = 0; s < 4; s++)
        {
            int op = ch * 4 + s;
            _phase[op] = (_phase[op] + _inc[op]) & 0xFFFFF;
        }
    }

    int Attenuation(int op, int ch, int amLevel)
    {
        int a = _att[op];
        if (SsgInverted(op)) a = (0x200 - a) & MaxAtt;
        a += _tl[op] << 3;
        if (_amOn[op] != 0) a += amLevel >> AmShift[_ams[ch]];
        return a > MaxAtt ? MaxAtt : a;
    }

    /// <summary>One operator: the 10-bit phase plus modulation through the log-sine and exponent tables; 14-bit signed.</summary>
    int Operator(int op, int mod, int att)
    {
        int p = ((_phase[op] >> 10) + mod) & 0x3FF;
        _phase[op] = (_phase[op] + _inc[op]) & 0xFFFFF;
        int q = p & 0xFF;
        if ((p & 0x100) != 0) q ^= 0xFF;
        int t = LogSin[q] + (att << 2);
        int v = (Exp[t & 0xFF] << 2) >> (t >> 8);
        return (p & 0x200) != 0 ? -v : v;
    }

    /// <summary>A channel's 14-bit output (modulators feed half their output into the next operator's phase: full scale is
    /// 4 cycles, 8 pi; feedback 1..7 is pi/16 .. 4 pi).</summary>
    int ChannelOutput(int ch, int amLevel)
    {
        int b = ch * 4;
        int a0 = Attenuation(b, ch, amLevel), a1 = Attenuation(b + 1, ch, amLevel);
        int a2 = Attenuation(b + 2, ch, amLevel), a3 = Attenuation(b + 3, ch, amLevel);
        if (a0 == MaxAtt && a1 == MaxAtt && a2 == MaxAtt && a3 == MaxAtt
            && _egState[b] == EgRelease && _egState[b + 1] == EgRelease && _egState[b + 2] == EgRelease && _egState[b + 3] == EgRelease)
        {
            // silent and released: the phases restart at the next key-on, so there is nothing to run
            _fbOut1[ch] = _fbOut2[ch] = 0;
            return 0;
        }
        int fb = _feedback[ch];
        int fbIn = fb != 0 ? (_fbOut1[ch] + _fbOut2[ch]) >> (10 - fb) : 0;
        int s1 = Operator(b, fbIn, a0);
        _fbOut2[ch] = _fbOut1[ch];
        _fbOut1[ch] = s1;
        int s2, s3, outp;
        switch (_algorithm[ch])
        {
            case 0:
                s2 = Operator(b + 1, s1 >> 1, a1);
                s3 = Operator(b + 2, s2 >> 1, a2);
                outp = Operator(b + 3, s3 >> 1, a3);
                break;
            case 1:
                s2 = Operator(b + 1, 0, a1);
                s3 = Operator(b + 2, (s1 + s2) >> 1, a2);
                outp = Operator(b + 3, s3 >> 1, a3);
                break;
            case 2:
                s2 = Operator(b + 1, 0, a1);
                s3 = Operator(b + 2, s2 >> 1, a2);
                outp = Operator(b + 3, (s1 + s3) >> 1, a3);
                break;
            case 3:
                s2 = Operator(b + 1, s1 >> 1, a1);
                s3 = Operator(b + 2, 0, a2);
                outp = Operator(b + 3, (s2 + s3) >> 1, a3);
                break;
            case 4:
                s2 = Operator(b + 1, s1 >> 1, a1);
                s3 = Operator(b + 2, 0, a2);
                outp = s2 + Operator(b + 3, s3 >> 1, a3);
                break;
            case 5:
                {
                    int m = s1 >> 1;
                    outp = Operator(b + 1, m, a1) + Operator(b + 2, m, a2) + Operator(b + 3, m, a3);
                }
                break;
            case 6:
                s2 = Operator(b + 1, s1 >> 1, a1);
                outp = s2 + Operator(b + 2, 0, a2) + Operator(b + 3, 0, a3);
                break;
            default:
                outp = s1 + Operator(b + 1, 0, a1) + Operator(b + 2, 0, a2) + Operator(b + 3, 0, a3);
                break;
        }
        return outp > 8191 ? 8191 : outp < -8192 ? -8192 : outp;
    }

    // ---------------------------------------------------------------- states

    /// <summary>False when a loaded state holds a value the chip would index a table with or that the hardware cannot hold.</summary>
    public bool IsConsistent()
    {
        if (_address.Length != 2 || _latch.Length != 2 || _fnum3.Length != 3 || _block3.Length != 3) return false;
        if (_fnum.Length != Channels || _block.Length != Channels || _algorithm.Length != Channels || _feedback.Length != Channels
            || _pan.Length != Channels || _ams.Length != Channels || _pms.Length != Channels || _fbOut1.Length != Channels
            || _fbOut2.Length != Channels) return false;
        byte[][] ops = [_dt, _mul, _tl, _ks, _ar, _d1r, _d2r, _sl, _rr, _amOn, _ssg, _kc, _egState];
        foreach (var a in ops) if (a.Length != Operators) return false;
        if (_phase.Length != Operators || _inc.Length != Operators || _att.Length != Operators || _key.Length != Operators
            || _keyReg.Length != Operators || _ssgInv.Length != Operators) return false;
        if (_lfoReg > 15 || _lfoCounter is < 0 or > 127 || _lfoDiv < 0 || _lfoDiv > 108) return false;
        if (_timerAValue is < 0 or > 1023 || _timerBValue is < 0 or > 255 || _timerA is < 0 or > 1023 || _timerB is < 0 or > 255
            || _timerBSub is < 0 or > 15 || _egDiv is < 0 or > 2 || _egCounter is < 0 or > 0xFFF || _busy is < 0 or > 2) return false;
        for (int c = 0; c < Channels; c++)
        {
            if (_fnum[c] is < 0 or > 0x7FF || _block[c] > 7 || _algorithm[c] > 7 || _feedback[c] > 7 || _pan[c] > 3 || _ams[c] > 3
                || _pms[c] > 7 || Math.Abs(_fbOut1[c]) > 8192 || Math.Abs(_fbOut2[c]) > 8192) return false;
        }
        for (int i = 0; i < 3; i++) if (_fnum3[i] is < 0 or > 0x7FF || _block3[i] > 7) return false;
        for (int o = 0; o < Operators; o++)
        {
            if (_dt[o] > 7 || _mul[o] > 15 || _tl[o] > 127 || _ks[o] > 3 || _ar[o] > 31 || _d1r[o] > 31 || _d2r[o] > 31 || _sl[o] > 15
                || _rr[o] > 15 || _amOn[o] > 1 || _ssg[o] > 15 || _kc[o] > 31 || _egState[o] > EgRelease
                || _att[o] is < 0 or > MaxAtt || _phase[o] is < 0 or > 0xFFFFF || _inc[o] is < 0 or > 0xFFFFF) return false;
        }
        return true;
    }
}
