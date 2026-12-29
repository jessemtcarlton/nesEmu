using Mos6502Core;
using NesCore;

namespace AtariCore;

/// <summary>
/// What the 5200 and the 8-bit computers share: the 6502C ("SALLY") at 1.79 MHz (1.77 MHz PAL), ANTIC, GTIA and POKEY on one
/// clock of 114 machine cycles a line, 262 lines a frame (312 PAL). Every CPU bus cycle first waits out the cycles ANTIC's DMA
/// takes (<see cref="Antic.Busy"/>), and a write to WSYNC holds the CPU until cycle 105 (of the next line when written at 104
/// or later); the VBI comes at line 248 cycle 7, a DLI at cycle 8 of the last line of its mode line. The machine (the bus
/// decoding, the firmware, the inputs) is the subclass's.
/// </summary>
public abstract partial class AnticMachine : IMos6502Bus
{
    public readonly Mos6502 Cpu;
    public readonly Antic Antic = new();
    public readonly Gtia Gtia = new();
    public readonly Pokey Pokey = new();

    public bool Pal;
    public int Line, Cycle;
    public bool FrameDone, DliPending;
    /// <summary>A WSYNC write is waiting: the CPU stops at cycle 105 of line <see cref="WsyncLine"/>.</summary>
    public bool WsyncPending;
    public int WsyncLine;
    public long FrameCount;
    public byte DataBus;
    public bool InputRead;

    public const int PictureHeight = Antic.VblankLine - Antic.FirstLine;
    [NonState] protected readonly uint[] Video = new uint[Gtia.Width * PictureHeight];
    [NonState] protected bool Speculating;
    [NonState] readonly float[] _audio = new float[8192];
    [NonState] int _audioCount;
    [NonState] protected float Volume = 1f;
    /// <summary>Tools: called before each instruction with its address, and with each CPU write.</summary>
    [NonState] public Action<int>? Probe;
    [NonState] public Action<int, byte>? WriteProbe;
    /// <summary>Tools: called with each CPU read and the value read.</summary>
    [NonState] public Action<int, byte>? ReadProbe;

    protected AnticMachine()
    {
        Cpu = new Mos6502(this, Mos6502Variant.Nmos);
        Antic.Attach(DmaRead);
        Gtia.Attach(Antic, Video);
    }

    public int Lines => Pal ? 312 : 262;

    byte DmaRead(int a) => PeekBus(a & 0xFFFF);

    protected abstract byte ReadBus(int address);
    protected abstract void WriteBus(int address, byte value);
    /// <summary>Memory as ANTIC's DMA and the debugger see it: no side effects.</summary>
    public abstract byte PeekBus(int address);
    /// <summary>A built-in firmware's routine at the CPU's PC, run in C# instead of 6502 code; true when one ran.</summary>
    protected virtual bool Trap() => false;
    /// <summary>Called at the start of every line (keyboard scans, inputs).</summary>
    protected virtual void OnLine() { }
    /// <summary>The IRQ sources besides POKEY (the PIA).</summary>
    protected virtual bool ExtraIrq => false;

    protected void PowerOnChips()
    {
        Antic.PowerOn();
        Gtia.PowerOn();
        Gtia.Pal = Pal;
        Gtia.SetPalette(Pal ? AtariPalettes.GtiaPal : AtariPalettes.Ntsc16);
        Pokey.PowerOn();
        Line = 0;
        Cycle = 0;
        FrameDone = DliPending = WsyncPending = false;
        WsyncLine = 0;
        FrameCount = 0;
        DataBus = 0xFF;
        _audioCount = 0;
        Array.Clear(Video);
        Antic.BeginLine(0, []);
        Gtia.BeginLine(0, -1);
    }

    // ---------------------------------------------------------------- time

    /// <summary>One machine cycle passes (none while the overclock holds time, <see cref="RunHeldTime"/>).</summary>
    protected void Tick()
    {
        if (_holding) { _heldCycles++; return; }
        Pokey.Tick();
        Cycle++;
        if (Cycle == 8 && DliPending)
        {
            DliPending = false;
            if (Antic.SignalDli()) Cpu.NmiPending = true;
        }
        else if (Cycle == 7 && Line == Antic.VblankLine)
        {
            if (Antic.StartVblank()) Cpu.NmiPending = true;
        }
        if (Cycle >= Antic.Cycles) EndLine();
        Cpu.IrqLine = Pokey.Irq || ExtraIrq;
    }

    void EndLine()
    {
        if (!Speculating) Gtia.RenderTo(Antic.Clocks);
        TakeAudio();
        Cycle = 0;
        Line++;
        if (Line >= Lines) { Line = 0; FrameDone = true; }
        else if (Line == Antic.VblankLine) _holdDue = true;
        DliPending = Antic.BeginLine(Line, []);
        int row = Line - Antic.FirstLine;
        Gtia.BeginLine(Line, Speculating || row < 0 || row >= PictureHeight ? -1 : row);
        if (_lineRegs != null && !Speculating) NoteLineRegisters();
        OnLine();
    }

    /// <summary>Waits out ANTIC's DMA and a pending WSYNC before a CPU bus cycle.</summary>
    void Stall()
    {
        if (_holding) return;
        if (WsyncPending)
        {
            WsyncPending = false;
            while (Line != WsyncLine || Cycle < 105) Tick();
        }
        while (Antic.Busy[Cycle]) Tick();
    }

    public byte Read(ushort address)
    {
        Stall();
        byte v = ReadBus(address);
        ReadProbe?.Invoke(address, v);
        DataBus = v;
        Tick();
        return v;
    }

    public void Write(ushort address, byte value)
    {
        WriteProbe?.Invoke(address, value);
        Stall();
        DataBus = value;
        WriteBus(address, value);
        Tick();
    }

    /// <summary>The colour clock the CPU's current cycle reaches (for the GTIA's drawing before a write).</summary>
    protected int Clock => Math.Max(0, 2 * Cycle - 1);

    protected void WriteGtia(int reg, byte v)
    {
        if (!Speculating) Gtia.RenderTo(Clock);
        Gtia.Write(reg, v);
    }

    protected void WriteAntic(int reg, byte v)
    {
        if ((reg & 0x0F) == 0x0A)
        {
            WsyncPending = true;
            WsyncLine = Cycle <= 103 ? Line : (Line + 1) % Lines;
            return;
        }
        Antic.Write(reg, v);
    }

    protected byte ReadAntic(int reg) => Antic.Read(reg, Line, Cycle, Lines);

    // ---------------------------------------------------------------- frames

    public void RunFrame()
    {
        InputRead = false;
        BeforeFrame();
        FrameDone = false;
        if (_audioCount > 4096) _audioCount = 0;
        long limit = Cpu.Cycles + 60000;
        while (!FrameDone)
        {
            if (Trap()) continue;
            Probe?.Invoke(Cpu.PC);
            if (Cpu.Jammed) { Tick(); continue; }
            Cpu.Step();
            if (_holdDue) RunHeldTime();
            if (Cpu.Cycles > limit) { while (!FrameDone) Tick(); }
        }
        // a hold that the frame's end overtook (the guard above ticks the rest of the frame) must not carry into the next frame:
        // _holdDue is not saved in a state, so a run that loads the state would lose it
        _holdDue = false;
        FrameCount++;
    }

    protected virtual void BeforeFrame() { }

    // ---------------------------------------------------------------- overclock (an enhancement, off by default)

    [NonState] bool _holdDue, _holding;
    [NonState] long _heldCycles;
    /// <summary>Extra CPU cycles given since power on (statistics; the tests read it).</summary>
    [NonState] public long OverclockCycles;

    /// <summary>The extra CPU time to give this frame, in percent of a frame's cycles (0: none, the real computer).</summary>
    protected virtual int ExtraTimePercent => 0;

    /// <summary>
    /// The overclock: when the last picture line is done (the start of line <see cref="Antic.VblankLine"/>, before the VBI) the
    /// CPU runs on for a share of a frame while time stands still for everything else: no bus cycle ticks ANTIC, GTIA or POKEY,
    /// and no DMA or WSYNC stalls it, so VCOUNT, the timers and the interrupts see the same moment throughout. A game whose
    /// main loop overran the frame finishes its work before the VBI comes, and slows down less. The hold ends early at a WSYNC
    /// write (the program waits for the beam), a pending NMI, or a jammed CPU.
    /// </summary>
    void RunHeldTime()
    {
        _holdDue = false;
        int percent = ExtraTimePercent;
        if (percent <= 0 || Cpu.NmiPending || WsyncPending) return;
        long budget = (long)Antic.Cycles * Lines * percent / 100;
        long cpuCycles = Cpu.Cycles;
        _holding = true;
        _heldCycles = 0;
        try
        {
            while (_heldCycles < budget && !WsyncPending && !Cpu.NmiPending && !Cpu.Jammed)
            {
                long before = _heldCycles;
                if (Trap())
                {
                    // a firmware routine that spent no time (one waiting for a key does that until time moves) still uses
                    // some of the budget, so the hold always ends
                    if (_heldCycles == before) _heldCycles += 6;
                }
                else
                {
                    Probe?.Invoke(Cpu.PC);
                    Cpu.Step();
                }
                Cpu.IrqLine = Pokey.Irq || ExtraIrq; // an acknowledged IRQ drops at once (Tick does this when time runs)
            }
        }
        finally
        {
            _holding = false;
            OverclockCycles += _heldCycles;
            Cpu.Cycles = cpuCycles; // the frame's cycle guard counts real time only
        }
    }

    void TakeAudio()
    {
        // one sample a line (15.7 kHz); run-ahead and rollback frames drop theirs at the source
        float v = Pokey.TakeSample() / 60f * Volume;
        if (!Speculating && _audioCount < _audio.Length) _audio[_audioCount++] = v;
        if (_soundHistory.On && !Speculating) RecordSoundHistory(v); // the audio viewer (AnticMachine.Inspect.cs)
    }

    public double FrameRate => Pal ? 1773447.0 / 114 / 312 : 1789773.0 / 114 / 262;
    public string RegionName => Pal ? "PAL" : "NTSC";
    public int VideoWidth => Gtia.Width;
    public int VideoHeight => PictureHeight;
    public uint[] VideoBuffer => Video;

    public int AudioSampleRate => (int)Math.Round((Pal ? 1773447.0 : 1789773.0) / 114);
    public int AudioChannels => 1;

    public int ReadAudio(Span<float> dest)
    {
        int n = Math.Min(dest.Length, _audioCount);
        _audio.AsSpan(0, n).CopyTo(dest);
        if (n < _audioCount) Array.Copy(_audio, n, _audio, 0, _audioCount - n);
        _audioCount -= n;
        return n;
    }

    public void BeginSpeculation() => Speculating = true;
    public void EndSpeculation() => Speculating = false;

    // ---------------------------------------------------------------- firmware helpers

    /// <summary>Pushes a byte as the CPU does (no bus timing: the built-in firmware's traps).</summary>
    protected void Push(byte v)
    {
        WriteBus(0x100 | Cpu.S, v);
        Cpu.S--;
    }

    protected byte Pull()
    {
        Cpu.S++;
        return PeekBus(0x100 | Cpu.S);
    }

    protected ushort Word(int a) => (ushort)(PeekBus(a) | PeekBus((a + 1) & 0xFFFF) << 8);
}
