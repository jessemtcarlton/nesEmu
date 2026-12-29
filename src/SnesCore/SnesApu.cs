using NesCore;

namespace SnesCore;

/// <summary>
/// The sound module: SPC700 with 64 KiB of audio RAM, the boot ROM, three timers, the four communication ports and the S-DSP,
/// with the host-rate stereo output. Every SPC700 bus cycle is one 1.024 MHz clock; the DSP makes a sample every 32 of them.
/// Register behaviour from fullsnes ("SNES APU ..." chapters).
/// <para>The boot ROM: the console's 64-byte IPL ROM is Nintendo's code and is not included. <see cref="BootRom"/> is an
/// original 64-byte SPC700 program, written for this core, that implements the same documented upload protocol at the same
/// addresses and ports (fullsnes "Uploader": $BBAA ready signature, $CC kick, block transfers acknowledged through port 0,
/// a zero command to jump to the entry point with A = X = Y = 0, SP = $EF) and starts at $FFC0, where games jump to restart
/// it. Its signature code starts at $FFC9: sound drivers that hand control back without clearing RAM call $FFC9 and wait for
/// $BBAA on ports 0/1 (Young Merlin and Champions World Class Soccer; entered mid-instruction there, the program wrote $0000
/// and both games waited for good). Code that enters the original ROM at other addresses is not supported.</para>
/// </summary>
public sealed partial class SnesApu : ISpcBus
{
    /// <summary>The boot program (see the class notes), mapped at $FFC0-$FFFF while CONTROL bit 7 is set. A byte of a transfer
    /// takes 25 SPC700 cycles when the main CPU keeps up (3 + 2 + 3 + 4 + 7 + 2 + 4 from $FFE9 round to it), with 16 from the
    /// acknowledge's write to the next read of port 0, the rate and slack three other emulators upload with as black boxes
    /// (gsutest --probe-rom's boot ROM rows: 525 master clocks a byte up to 3 NOPs after the acknowledge); the first version took
    /// 27, and a game's upload of its sound program, byte by byte, ended 6 frames later (docs/cleanroom/SNESCORE.md "The
    /// IPL boot ROM").</summary>
    static readonly byte[] BootRom =
    [
        0xE8, 0x00, 0xCD, 0xEF, 0xBD, 0xC6, 0x1D, 0xD0, 0xFC,       // clear $01-$EF, SP = $EF
        0xE8, 0xAA, 0x8D, 0xBB, 0xDA, 0xF4,                         // $FFC9: ports 0/1 = $AA/$BB (games call it, see above)
        0x00,                                                       // NOP: the rest stays where earlier builds had it (their states)
        0xE8, 0xCC, 0x2E, 0xF4, 0xFD,                               // wait for the $CC kick
        0xBA, 0xF6, 0xDA, 0x00,                                     // $FFD5 cmd: address from ports 2/3 to $00/$01
        0xBA, 0xF4, 0xC4, 0xF4,                                     // kick and command from ports 0/1, acknowledge the kick
        0xDD, 0xD0, 0x04,                                           // command 0: jump; otherwise transfer
        0x5D, 0x1F, 0x00, 0x00,                                     // A = Y = X = 0, jump to [$0000]
        0xE4, 0xF4, 0xD0, 0xFC, 0xFD,                               // wait for index 0, Y = 0
        0x7E, 0xF4, 0xD0, 0x0D,                                     // $FFE9: index Y on port 0? (else $FFFA)
        0xE4, 0xF5, 0xCB, 0xF4, 0xD7, 0x00, 0xFC, 0xD0, 0xF3,       // acknowledge, store the byte, Y + 1
        0xAB, 0x01, 0x2F, 0xEF,                                     // next page
        0x10, 0xED, 0x2F, 0xD7,                                     // $FFFA: port 0 behind: wait; ahead: a new command
        0xC0, 0xFF,                                                 // reset vector
    ];

    public readonly byte[] Ram = new byte[0x10000];
    public readonly Spc700 Smp;
    public readonly SnesDsp Dsp;
    /// <summary>Ports written by the main CPU ($2140-$2143, through <see cref="WritePortIn"/>), read by the SPC700 at $F4-$F7:
    /// the values the SPC700 sees by its current cycle; later writes wait in the queue below.</summary>
    public readonly byte[] PortIn = new byte[4];
    /// <summary>The main CPU's port writes the SPC700 has not reached yet, oldest first: the SPC700 cycle of each, the port and
    /// the value. The SPC700 never runs past the CPU's time: it runs a little behind (<see cref="RunBefore"/>), or exactly up
    /// to it for a CPU read of the ports, stopping partway through an instruction if need be (<see cref="RunTo"/>), so a write
    /// is known before the SPC700 reaches its cycle, and a read sees it from the cycle after (<see cref="ReadPortIn"/>).</summary>
    readonly long[] _portInAt = new long[PortQueue];
    readonly byte[] _portInPort = new byte[PortQueue];
    readonly byte[] _portInValue = new byte[PortQueue];
    int _portInCount;
    /// <summary>The queue holds the writes of the 13 or so SPC700 cycles the SPC700 is behind (the due ones are dropped after
    /// each run). The fastest writer is a DMA to the ports, one write every 8 master clocks, about 2.6 an SPC700 cycle, so 34
    /// at most; the CPU's own stores make fewer (16-bit stores from fast ROM, 1.4 a cycle). Were it full, the oldest write
    /// would be made visible early.</summary>
    const int PortQueue = 64;
    const int LongestInstruction = Spc700.LongestInstruction;
    /// <summary>Ports written by the SPC700, read by the main CPU (through <see cref="ReadPortOut"/>).</summary>
    public readonly byte[] PortOut = new byte[4];
    /// <summary>Each port's value before the SPC700's last write to it, and the SPC700 cycle of that write. Since the SPC700
    /// stops at the console's moment (<see cref="RunTo"/>) no write is ever later than a CPU read; kept for a state of a build
    /// that ran the instruction crossing a CPU read whole, where a write it made in a later cycle than that read must not be
    /// seen yet (see <see cref="ReadPortOut"/>).</summary>
    readonly byte[] _portOutBefore = new byte[4];
    readonly long[] _portOutAt = new long[4];

    byte _control = 0xB0, _dspAddr;
    readonly byte[] _timerTarget = new byte[3];
    readonly byte[] _timerStage = new byte[3];
    readonly byte[] _timerOut = new byte[3];
    /// <summary>SPC700 cycles run since power on.</summary>
    public long Cycles;
    int _dspDiv;

    // ---------------------------------------------------------------- host output
    const int RingFrames = 16384;
    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly object _lock = new();
    /// <summary>Time past the last host sample, in units of 1 / (32000 × host rate) s.</summary>
    long _resample;
    /// <summary>The previous 32 kHz DSP sample (left, right), for interpolating the host samples between it and the next.</summary>
    double _accL, _accR;
    /// <summary>Unused since the resampler interpolates; kept (always 0) so save states keep their layout.</summary>
#pragma warning disable CS0414, IDE0052 // a state field: removing it would change the save state layout
    int _accN;
#pragma warning restore CS0414, IDE0052
    /// <summary>Host output rate (a host setting).</summary>
    [NonState] public int SampleRate = 48000;
    /// <summary>Drop all output (speculative frames, headless tests).</summary>
    [NonState] public bool DiscardOutput;
    /// <summary>The MSU-1 chip of the game (its track is mixed into the output; null for a game without one).</summary>
    [NonState] public SnesMsu1? Msu;

    public SnesApu()
    {
        Smp = new Spc700(this);
        Dsp = new SnesDsp(Ram);
    }

    /// <summary>Power on: RAM keeps its (undefined) content, registers to their reset values, the boot program runs.</summary>
    public void Reset()
    {
        _control = 0xB0; _dspAddr = 0;
        Array.Clear(PortIn); Array.Clear(PortOut); Array.Clear(_portOutBefore); Array.Clear(_portOutAt);
        Array.Clear(_portInAt); Array.Clear(_portInPort); Array.Clear(_portInValue); _portInCount = 0;
        Array.Clear(_timerTarget); Array.Clear(_timerStage); Array.Clear(_timerOut);
        _dspDiv = 0;
        Cycles = 0;
        _resample = 0; _accL = _accR = 0; _accN = 0;
        Dsp.Reset();
        Smp.Reset();
    }

    /// <summary>Port <paramref name="p"/> as the main CPU sees it at SPC700 cycle <paramref name="at"/>, after
    /// <see cref="RunTo"/>(<paramref name="at"/>): the value before the SPC700's last write if that write's cycle comes later
    /// (only after loading a state of an earlier build, see <see cref="_portOutBefore"/>). Seen a few cycles early, a
    /// handshake acknowledged in the last cycle of an instruction broke two games: Parlor!
    /// Mini 6 and Sankyo Fever! Fever! stream sound data three bytes per acknowledgement and read ports 2 and 3 right after
    /// acknowledging, before the console overwrites them; seeing the acknowledgement early let the console's writes win the
    /// race and the sound program ran off into its data (docs/cleanroom/SNESCORE.md "Timing constants").</summary>
    public byte ReadPortOut(int p, long at) => _portOutAt[p] > at ? _portOutBefore[p] : PortOut[p];

    /// <summary>The main CPU writes port <paramref name="p"/> at SPC700 cycle <paramref name="at"/>: queued, and seen by the
    /// SPC700's reads from the cycle that starts after it (<see cref="ReadPortIn"/>), also by the instruction that crosses it. Run up to the write first and written after, that
    /// instruction read the old value even in its cycles after the write: Dream Basketball - Dunk &amp; Hoop uploads with a
    /// copy of the boot ROM's loop that checks for the next index twice, about 20 cycles after acknowledging the last byte of
    /// a page, and took a write that came in time as the end of the block (docs/cleanroom/SNESCORE.md "Timing constants").</summary>
    public void WritePortIn(int p, byte v, long at)
    {
        if (_portInCount == PortQueue) ApplyPortIn(1); // not reached (see PortQueue); if it were, the oldest is seen early
        _portInAt[_portInCount] = at;
        _portInPort[_portInCount] = (byte)p;
        _portInValue[_portInCount] = v;
        _portInCount++;
        RunBefore(at);
    }

    /// <summary>The SPC700 reads port <paramref name="p"/> in its current cycle, <see cref="Cycles"/>. SPC700 cycle N spans
    /// the time from N-1 to N. A read takes the port's value at the start of its cycle, at N-1, while a write to CONTROL (the
    /// port clear) takes effect at its end (see <see cref="ClearPortIn"/>); a CPU write queued at <c>at</c> (its moment rounded
    /// down to whole SPC700 cycles) is seen when <c>at</c> is before N-1 (<see cref="ReadLead"/>). The Lost Vikings missed a
    /// 00 on port 0 when a write made in the read's own cycle was seen; Kishin Douji Zenki - Tenchi Meidou needs the clear to
    /// come later in its cycle than the read (docs/cleanroom/SNESCORE.md "Timing constants").</summary>
    byte ReadPortIn(int p)
    {
        ApplyDue();
        SpcPortRead?.Invoke(p, PortIn[p]);
        return PortIn[p];
    }

    /// <summary>Diagnostics: called for every SPC700 read of $F4-$F7 (port, value; the cycle is <see cref="Cycles"/>) when
    /// set (snesrun --substep).</summary>
    [NonState] public Action<int, byte>? SpcPortRead;

    /// <summary>Makes the queued writes a read in the current cycle sees visible: those made before the cycle's start.</summary>
    void ApplyDue()
    {
        int n = 0;
        while (n < _portInCount && _portInAt[n] + ReadLead < Cycles) n++;
        if (n > 0) ApplyPortIn(n);
    }

    /// <summary>How much earlier in its cycle an SPC700 read takes the port's value than a write to CONTROL clears it, in
    /// SPC700 cycles: a read in cycle N sees the CPU's writes made before N-1, a clear in cycle N clears those made before N
    /// (inferred from Kishin Douji Zenki - Tenchi Meidou and Rendering Ranger R2, unverified on hardware).</summary>
    public const int ReadLead = 1;

    /// <summary>Makes the first <paramref name="n"/> queued writes visible and drops them from the queue.</summary>
    void ApplyPortIn(int n)
    {
        for (int i = 0; i < n; i++) PortIn[_portInPort[i]] = _portInValue[i];
        for (int i = n; i < _portInCount; i++)
        {
            _portInAt[i - n] = _portInAt[i];
            _portInPort[i - n] = _portInPort[i];
            _portInValue[i - n] = _portInValue[i];
        }
        _portInCount -= n;
    }

    /// <summary>Runs the SPC700 while a whole instruction surely ends by <paramref name="target"/>. Used where the console
    /// only needs the sound module to keep up (a port write, the end of a line or frame): an instruction run past the console's
    /// time would read the ports before the console's next write is known. Lost Vikings 2 acknowledges a request through port
    /// 0 and checks it for 00; the end-of-line catch-up ran that check past the console's write of 00, and both sides waited
    /// for good.</summary>
    public void RunBefore(long target)
    {
        while (Cycles + LongestInstruction <= target) Smp.Step();
        ApplyDue(); // PortIn shows what the SPC700 sees now (the debugger, a state), and the queue keeps only writes to come
    }

    /// <summary>Runs the SPC700 until <see cref="Cycles"/> is exactly <paramref name="target"/>, for a CPU read of the ports:
    /// the instruction crossing it stops at that cycle (<see cref="Spc700.StepWithin"/>) and goes on in the next run. Its
    /// later cycles, among them reads of $F4-$F7, are made only once the console has got there, so they see the CPU's writes
    /// made in between; and the CPU sees exactly the SPC700's writes made by its moment. Run whole, the instruction read the
    /// ports up to 11 cycles early (snestest --part ports measured 329 of 9390 reads of one test run ahead).</summary>
    public void RunTo(long target)
    {
        while (Cycles < target)
        {
            long left = target - Cycles;
            if (left >= LongestInstruction && !Smp.InInstruction) Smp.Step();
            else Smp.StepWithin((int)Math.Min(left, LongestInstruction));
        }
        ApplyDue();
    }

    void Tick()
    {
        Cycles++;
        if ((Cycles & 15) == 0)
        {
            if ((_control & 4) != 0) TimerTick(2);
            if ((Cycles & 127) == 0)
            {
                if ((_control & 1) != 0) TimerTick(0);
                if ((_control & 2) != 0) TimerTick(1);
            }
        }
        if (++_dspDiv == 32)
        {
            _dspDiv = 0;
            Dsp.Sample();
            Msu?.Advance();
            Output(Dsp.OutL, Dsp.OutR);
        }
    }

    void TimerTick(int t)
    {
        if (++_timerStage[t] == _timerTarget[t]) // target 0 counts 256
        {
            _timerStage[t] = 0;
            _timerOut[t] = (byte)((_timerOut[t] + 1) & 0xF);
        }
    }

    public void Idle() => Tick();

    /// <summary>A clear by the SPC700 (control bits 4 and 5), at the end of the write's cycle: the CPU's writes to the port made
    /// before then are cleared, also one made too late in the cycle before for a read to have seen it yet (<see cref="ReadLead"/>);
    /// later ones stay queued. Kishin Douji Zenki - Tenchi Meidou's sound program clears the ports and reads port 1 eight cycles
    /// later, waiting for 00, while the CPU writes 10h to port 1 every 6 cycles (7.9 across the DRAM refresh); with the read
    /// and the clear at the same point of their cycles, eight cycles apart, a write always fell between them and both sides
    /// waited for good.</summary>
    void ClearPortIn(int p)
    {
        ApplyDue();
        int k = 0;
        for (int i = 0; i < _portInCount; i++)
        {
            if (_portInPort[i] == p && _portInAt[i] < Cycles) continue;
            _portInAt[k] = _portInAt[i];
            _portInPort[k] = _portInPort[i];
            _portInValue[k] = _portInValue[i];
            k++;
        }
        _portInCount = k;
        PortIn[p] = 0;
    }

    public byte Read(ushort a)
    {
        Tick();
        if (a is >= 0xF0 and <= 0xFF)
        {
            switch (a)
            {
                case 0xF2: return _dspAddr;
                case 0xF3: return Dsp.Read(_dspAddr);
                case >= 0xF4 and <= 0xF7: return ReadPortIn(a - 0xF4);
                case 0xF8: case 0xF9: return Ram[a];
                case >= 0xFD:
                {
                    byte v = _timerOut[a - 0xFD];
                    _timerOut[a - 0xFD] = 0;
                    return v;
                }
                default: return 0;
            }
        }
        if (a >= 0xFFC0 && (_control & 0x80) != 0) return BootRom[a - 0xFFC0];
        return Ram[a];
    }

    public void Write(ushort a, byte v)
    {
        Tick();
        if (a is >= 0xF0 and <= 0xFF)
        {
            switch (a)
            {
                case 0xF0: break; // TEST: the speed and RAM settings are left at their normal values
                case 0xF1:
                    for (int t = 0; t < 3; t++)
                        if ((v >> t & 1) != 0 && (_control >> t & 1) == 0) { _timerStage[t] = 0; _timerOut[t] = 0; }
                    if ((v & 0x10) != 0) { ClearPortIn(0); ClearPortIn(1); }
                    if ((v & 0x20) != 0) { ClearPortIn(2); ClearPortIn(3); }
                    _control = v;
                    break;
                case 0xF2: _dspAddr = v; break;
                case 0xF3: Dsp.Write(_dspAddr, v); break;
                case >= 0xF4 and <= 0xF7:
                {
                    int p = a - 0xF4;
                    _portOutBefore[p] = PortOut[p];
                    _portOutAt[p] = Cycles; // the cycle this write takes place in (Tick ran above)
                    PortOut[p] = v;
                    break;
                }
                case >= 0xFA and <= 0xFC: _timerTarget[a - 0xFA] = v; break;
            }
        }
        Ram[a] = v;
    }

    // ---------------------------------------------------------------- output

    /// <summary>
    /// One 32 kHz DSP sample in, as many host samples out as fall since the previous one, interpolated between the two (the host
    /// runs at 44.1 / 48 kHz, so most DSP samples give one or two host samples). <c>_resample</c> counts time in units of
    /// 1 / (32000 * SampleRate) s past the last host sample; <c>_accL</c> / <c>_accR</c> hold the previous DSP sample.
    /// (It used to give at most one host sample per DSP sample, i.e. 32000 a second at any host rate: two thirds of the sound a
    /// 48 kHz host needs, heard as a pulsing stream of gaps.)
    /// </summary>
    void Output(int l, int r)
    {
        if (DiscardOutput) return;
        int rate = SampleRate;
        _resample += rate;
        while (_resample >= 32000)
        {
            _resample -= 32000;
            double frac = 1.0 - (double)_resample / rate; // where this host sample falls between the previous DSP sample and this one
            float fl = (float)((_accL + (l - _accL) * frac) / 32768.0), fr = (float)((_accR + (r - _accR) * frac) / 32768.0);
            Msu?.Mix(frac, ref fl, ref fr);
            lock (_lock)
            {
                int tail = (_ringHead + _ringCount) % RingFrames;
                _ring[tail * 2] = fl;
                _ring[tail * 2 + 1] = fr;
                if (_ringCount < RingFrames) _ringCount++;
                else _ringHead = (_ringHead + 1) % RingFrames;
            }
        }
        _accL = l; _accR = r; _accN = 0;
    }

    /// <summary>Copies pending stereo samples, interleaved left, right, into <paramref name="dest"/>; returns the number of
    /// floats written (an even number).</summary>
    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        lock (_lock)
        {
            int n = Math.Min(dest.Length / 2, _ringCount);
            for (int i = 0; i < n; i++)
            {
                int k = (_ringHead + i) % RingFrames;
                dest[i * 2] = _ring[k * 2];
                dest[i * 2 + 1] = _ring[k * 2 + 1];
            }
            _ringHead = (_ringHead + n) % RingFrames;
            _ringCount -= n;
            return n * 2;
        }
    }

    /// <summary>Pending stereo sample pairs.</summary>
    public int SamplesAvailable { get { lock (_lock) return _ringCount; } }

    public void ClearAudio()
    {
        lock (_lock) { _ringHead = _ringCount = 0; }
    }

    internal bool StateIsConsistent() => _dspDiv is >= 0 and < 32 && Smp.StateIsConsistent() && Dsp.StateIsConsistent() && PortsAreConsistent();

    /// <summary>The port queue of a loaded state: its count within the queue and each queued write for one of the four ports
    /// (ApplyPortIn indexes PortIn by it), the arrays of their sizes.</summary>
    bool PortsAreConsistent()
    {
        if (PortIn.Length != 4 || PortOut.Length != 4 || _portOutBefore.Length != 4 || _portOutAt.Length != 4) return false;
        if (_portInAt.Length != PortQueue || _portInPort.Length != PortQueue || _portInValue.Length != PortQueue) return false;
        if (_portInCount is < 0 or > PortQueue) return false;
        for (int i = 0; i < _portInCount; i++)
            if (_portInPort[i] > 3) return false;
        return true;
    }
}
