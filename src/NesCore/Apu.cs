namespace NesCore;

/// <summary>
/// 2A03 APU. The frame counter, the length counters' write/clock interaction and the DMC implicit abort follow
/// docs/cleanroom/SPEC.md (sections 4 and 5).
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

    /// <summary>Pulse duty sequences, one byte per duty setting: bit n = output at sequencer step n
    /// (01000000, 01100000, 01111000, 10011111).</summary>
    static ReadOnlySpan<byte> DutyBits => [0x02, 0x06, 0x1E, 0xF9];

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

    static readonly float[] PulseTable = new float[31];
    static readonly float[] TndTable = new float[203];

    static Apu()
    {
        for (int i = 1; i < 31; i++) PulseTable[i] = (float)(95.52 / (8128.0 / i + 100));
        for (int i = 1; i < 203; i++) TndTable[i] = (float)(163.67 / (24329.0 / i + 100));
    }

    // ---------------------------------------------------------------- building blocks
    /// <summary>
    /// Length counter of one channel. <see cref="Counter"/> (read by $4015 and the channel outputs), <see cref="Enabled"/>
    /// ($4015 bit) and <see cref="Halt"/> (the halt flag as the length clock and the envelope loop see it) are the shared
    /// surface; Load / SetHalt take effect in EndOfCycle of the next cycle (docs/cleanroom/SPEC.md, "Length counter").
    /// </summary>
    struct LengthCounter
    {
        public byte Counter;
        public bool Halt, Enabled;
        /// <summary>A register write of the previous cycle that the counter has not taken yet (see <see cref="EndOfCycle"/>).</summary>
        bool _reloadWritten, _haltWritten;
        byte _reloadIndex;
        bool _haltValue;
        /// <summary>Counter value when the reload was written, to tell whether a length clock has hit it since.</summary>
        byte _counterAtReload;

        /// <summary>Length-load register write ($4003/$4007/$400B/$400F bits 3-7 = <paramref name="index"/>).</summary>
        public void Load(int index)
        {
            _reloadWritten = true;
            _reloadIndex = (byte)(index & 0x1F);
            _counterAtReload = Counter;
        }

        /// <summary>Halt-flag register write ($4000/$4004/$400C bit 5, $4008 bit 7).</summary>
        public void SetHalt(bool halt)
        {
            _haltWritten = true;
            _haltValue = halt;
        }

        /// <summary>Called once per CPU cycle by Apu.Step after the frame counter has run for the cycle.</summary>
        /// <remarks>
        /// A write lands after the length clock of the APU cycle it falls in (blargg 10.len_halt_timing, 11.len_reload_timing):
        /// the new halt flag does not affect that clock, and a reload is lost when that clock has just decremented a non-zero
        /// counter (from zero it is not decremented, and the reload then works).
        /// </remarks>
        public void EndOfCycle()
        {
            if (!(_reloadWritten | _haltWritten)) return;
            if (_haltWritten) { Halt = _haltValue; _haltWritten = false; }
            if (_reloadWritten)
            {
                _reloadWritten = false;
                bool clockedMeanwhile = Counter != _counterAtReload;
                if (Enabled && !clockedMeanwhile) Counter = LengthTable[_reloadIndex];
            }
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
        /// <summary><see cref="Out"/> may be out of date: something it depends on changed since <see cref="Tick"/> last
        /// computed it (set by the sequencer step here and by the APU for register writes and frame clocks). Not state: the
        /// APU sets it again after a state load.</summary>
        [NonState] public bool OutStale = true;

        public Pulse(bool isOne) { _isOne = isOne; }

        public void Reset()
        {
            OutStale = true;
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
                    Len.SetHalt((v & 0x20) != 0);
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

        /// <summary>One CPU cycle; returns true when <see cref="Out"/> changed.</summary>
        public bool Tick()
        {
            if (Timer == 0)
            {
                Timer = TimerPeriod;
                DutyPos = (byte)((DutyPos - 1) & 7);
                OutStale = true;
            }
            else Timer--;
            if (!OutStale) return false;
            OutStale = false;
            byte o = Len.Counter != 0 && ((DutyBits[Duty] >> DutyPos) & 1) != 0 && !Muted ? Env.Output : (byte)0;
            if (o == Out) return false;
            Out = o;
            return true;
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
                    Len.SetHalt(Control);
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

        /// <summary>One CPU cycle; returns true when <see cref="Out"/> may have changed.</summary>
        public bool Tick()
        {
            if (Timer != 0) { Timer--; return false; }
            Timer = Period;
            if (Len.Counter == 0 || Linear == 0) return false;
            SeqPos = (byte)((SeqPos + 1) & 31);
            // ultrasonic: hold mid-level instead of aliasing
            Out = Period < 2 ? (byte)7 : TriSeq[SeqPos];
            return true;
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
        /// <summary>As <see cref="Pulse.OutStale"/>.</summary>
        [NonState] public bool OutStale = true;

        public void Reset()
        {
            OutStale = true;
            Len = default; Env = default;
            Period = Periods[0] - 1; Timer = 0; Shift = 1; Mode = false; Out = 0;
        }

        public void Write(int reg, byte v)
        {
            switch (reg)
            {
                case 0:
                    Len.SetHalt((v & 0x20) != 0);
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

        /// <summary>One CPU cycle; returns true when <see cref="Out"/> changed.</summary>
        public bool Tick()
        {
            if (Timer == 0)
            {
                Timer = Period;
                int fb = (Shift & 1) ^ ((Shift >> (Mode ? 6 : 1)) & 1);
                Shift = (ushort)((Shift >> 1) | (fb << 14));
                OutStale = true;
            }
            else Timer--;
            if (!OutStale) return false;
            OutStale = false;
            byte o = (Len.Counter == 0 || (Shift & 1) != 0) ? (byte)0 : Env.Output;
            if (o == Out) return false;
            Out = o;
            return true;
        }
    }

    // ---------------------------------------------------------------- state
    readonly Nes _nes;
    Mapper? _exp; // mapper with expansion audio (null for most boards: keeps the hot path to one null check)
    public int SampleRate = 44100;

    readonly Pulse _p1 = new(true), _p2 = new(false);
    readonly Triangle _tri = new();
    readonly Noise _noise = new();
    /// <summary>A channel register was written since the last <see cref="Step"/>: a length counter may have a load or halt
    /// write to take (<see cref="LengthCounter.EndOfCycle"/>). Lets Step skip the four counters on the other cycles. Not
    /// state: set again after a state load (<see cref="AfterStateLoad"/>), where it only costs one idle check.</summary>
    [NonState] bool _lengthWritePending = true;
    /// <summary>The 2A03 mixer output for the current channel outputs (<see cref="_mix"/>), recomputed only when
    /// <see cref="_mixStale"/>: a channel output or the DMC level may have changed. Not state (set stale after a state load).</summary>
    [NonState] float _mix;
    [NonState] bool _mixStale = true;

    // DMC
    bool _dmcIrqEnable, _dmcLoop, _dmcIrq, _dmcSilence = true, _dmcBufferEmpty = true, _dmcPending;
    [NonState] ushort[] _dmcRates = DmcRatesNtsc;
    int _dmcPeriod = DmcRatesNtsc[0] - 1, _dmcTimer, _dmcStartDelay, _dmcDisableDelay;
    long _dmcReloadCycle = -1;
    ushort _dmcSampleAddr = 0xC000, _dmcCurAddr = 0xC000, _dmcSampleLen = 1, _dmcBytesLeft;
    byte _dmcShift, _dmcReadBuf, _dmcBits = 8, _dmcLevel;

    // ---------------------------------------------------------------- frame counter
    //
    // NESdev "APU Frame Counter", blargg's APU tests, AccuracyCoin "Frame Counter IRQ". The sequencer is a count of CPU cycles
    // since it was last restarted (_seqCycle); the steps fire at fixed counts (tables below). A $4017 write restarts it 3 or 4
    // cycles later depending on the APU cycle half it lands in. The IRQ flag is raised on the last three cycles of the
    // 4-step sequence and acknowledged by $4015 reads at the next APU get cycle.

    /// <summary>Step positions in CPU cycles after a restart: quarter, quarter+half, quarter, then the last four
    /// (4-step: flag, flag+quarter+half, flag+wrap; 5-step: nothing, quarter+half, wrap).</summary>
    sealed record SequencerTiming(int Q1, int H1, int Q2, int Flag, int H2, int Wrap4, int H2Five, int Wrap5);
    static readonly SequencerTiming TimingNtsc = new(7457, 14913, 22371, 29828, 29829, 29830, 37281, 37282);
    static readonly SequencerTiming TimingPal = new(8313, 16627, 24939, 33252, 33253, 33254, 41565, 41566);
    [NonState] SequencerTiming _seqTiming = TimingNtsc;

    /// <summary>CPU cycles since the sequence last restarted.</summary>
    int _seqCycle;
    bool _fiveStep, _irqInhibit, _frameIrq;
    /// <summary>Cycles until a $4017 write restarts the sequence (0 = none pending).</summary>
    int _seqRestartIn;
    /// <summary>A $4015 read saw the flag set: it is cleared at the start of the next get (odd) cycle.</summary>
    bool _frameIrqAck;
    /// <summary>CycleCount of the last quarter-frame clock (two frame clocks never land on consecutive cycles).</summary>
    long _lastFrameClock = long.MinValue;

    /// <summary>Power on (<paramref name="hard"/>) / reset button: frame counter and frame IRQ flag state.</summary>
    void ResetFrameCounter(bool hard)
    {
        _frameIrq = false;
        _frameIrqAck = false;
        if (hard) { _fiveStep = false; _irqInhibit = false; }
        else if (_oldApu) return; // letterless RP2A03: reset does not restart the sequence (NESdev "CPU variants")
        // as if $4017 had been written (again) before the reset sequence: the sequence restarted one cycle before the CPU's
        // first reset cycle, so the first instruction sees 8 (blargg 09.reset_timing, apu_reset 4017_timing)
        _seqCycle = 1;
        _seqNextStep = 0;
        _seqRestartIn = 0;
        _lastFrameClock = long.MinValue;
    }

    /// <summary>Once per CPU cycle, first thing in <see cref="Step"/>; calls <see cref="QuarterFrame"/> / <see cref="HalfFrame"/>.</summary>
    void StepFrameCounter()
    {
        if (_frameIrqAck && (_nes.CycleCount & 1) != 0) { _frameIrqAck = false; _frameIrq = false; }

        if (_seqRestartIn != 0 && --_seqRestartIn == 0)
        {
            _seqCycle = 0;
            _seqNextStep = 0;
            if (_fiveStep) FrameClock(_nes.CycleCount, true);
            return;
        }

        int c = ++_seqCycle;
        if (c >= _seqNextStep) SequencerStep(c);
    }

    /// <summary>Sequencer count at or after which <see cref="SequencerStep"/> may have something to do: the next step position.
    /// Not state: 0 (always step, which recomputes it) after anything that moves the sequence or changes its mode or timing,
    /// and after a state load (<see cref="AfterStateLoad"/>).</summary>
    [NonState] int _seqNextStep;

    /// <summary>The sequencer at count <paramref name="c"/> (see <see cref="StepFrameCounter"/>).</summary>
    void SequencerStep(int c)
    {
        var t = _seqTiming;
        if (c >= t.Q1)
        {
            long now = _nes.CycleCount;
            if (c == t.Q1 || c == t.Q2) FrameClock(now, false);
            else if (c == t.H1) FrameClock(now, true);
            else if (!_fiveStep)
            {
                if (c == t.Flag) _frameIrq = true;
                else if (c == t.H2) { _frameIrq = true; FrameClock(now, true); }
                else if (c >= t.Wrap4)
                {
                    // the third flag cycle follows the inhibit bit (AccuracyCoin "Frame Counter IRQ" I-L)
                    _frameIrq = !_irqInhibit;
                    _seqCycle = 0;
                }
            }
            else if (c == t.H2Five) FrameClock(now, true);
            else if (c >= t.Wrap5) _seqCycle = 0;
        }
        _seqNextStep = NextStepAfter(_seqCycle, t);
    }

    /// <summary>The first step position of the current mode after count <paramref name="c"/> (the wrap position once past it).</summary>
    int NextStepAfter(int c, SequencerTiming t)
    {
        if (c < t.Q1) return t.Q1;
        if (c < t.H1) return t.H1;
        if (c < t.Q2) return t.Q2;
        if (_fiveStep) return c < t.H2Five ? t.H2Five : t.Wrap5;
        if (c < t.Flag) return t.Flag;
        return c < t.H2 ? t.H2 : t.Wrap4;
    }

    void FrameClock(long now, bool half)
    {
        if (_lastFrameClock == now - 1) return;
        _lastFrameClock = now;
        QuarterFrame();
        if (half) HalfFrame();
        OutputsStale();
    }

    /// <summary>$4017 write (during the write cycle).</summary>
    void WriteFrameCounter(byte value)
    {
        _fiveStep = (value & 0x80) != 0;
        _seqNextStep = 0;
        _irqInhibit = (value & 0x40) != 0;
        if (_irqInhibit) { _frameIrq = false; _frameIrqAck = false; }
        // the restart happens on an APU cycle boundary: 3 cycles after a write on a put (even) cycle, 4 after a get
        _seqRestartIn = (_nes.CycleCount & 1) != 0 ? 4 : 3;
    }

    /// <summary>A $4015 read (not a peek) happened in the current cycle: frame IRQ flag acknowledge.</summary>
    void OnStatusRead()
    {
        if (_frameIrq) _frameIrqAck = true;
    }

    /// <summary>Frame IRQ flag as $4015 bit 6 shows it.</summary>
    public bool FrameIrqFlag => _frameIrq;
    /// <summary>Whether the frame counter currently drives the CPU's IRQ line.</summary>
    bool FrameIrqAsserted => _frameIrq && !_irqInhibit;
    /// <summary>The frame counter's part of <see cref="Irq"/>.</summary>
    internal bool FrameIrqLine => FrameIrqAsserted;
    /// <summary>Debugger: true in 5-step mode.</summary>
    public bool FrameCounterFiveStep => _fiveStep;
    /// <summary>Debugger: $4017 bit 6 (IRQ inhibit).</summary>
    public bool FrameIrqInhibit => _irqInhibit;
    /// <summary>CPU cycles since the frame counter's sequence (re)started (tests, debugger).</summary>
    public int FrameCounterCycle => _seqCycle;
    /// <summary>Save-state check (see Nes.StateIsConsistent): the frame counter state must be one this APU can be in.</summary>
    internal bool StateIsConsistent() =>
        _seqCycle >= 0 && _seqCycle <= Math.Max(TimingPal.Wrap5, TimingNtsc.Wrap5) && _seqRestartIn is >= 0 and <= 4;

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
    double _hp1Y, _hp1X, _lpY;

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
        _seqTiming = pal ? TimingPal : TimingNtsc;
        _seqNextStep = 0;
        _ratio = ClockOf(region) / SampleRate;
    }

    /// <summary>After a state load: the per-cycle shortcuts (not state) go back to their safe values.</summary>
    internal void AfterStateLoad()
    {
        _lengthWritePending = true;
        OutputsStale();
        _mixStale = true;
        _seqNextStep = 0;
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
            _dmcLevel = 0; _dmcSampleAddr = 0xC000; _dmcSampleLen = 1;
            _dmcShift = 0; _dmcReadBuf = 0; _dmcCurAddr = 0xC000;
        }
        _dmcIrqEnable = _dmcLoop = _dmcIrq = false;
        _dmcSilence = true; _dmcBufferEmpty = true; _dmcPending = false;
        _dmcPeriod = _dmcRates[0] - 1; _dmcTimer = _dmcPeriod - 1; _dmcStartDelay = 0; _dmcDisableDelay = 0;
        _dmcBytesLeft = 0; _dmcBits = 8;

        // letterless RP2A03: "the frame counter is not restarted on reset" (NESdev wiki "CPU variants"); see the spec
        ResetFrameCounter(hard);
        if (hard) lock (_lock) { _ringHead = _ringCount = 0; }
        _acc = 0; _accN = 0; _phase = 0;
        _mixStale = true;
    }

    // ---------------------------------------------------------------- per-cycle
    public void Step()
    {
        StepFrameCounter();
        if (_lengthWritePending)
        {
            _lengthWritePending = false;
            _p1.Len.EndOfCycle(); _p2.Len.EndOfCycle(); _tri.Len.EndOfCycle(); _noise.Len.EndOfCycle();
            OutputsStale();
        }

        // ---- channels
        if (_p1.Tick() | _p2.Tick() | _tri.Tick() | _noise.Tick()) _mixStale = true;
        StepDmc();

        // ---- mix + downsample
        if (_slowMix) { MixTapped(); _mixStale = true; }
        else
        {
            if (_mixStale)
            {
                _mixStale = false;
                _mix = PulseTable[_p1.Out + _p2.Out] + TndTable[3 * _tri.Out + 2 * _noise.Out + _dmcLevel];
            }
            _acc += _mix;
            if (_exp != null) _acc += _exp.ExpansionAudio;
        }
        _accN++;
        _phase += 1.0;
        if (_phase >= _ratio) EmitSample();
    }

    /// <summary>The pulse and noise outputs are recomputed at their next tick (see <see cref="Pulse.OutStale"/>): called whenever
    /// a length counter, envelope, sweep or register they depend on may have changed.</summary>
    void OutputsStale() => _p1.OutStale = _p2.OutStale = _noise.OutStale = true;

    /// <summary>Quarter-frame clock: envelopes and the triangle's linear counter.</summary>
    void QuarterFrame()
    {
        _p1.Env.Clock(_p1.Len.Halt); _p2.Env.Clock(_p2.Len.Halt); _noise.Env.Clock(_noise.Len.Halt);
        _tri.ClockLinear();
    }

    /// <summary>Half-frame clock: length counters and sweep units (a half-frame step also clocks <see cref="QuarterFrame"/>).</summary>
    void HalfFrame()
    {
        _p1.Len.Clock(); _p2.Len.Clock(); _tri.Len.Clock(); _noise.Len.Clock();
        _p1.ClockSweep(); _p2.ClockSweep();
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
            _mixStale = true; // the output unit may step the level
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
        CheckImplicitDmcAbort();
    }

    /// <summary>
    /// Called at the end of every completed DMC sample fetch (SetDmcReadBuffer), after the byte was stored and the address /
    /// bytes-remaining counters updated: emulates the "implicit stop" DMA abort of a 1-byte non-looping sample (see
    /// docs/cleanroom/SPEC.md section 5).
    /// </summary>
    /// <remarks>
    /// NESdev "DMA" (DMC DMA bugs): starting a non-looping 1-byte sample with an empty buffer can stop playback in the APU
    /// cycle before a reload DMA would be scheduled, which costs the CPU one aborted (halt-only) DMA cycle, like a $4015
    /// disable. It happens when the fetched byte is needed by the output unit at once (last bit of its byte, timer about to
    /// expire): the byte goes straight to the shift register, the sample restarts, the buffer empties again at the expiry and
    /// requests a reload, and the stop lands 3 cycles after the fetch through the explicit-disable path, cancelling it
    /// (AccuracyCoin "Implicit DMA Abort"). We model the early RP2A03G, without the later chips' extra "unexpected" reload.
    /// </remarks>
    void CheckImplicitDmcAbort()
    {
        if (_dmcSampleLen != 1 || _dmcLoop || _dmcBytesLeft != 0) return;
        if (_dmcBits != 1 || _dmcTimer > 1) return;
        _dmcShift = _dmcReadBuf;
        DmcInitSample();
        if (_dmcDisableDelay == 0) _dmcDisableDelay = 3;
    }

    // ---------------------------------------------------------------- registers
    /// <summary>$4000-$4013, $4015, $4017. Ignore other addresses.</summary>
    public void WriteRegister(ushort addr, byte value)
    {
        if (addr < 0x4010) _lengthWritePending = true;
        OutputsStale();
        _mixStale = true; // $4011 sets the DMC level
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
                // aborted then, halting the CPU briefly (AccuracyCoin "Explicit DMA Abort"; NESdev wiki "DMA", DMC DMA bugs).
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
        else if (addr == 0x4017) WriteFrameCounter(value);
    }

    byte Status()
    {
        int s = 0;
        if (_p1.Len.Counter > 0) s |= 1;
        if (_p2.Len.Counter > 0) s |= 2;
        if (_tri.Len.Counter > 0) s |= 4;
        if (_noise.Len.Counter > 0) s |= 8;
        if (_dmcBytesLeft > 0) s |= 0x10;
        if (FrameIrqFlag) s |= 0x40;
        if (_dmcIrq) s |= 0x80;
        return (byte)s;
    }

    /// <summary>$4015 read: returns the status and acknowledges the frame IRQ (see <see cref="OnStatusRead"/>).</summary>
    public byte ReadStatus()
    {
        byte s = Status();
        OnStatusRead();
        return s;
    }

    public byte PeekStatus() => Status();

    /// <summary>Frame counter IRQ | DMC IRQ.</summary>
    public bool Irq => FrameIrqAsserted | _dmcIrq;

    // ---------------------------------------------------------------- audio out
    void EmitSample()
    {
        _phase -= _ratio;
        double x = _acc / _accN;
        _accN0 = _accN;
        _acc = 0; _accN = 0;
        double rate = SampleRate;
        _ratio = ClockOf(_nes.Region) / rate;
        if (SampleRate != _filterRate) SetFilterRate();

        // NES output path (NESdev wiki "APU Mixer"): first-order high-pass at 90 Hz and first-order low-pass at 14 kHz.
        // There is no 440 Hz high-pass: the wiki dropped it in 2026 as wrong (blargg's measurements had suggested one).
        double y1 = _hp1Alpha * (_hp1Y + x - _hp1X); _hp1X = x; _hp1Y = y1;
        _lpY += _lpAlpha * (y1 - _lpY);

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

    /// <summary>Output filter coefficients for <see cref="_filterRate"/> (a cache of <see cref="SetFilterRate"/>, not state).</summary>
    [NonState] int _filterRate;
    [NonState] double _hp1Alpha, _lpAlpha;

    void SetFilterRate()
    {
        _filterRate = SampleRate;
        double dt = 1.0 / SampleRate;
        _hp1Alpha = HpAlpha(90.0, dt);
        double rc = 1.0 / (2 * Math.PI * 14000.0);
        _lpAlpha = dt / (rc + dt);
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
    /// <summary>Sample bytes the DMC still has to fetch (strict mode: a fetch can clash with a controller or $2007 read).</summary>
    public int DmcBytesLeft => _dmcBytesLeft;
    public int Pulse1Period => _p1.RealPeriod;
    public int Pulse2Period => _p2.RealPeriod;
    public int TrianglePeriod => _tri.Period;
    public int NoisePeriod => _noise.Period + 1;
    public bool DmcIrqFlag => _dmcIrq;
}
