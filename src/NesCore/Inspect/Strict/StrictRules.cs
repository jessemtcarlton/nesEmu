namespace NesCore.Inspect.Strict;

/// <summary>A core that knows what its hardware punishes: it gives the strict-hardware checks its rules.</summary>
public interface IStrictHardware
{
    /// <summary>The rules for the game loaded now (made again after another game is loaded).</summary>
    StrictRules CreateStrictRules();
}

/// <summary>
/// One system's strict-hardware rules, called by <see cref="StrictMonitor"/> on the emulation thread: which RAM to watch for reads
/// before writes, a check of every access, and a check at the end of every frame. A rule reads the core's state only (no side
/// effects) and reports through the monitor: <c>if (m.IsNew(...)) m.Report(...)</c>, so a warning met again costs no string.
/// </summary>
public abstract class StrictRules
{
    /// <summary>Bytes of RAM watched for reads before writes on processor <paramref name="cpu"/> (0: none).</summary>
    public virtual int RamSize(int cpu) => 0;

    /// <summary>The RAM byte (0 .. <see cref="RamSize"/> - 1) that <paramref name="address"/> reaches on processor
    /// <paramref name="cpu"/>, mirrors folded, or -1 when it is not watched RAM.</summary>
    public virtual long RamIndex(int cpu, long address) => -1;

    /// <summary>Processor <paramref name="cpu"/> read or wrote <paramref name="address"/> (<paramref name="size"/> bytes where known).</summary>
    public virtual void Access(StrictMonitor m, int cpu, long address, int value, bool write, int size) { }

    /// <summary>Processor <paramref name="cpu"/> is about to run the instruction at <paramref name="pc"/> (before its accesses).</summary>
    public virtual void Exec(StrictMonitor m, int cpu, long pc) { }

    /// <summary>True when the read of <paramref name="address"/> that is happening now is a dummy bus cycle the program never sees
    /// (it is then not a read of uninitialised RAM). Asked before <see cref="Access"/> is told of the same read.</summary>
    public virtual bool DummyRead(int cpu, long address) => false;

    /// <summary>The monitor stops: a rule that hooked its core (to see writes the processor's hook does not) lets go here.</summary>
    public virtual void Detach() { }

    /// <summary>A frame has ended (sprite limits and other per-frame checks).</summary>
    public virtual void Frame(StrictMonitor m) { }

    /// <summary>The opcode at <paramref name="pc"/> of processor <paramref name="cpu"/> decodes to <paramref name="text"/>: true when it
    /// is to be reported as undefined or unofficial. The default asks <see cref="IsIllegal"/>; a core whose own firmware uses an
    /// undefined opcode on purpose (an emulator trap) leaves it out here.</summary>
    public virtual bool IsIllegalAt(int cpu, long pc, string text) => IsIllegal(text);

    /// <summary>An opcode decodes to <paramref name="text"/>: true when it is undefined or unofficial.
    /// The default knows the shared disassemblers' marks ("db", "*" for the 6502's unofficial opcodes, "DC.W", "ILLEGAL").</summary>
    public virtual bool IsIllegal(string text) =>
        text.StartsWith("db ", StringComparison.Ordinal) || text.StartsWith('*') || text.StartsWith("DC.W", StringComparison.Ordinal)
        || text.StartsWith("ILLEGAL", StringComparison.Ordinal) || text.StartsWith("UND", StringComparison.Ordinal);

    /// <summary>Counts the sprites on each line from <paramref name="sprites"/> and reports each line above
    /// <paramref name="limit"/> as information, since many games flicker their sprites by design (the first such line of the frame
    /// only, so a busy scene gives one warning; each line once). Lines outside 0..<paramref name="height"/>-1 do not count, nor
    /// sprites <paramref name="listed"/> says the chip never reaches (past the end of the sprite table, out of the link list).</summary>
    protected static void SpriteLines(StrictMonitor m, ISpriteInspector sprites, int height, int limit, string chip, Func<int, bool>? listed = null)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(sprites);
        Span<byte> lines = stackalloc byte[Math.Clamp(height, 1, 1024)];
        lines.Clear();
        int n = sprites.SpriteCount;
        for (int i = 0; i < n; i++)
        {
            if (listed != null && !listed(i)) continue;
            sprites.GetSprite(i, out var s);
            if (s.Height <= 0) continue;
            int top = Math.Max(0, s.Y), bottom = Math.Min(lines.Length, s.Y + s.Height);
            for (int y = top; y < bottom; y++) if (lines[y] < 255) lines[y]++;
        }
        for (int y = 0; y < lines.Length; y++)
        {
            if (lines[y] <= limit) continue;
            if (m.IsNew(StrictKind.SpriteLimit, 0, -1, y))
                m.Report(StrictKind.SpriteLimit, 0, -1, y, $"{lines[y]} sprites on line {y}: the {chip} draws {limit}, the rest are not drawn", info: true);
            return;
        }
    }
}
