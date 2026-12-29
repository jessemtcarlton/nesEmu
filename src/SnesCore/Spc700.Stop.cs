using NesCore;

namespace SnesCore;

/// <summary>
/// Stopping an instruction at any of its cycles, so that the sound module can be run exactly up to the console's moment.
/// <para>An instruction stopped after k bus cycles has made those k accesses for real (the I/O ports saw them, time went on),
/// and its read values are kept in <see cref="_madeReads"/>. The registers stay as they were before the instruction. To go on,
/// the instruction runs again from its start: its first k cycles take the kept values without touching the bus, and the rest
/// run as usual. An instruction does the same bus cycles in the same order for the same read values, so the second run goes
/// down the path the first one began. Past the stop, the first run goes on with dummy values and no bus; what it computes is
/// thrown away with the registers.</para>
/// </summary>
public sealed partial class Spc700
{
    /// <summary>The most bus cycles one instruction makes (DIV YA,X: 12).</summary>
    public const int LongestInstruction = 12;

    /// <summary>Bus cycles the instruction in progress has made; 0 between instructions. A state saved there keeps it, with
    /// the registers as they were before that instruction.</summary>
    int _made;
    /// <summary>The value of each read among those <see cref="_made"/> cycles (0 for writes and idle cycles).</summary>
    readonly byte[] _madeReads = new byte[LongestInstruction];

    // within one StepWithin call
    [NonState] bool _bounded;
    /// <summary>Bus cycles of this run so far, made or taken from <see cref="_madeReads"/>.</summary>
    [NonState] int _cycle;
    /// <summary>Bus cycles still allowed in this run.</summary>
    [NonState] int _allowed;
    /// <summary>A cycle past the allowed ones came: the instruction stops there.</summary>
    [NonState] bool _stopped;

    /// <summary>True while an instruction is stopped partway (<see cref="StepWithin"/>).</summary>
    public bool InInstruction => _made != 0;

    /// <summary>Runs the instruction in progress, or the next one, for at most <paramref name="cycles"/> more bus cycles.
    /// Returns true when it ended within them; false when it stopped, to be gone on with by the next StepWithin or
    /// <see cref="Step"/>.</summary>
    public bool StepWithin(int cycles)
    {
        if (cycles <= 0) return false;
        if (Halted) { _bus.Idle(); return true; }
        if (_made == 0) { StepHook?.Invoke(); Debug?.Exec(PC); Script?.Exec(PC); }
        byte a = A, x = X, y = Y, sp = SP, psw = Psw;
        ushort pc = PC;
        _bounded = true; _cycle = 0; _allowed = cycles; _stopped = false;
        try { Execute(Fetch()); }
        finally { _bounded = false; }
        if (!_stopped) { _made = 0; return true; }
        _made += cycles;
        A = a; X = x; Y = y; SP = sp; Psw = psw; PC = pc; Halted = false;
        return false;
    }

    /// <summary>True when this cycle is one the instruction made before it stopped (it is replayed, not made again).</summary>
    bool Replayed(out int i)
    {
        i = _cycle++;
        return i < _made;
    }

    /// <summary>Takes one of the allowed cycles; false once they are used up (the rest of the run is thrown away).</summary>
    bool Allowed()
    {
        if (_allowed == 0) { _stopped = true; return false; }
        _allowed--;
        return true;
    }

    byte BoundedRead(int a)
    {
        if (Replayed(out int i)) return _madeReads[i];
        if (!Allowed()) return 0;
        byte v = _bus.Read((ushort)a);
        _madeReads[i] = v;
        return v;
    }

    void BoundedWrite(int a, byte v)
    {
        if (Replayed(out int i) || !Allowed()) return;
        _bus.Write((ushort)a, v);
        _madeReads[i] = 0;
    }

    void BoundedIdle()
    {
        if (Replayed(out int i) || !Allowed()) return;
        _bus.Idle();
        _madeReads[i] = 0;
    }

    /// <summary>A loaded state's instruction in progress is within the longest instruction.</summary>
    internal bool StateIsConsistent() => _made is >= 0 and < LongestInstruction && _madeReads.Length == LongestInstruction;
}
