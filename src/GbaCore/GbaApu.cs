namespace GbaCore;

/// <summary>
/// The sound unit (GBATEK "GBA Sound Controller"): the four Game Boy channels (the PSG; the design of GbCore's <c>GbApu</c>,
/// with the GBA's register layout, the two-bank wave RAM and the 75 % wave volume) and the two Direct Sound FIFOs fed by DMA 1 / 2
/// and stepped by timer 0 or 1 overflows. Mixing follows "Max Output Levels": each PSG channel spans a quarter of the 10-bit range
/// scaled by SOUNDCNT_H, each FIFO the full range at 100 % (half at 50 %), plus the SOUNDBIAS level, clipped to 0..3FFh. The
/// result is taken at 32768 Hz (the default SOUNDBIAS rate; the other rates and the lower bit depths of the PWM output are not
/// modelled) and resampled to the host rate with a DC-removing high-pass.
/// </summary>
public sealed partial class GbaApu
{
    readonly Gba _gba;

    public GbaApu(Gba gba) { _gba = gba; }

    /// <summary>Cycles between output samples (32768 Hz).</summary>
    public const int SampleCycles = 512;
    /// <summary>The frame sequencer (length, sweep, envelope) runs at 512 Hz.</summary>
    const int SequencerCycles = 32768;

    /// <summary>The cycle the PSG has been run to.</summary>
    long _last;
    long _nextSample;
    int _seqPhase;
    /// <summary>CPU cycles not yet given to the PSG (it counts in 4-cycle "dots", the Game Boy's 4.19 MHz).</summary>
    int _dotRemainder;

    bool _power;
    int _fsStep;
    byte _nr50, _nr51;
    ushort _soundcntH, _bias = 0x200;
    /// <summary>Wave RAM, two banks of 16 bytes (bank 0 at 0-15).</summary>
    public readonly byte[] WaveRam = new byte[32];

    readonly bool[] _on = new bool[4];
    readonly bool[] _dac = new bool[4];
    readonly bool[] _lenEnable = new bool[4];
    readonly int[] _length = new int[4];
    readonly byte[] _env = new byte[4];
    readonly int[] _volume = new int[4];
    readonly int[] _envTimer = new int[4];
    readonly bool[] _envStopped = new bool[4];
    readonly int[] _period = new int[3];
    readonly int[] _divider = new int[3];
    readonly byte[] _duty = new byte[2];
    readonly int[] _dutyStep = new int[2];
    int _pulsePrescale, _wavePrescale;

    byte _nr10;
    int _sweepShadow, _sweepTimer;
    bool _sweepEnabled, _sweepNegateUsed;

    byte _nr30, _nr32;
    int _wavePos;
    byte _waveSample;

    byte _nr43;
    int _lfsr;
    int _noiseTimer;

    // Direct Sound
    readonly byte[] _fifo = new byte[64];
    readonly int[] _fifoHead = new int[2], _fifoCount = new int[2];
    readonly sbyte[] _fifoSample = new sbyte[2];

    internal long NextEventTime => _nextSample;

    internal void Reset()
    {
        PowerOff();
        _power = false;
        _fsStep = 0;
        Array.Clear(_length);
        Array.Clear(WaveRam);
        _soundcntH = 0;
        _bias = 0x200;
        Array.Clear(_fifo); Array.Clear(_fifoHead); Array.Clear(_fifoCount); Array.Clear(_fifoSample);
        _last = 0; _nextSample = SampleCycles; _seqPhase = 0; _dotRemainder = 0;
        ResetOutput();
    }

    void PowerOff()
    {
        _nr50 = _nr51 = _nr10 = _nr30 = _nr32 = _nr43 = 0;
        Array.Clear(_on); Array.Clear(_dac); Array.Clear(_lenEnable); Array.Clear(_env); Array.Clear(_volume);
        Array.Clear(_envTimer); Array.Clear(_envStopped); Array.Clear(_period); Array.Clear(_divider);
        Array.Clear(_duty); Array.Clear(_dutyStep); Array.Clear(_length);
        _sweepShadow = _sweepTimer = 0; _sweepEnabled = _sweepNegateUsed = false;
        _wavePos = 0; _waveSample = 0; _lfsr = 0; _noiseTimer = 0;
        _pulsePrescale = _wavePrescale = 0;
    }

    // ---------------------------------------------------------------- time

    /// <summary>Runs the PSG and its 512 Hz sequencer up to <paramref name="now"/>.</summary>
    internal void CatchUp(long now)
    {
        long d = now - _last;
        if (d <= 0) return;
        _last = now;
        while (d > 0)
        {
            int step = (int)Math.Min(d, SequencerCycles - _seqPhase);
            RunPsg(step);
            _seqPhase += step;
            d -= step;
            if (_seqPhase >= SequencerCycles)
            {
                _seqPhase = 0;
                Sequencer();
            }
        }
    }

    /// <summary>The 32768 Hz output sample due at <paramref name="t"/>; returns when the next is due.</summary>
    internal long RunEvent(long t)
    {
        CatchUp(t);
        MixSample();
        _nextSample = t + SampleCycles;
        return _nextSample;
    }

    /// <summary>End of a frame: catch up so register reads between frames see the present.</summary>
    internal void EndFrame(long now) => CatchUp(now);

    void RunPsg(int cycles)
    {
        if (!_power) return;
        _dotRemainder += cycles;
        int dots = _dotRemainder >> 2;
        _dotRemainder &= 3;
        if (dots == 0) return;
        // pulse dividers: one clock per 4 dots; wave: one per 2 dots
        _pulsePrescale += dots;
        int pulseClocks = _pulsePrescale >> 2;
        _pulsePrescale &= 3;
        if (pulseClocks > 0) { ClockPulse(0, pulseClocks); ClockPulse(1, pulseClocks); }
        _wavePrescale += dots;
        int waveClocks = _wavePrescale >> 1;
        _wavePrescale &= 1;
        if (waveClocks > 0) ClockWave(waveClocks);
        if (_on[3])
        {
            _noiseTimer -= dots;
            while (_noiseTimer <= 0)
            {
                _noiseTimer += NoisePeriod();
                ClockLfsr();
            }
        }
    }

    int NoisePeriod()
    {
        int div = _nr43 & 7;
        return (div == 0 ? 8 : div * 16) << (_nr43 >> 4);
    }

    void ClockLfsr()
    {
        int bit = ~(_lfsr ^ (_lfsr >> 1)) & 1;
        _lfsr = (_lfsr & 0x7FFF) | bit << 15;
        if ((_nr43 & 8) != 0) _lfsr = (_lfsr & ~0x80) | bit << 7;
        _lfsr >>= 1;
    }

    static readonly byte[] DutyTable = [0b00000001, 0b10000001, 0b10000111, 0b01111110];

    void ClockPulse(int c, int clocks)
    {
        if (!_on[c]) return;
        while (clocks > 0)
        {
            int toOverflow = 2048 - _divider[c];
            if (clocks < toOverflow) { _divider[c] += clocks; return; }
            clocks -= toOverflow;
            _divider[c] = _period[c];
            _dutyStep[c] = (_dutyStep[c] + 1) & 7;
        }
    }

    void ClockWave(int clocks)
    {
        if (!_on[2]) return;
        while (clocks > 0)
        {
            int toOverflow = 2048 - _divider[2];
            if (clocks < toOverflow) { _divider[2] += clocks; return; }
            clocks -= toOverflow;
            _divider[2] = _period[2];
            int len = (_nr30 & 0x20) != 0 ? 64 : 32;
            _wavePos = (_wavePos + 1) % len;
            int bank = (_nr30 >> 6 & 1) ^ (_wavePos >> 5);
            byte b = WaveRam[bank * 16 + ((_wavePos & 31) >> 1)];
            _waveSample = (byte)((_wavePos & 1) == 0 ? b >> 4 : b & 0x0F);
        }
    }

    void Sequencer()
    {
        if (!_power) return;
        int step = _fsStep;
        _fsStep = (_fsStep + 1) & 7;
        if ((step & 1) == 0) for (int c = 0; c < 4; c++) ClockLength(c);
        if (step == 2 || step == 6) ClockSweep();
        if (step == 7) { ClockEnvelope(0); ClockEnvelope(1); ClockEnvelope(3); }
    }

    void ClockLength(int c)
    {
        if (!_lenEnable[c] || _length[c] == 0) return;
        if (--_length[c] == 0) _on[c] = false;
    }

    void ClockEnvelope(int c)
    {
        int pace = _env[c] & 7;
        if (pace == 0 || _envStopped[c]) return;
        if (--_envTimer[c] > 0) return;
        _envTimer[c] = pace;
        bool up = (_env[c] & 8) != 0;
        if (up && _volume[c] < 15) _volume[c]++;
        else if (!up && _volume[c] > 0) _volume[c]--;
        else _envStopped[c] = true;
    }

    void ClockSweep()
    {
        if (--_sweepTimer > 0) return;
        int pace = _nr10 >> 4 & 7;
        _sweepTimer = pace == 0 ? 8 : pace;
        if (!_sweepEnabled || pace == 0) return;
        int f = SweepCalc();
        if (f <= 2047 && (_nr10 & 7) != 0)
        {
            _sweepShadow = f;
            _period[0] = f;
            SweepCalc();
        }
    }

    int SweepCalc()
    {
        int delta = _sweepShadow >> (_nr10 & 7);
        int f;
        if ((_nr10 & 8) != 0) { f = _sweepShadow - delta; _sweepNegateUsed = true; }
        else f = _sweepShadow + delta;
        if (f > 2047) _on[0] = false;
        return f;
    }

    /// <summary>The digital output (0-15) of PSG channel <paramref name="c"/> now.</summary>
    int ChannelOutput(int c)
    {
        if (!_on[c]) return 0;
        switch (c)
        {
            case 0: case 1:
                return (DutyTable[_duty[c]] >> _dutyStep[c] & 1) != 0 ? _volume[c] : 0;
            case 2:
            {
                if ((_nr32 & 0x80) != 0) return _waveSample * 3 / 4;
                int level = _nr32 >> 5 & 3;
                return level == 0 ? 0 : _waveSample >> (level - 1);
            }
            default:
                return (_lfsr & 1) != 0 ? _volume[3] : 0;
        }
    }

    // ---------------------------------------------------------------- Direct Sound

    /// <summary>Timer <paramref name="timer"/> overflowed: the FIFOs that use it move to their next sample and ask for data when
    /// half empty.</summary>
    internal void TimerOverflow(int timer, long when)
    {
        if (!_power) return;
        for (int f = 0; f < 2; f++)
        {
            int sel = (_soundcntH >> (10 + f * 4)) & 1;
            if (sel != timer) continue;
            if ((_soundcntH >> (8 + f * 4) & 3) == 0) continue;
            CatchUp(when);
            if (_fifoCount[f] > 0)
            {
                _fifoSample[f] = (sbyte)_fifo[f * 32 + _fifoHead[f]];
                _fifoHead[f] = (_fifoHead[f] + 1) & 31;
                _fifoCount[f]--;
            }
            if (_fifoCount[f] <= 16) _gba.DmaFifoRequest(f);
        }
    }

    void FifoPush(int f, byte v)
    {
        if (_fifoCount[f] >= 32) return;
        _fifo[f * 32 + ((_fifoHead[f] + _fifoCount[f]) & 31)] = v;
        _fifoCount[f]++;
    }

    // ---------------------------------------------------------------- registers

    internal ushort ReadRegister(int off) => (ushort)(ReadByte(off & ~1) | ReadByte((off & ~1) + 1) << 8);

    byte ReadByte(int a) => a switch
    {
        0x60 => _nr10,
        0x62 => (byte)(_duty[0] << 6),
        0x63 => _env[0],
        0x65 => (byte)(_lenEnable[0] ? 0x40 : 0),
        0x68 => (byte)(_duty[1] << 6),
        0x69 => _env[1],
        0x6D => (byte)(_lenEnable[1] ? 0x40 : 0),
        0x70 => _nr30,
        0x73 => _nr32,
        0x75 => (byte)(_lenEnable[2] ? 0x40 : 0),
        0x79 => _env[3],
        0x7C => _nr43,
        0x7D => (byte)(_lenEnable[3] ? 0x40 : 0),
        0x80 => _nr50,
        0x81 => _nr51,
        0x82 => (byte)_soundcntH,
        0x83 => (byte)(_soundcntH >> 8),
        0x84 => (byte)((_power ? 0x80 : 0) | (_on[0] ? 1 : 0) | (_on[1] ? 2 : 0) | (_on[2] ? 4 : 0) | (_on[3] ? 8 : 0)),
        0x88 => (byte)_bias,
        0x89 => (byte)(_bias >> 8),
        >= 0x90 and < 0xA0 => WaveRam[(((_nr30 >> 6 & 1) ^ 1) * 16) + (a - 0x90)],
        _ => 0,
    };

    internal void WriteRegister(int off, ushort v, ushort mask)
    {
        if ((mask & 0x00FF) != 0) WriteByte(off & ~1, (byte)v);
        if ((mask & 0xFF00) != 0) WriteByte((off & ~1) + 1, (byte)(v >> 8));
    }

    void WriteByte(int a, byte v)
    {
        switch (a)
        {
            case >= 0x90 and < 0xA0:
                WaveRam[(((_nr30 >> 6 & 1) ^ 1) * 16) + (a - 0x90)] = v;
                return;
            case >= 0xA0 and < 0xA8:
                FifoPush((a - 0xA0) >> 2, v);
                return;
            case 0x82: _soundcntH = (ushort)((_soundcntH & 0xFF00) | (v & 0x0F)); return;
            case 0x83:
                _soundcntH = (ushort)((_soundcntH & 0x00FF) | (v & 0x77) << 8);
                if ((v & 0x08) != 0) { _fifoCount[0] = 0; _fifoHead[0] = 0; }
                if ((v & 0x80) != 0) { _fifoCount[1] = 0; _fifoHead[1] = 0; }
                return;
            case 0x84:
            {
                bool on = (v & 0x80) != 0;
                if (_power && !on) PowerOff();
                else if (!_power && on) { _fsStep = 0; _waveSample = 0; }
                _power = on;
                return;
            }
            case 0x88: _bias = (ushort)((_bias & 0xFF00) | (v & 0xFE)); return;
            case 0x89: _bias = (ushort)((_bias & 0x00FF) | (v & 0xC3) << 8); return;
        }
        if (!_power) return;
        switch (a)
        {
            case 0x60:
                if ((_nr10 & 8) != 0 && (v & 8) == 0 && _sweepNegateUsed) _on[0] = false;
                _nr10 = (byte)(v & 0x7F);
                break;
            case 0x62: _duty[0] = (byte)(v >> 6); _length[0] = 64 - (v & 63); break;
            case 0x63: WriteEnvelope(0, v); break;
            case 0x64: _period[0] = (_period[0] & 0x700) | v; break;
            case 0x65: _period[0] = (_period[0] & 0xFF) | (v & 7) << 8; WriteControl(0, v); break;
            case 0x68: _duty[1] = (byte)(v >> 6); _length[1] = 64 - (v & 63); break;
            case 0x69: WriteEnvelope(1, v); break;
            case 0x6C: _period[1] = (_period[1] & 0x700) | v; break;
            case 0x6D: _period[1] = (_period[1] & 0xFF) | (v & 7) << 8; WriteControl(1, v); break;
            case 0x70:
                _nr30 = (byte)(v & 0xE0);
                _dac[2] = (v & 0x80) != 0;
                if (!_dac[2]) _on[2] = false;
                break;
            case 0x72: _length[2] = 256 - v; break;
            case 0x73: _nr32 = (byte)(v & 0xE0); break;
            case 0x74: _period[2] = (_period[2] & 0x700) | v; break;
            case 0x75: _period[2] = (_period[2] & 0xFF) | (v & 7) << 8; WriteControl(2, v); break;
            case 0x78: _length[3] = 64 - (v & 63); break;
            case 0x79: WriteEnvelope(3, v); break;
            case 0x7C: _nr43 = v; break;
            case 0x7D: WriteControl(3, v); break;
            case 0x80: _nr50 = (byte)(v & 0x77); break;
            case 0x81: _nr51 = v; break;
        }
    }

    void WriteEnvelope(int c, byte v)
    {
        _env[c] = v;
        _dac[c] = (v & 0xF8) != 0;
        if (!_dac[c]) _on[c] = false;
    }

    void WriteControl(int c, byte v)
    {
        bool wasEnabled = _lenEnable[c];
        _lenEnable[c] = (v & 0x40) != 0;
        bool oddStep = (_fsStep & 1) != 0;
        bool trigger = (v & 0x80) != 0;
        if (oddStep && !wasEnabled && _lenEnable[c] && _length[c] != 0)
        {
            if (--_length[c] == 0 && !trigger) _on[c] = false;
        }
        if (!trigger) return;
        if (_length[c] == 0)
        {
            _length[c] = c == 2 ? 256 : 64;
            if (oddStep && _lenEnable[c]) _length[c]--;
        }
        switch (c)
        {
            case 0:
            case 1:
                _divider[c] = _period[c];
                TriggerEnvelope(c);
                if (c == 0) TriggerSweep();
                break;
            case 2:
                _divider[2] = _period[2];
                _wavePos = 0;
                _waveSample = (byte)(WaveRam[(_nr30 >> 6 & 1) * 16] >> 4);
                break;
            case 3:
                TriggerEnvelope(3);
                _lfsr = 0;
                _noiseTimer = NoisePeriod();
                break;
        }
        _on[c] = _dac[c];
        if (c == 0 && _on[0] && (_nr10 & 7) != 0) SweepCalc();
    }

    void TriggerEnvelope(int c)
    {
        int pace = _env[c] & 7;
        _envTimer[c] = (pace == 0 ? 8 : pace) + (_fsStep == 7 ? 1 : 0);
        _volume[c] = _env[c] >> 4;
        _envStopped[c] = false;
    }

    void TriggerSweep()
    {
        _sweepShadow = _period[0];
        int pace = _nr10 >> 4 & 7;
        _sweepTimer = pace == 0 ? 8 : pace;
        _sweepEnabled = pace != 0 || (_nr10 & 7) != 0;
        _sweepNegateUsed = false;
    }

    /// <summary>The BIOS's SoundBias function sets the level directly.</summary>
    internal ushort Bias { get => _bias; set => _bias = (ushort)(value & 0xC3FE); }

    internal bool StateIsConsistent() =>
        _fsStep is >= 0 and < 8 && _wavePos is >= 0 and < 64 && _duty[0] < 4 && _duty[1] < 4
        && _dutyStep[0] is >= 0 and < 8 && _dutyStep[1] is >= 0 and < 8 && _fifoHead[0] is >= 0 and < 32 && _fifoHead[1] is >= 0 and < 32
        && _fifoCount[0] is >= 0 and <= 32 && _fifoCount[1] is >= 0 and <= 32 && _seqPhase is >= 0 and < SequencerCycles
        && WaveRam.Length == 32 && _fifo.Length == 64;
}
