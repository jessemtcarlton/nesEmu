using MoonSharp.Interpreter;

using NesCore.Systems;

namespace NesCore.Scripting;

// Bus hooks on a system other than the NES (memory.registerwrite / registerread / registerexec, event.onmemory*, Mesen's
// emu.addMemoryCallback): the core lists its processors (IScriptCore.ScriptCpus) and each processor with a hook on it gets a
// ScriptCpuHook, which reports its reads, writes and the instructions on hooked pages. A processor with no hook has none, so a
// game without hooks runs exactly as without a script. The hooks name their processor by its cpuType ("snes", "spc", "sa1",
// "gsu", "md", "mdZ80", ...), the main one when left out; addresses are the processor's own.
public sealed partial class LuaHost : IScriptHookSink
{
    /// <summary>cpuType names and numbers (emu.cpuType): Mesen 2's names first, then the processors Mesen does not have.</summary>
    static readonly string[] CpuTypeNames =
    [
        "nes", "snes", "spc", "necDsp", "sa1", "gsu", "cx4", "st018", "gameboy", "pce", "sms", "gba", "ws",
        "md", "mdZ80", "segaCd", "sh2Master", "sh2Slave", "vb", "pokemonMini", "gameAndWatch", "msx", "c64", "c64Drive", "vic20",
        "atari8", "fmTowns", "a2600", "a5200", "a7800", "lynx", "jaguar", "jaguarGpu", "jaguarDsp",
    ];

    /// <summary>The processors the hooks were last given to, and the list they came from (made again when it changes).</summary>
    ScriptCpu[] _hookCpus = [];
    IReadOnlyList<ScriptCpu>? _hookCpuList;
    /// <summary>Per processor: one bit per page of 2^bits bytes with a read hook, a write hook.</summary>
    ulong[]?[] _rdPages = [], _wrPages = [];
    int[] _pageBits = [];

    /// <summary>The running core's processors (none on the NES, or on a core that does not offer them).</summary>
    IReadOnlyList<ScriptCpu> CoreCpus => !OnNes && ScriptCoreOf(Core) is { } sc ? sc.ScriptCpus : [];

    /// <summary>The script services of <paramref name="core"/>: its own, or a plugin's.</summary>
    static IScriptCore? ScriptCoreOf(Systems.IConsoleCore core) => core as IScriptCore ?? (core as Systems.PluginConsoleCore)?.ScriptCore;

    /// <summary>The highest address of processor <paramref name="cpu"/> (the NES: $FFFF).</summary>
    long CpuMaxAddress(int cpu)
    {
        if (OnNes) return 0xFFFF;
        var cpus = CoreCpus;
        return (uint)cpu < (uint)cpus.Count ? cpus[cpu].MaxAddress : 0xFFFF;
    }

    /// <summary>A processor argument: nil = the main one; a cpuType number (emu.cpuType.spc) or name ("spc"), or the processor's
    /// name ("SPC700"). The NES has one processor.</summary>
    int CpuArg(DynValue v, string fn)
    {
        if (v.IsNil()) return 0;
        string? want = v.Type == DataType.Number ? ((int)v.Number is var n && (uint)n < (uint)CpuTypeNames.Length ? CpuTypeNames[n] : ExtraCpuType((int)v.Number))
            : v.Type == DataType.String ? v.String : throw new ScriptRuntimeException($"{fn}: the processor is a cpuType name or number");
        if (OnNes)
        {
            if (want is "nes" or "cpu" || (v.Type == DataType.Number && v.Number == 0)) return 0;
            throw new ScriptRuntimeException($"{fn}: the NES has one processor (cpuType nes)");
        }
        var cpus = CoreCpus;
        for (int i = 0; i < cpus.Count; i++)
            if (string.Equals(cpus[i].Type, want, StringComparison.OrdinalIgnoreCase) || string.Equals(cpus[i].Name, want, StringComparison.OrdinalIgnoreCase)) return i;
        if (want is "cpu" or "main" || (cpus.Count > 0 && want == "System Bus")) return 0;
        string sys = Systems.ConsoleSystems.Name(Core.System);
        throw new ScriptRuntimeException($"{fn}: no processor '{want}' on {sys} (it has {string.Join(", ", cpus.Select(c => c.Type + " = " + c.Name))})");
    }

    /// <summary>The cpuType number of a processor type the fixed list does not have (a plugin's), from 100 on.</summary>
    string? ExtraCpuType(int n)
    {
        int i = 100;
        foreach (var c in CoreCpus)
            if (Array.IndexOf(CpuTypeNames, c.Type) < 0) { if (i == n) return c.Type; i++; }
        return null;
    }

    /// <summary>emu.cpuType off the NES: every name in the list, and the running core's other types from 100 on.</summary>
    IEnumerable<(string, int)> CoreCpuTypes()
    {
        for (int i = 0; i < CpuTypeNames.Length; i++) yield return (CpuTypeNames[i], i);
        int n = 100;
        foreach (var c in CoreCpus) if (Array.IndexOf(CpuTypeNames, c.Type) < 0) yield return (c.Type, n++);
        yield return ("cpu", 0 + CpuTypeIndexOfMain());
    }

    int CpuTypeIndexOfMain()
    {
        var cpus = CoreCpus;
        return cpus.Count > 0 && Array.IndexOf(CpuTypeNames, cpus[0].Type) is var i and >= 0 ? i : 0;
    }

    /// <summary>Gives each of the core's processors the hook its scripts need, or none (another system than the NES).</summary>
    void RebuildCoreHooks()
    {
        var list = CoreCpus;
        bool live = Running && !_env.NetplayActive;
        // processors of an earlier list (another game) lose their hooks
        if (!ReferenceEquals(list, _hookCpuList))
        {
            foreach (var c in _hookCpus) c.SetHook(null);
            _hookCpuList = list;
            _hookCpus = [.. list];
        }
        int n = _hookCpus.Length;
        _rdPages = new ulong[]?[n]; _wrPages = new ulong[]?[n]; _pageBits = new int[n];
        for (int i = 0; i < n; i++)
        {
            var cpu = _hookCpus[i];
            // pages small enough to filter well, few enough that a bitmap of the whole space stays under 512 KB
            int bits = Math.Max(4, cpu.AddressBits - 22);
            _pageBits[i] = bits;
            ulong[]? Pages(IEnumerable<Hook> hooks)
            {
                ulong[]? p = null;
                foreach (var h in hooks)
                {
                    if (h.Cpu != i) continue;
                    long first = h.Lo >> bits, last = h.Hi >> bits;
                    if (p == null || p.Length <= last >> 6) Array.Resize(ref p, (int)(last >> 6) + 1);
                    for (long pg = first; pg <= last; pg++) p[pg >> 6] |= 1UL << (int)(pg & 63);
                }
                return p;
            }
            _rdPages[i] = Pages(_rd);
            _wrPages[i] = Pages(_wr);
            var exec = Pages(_ex);
            bool access = _rdPages[i] != null || _wrPages[i] != null;
            cpu.SetHook(live && (access || exec != null) ? new ScriptCpuHook(this, i, access, exec, bits) : null);
        }
    }

    /// <summary>Takes every hook off the core's processors (the script stopped).</summary>
    void DetachCoreHooks()
    {
        foreach (var c in _hookCpus) c.SetHook(null);
        _hookCpus = []; _hookCpuList = null;
        _rdPages = _wrPages = []; _pageBits = [];
    }

    /// <summary>Called before each frame off the NES: another game (or a new SA-1) gave the core new processors; hooks follow them.</summary>
    void FollowCoreCpus()
    {
        if (_rd.Length == 0 && _wr.Length == 0 && _ex.Length == 0) return;
        if (!ReferenceEquals(CoreCpus, _hookCpuList)) RebuildCoreHooks();
    }

    static bool PageSet(ulong[]? pages, long addr, int bits)
    {
        if (pages == null) return false;
        ulong pg = (ulong)addr >> bits, w = pg >> 6;
        return w < (ulong)pages.Length && (pages[w] >> (int)(pg & 63) & 1) != 0;
    }

    int IScriptHookSink.OnAccess(int cpu, long address, int value, int size, bool write)
    {
        if (_inBus || !Running || _env.NetplayActive || (uint)cpu >= (uint)_pageBits.Length) return value;
        int bits = _pageBits[cpu];
        var pages = write ? _wrPages[cpu] : _rdPages[cpu];
        long end = address + Math.Max(1, size) - 1;
        if (!PageSet(pages, address, bits) && !PageSet(pages, end, bits)) return value;
        if (Core.Speculating) return value; // run-ahead and rollback frames report nothing
        return DispatchAccess(write ? _wr : _rd, cpu, address, value, size, write);
    }

    void IScriptHookSink.OnExec(int cpu, long pc)
    {
        if (_inBus || !Running || _env.NetplayActive || Core.Speculating) return;
        DispatchExec(cpu, pc);
    }

    /// <summary>The byte at <paramref name="addr"/> as processor <paramref name="cpu"/> sees it (a Mesen exec callback's opcode).</summary>
    byte HookPeek(int cpu, long addr)
    {
        if (OnNes) return Rd((int)addr);
        var cpus = CoreCpus;
        if ((uint)cpu < (uint)cpus.Count && cpus[cpu].Peek(addr) is byte b) return b;
        return Core.FindMemory(Systems.MemoryKind.Bus)?.Peek((int)Math.Min(addr, int.MaxValue)) ?? 0;
    }
}
