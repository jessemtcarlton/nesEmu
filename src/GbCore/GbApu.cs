namespace GbCore;

/// <summary>
/// The audio unit (Pan Docs "Audio", "Audio Registers", "Audio Details"): two pulse channels (the first with a period sweep),
/// a wave channel and a noise channel; length timers, envelopes and the sweep are clocked by DIV-APU (the 512 Hz falling edge
/// of a system counter bit, <see cref="DivEvent"/>). The period dividers are up counters reloaded from the period register on
/// overflow, clocked at 1 MHz (pulse) and 2 MHz (wave). The mixer turns each channel's 4-bit output into an analog level through
/// its DAC, pans and scales them per NR50/NR51, then a high-pass filter per side removes the DC offset. Output is averaged over
/// each host sample period and kept in a stereo ring buffer, like <c>NesCore.Apu</c>'s mono one.
/// </summary>
public sealed partial class GbApu
{
    readonly GameBoy _gb;

    public GbApu(GameBoy gb) { _gb = gb; }

    /// <summary>NR52 bit 7.</summary>
    bool _power;
    /// <summary>The DIV-APU step that comes next (0-7): length on even steps, sweep on 2 and 6, envelope on 7.</summary>
    int _fsStep;
    /// <summary>NR50, NR51.</summary>
    byte _nr50, _nr51;
    /// <summary>Wave RAM.</summary>
    public readonly byte[] WaveRam = new byte[16];

    // per channel (index 0-3)
    readonly bool[] _on = new bool[4];
    readonly bool[] _dac = new bool[4];
    readonly bool[] _lenEnable = new bool[4];
    /// <summary>Length timer, counting down to 0 (64 or 256 steps from a write of 0).</summary>
    readonly int[] _length = new int[4];
    /// <summary>Envelope register (NRx2) of channels 1, 2, 4 (index 2 unused), current volume and envelope timer.</summary>
    readonly byte[] _env = new byte[4];
    readonly int[] _volume = new int[4];
    readonly int[] _envTimer = new int[4];
    readonly bool[] _envStopped = new bool[4];
    /// <summary>Period value (11 bits) of channels 1-3 and their period dividers (up counters).</summary>
    readonly int[] _period = new int[3];
    readonly int[] _divider = new int[3];
    /// <summary>Digital output (0-15) of each channel.</summary>
    readonly int[] _out = new int[4];

    // pulse
    readonly byte[] _duty = new byte[2];
    readonly int[] _dutyStep = new int[2];
    /// <summary>A pulse channel outputs 0 until its first duty step after power on (Pan Docs "Obscure Behavior").</summary>
    readonly bool[] _pulseStarted = new bool[2];
    /// <summary>Dots toward the next pulse divider clock (every 4 dots) and wave divider clock (every 2).</summary>
    int _pulsePrescale, _wavePrescale;

    // sweep (CH1)
    byte _nr10;
    int _sweepShadow, _sweepTimer;
    bool _sweepEnabled, _sweepNegateUsed;

    // wave (CH3)
    byte _nr32;
    int _wavePos;
    byte _waveSample;
    /// <summary>Dots since CH3 last read wave RAM (the DMG lets the CPU at wave RAM only on that cycle).</summary>
    int _waveReadAgo = 1000;
    int _waveByteIndex;

    // noise (CH4)
    byte _nr43;
    int _lfsr;
    int _noiseTimer;

    public int SampleRate = 44100;

    /// <summary>Power on: everything off and cleared, wave RAM left as it was (it is not cleared by the hardware either, but
    /// starts with a pattern on DMG; zero here).</summary>
    public void Reset()
    {
        PowerOff();
        _power = false;
        _fsStep = 0;
        Array.Clear(_length);
        Array.Clear(WaveRam);
        _hpL = _hpR = 0;
        _accL = _accR = 0; _accDots = 0; _sampleClock = 0;
        _waveReadAgo = 1000;
    }

    /// <summary>NR52 bit 7 cleared: all registers but wave RAM (and the DMG's length timers) are cleared.</summary>
    void PowerOff()
    {
        _nr50 = _nr51 = _nr10 = _nr32 = _nr43 = 0;
        Array.Clear(_on); Array.Clear(_dac); Array.Clear(_lenEnable); Array.Clear(_env); Array.Clear(_volume);
        Array.Clear(_envTimer); Array.Clear(_envStopped); Array.Clear(_period); Array.Clear(_divider); Array.Clear(_out);
        Array.Clear(_duty); Array.Clear(_dutyStep); Array.Clear(_pulseStarted);
        if (_gb.IsCgbHardware) Array.Clear(_length);
        _sweepShadow = _sweepTimer = 0; _sweepEnabled = _sweepNegateUsed = false;
        _wavePos = 0; _waveSample = 0; _waveByteIndex = 0; _lfsr = 0; _noiseTimer = 0;
        _pulsePrescale = _wavePrescale = 0;
    }

    // ---------------------------------------------------------------- clock

    /// <summary>Runs <paramref name="dots"/> base clocks (4.194304 MHz).</summary>
    public void Step(int dots)
    {
        if (_power)
        {
            _waveReadAgo += dots;
            // pulse dividers: one clock per 4 dots
            _pulsePrescale += dots;
            while (_pulsePrescale >= 4)
            {
                _pulsePrescale -= 4;
                ClockPulse(0);
                ClockPulse(1);
            }
            _wavePrescale += dots;
            while (_wavePrescale >= 2)
            {
                _wavePrescale -= 2;
                ClockWave(_wavePrescale);
            }
            if (_on[3])
            {
                _noiseTimer -= dots;
                while (_noiseTimer <= 0)
                {
                    int shift = _nr43 >> 4;
                    if (shift >= 14) { _noiseTimer = int.MaxValue; break; }
                    _noiseTimer += NoisePeriod();
                    ClockLfsr();
                }
            }
            _out[3] = _on[3] && (_lfsr & 1) != 0 ? _volume[3] : 0;
        }
        Mix(dots);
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

    void ClockPulse(int c)
    {
        if (!_on[c]) { _out[c] = 0; return; }
        if (++_divider[c] >= 2048)
        {
            _divider[c] = _period[c];
            _dutyStep[c] = (_dutyStep[c] + 1) & 7;
            _pulseStarted[c] = true;
        }
        bool high = _pulseStarted[c] && (DutyTable[_duty[c]] >> _dutyStep[c] & 1) != 0;
        _out[c] = high ? _volume[c] : 0;
    }

    void ClockWave(int dotInStep)
    {
        if (!_on[2]) { _out[2] = 0; return; }
        if (++_divider[2] >= 2048)
        {
            _divider[2] = _period[2];
            _wavePos = (_wavePos + 1) & 31;
            _waveByteIndex = _wavePos >> 1;
            byte b = WaveRam[_waveByteIndex];
            _waveSample = (byte)((_wavePos & 1) == 0 ? b >> 4 : b & 0x0F);
            _waveReadAgo = dotInStep;
        }
        int level = _nr32 >> 5 & 3;
        _out[2] = level == 0 ? 0 : _waveSample >> (level - 1);
    }

    /// <summary>DIV-APU tick (512 Hz).</summary>
    internal void DivEvent()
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

    /// <summary>The next period from the shadow register; disables CH1 when it passes 2047.</summary>
    int SweepCalc()
    {
        int delta = _sweepShadow >> (_nr10 & 7);
        int f;
        if ((_nr10 & 8) != 0) { f = _sweepShadow - delta; _sweepNegateUsed = true; }
        else f = _sweepShadow + delta;
        if (f > 2047) _on[0] = false;
        return f;
    }

    // ---------------------------------------------------------------- registers

    static readonly byte[] ReadMask =
    [
        0x80, 0x3F, 0x00, 0xFF, 0xBF, // NR10-NR14
        0xFF, 0x3F, 0x00, 0xFF, 0xBF, // NR20-NR24
        0x7F, 0xFF, 0x9F, 0xFF, 0xBF, // NR30-NR34
        0xFF, 0xFF, 0x00, 0x00, 0xBF, // NR40-NR44
        0x00, 0x00, 0x70,             // NR50-NR52
        0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
    ];

    /// <summary>The value a register would read without the write-only and unused bits.</summary>
    byte RawRegister(int r) => r switch
    {
        0x10 => _nr10,
        0x11 => (byte)(_duty[0] << 6),
        0x12 => _env[0],
        0x14 => (byte)(_lenEnable[0] ? 0x40 : 0),
        0x16 => (byte)(_duty[1] << 6),
        0x17 => _env[1],
        0x19 => (byte)(_lenEnable[1] ? 0x40 : 0),
        0x1A => (byte)(_dac[2] ? 0x80 : 0),
        0x1C => _nr32,
        0x1E => (byte)(_lenEnable[2] ? 0x40 : 0),
        0x21 => _env[3],
        0x22 => _nr43,
        0x23 => (byte)(_lenEnable[3] ? 0x40 : 0),
        0x24 => _nr50,
        0x25 => _nr51,
        0x26 => (byte)((_power ? 0x80 : 0) | (_on[0] ? 1 : 0) | (_on[1] ? 2 : 0) | (_on[2] ? 4 : 0) | (_on[3] ? 8 : 0)),
        _ => 0,
    };

    internal byte ReadRegister(ushort a)
    {
        int r = a & 0xFF;
        if (r >= 0x30) return ReadWave(r - 0x30);
        return (byte)(RawRegister(r) | ReadMask[r - 0x10]);
    }

    byte ReadWave(int i)
    {
        if (!_on[2]) return WaveRam[i];
        if (_gb.IsCgbHardware) return WaveRam[_waveByteIndex];
        return _waveReadAgo < WaveAccessWindow ? WaveRam[_waveByteIndex] : (byte)0xFF;
    }

    void WriteWave(int i, byte v)
    {
        if (!_on[2]) { WaveRam[i] = v; return; }
        if (_gb.IsCgbHardware) WaveRam[_waveByteIndex] = v;
        else if (_waveReadAgo < WaveAccessWindow) WaveRam[_waveByteIndex] = v;
    }

    /// <summary>Dots after CH3's read in which the DMG CPU still reaches wave RAM (the access lands in the same cycle).</summary>
    const int WaveAccessWindow = 2;

    /// <summary>The chip debugger's listener (NesCore.ChipStudio): told every register write while attached. Not state.</summary>
    [NesCore.NonState] public NesCore.ChipStudio.IChipWriteSink? WriteSink;

    internal void WriteRegister(ushort a, byte v)
    {
        WriteSink?.ChipWrite(a, v);
        int r = a & 0xFF;
        if (r >= 0x30) { WriteWave(r - 0x30, v); return; }
        if (r == 0x26) { WriteNr52(v); return; }
        if (!_power)
        {
            // DMG: the length timers stay writable while the APU is off
            if (_gb.IsCgbHardware) return;
            switch (r)
            {
                case 0x11: _length[0] = 64 - (v & 63); break;
                case 0x16: _length[1] = 64 - (v & 63); break;
                case 0x1B: _length[2] = 256 - v; break;
                case 0x20: _length[3] = 64 - (v & 63); break;
            }
            return;
        }
        switch (r)
        {
            case 0x10:
                if ((_nr10 & 8) != 0 && (v & 8) == 0 && _sweepNegateUsed) _on[0] = false;
                _nr10 = (byte)(v & 0x7F);
                break;
            case 0x11: _duty[0] = (byte)(v >> 6); _length[0] = 64 - (v & 63); break;
            case 0x12: WriteEnvelope(0, v); break;
            case 0x13: _period[0] = (_period[0] & 0x700) | v; break;
            case 0x14: _period[0] = (_period[0] & 0xFF) | (v & 7) << 8; WriteControl(0, v); break;
            case 0x16: _duty[1] = (byte)(v >> 6); _length[1] = 64 - (v & 63); break;
            case 0x17: WriteEnvelope(1, v); break;
            case 0x18: _period[1] = (_period[1] & 0x700) | v; break;
            case 0x19: _period[1] = (_period[1] & 0xFF) | (v & 7) << 8; WriteControl(1, v); break;
            case 0x1A:
                _dac[2] = (v & 0x80) != 0;
                if (!_dac[2]) _on[2] = false;
                break;
            case 0x1B: _length[2] = 256 - v; break;
            case 0x1C: _nr32 = (byte)(v & 0x60); break;
            case 0x1D: _period[2] = (_period[2] & 0x700) | v; break;
            case 0x1E: _period[2] = (_period[2] & 0xFF) | (v & 7) << 8; WriteControl(2, v); break;
            case 0x20: _length[3] = 64 - (v & 63); break;
            case 0x21: WriteEnvelope(3, v); break;
            case 0x22: _nr43 = v; break;
            case 0x23: WriteControl(3, v); break;
            case 0x24: _nr50 = v; break;
            case 0x25: _nr51 = v; break;
        }
    }

    void WriteEnvelope(int c, byte v)
    {
        _env[c] = v;
        _dac[c] = (v & 0xF8) != 0;
        if (!_dac[c]) _on[c] = false;
    }

    void WriteNr52(byte v)
    {
        bool on = (v & 0x80) != 0;
        if (_power && !on) PowerOff();
        else if (!_power && on)
        {
            _fsStep = 0;
            _waveSample = 0;
        }
        _power = on;
    }

    /// <summary>NRx4: length enable (with the extra length clock when the next DIV-APU step does not clock lengths) and trigger.</summary>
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
                if (!_gb.IsCgbHardware && _on[2] && _divider[2] == 2047) CorruptWaveRam(); // the read would come with the next wave clock
                _divider[2] = _period[2] - WaveTriggerDelay;
                _wavePos = 0;
                _waveByteIndex = 0;
                break;
            case 3:
                TriggerEnvelope(3);
                _lfsr = 0;
                _noiseTimer = NoisePeriod();
                break;
        }
        _on[c] = _dac[c];
        if (c == 0 && _on[0] && (_nr10 & 7) != 0) { SweepCalc(); }
    }

    /// <summary>Wave clocks before CH3 reads its first sample after a trigger, beyond one period (the channel starts late).</summary>
    const int WaveTriggerDelay = 3;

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

    /// <summary>DMG: retriggering CH3 as it reads wave RAM rewrites the start of wave RAM (Pan Docs "Obscure Behavior").</summary>
    void CorruptWaveRam()
    {
        int next = ((_wavePos + 1) & 31) >> 1;
        if (next < 4) WaveRam[0] = WaveRam[next];
        else
        {
            int b = next & ~3;
            for (int i = 0; i < 4; i++) WaveRam[i] = WaveRam[b + i];
        }
    }

    /// <summary>The boot ROM's sound has faded out by the time it hands over: channel 1 stays on at volume 0 (Mooneye
    /// unused_hwio-C reads PCM12 = 0).</summary>
    internal void BootSoundFinished()
    {
        _volume[0] = 0;
        _envStopped[0] = true;
        _out[0] = 0;
    }

    /// <summary>PCM12 / PCM34 (CGB): the digital outputs of channels 1 and 2, 3 and 4.</summary>
    internal byte Pcm12 => (byte)(_out[0] | _out[1] << 4);
    internal byte Pcm34 => (byte)(_out[2] | _out[3] << 4);

    internal bool StateIsConsistent() =>
        _fsStep is >= 0 and < 8 && _wavePos is >= 0 and < 32 && _waveByteIndex is >= 0 and < 16
        && _duty[0] < 4 && _duty[1] < 4 && _dutyStep[0] is >= 0 and < 8 && _dutyStep[1] is >= 0 and < 8;
}
