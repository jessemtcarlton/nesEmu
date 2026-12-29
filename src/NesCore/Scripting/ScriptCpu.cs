using System.Runtime.CompilerServices;
using NesCore.Inspect.Cpu;

namespace NesCore.Scripting;

/// <summary>Where a processor's Lua hooks report to (the Lua host). Called on the emulation thread inside the instruction loop.</summary>
public interface IScriptHookSink
{
    /// <summary>Processor <paramref name="cpu"/> read or wrote <paramref name="size"/> bytes at <paramref name="address"/>.
    /// Returns the value the processor receives for a read (normally <paramref name="value"/>; a Mesen read callback may replace
    /// it); ignored for writes.</summary>
    int OnAccess(int cpu, long address, int value, int size, bool write);

    /// <summary>Processor <paramref name="cpu"/> is about to run the instruction at <paramref name="pc"/> (an address the host asked for).</summary>
    void OnExec(int cpu, long pc);
}

/// <summary>
/// One processor's Lua hooks (memory.registerwrite / registerread / registerexec, event.onmemory*, emu.addMemoryCallback). The
/// Lua host gives a processor a hook only while a script has a hook on it; the processor tests its field for null before each
/// instruction and at each read and write, so a game without a script pays one null test there and nothing else:
/// <code>
/// if (Script is { } s) s.Exec(pc);                     // before an instruction
/// if (Script is { Access: true } s) v = (byte)s.Read(address, v);   // after a read
/// if (Script is { Access: true } s) s.Write(address, v);            // at a write
/// </code>
/// Addresses are the processor's own (24 bits on the 65816 and the 68000, 32 on the ARM and the SH-2). Nothing here is console state.
/// </summary>
public sealed class ScriptCpuHook
{
    readonly IScriptHookSink _sink;
    readonly int _cpu;
    readonly ulong[]? _exec;
    readonly int _pageBits;

    /// <param name="sink">The Lua host.</param>
    /// <param name="cpu">The processor's place in the core's <see cref="IScriptCore.ScriptCpus"/>.</param>
    /// <param name="access">Report reads and writes.</param>
    /// <param name="execPages">One bit per page of 2^<paramref name="pageBits"/> bytes with an exec hook (null: none); the
    /// host checks the exact range.</param>
    /// <param name="pageBits">The page size's power of two.</param>
    public ScriptCpuHook(IScriptHookSink sink, int cpu, bool access, ulong[]? execPages, int pageBits)
    {
        _sink = sink;
        _cpu = cpu;
        Access = access;
        _exec = execPages;
        _pageBits = pageBits;
    }

    /// <summary>True when the processor must call <see cref="Read"/> and <see cref="Write"/>.</summary>
    public bool Access { get; }

    /// <summary>The processor is about to run the instruction at <paramref name="pc"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Exec(long pc)
    {
        var e = _exec;
        if (e == null) return;
        ulong page = (ulong)pc >> _pageBits;
        ulong word = page >> 6;
        if (word < (ulong)e.Length && (e[word] >> (int)(page & 63) & 1) != 0) _sink.OnExec(_cpu, pc);
    }

    /// <summary>A read of <paramref name="size"/> bytes returned <paramref name="value"/>: returns what the processor receives.</summary>
    public int Read(long address, int value, int size = 1) => _sink.OnAccess(_cpu, address, value, size, false);

    /// <summary>A write of <paramref name="size"/> bytes.</summary>
    public void Write(long address, int value, int size = 1) => _sink.OnAccess(_cpu, address, value, size, true);

    /// <summary><see cref="Write"/> when <see cref="Access"/> is set (for a processor that reaches its hook through <c>?.</c>).</summary>
    public void WriteIf(long address, int value, int size = 1) { if (Access) _sink.OnAccess(_cpu, address, value, size, true); }
}

/// <summary>
/// One processor as Lua scripts see it: its names (the Mesen 2 cpuType name where Mesen has the processor, for example "snes",
/// "spc", "sa1", "gsu", "gameboy", "gba", "pce", "sms"; a name in the same style otherwise), its address width, its registers and
/// where its hook goes. A core lists its processors in <see cref="IScriptCore.ScriptCpus"/>, the main one first.
/// </summary>
public sealed class ScriptCpu
{
    readonly Func<int, long> _get;
    readonly Func<int, long, bool>? _set;
    readonly Func<long> _pc;
    readonly Action<ScriptCpuHook?> _setHook;
    readonly Func<long, byte>? _peek;
    readonly Func<long>? _cycles;

    /// <param name="name">The processor's name in the console ("Main 65816", "Super FX").</param>
    /// <param name="type">Its cpuType name (emu.cpuType.&lt;type&gt;, the scope / cpu argument of the hook functions).</param>
    /// <param name="addressBits">Width of its address space.</param>
    /// <param name="registers">Register names, in <paramref name="get"/>'s order.</param>
    /// <param name="get">A register's value by index.</param>
    /// <param name="pc">The address of the next instruction.</param>
    /// <param name="setHook">Stores the hook in the processor's field (null: none).</param>
    /// <param name="set">Sets a register by index; false where it cannot be set (null: none can).</param>
    /// <param name="peek">A side-effect-free read of its address space (null: the core's bus space is used).</param>
    /// <param name="cycles">Its cycle count since power on (null: not known).</param>
    /// <param name="hasBus">False for a processor whose data memory is inside it (a Game &amp; Watch microcontroller): only exec
    /// hooks then.</param>
    public ScriptCpu(string name, string type, int addressBits, IReadOnlyList<string> registers, Func<int, long> get, Func<long> pc,
        Action<ScriptCpuHook?> setHook, Func<int, long, bool>? set = null, Func<long, byte>? peek = null, Func<long>? cycles = null,
        bool hasBus = true)
    {
        HasBus = hasBus;
        _peek = peek;
        _cycles = cycles;
        Name = name;
        Type = type;
        AddressBits = addressBits;
        Registers = registers;
        _get = get;
        _pc = pc;
        _setHook = setHook;
        _set = set;
    }

    /// <summary>A processor the debugger already describes: its name, width and registers come from <paramref name="cpu"/>.</summary>
    public static ScriptCpu Of(DebugCpu cpu, string type, Action<ScriptCpuHook?> setHook)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        return new ScriptCpu(cpu.Name, type, cpu.AddressBits, cpu.RegisterNames, cpu.GetRegister, () => cpu.Pc, setHook, cpu.SetRegister, cpu.Peek, () => cpu.Cycles);
    }

    public string Name { get; }
    /// <summary>Reads and writes can be hooked (false: exec hooks only).</summary>
    public bool HasBus { get; }
    public string Type { get; }
    public int AddressBits { get; }
    public IReadOnlyList<string> Registers { get; }
    public long Pc => _pc();
    /// <summary>The highest address.</summary>
    public long MaxAddress => AddressBits >= 63 ? long.MaxValue : (1L << AddressBits) - 1;
    public long Get(int index) => (uint)index < (uint)Registers.Count ? _get(index) : 0;
    public bool Set(int index, long value) => (uint)index < (uint)Registers.Count && _set != null && _set(index, value);
    public void SetHook(ScriptCpuHook? hook) { _setHook(hook); Hooked = hook != null; }

    /// <summary>The processor has a script hook (the last SetHook gave one); none means the core runs as without a script.</summary>
    public bool Hooked { get; private set; }
    /// <summary>A byte of its address space without side effects, or null when the processor offers no read of its own.</summary>
    public byte? Peek(long address) => _peek?.Invoke(address);
    /// <summary>Its cycle count, or null when not known.</summary>
    public long? Cycles => _cycles?.Invoke();
}

/// <summary>
/// What a core other than the NES offers Lua scripts beyond <see cref="Systems.IConsoleCore"/>: its processors (registers and bus
/// hooks), the game's ROM (rom.* and Mesen's PRG ROM memory types) and a view of its video chip's state (emu.getState).
/// Implemented in a partial file of the core (for example Snes.Scripting.cs). Every member is used under the emulation lock.
/// </summary>
public interface IScriptCore
{
    /// <summary>The processors, the main one first. The list may be made again when another game is loaded.</summary>
    IReadOnlyList<ScriptCpu> ScriptCpus { get; }

    /// <summary>The game's ROM as loaded (read only), or empty.</summary>
    ReadOnlyMemory<byte> ScriptRom { get; }

    /// <summary>The video chip's state now as (name, value) pairs (scanline, dot, frame and the mode registers); empty when there
    /// is nothing to say.</summary>
    IEnumerable<(string Name, long Value)> ScriptVideoState();
}
