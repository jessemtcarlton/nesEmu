namespace NesCore;

/// <summary>
/// 2A03 APU (NTSC). Modeled after Mesen's behavior.
///  * Step() is called once per CPU cycle (at cycle start).
///  * DMC sample fetch: _nes.StartDmcDma() when a byte is needed; the bus later calls SetDmcReadBuffer()
///    after reading DmcReadAddress. _nes.StopDmcDma() when DMC is disabled via $4015.
///  * Audio output: mono float samples at SampleRate in a ring buffer; the frontend drains it via ReadSamples.
/// </summary>
public sealed partial class Apu
{
    const double CpuClock = 1789773.0, CpuClockPal = 1662607.0, CpuClockDendy = 1773448.0;
    /// <summary>CPU clock of a timing standard (Dendy: 26.601712 MHz / 15).</summary>
    internal static double ClockOf(Region r) => r == Region.Pal ? CpuClockPal : r == Region.Dendy ? CpuClockDendy : CpuClock;

    static readonly byte[] LengthTable =
    {
        10, 254, 20, 2, 40, 4, 80, 6, 160, 8, 60, 10, 14, 12, 26, 14,
        12, 16, 24, 18, 48, 20, 96, 22, 192, 24, 72, 26, 16, 28, 32, 30
    };

    static readonly byte[][] Duties =
    {
        new byte[] { 0, 1, 0, 0, 0, 0, 0, 0 },
        new byte[] { 0, 1, 1, 0, 0, 0, 0, 0 },
        new byte[] { 0, 1, 1, 1, 1, 0, 0, 0 },
        new byte[] { 1, 0, 0, 1, 1, 1, 1, 1 },
    };

    static readonly ushort[] NoisePeriods = { 4, 8, 16, 32, 64, 96, 128, 160, 202, 254, 380, 508, 762, 1016, 2034, 4068 };
    /// <summary>Letterless RP2A03: "the lowest period (rate $F) lasts 2046 M2 cycles instead of 4068" (NESdev wiki "APU Noise").</summary>
    static readonly ushort[] NoisePeriodsOld = { 4, 8, 16, 32, 64, 96, 128, 160, 202, 254, 380, 508, 762, 1016, 2034, 2046 };
    static readonly ushort[] NoisePeriodsPal = { 4, 8, 14, 30, 60, 88, 118, 148, 188, 236, 354, 472, 708, 944, 1890, 3778 };
    static readonly ushort[] DmcRatesPal = { 398, 354, 316, 298, 276, 236, 210, 198, 176, 148, 132, 118, 98, 78, 66, 50 };
    static readonly ushort[] DmcRatesNtsc = { 428, 380, 340, 320, 286, 254, 226, 214, 190, 160, 142, 128, 106, 84, 72, 54 };

    static readonly byte[] TriSeq =
    {
        15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0,
        0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15
    };

    // frame counter step cycles: [mode][step]; type: 0 none, 1 quarter, 2 quarter+half
    static readonly int[][] StepCycles =
    {
        new[] { 7457, 14913, 22371, 29828, 29829, 29830 },
        new[] { 7457, 14913, 22371, 29829, 37281, 37282 },
    };
    static readonly int[][] StepCyclesPal =
    {
        new[] { 8313, 16627, 24939, 33252, 33253, 33254 },
        new[] { 8313, 16627, 24939, 33253, 41565, 41566 },
    };
    static readonly byte[][] StepTypes =
    {
        new byte[] { 1, 2, 1, 0, 2, 0 },
        new byte[] { 1, 2, 1, 0, 2, 0 },
    };

    static readonly float[] PulseTable = new float[31];
    static readonly float[] TndTable = new float[203];

    static Apu()
    {
        for (int i = 1; i < 31; i++) PulseTable[i] = (float)(95.52 / (8128.0 / i + 100));
        for (int i = 1; i < 203; i++) TndTable[i] = (float)(163.67 / (24329.0 / i + 100));
    }

    // ---------------------------------------------------------------- building blocks
    struct LengthCounter
    {
        public byte Counter, ReloadValue, PrevValue;
        public bool Halt, NewHalt, Enabled;

        public void Load(int index)
        {
            if (!Enabled) return;
            ReloadValue = LengthTable[index];
            PrevValue = Counter;
        }
        public void Reload()
        {
            if (ReloadValue != 0)
            {
                if (PrevValue == Counter) Counter = ReloadValue;
                ReloadValue = 0;
            }
            Halt = NewHalt;
        }
        public void Clock() { if (Counter > 0 && !Halt) Counter--; }
        public void SetEnabled(bool e) { Enabled = e; if (!e) Counter = 0; }
    }

    struct Envelope
    {
        public bool Start, Constant;
        public byte Volume, Divider, Counter;
        public byte Output => Constant ? Volume : Counter;
        public void Clock(bool loop)
        {
            if (Start) { Counter = 15; Divider = Volume; Start = false; }
            else if (Divider == 0)
            {
                Divider = Volume;
                if (Counter > 0) Counter--;
                else if (loop) Counter = 15;
            }
            else Divider--;
        }
    }

    sealed class Pulse
    {
        readonly bool _isOne;
        public LengthCounter Len;
        public Envelope Env;
        public byte Duty, DutyPos;
        public int RealPeriod, Timer, TimerPeriod;
        public bool SweepEnabled, SweepNegate, SweepReload;
        public byte SweepPeriod, SweepShift, SweepDivider;
        public int Target;
        public byte Out;

        public Pulse(bool isOne) { _isOne = isOne; }

        public void Reset()
        {
            Len = default; Env = default;
            Duty = DutyPos = 0; RealPeriod = 0; Timer = 0; TimerPeriod = 1;
            SweepEnabled = SweepNegate = SweepReload = false;
            SweepPeriod = 1; SweepShift = 0; SweepDivider = 0; Target = 0; Out = 0;
        }

        bool Muted => RealPeriod < 8 || (!SweepNegate && Target > 0x7FF);

        void UpdateTarget()
        {
            int shifted = RealPeriod >> SweepShift;
            if (SweepNegate) { Target = RealPeriod - shifted; if (_isOne) Target--; }
            else Target = RealPeriod + shifted;
        }

        void SetPeriod(int p)
        {
            RealPeriod = p;
            TimerPeriod = p * 2 + 1;
            UpdateTarget();
        }

        public void Write(int reg, byte v)
        {
            switch (reg)
            {
                case 0:
                    Duty = (byte)(v >> 6);
                    Len.NewHalt = (v & 0x20) != 0;
                    Env.Constant = (v & 0x10) != 0;
                    Env.Volume = (byte)(v & 0xF);
                    break;
                case 1:
                    SweepEnabled = (v & 0x80) != 0;
                    SweepPeriod = (byte)(((v >> 4) & 7) + 1);
                    SweepNegate = (v & 8) != 0;
                    SweepShift = (byte)(v & 7);
                    SweepReload = true;
                    UpdateTarget();
                    break;
                case 2:
                    SetPeriod((RealPeriod & 0x700) | v);
                    break;
                case 3:
                    Len.Load(v >> 3);
                    SetPeriod((RealPeriod & 0xFF) | ((v & 7) << 8));
                    DutyPos = 0;
                    Env.Start = true;
                    break;
            }
        }

        public void ClockSweep()
        {
            if (SweepDivider == 0 && SweepEnabled && SweepShift > 0 && !Muted) SetPeriod(Target);
            if (SweepDivider == 0 || SweepReload) { SweepDivider = SweepPeriod; SweepReload = false; }
            else SweepDivider--;
        }

        public void Tick()
        {
            if (Timer == 0)
            {
                Timer = TimerPeriod;
                DutyPos = (byte)((DutyPos - 1) & 7);
            }
            else Timer--;
            Out = (Len.Counter == 0 || Muted || Duties[Duty][DutyPos] == 0) ? (byte)0 : Env.Output;
        }
    }

    sealed class Triangle
    {
        public LengthCounter Len;
        public bool Control, LinearReloadFlag;
        public byte LinearReload, Linear, SeqPos;
        public int Period, Timer;
        public byte Out;

        public void Reset()
        {
            Len = default; Control = LinearReloadFlag = false;
            LinearReload = Linear = SeqPos = 0; Period = Timer = 0; Out = 0;
        }

        public void Write(int reg, byte v)
        {
            switch (reg)
            {
                case 0:
                    Control = (v & 0x80) != 0;
                    LinearReload = (byte)(v & 0x7F);
                    Len.NewHalt = Control;
                    break;
                case 2: Period = (Period & 0x700) | v; break;
                case 3:
                    Len.Load(v >> 3);
                    Period = (Period & 0xFF) | ((v & 7) << 8);
                    LinearReloadFlag = true;
                    break;
            }
        }

        public void ClockLinear()
        {
            if (LinearReloadFlag) Linear = LinearReload;
            else if (Linear > 0) Linear--;
            if (!Control) LinearReloadFlag = false;
        }

        public void Tick()
        {
            if (Timer == 0)
            {
                Timer = Period;
                if (Len.Counter > 0 && Linear > 0)
                {
                    SeqPos = (byte)((SeqPos + 1) & 31);
                    // ultrasonic: hold mid-level instead of aliasing
                    Out = Period < 2 ? (byte)7 : TriSeq[SeqPos];
                }
            }
            else Timer--;
        }
    }

    sealed class Noise
    {
        public LengthCounter Len;
        public Envelope Env;
        [NonState] public ushort[] Periods = NoisePeriods;
        public int Period = NoisePeriods[0] - 1, Timer;
        public ushort Shift = 1;
        public bool Mode;
        /// <summary>Letterless RP2A03: no mode flag ("the shift register always used bits 0 and 1 for feedback").</summary>
        public bool NoMode;
        public byte Out;

        public void Reset()
        {
            Len = default; Env = default;
            Period = Periods[0] - 1; Timer = 0; Shift = 1; Mode = false; Out = 0;
        }

        public void Write(int reg, byte v)
        {
            switch (reg)
            {
                case 0:
                    Len.NewHalt = (v & 0x20) != 0;
                    Env.Constant = (v & 0x10) != 0;
                    Env.Volume = (byte)(v & 0xF);
                    break;
                case 2:
                    Period = Periods[v & 0xF] - 1;
                    Mode = (v & 0x80) != 0 && !NoMode;
                    break;
                case 3:
                    Len.Load(v >> 3);
                    Env.Start = true;
                    break;
            }
        }

        public void Tick()
        {
            if (Timer == 0)
            {
                Timer = Period;
                int fb = (Shift & 1) ^ ((Shift >> (Mode ? 6 : 1)) & 1);
                Shift = (ushort)((Shift >> 1) | (fb << 14));
            }
            else Timer--;
            Out = (Len.Counter == 0 || (Shift & 1) != 0) ? (byte)0 : Env.Output;
        }
    }

    // ---------------------------------------------------------------- state
    readonly Nes _nes;
    Mapper? _exp; // mapper with expansion audio (null for most boards: keeps the hot path to one null check)
    public int SampleRate = 44100;

    readonly Pulse _p1 = new(true), _p2 = new(false);
    readonly Triangle _tri = new();
    readonly Noise _noise = new();

    // DMC
    bool _dmcIrqEnable, _dmcLoop, _dmcIrq, _dmcSilence = true, _dmcBufferEmpty = true, _dmcPending;
    [NonState] ushort[] _dmcRates = DmcRatesNtsc;
    [NonState] int[][] _stepCycles = StepCycles;
    int _dmcPeriod = DmcRatesNtsc[0] - 1, _dmcTimer, _dmcStartDelay, _dmcDisableDelay;
    long _dmcReloadCycle = -1;
    ushort _dmcSampleAddr = 0xC000, _dmcCurAddr = 0xC000, _dmcSampleLen = 1, _dmcBytesLeft;
    byte _dmcShift, _dmcReadBuf, _dmcBits = 8, _dmcLevel;

    // frame counter
    int _fcMode, _fcStep, _fcCycle, _fcNewValue = -1, _fcDelay, _fcBlock;
    bool _fcInhibit, _frameIrq;
    /// <summary>A $4015 read happened: the frame IRQ flag is cleared at the start of the next APU "get" cycle (AccuracyCoin "Frame Counter IRQ" 6/7).</summary>
    bool _frameIrqClearPending;

    // audio out
    const int RingSize = 16384;
    [NonState] readonly float[] _ring = new float[RingSize];
    [NonState] int _ringHead, _ringCount;
    readonly object _lock = new();
    double _acc, _phase, _ratio = CpuClock / 44100.0;
    int _accN;
    [NonState] int _accN0;
    /// <summary>Run-ahead: while set, generated samples are dropped (not queued, not tapped). See <see cref="Nes.RunFrameAhead"/>.</summary>
    [NonState] internal bool DiscardOutput;
    double _hp1Y, _hp1X, _hp2Y, _hp2X, _lpY;

    public Apu(Nes nes) { _nes = nes; Reset(true); }

    /// <summary>Letterless RP2A03 (CPU revision): see <see cref="NoisePeriodsOld"/>, <see cref="Noise.NoMode"/>; reset does not restart the frame counter.</summary>
    bool _oldApu;

    /// <summary>Re-derives the region / CPU-revision tables (not part of save states). Dendy (UA6527P) uses the NTSC tables.</summary>
    internal void RefreshTables()
    {
        var region = _nes.Region;
        bool pal = region == Region.Pal;
        _oldApu = _nes.CpuRevision == CpuRevision.Rp2A03 && !pal;
        _noise.NoMode = _oldApu;
        _noise.Periods = pal ? NoisePeriodsPal : _oldApu ? NoisePeriodsOld : NoisePeriods;
        _dmcRates = pal ? DmcRatesPal : DmcRatesNtsc;
        _stepCycles = pal ? StepCyclesPal : StepCycles;
        _ratio = ClockOf(region) / SampleRate;
    }

    public void Reset(bool hard)
    {
        RefreshTables();
        _exp = _nes.Cart != null && _nes.Mapper.HasExpansionAudio ? _nes.Mapper : null;
        _p1.Reset(); _p2.Reset(); _noise.Reset();
        if (hard) _tri.Reset(); // soft reset leaves the triangle's counters untouched
        _p1.Len.Enabled = _p2.Len.Enabled = _noise.Len.Enabled = _tri.Len.Enabled = false;
        if (hard)
        {
            _dmcLevel = 0; _dmcSampleAddr = 0xC000; _dmcSampleLen = 1; _fcInhibit = false; _fcMode = 0;
            _dmcShift = 0; _dmcReadBuf = 0; _dmcCurAddr = 0xC000;
        }
        _dmcIrqEnable = _dmcLoop = _dmcIrq = false;
        _dmcSilence = true; _dmcBufferEmpty = true; _dmcPending = false;
        _dmcPeriod = _dmcRates[0] - 1; _dmcTimer = _dmcPeriod - 1; _dmcStartDelay = 0; _dmcDisableDelay = 0;
        _dmcBytesLeft = 0; _dmcBits = 8;

        _frameIrq = false; _frameIrqClearPending = false;
        // letterless RP2A03: "the frame counter is not restarted on reset" (NESdev wiki "CPU variants")
        if (!hard && _oldApu) { _acc = 0; _accN = 0; _phase = 0; return; }
        _fcStep = 0; _fcCycle = 0; _fcBlock = 0;
        // behaves as if the last written $4017 value was rewritten
        _fcNewValue = _fcMode != 0 ? 0x80 : 0;
        _fcDelay = 3;
        // blargg: after reset/power-up the APU acts as if $4017 was written 9-12 clocks before the first
        // instruction. The CPU reset sequence provides 7 clocks; pre-run the frame counter for the rest.
        for (int i = 0; i < 4; i++)
        {
            _fcCycle++;
            if (_fcNewValue >= 0 && --_fcDelay <= 0)
            {
                _fcMode = (_fcNewValue & 0x80) != 0 ? 1 : 0;
                _fcNewValue = -1; _fcStep = 0; _fcCycle = 0;
            }
        }
        if (hard) lock (_lock) { _ringHead = _ringCount = 0; }
        _acc = 0; _accN = 0; _phase = 0;
    }

    /// <summary>Save-state check (see Nes.StateIsConsistent): the frame counter indexes its step tables every cycle.</summary>
    internal bool StateIsConsistent() => (uint)_fcMode < (uint)_stepCycles.Length && (uint)_fcStep < 6;

    // ---------------------------------------------------------------- per-cycle
    public void Step()
    {
        // A $4015 read clears the frame IRQ flag only when the APU next enters a "get" cycle (odd CycleCount here,
        // see Nes.ProcessPendingDma): reading on a put cycle clears it before the following cycle, reading on a
        // get cycle leaves it visible for one more cycle. Done before the frame counter may set it again this cycle.
        if (_frameIrqClearPending && (_nes.CycleCount & 1) != 0) { _frameIrq = false; _frameIrqClearPending = false; }

        // ---- frame counter
        _fcCycle++;
        if (_fcCycle >= _stepCycles[_fcMode][_fcStep])
        {
            if (_fcMode == 0 && _fcStep >= 3)
            {
                // The flag is raised on 3 consecutive cycles (29828-29830). The first two set it even while IRQs are
                // inhibited by $4017 bit 6 (visible in $4015 only, the IRQ line stays high); the third sets it to
                // !inhibit, so an inhibited flag is gone again one cycle later (AccuracyCoin "Frame Counter IRQ" I-M).
                _frameIrq = _fcStep < 5 || !_fcInhibit;
            }
            int type = StepTypes[_fcMode][_fcStep];
            if (type != 0 && _fcBlock == 0)
            {
                ClockFrame(type);
                _fcBlock = 2;
            }
            if (++_fcStep == 6) { _fcStep = 0; _fcCycle = 0; }
        }
        if (_fcNewValue >= 0 && --_fcDelay <= 0)
        {
            _fcMode = (_fcNewValue & 0x80) != 0 ? 1 : 0;
            _fcNewValue = -1;
            _fcStep = 0; _fcCycle = 0;
            if (_fcMode == 1 && _fcBlock == 0)
            {
                ClockFrame(2);
                _fcBlock = 2;
            }
        }
        if (_fcBlock > 0) _fcBlock--;

        // length counter reloads / halt latch
        _p1.Len.Reload(); _p2.Len.Reload(); _tri.Len.Reload(); _noise.Len.Reload();

        // ---- channels
        _p1.Tick(); _p2.Tick(); _tri.Tick(); _noise.Tick();
        StepDmc();

        // ---- mix + downsample
        if (_slowMix) MixTapped();
        else
        {
            _acc += PulseTable[_p1.Out + _p2.Out] + TndTable[3 * _tri.Out + 2 * _noise.Out + _dmcLevel];
            if (_exp != null) _acc += _exp.ExpansionAudio;
        }
        _accN++;
        _phase += 1.0;
        if (_phase >= _ratio) EmitSample();
    }

    void ClockFrame(int type)
    {
        _p1.Env.Clock(_p1.Len.Halt); _p2.Env.Clock(_p2.Len.Halt); _noise.Env.Clock(_noise.Len.Halt);
        _tri.ClockLinear();
        if (type == 2)
        {
            _p1.Len.Clock(); _p2.Len.Clock(); _tri.Len.Clock(); _noise.Len.Clock();
            _p1.ClockSweep(); _p2.ClockSweep();
        }
    }

    void StepDmc()
    {
        if (_dmcDisableDelay > 0 && --_dmcDisableDelay == 0)
        {
            // $4015 disable lands now: a DMA that was requested meanwhile is aborted (it may still cost a halt cycle)
            _dmcBytesLeft = 0;
            if (_dmcPending) { _dmcPending = false; _nes.StopDmcDma(); }
        }
        if (_dmcStartDelay > 0 && --_dmcStartDelay == 0) TryStartDmcDma();

        if (_dmcTimer == 0)
        {
            _dmcTimer = _dmcPeriod;
            _dmcReloadCycle = _nes.CycleCount;
            if (!_dmcSilence)
            {
                if ((_dmcShift & 1) != 0) { if (_dmcLevel <= 125) _dmcLevel += 2; }
                else if (_dmcLevel >= 2) _dmcLevel -= 2;
                _dmcShift >>= 1;
            }
            if (--_dmcBits == 0)
            {
                _dmcBits = 8;
                if (_dmcBufferEmpty) _dmcSilence = true;
                else
                {
                    _dmcSilence = false;
                    _dmcShift = _dmcReadBuf;
                    _dmcBufferEmpty = true;
                    // a $4015 enable still in its 2-3 cycle start delay owns the next fetch (AccuracyCoin DMC L-N)
                    if (_dmcStartDelay == 0) TryStartDmcDma();
                }
            }
        }
        else _dmcTimer--;
    }

    void TryStartDmcDma()
    {
        if (_dmcBufferEmpty && _dmcBytesLeft > 0 && !_dmcPending)
        {
            _dmcPending = true;
            _nes.StartDmcDma();
        }
    }

    void DmcInitSample()
    {
        _dmcCurAddr = _dmcSampleAddr;
        _dmcBytesLeft = _dmcSampleLen;
    }

    public ushort DmcReadAddress => _dmcCurAddr;

    public void SetDmcReadBuffer(byte value)
    {
        _dmcPending = false;
        if (_dmcBytesLeft == 0) return;
        _dmcReadBuf = value;
        _dmcBufferEmpty = false;
        _dmcCurAddr = (ushort)((_dmcCurAddr + 1) | 0x8000);
        if (--_dmcBytesLeft == 0)
        {
            if (_dmcLoop) DmcInitSample();
            else if (_dmcIrqEnable) _dmcIrq = true;
        }
        // Implicit abort (AccuracyCoin "Implicit DMA Abort", behaviour of pre-mid-1990 2A03s; same model as Mesen):
        // a 1-byte non-looping sample whose fetch completes on the APU cycle before the bit counter reloads gets
        // its byte moved straight into the shifter and the sample restarted; the reload DMA this requests is
        // aborted one cycle later, leaving a single halted CPU cycle.
        if (_dmcSampleLen == 1 && !_dmcLoop && _dmcBits == 1 && _dmcTimer < 2)
        {
            _dmcShift = _dmcReadBuf;
            _dmcBufferEmpty = false;
            DmcInitSample();
            _dmcDisableDelay = 3;
        }
    }

    // ---------------------------------------------------------------- registers
    /// <summary>$4000-$4013, $4015, $4017. Ignore other addresses.</summary>
    public void WriteRegister(ushort addr, byte value)
    {
        if (addr < 0x4004) { if (addr >= 0x4000) _p1.Write(addr & 3, value); }
        else if (addr < 0x4008) _p2.Write(addr & 3, value);
        else if (addr < 0x400C) _tri.Write(addr & 3, value);
        else if (addr < 0x4010) _noise.Write(addr & 3, value);
        else if (addr < 0x4014)
        {
            switch (addr & 3)
            {
                case 0:
                    _dmcIrqEnable = (value & 0x80) != 0;
                    _dmcLoop = (value & 0x40) != 0;
                    _dmcPeriod = _dmcRates[value & 0xF] - 1;
                    // a write on the cycle the timer reloads still gets the new period (AccuracyCoin "DMC Reload Timing")
                    if (_dmcReloadCycle == _nes.CycleCount) _dmcTimer = _dmcPeriod;
                    if (!_dmcIrqEnable) _dmcIrq = false;
                    break;
                case 1: _dmcLevel = (byte)(value & 0x7F); break;
                case 2: _dmcSampleAddr = (ushort)(0xC000 | (value << 6)); break;
                case 3: _dmcSampleLen = (ushort)((value << 4) | 1); break;
            }
        }
        else if (addr == 0x4015)
        {
            _p1.Len.SetEnabled((value & 1) != 0);
            _p2.Len.SetEnabled((value & 2) != 0);
            _tri.Len.SetEnabled((value & 4) != 0);
            _noise.Len.SetEnabled((value & 8) != 0);
            _dmcIrq = false;
            if ((value & 0x10) == 0)
            {
                // Disabling takes effect 2-3 cycles later (parity as for enabling): a DMA that starts in between is
                // aborted then, halting the CPU briefly (AccuracyCoin "Explicit DMA Abort"; Mesen does the same).
                _dmcStartDelay = 0;
                if (_dmcDisableDelay == 0) _dmcDisableDelay = (_nes.CycleCount & 1) != 0 ? 3 : 2;
            }
            else if (_dmcBytesLeft == 0)
            {
                DmcInitSample();
                // DMA starts 2-3 cycles later depending on CPU cycle parity
                _dmcStartDelay = (_nes.CycleCount & 1) != 0 ? 3 : 2;
            }
        }
        else if (addr == 0x4017)
        {
            _fcNewValue = value;
            _fcDelay = (_nes.CycleCount & 1) != 0 ? 4 : 3;
            _fcInhibit = (value & 0x40) != 0;
            if (_fcInhibit) _frameIrq = false;
        }
    }

    byte Status()
    {
        int s = 0;
        if (_p1.Len.Counter > 0) s |= 1;
        if (_p2.Len.Counter > 0) s |= 2;
        if (_tri.Len.Counter > 0) s |= 4;
        if (_noise.Len.Counter > 0) s |= 8;
        if (_dmcBytesLeft > 0) s |= 0x10;
        if (_frameIrq) s |= 0x40;
        if (_dmcIrq) s |= 0x80;
        return (byte)s;
    }

    /// <summary>$4015 read: returns the status; the frame IRQ flag is cleared on the next APU get cycle (see Step).</summary>
    public byte ReadStatus()
    {
        byte s = Status();
        if (_frameIrq) _frameIrqClearPending = true;
        return s;
    }

    public byte PeekStatus() => Status();

    /// <summary>Frame counter IRQ | DMC IRQ.</summary>
    public bool Irq => (_frameIrq && !_fcInhibit) | _dmcIrq;

    // ---------------------------------------------------------------- audio out
    void EmitSample()
    {
        _phase -= _ratio;
        double x = _acc / _accN;
        _accN0 = _accN;
        _acc = 0; _accN = 0;
        double rate = SampleRate;
        _ratio = ClockOf(_nes.Region) / rate;
        double dt = 1.0 / rate;

        // first-order filters: HP 90 Hz, HP 440 Hz, LP 14 kHz
        double a1 = HpAlpha(90.0, dt), a2 = HpAlpha(440.0, dt);
        double y1 = a1 * (_hp1Y + x - _hp1X); _hp1X = x; _hp1Y = y1;
        double y2 = a2 * (_hp2Y + y1 - _hp2X); _hp2X = y1; _hp2Y = y2;
        double rc = 1.0 / (2 * Math.PI * 14000.0);
        _lpY += dt / (rc + dt) * (y2 - _lpY);

        float o = (float)(_lpY * 1.8); // full-scale mix is ~1.0 peak-to-peak after DC removal
        bool clipped = o > 1f || o < -1f;
        if (o > 1f) o = 1f; else if (o < -1f) o = -1f;
        if (DiscardOutput) return; // run-ahead speculative frame: its audio is never heard
        if (clipped) System.Threading.Interlocked.Increment(ref _clips);
        float mag = o < 0 ? -o : o;
        if (mag > _peak) _peak = mag;
        o *= OutputGain;
        _tap?.Commit(_accN0, o);
        lock (_lock)
        {
            if (_ringCount == RingSize) { _ringHead = (_ringHead + 1) & (RingSize - 1); _ringCount--; }
            _ring[(_ringHead + _ringCount) & (RingSize - 1)] = o;
            _ringCount++;
        }
    }

    static double HpAlpha(double fc, double dt)
    {
        double rc = 1.0 / (2 * Math.PI * fc);
        return rc / (rc + dt);
    }

    /// <summary>Copies up to dest.Length pending samples into dest; returns count copied.</summary>
    public int ReadSamples(float[] dest)
    {
        int n;
        lock (_lock)
        {
            n = Math.Min(dest.Length, _ringCount);
            for (int i = 0; i < n; i++) dest[i] = _ring[(_ringHead + i) & (RingSize - 1)];
            _ringHead = (_ringHead + n) & (RingSize - 1);
            _ringCount -= n;
        }
        if (HdMix != null && n > 0) HdMix.MixInto(dest, n, SampleRate);
        return n;
    }

    /// <summary>HD pack replacement audio added to the output as it is read (null = none).</summary>
    [NonState] public HdPacks.HdAudio? HdMix;
    /// <summary>Gain applied to the output samples after filtering (NSF player fade-out). Not part of save states.</summary>
    [NonState] public float OutputGain = 1f;
    [NonState] float _peak;
    /// <summary>Largest |sample| (before <see cref="OutputGain"/>) produced since the last call; resets it. Used for silence detection.</summary>
    public float TakePeak() { float p = _peak; _peak = 0; return p; }
    [NonState] int _clips;
    /// <summary>Output samples that went past full scale (and were clamped) since the last call; resets the count. NSF player clip light.</summary>
    public int TakeClips() => System.Threading.Interlocked.Exchange(ref _clips, 0);

    public void ClearAudioBuffer() { lock (_lock) { _ringHead = _ringCount = 0; } }

    public int SamplesAvailable { get { lock (_lock) return _ringCount; } }

    // ---------------------------------------------------------------- debug accessors
    public int Pulse1Volume => _p1.Out;
    public int Pulse2Volume => _p2.Out;
    public int TriangleVolume => _tri.Out;
    public int NoiseVolume => _noise.Out;
    public int DmcLevel => _dmcLevel;
    public int Pulse1Period => _p1.RealPeriod;
    public int Pulse2Period => _p2.RealPeriod;
    public int TrianglePeriod => _tri.Period;
    public int NoisePeriod => _noise.Period + 1;
    public bool FrameIrqFlag => _frameIrq;
    public bool DmcIrqFlag => _dmcIrq;
}
