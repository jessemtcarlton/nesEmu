using System.Globalization;
using MoonSharp.Interpreter;

namespace NesCore.Scripting;

public sealed partial class LuaHost
{
    /// <summary>Calling convention of a bus hook's Lua callback.</summary>
    enum HookStyle : byte
    {
        /// <summary>FCEUX memory.register*: (addr, size, value); exec: (addr).</summary>
        Fceux,
        /// <summary>BizHawk event.onmemory*: (addr, value, flags).</summary>
        Biz,
        /// <summary>Mesen emu.addMemoryCallback: (addr, value); a number returned from a write callback replaces the value (RAM / PRG RAM).</summary>
        Mesen,
        /// <summary>Mesen nmi / irq event: no arguments (vector fetch hook).</summary>
        Event,
    }

    /// <summary>A bus hook (see <see cref="HookStyle"/> for the callback arguments).</summary>
    /// <summary>A bus hook on processor <see cref="Cpu"/> (its place in the core's script processors; 0 = the main one, the only
    /// one on the NES) for addresses <see cref="Lo"/> to <see cref="Hi"/>.</summary>
    sealed class Hook { public long Lo, Hi; public int Cpu; public DynValue Fn = DynValue.Nil; public HookStyle Style; public int Offset; }
    sealed class Graph { public float[] Data = Array.Empty<float>(); public int Count; public long LastFrame = -1; }

    readonly List<DynValue> _before = new(), _after = new(), _exit = new();
    Hook[] _wr = Array.Empty<Hook>(), _rd = Array.Empty<Hook>(), _ex = Array.Empty<Hook>();
    readonly byte[] _rw = new byte[0x10000];       // bit0 = read hook, bit1 = write hook
    readonly bool[] _execMask = new bool[0x10000];
    int _execCount;
    bool _bus, _inBus;
    uint _padMask, _padBits;                        // joypad.set overrides for the next frame (byte per port)
    readonly Dictionary<string, Graph> _graphs = new();
    readonly Dictionary<int, byte[]> _states = new();
    int _nextState = 1;
    bool _persist;
    float _opacity = 1f;
    OverlaySpace _space = OverlaySpace.Nes;
    /// <summary>Where gui.* drawing goes: the frame's overlay, or a canvas while one of its methods runs (LuaHost.Canvas.cs).</summary>
    OverlayBuilder _target = null!;

    // ------------------------------------------------------------------ IBusHooks

    bool IBusHooks.WantsAccess => _bus;
    bool[]? IBusHooks.ExecMask => !Running || _env.NetplayActive ? null : _counters != null ? AllExec : _execCount > 0 ? _execMask : null;

    byte IBusHooks.OnAccess(ushort addr, byte value, bool write)
    {
        if (_counters != null) CountAccess(addr, write); // emu.getAccessCounters (LuaHost.Mesen2.cs)
        int m = _rw[addr];
        if (m == 0 || _inBus || !Running || _env.NetplayActive) return value;
        if ((m & (write ? 2 : 1)) == 0) return value;
        return (byte)DispatchAccess(write ? _wr : _rd, 0, addr, value, 1, write);
    }

    /// <summary>Runs the hooks of <paramref name="list"/> on processor <paramref name="cpu"/> that cover the access; returns the
    /// value the processor receives (a Mesen read callback may replace it).</summary>
    int DispatchAccess(Hook[] list, int cpu, long addr, int value, int size, bool write)
    {
        long end = addr + Math.Max(1, size) - 1;
        _inBus = true;
        try
        {
            foreach (var h in list)
            {
                if (h.Cpu != cpu || end < h.Lo || addr > h.Hi) continue;
                bool ok;
                switch (h.Style)
                {
                    case HookStyle.Biz: ok = CallFn(h.Fn, false, D(addr - h.Offset), D(value), D(0)); break;
                    case HookStyle.Event: ok = CallFn(h.Fn, false, D(0)); break;
                    case HookStyle.Mesen:
                    {
                        var r = CallFnValue(h.Fn, D(addr - h.Offset), D(value));
                        ok = r != null;
                        // Mesen 2: a number returned from a callback replaces the value. Reads: the CPU receives it.
                        // Writes: applied where a poke reaches the memory (the NES's internal RAM, PRG RAM).
                        if (ok && r!.Type == DataType.Number && !_env.NetplayActive)
                        {
                            long nv = (long)r.Number;
                            int mask = size >= 4 ? -1 : (1 << (8 * Math.Max(1, size))) - 1;
                            if (!write) value = (int)nv & mask;
                            else if ((byte)nv != value && OnNes && (addr < 0x2000 || addr is >= 0x6000 and < 0x8000)) { Wr((int)addr, (byte)nv); value = (byte)nv; }
                        }
                        break;
                    }
                    default: ok = CallFn(h.Fn, false, D(addr), D(Math.Max(1, size)), D(value)); break;
                }
                if (!ok) break;
            }
        }
        finally { _inBus = false; }
        return value;
    }

    void IBusHooks.OnExec(ushort pc)
    {
        if (_counters != null) CountExec(pc);
        if (_inBus || !Running || !_execMask[pc]) return;
        DispatchExec(0, pc);
    }

    void DispatchExec(int cpu, long pc)
    {
        _inBus = true;
        try
        {
            foreach (var h in _ex)
            {
                if (h.Cpu != cpu || pc < h.Lo || pc > h.Hi) continue;
                bool ok = h.Style == HookStyle.Mesen ? CallFn(h.Fn, false, D(pc - h.Offset), D(HookPeek(cpu, pc))) : CallFn(h.Fn, false, D(pc));
                if (!ok) break;
            }
        }
        finally { _inBus = false; }
    }

    void UpdateHooks()
    {
        _bus = _wr.Length > 0 || _rd.Length > 0 || _counters != null;
        AttachHooks(_bus || _execCount > 0); // the NES's hook slot or another core's (LuaHost.Systems.cs)
    }

    void AddHook(ref Hook[] list, int bit, long lo, long hi, DynValue fn, int cpu = 0)
    {
        RequireBusHooks(bit == 1 ? "memory.registerread" : "memory.registerwrite");
        long max = CpuMaxAddress(cpu);
        lo = Math.Clamp(lo, 0, max); hi = Math.Clamp(hi, lo, max);
        if (fn.IsNil())
        {   // unregister every hook with this exact range
            list = list.Where(h => !(h.Lo == lo && h.Hi == hi && h.Cpu == cpu)).ToArray();
        }
        else
        {
            var l = list.ToList(); l.Add(new Hook { Lo = lo, Hi = hi, Cpu = cpu, Fn = fn }); list = l.ToArray();
        }
        if (bit == 0) return;
        RebuildRw(bit);
    }

    /// <summary>Recomputes the read (bit 1) or write (bit 2) address mask from the hook list (another system: the processors'
    /// hooks, LuaHost.Hooks.cs).</summary>
    void RebuildRw(int bit)
    {
        if (!OnNes) { RebuildCoreHooks(); return; }
        for (int a = 0; a < 0x10000; a++) _rw[a] &= (byte)~bit;
        foreach (var h in bit == 1 ? _rd : _wr) for (long a = h.Lo; a <= Math.Min(h.Hi, 0xFFFF); a++) _rw[a] |= (byte)bit;
        UpdateHooks();
    }

    void AddExec(long lo, long hi, DynValue fn, int cpu = 0)
    {
        RequireBusHooks("memory.registerexec");
        long max = CpuMaxAddress(cpu);
        lo = Math.Clamp(lo, 0, max); hi = Math.Clamp(hi, lo, max);
        if (fn.IsNil()) _ex = _ex.Where(h => !(h.Lo == lo && h.Hi == hi && h.Cpu == cpu)).ToArray();
        else { var l = _ex.ToList(); l.Add(new Hook { Lo = lo, Hi = hi, Cpu = cpu, Fn = fn }); _ex = l.ToArray(); }
        RebuildExec();
    }

    void RebuildExec()
    {
        if (!OnNes) { RebuildCoreHooks(); return; }
        Array.Clear(_execMask);
        _execCount = 0;
        foreach (var h in _ex) for (long a = h.Lo; a <= Math.Min(h.Hi, 0xFFFF); a++) { if (!_execMask[a]) _execCount++; _execMask[a] = true; }
        UpdateHooks();
    }

    // ------------------------------------------------------------------ argument helpers

    static ScriptRuntimeException BadArg(int i, string fn, string want, DynValue got) =>
        new($"bad argument #{i + 1} to '{fn}' ({want} expected, got {got.Type.ToLuaTypeString()})");

    static double Num(CallbackArguments a, int i, string fn)
    {
        var v = a[i];
        var n = v.CastToNumber();
        // emu.getLabelAddress / convertAddress tables also work where Mesen 0.9 returned a plain CPU address
        if (n == null && v.Type == DataType.Table && v.Table.MetaTable?.RawGet("__nesaddr") is { Type: DataType.Number } na) n = na.Number;
        if (n == null) throw BadArg(i, fn, "number", v);
        return n.Value;
    }
    static double Num(CallbackArguments a, int i, string fn, double def) => a[i].IsNil() ? def : Num(a, i, fn);
    static int Int(CallbackArguments a, int i, string fn) => (int)Math.Floor(Num(a, i, fn));
    static int Int(CallbackArguments a, int i, string fn, int def) => a[i].IsNil() ? def : Int(a, i, fn);
    static string Str(CallbackArguments a, int i, string fn)
    {
        var v = a[i];
        if (v.Type == DataType.String) return v.String;
        if (v.Type == DataType.Number) return v.ToPrintString();
        throw BadArg(i, fn, "string", v);
    }
    static DynValue D(double d) => DynValue.NewNumber(d);
    static DynValue B(bool b) => DynValue.NewBoolean(b);

    byte Rd(int addr) => _nes.IsLoaded ? _nes.Peek((ushort)(addr & 0xFFFF)) : (byte)0;

    void RequireWritable(string fn)
    {
        if (_env.NetplayActive) throw new ScriptRuntimeException(fn + " is disabled during netplay");
        if (_env.WriteBlocked() is { } why) throw new ScriptRuntimeException(fn + " is " + why);
    }

    // ------------------------------------------------------------------ colors

    static readonly Dictionary<string, uint> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["black"] = 0xFF000000, ["white"] = 0xFFFFFFFF, ["red"] = 0xFFFF0000, ["green"] = 0xFF00C000, ["lime"] = 0xFF00FF00,
        ["blue"] = 0xFF0000FF, ["yellow"] = 0xFFFFFF00, ["cyan"] = 0xFF00FFFF, ["magenta"] = 0xFFFF00FF, ["orange"] = 0xFFFFA500,
        ["gray"] = 0xFF808080, ["grey"] = 0xFF808080, ["darkgray"] = 0xFF404040, ["lightgray"] = 0xFFC0C0C0, ["pink"] = 0xFFFFC0CB,
        ["purple"] = 0xFF800080, ["brown"] = 0xFF8B4513, ["teal"] = 0xFF008080, ["gold"] = 0xFFFFD700, ["skyblue"] = 0xFF87CEEB,
        ["chartreuse"] = 0xFF7FFF00, ["navy"] = 0xFF000080, ["maroon"] = 0xFF800000, ["olive"] = 0xFF808000, ["silver"] = 0xFFC0C0C0,
        ["darkred"] = 0xFF8B0000, ["darkgreen"] = 0xFF006400, ["darkblue"] = 0xFF00008B, ["violet"] = 0xFFEE82EE, ["indigo"] = 0xFF4B0082,
        ["clear"] = 0, ["transparent"] = 0, ["none"] = 0,
    };

    /// <summary>Parses "red", "#RGB", "#RRGGBB", "#RRGGBBAA", numbers (0xAARRGGBB; values up to 0xFFFFFF are opaque RGB) or {r,g,b[,a]} tables.</summary>
    public static bool TryParseColor(DynValue v, out uint c)
    {
        c = 0;
        switch (v.Type)
        {
            case DataType.Nil: case DataType.Void: return true; // transparent / not given
            case DataType.Boolean: return !v.Boolean ? true : false;
            case DataType.Number:
            {
                long n = (long)v.Number;
                c = n <= 0xFFFFFF ? 0xFF000000 | (uint)n : (uint)n;
                return true;
            }
            case DataType.String:
            {
                string s = v.String.Trim();
                if (s.Length == 0) return true; // "" = transparent (FCEUX scripts pass it for "no outline")
                if (s.StartsWith('#') || s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    string h = s.StartsWith('#') ? s[1..] : s[2..];
                    if (h.Length == 3) h = string.Concat(h.Select(ch => new string(ch, 2)));
                    if (h.Length == 6 && uint.TryParse(h, NumberStyles.HexNumber, null, out uint rgb)) { c = 0xFF000000 | rgb; return true; }
                    if (h.Length == 8 && uint.TryParse(h, NumberStyles.HexNumber, null, out uint rgba))
                    {
                        c = ((rgba & 0xFF) << 24) | (rgba >> 8); return true; // #RRGGBBAA
                    }
                    if (h.Length is >= 1 and <= 7 && s.StartsWith('#') && uint.TryParse(h, NumberStyles.HexNumber, null, out uint part))
                    {   // FCEUX: digits fill RRGGBBAA from the left; alpha is FF when two or more digits are missing
                        int missing = 8 - h.Length;
                        uint fv = part << (missing * 4);
                        if (missing >= 2) fv |= 0xFF;
                        c = ((fv & 0xFF) << 24) | (fv >> 8); return true;
                    }
                    return false;
                }
                // FCEUX "P00".."P3F": an entry of the NES palette (current palette, no emphasis)
                if (s.Length == 3 && (s[0] == 'P' || s[0] == 'p') && int.TryParse(s.AsSpan(1), NumberStyles.HexNumber, null, out int pi) && pi < 64)
                {
                    c = 0xFF000000 | (Palettes.ActiveTable[pi] & 0xFFFFFF); return true;
                }
                return Named.TryGetValue(s, out c);
            }
            case DataType.Table:
            {
                var t = v.Table;
                double Get(string k, int idx, double def)
                {
                    var x = t.Get(k); if (x == null || x.IsNil()) x = t.Get(idx);
                    return x == null || x.IsNil() ? def : (x.CastToNumber() ?? def);
                }
                uint r = (uint)Math.Clamp(Get("r", 1, 0), 0, 255), g = (uint)Math.Clamp(Get("g", 2, 0), 0, 255), b = (uint)Math.Clamp(Get("b", 3, 0), 0, 255), a = (uint)Math.Clamp(Get("a", 4, 255), 0, 255);
                c = (a << 24) | (r << 16) | (g << 8) | b;
                return true;
            }
        }
        return false;
    }

    uint Col(CallbackArguments a, int i, string fn, uint def)
    {
        var v = a[i];
        uint c;
        if (v.IsNil()) c = def;
        else if (!TryParseColor(v, out c)) throw new ScriptRuntimeException($"bad argument #{i + 1} to '{fn}' (unknown color '{v.ToPrintString()}')");
        return ApplyOpacity(c);
    }

    uint ApplyOpacity(uint c)
    {
        if (_opacity >= 1f) return c;
        uint al = (uint)((c >> 24) * _opacity + 0.5f);
        return (al << 24) | (c & 0xFFFFFF);
    }

    // ------------------------------------------------------------------ API registration

    Table NewTable() => new(_script!);

    void Fn(Table t, string name, Func<CallbackArguments, DynValue> f)
    {
        t[name] = DynValue.NewCallback((ctx, args) => f(args));
    }

    void RegisterApi()
    {
        var s = _script!;
        var g = s.Globals;
        g["bit"] = g["bit32"];
        g["unpack"] = ((Table)g["table"])["unpack"];
        var math = (Table)g["math"];
        if (math["pow"] == null || ((DynValue)math.Get("pow")).IsNil()) math["pow"] = DynValue.NewCallback((c, a) => D(Math.Pow(Num(a, 0, "pow"), Num(a, 1, "pow"))));

        RegisterLua53(g);   // LuaHost.Lua53.cs
        RegisterIo(g);      // LuaHost.Io.cs
        RegisterEmu(g);
        RegisterMemory(g);
        RegisterPpu(g);
        RegisterJoypad(g);
        RegisterSavestate(g);
        RegisterGui(g);
        RegisterCompat(g);
        RegisterMesen(g);   // LuaHost.Mesen.cs
        RegisterInputDisplay(g); // LuaHost.InputDisplay.cs (before the canvases, which offer gui.inputdisplay as a method)
        RegisterCanvas(g);  // LuaHost.Canvas.cs
        RegisterLayers(g);  // LuaHost.Layers.cs
        RegisterBarcode(g); // LuaHost.Barcode.cs
    }

    void RegisterEmu(Table g)
    {
        var t = NewTable();
        g["emu"] = t;
        Fn(t, "framecount", a => D(CoreFrameCount()));
        Fn(t, "frameadvance", a =>
        {
            if (!_inMain) throw new ScriptRuntimeException("emu.frameadvance() can only be called from the script's main body, not from callbacks");
            return DynValue.NewYieldReq(new[] { DynValue.NewString(FrameTag) });
        });
        Fn(t, "registerbefore", a => { _before.Add(Callable(a, 0, "registerbefore")); return DynValue.Nil; });
        Fn(t, "registerafter", a => { _after.Add(Callable(a, 0, "registerafter")); return DynValue.Nil; });
        Fn(t, "registerexit", a => { _exit.Add(Callable(a, 0, "registerexit")); return DynValue.Nil; });
        Fn(t, "pause", a => { _env.Paused = true; return DynValue.Nil; });
        Fn(t, "unpause", a => { _env.Paused = false; return DynValue.Nil; });
        Fn(t, "paused", a => B(_env.Paused));
        Fn(t, "speedmode", a =>
        {
            var v = a[0];
            if (v.Type == DataType.Number) _env.SpeedPercent = (int)Math.Clamp(v.Number, 0, 1000);
            else if (v.Type == DataType.String)
                _env.SpeedPercent = v.String.ToLowerInvariant() switch
                {
                    "normal" => 100, "slow" or "slowmo" => 50, "turbo" => 300, "maximum" or "nothrottle" or "unlimited" => 0,
                    _ => throw new ScriptRuntimeException("emu.speedmode: expected normal, slow, turbo, maximum or a percentage"),
                };
            return DynValue.NewString(_env.SpeedPercent == 100 ? "normal" : _env.SpeedPercent == 0 ? "maximum" : _env.SpeedPercent + "%");
        });
        Fn(t, "message", a => { Print(Str(a, 0, "message")); return DynValue.Nil; });
        Fn(t, "print", a => { Print(Str(a, 0, "print")); return DynValue.Nil; });
        Fn(t, "romname", a => DynValue.NewString(_env.RomName));
        Fn(t, "getregisters", a => DynValue.NewTable(Registers()));
        Fn(t, "getscreenpixel", a =>
        {
            uint c = PicturePixel(Int(a, 0, "getscreenpixel"), Int(a, 1, "getscreenpixel"), "getscreenpixel");
            return DynValue.NewTuple(D((c >> 16) & 255), D((c >> 8) & 255), D(c & 255));
        });
        Fn(t, "reset", a => { RequireWritable("emu.reset"); Core.Reset(); return DynValue.Nil; });
        Fn(t, "isnetplay", a => B(_env.NetplayActive));
        // why a script may not drive the game now (netplay, RetroAchievements hardcore), or nil: for practice tools that feed input
        Fn(t, "inputblocked", a => _env.NetplayActive ? DynValue.NewString("netplay is active") : _env.WriteBlocked() is { } w ? DynValue.NewString(w) : DynValue.Nil);

        var dbg = NewTable();
        g["debugger"] = dbg;
        Fn(dbg, "getregister", a => GetRegister(Str(a, 0, "getregister")));
        Fn(dbg, "setregister", a => { SetRegister(Str(a, 0, "setregister"), Int(a, 1, "setregister")); return DynValue.Nil; });
        Fn(dbg, "getregisters", a => DynValue.NewTable(Registers()));
    }

    DynValue Callable(CallbackArguments a, int i, string fn)
    {
        var v = a[i];
        if (v.Type != DataType.Function && v.Type != DataType.ClrFunction) throw BadArg(i, fn, "function", v);
        return v;
    }

    Table Registers()
    {
        var c = _nes.Cpu;
        var t = NewTable();
        t["pc"] = D(c.PC); t["a"] = D(c.A); t["x"] = D(c.X); t["y"] = D(c.Y); t["sp"] = D(c.SP); t["s"] = D(c.SP); t["p"] = D(c.P);
        t["n"] = B((c.P & 0x80) != 0); t["v"] = B((c.P & 0x40) != 0); t["d"] = B((c.P & 8) != 0);
        t["i"] = B((c.P & 4) != 0); t["z"] = B((c.P & 2) != 0); t["c"] = B((c.P & 1) != 0);
        t["scanline"] = D(_nes.Ppu.Scanline); t["dot"] = D(_nes.Ppu.Dot); t["cycles"] = D(_nes.CycleCount);
        return t;
    }

    DynValue GetRegister(string name)
    {
        var c = _nes.Cpu;
        switch (name.ToLowerInvariant())
        {
            case "pc": return D(c.PC);
            case "a": return D(c.A);
            case "x": return D(c.X);
            case "y": return D(c.Y);
            case "s": case "sp": return D(c.SP);
            case "p": case "flags": return D(c.P);
            case "cycles": return D(_nes.CycleCount);
            case "scanline": return D(_nes.Ppu.Scanline);
            case "dot": return D(_nes.Ppu.Dot);
        }
        throw new ScriptRuntimeException("unknown register '" + name + "' (pc, a, x, y, s, p, cycles, scanline, dot)");
    }

    void SetRegister(string name, int v)
    {
        RequireWritable("setregister");
        var c = _nes.Cpu;
        switch (name.ToLowerInvariant())
        {
            case "pc": c.PC = (ushort)v; break;
            case "a": c.A = (byte)v; break;
            case "x": c.X = (byte)v; break;
            case "y": c.Y = (byte)v; break;
            case "s": case "sp": c.SP = (byte)v; break;
            case "p": c.P = (byte)v; break;
            default: throw new ScriptRuntimeException("cannot set register '" + name + "'");
        }
    }

    void RegisterMemory(Table g)
    {
        var t = NewTable();
        g["memory"] = t;
        // FCEUX names, with BizHawk's optional domain argument last (memory.readbyte(addr, "WRAM")); without it the current domain
        // (memory.usememorydomain), which starts as the system bus (LuaHost.Systems.cs)
        Fn(t, "readbyte", a => D(MemDom(a, 1, "readbyte").Read(Int(a, 0, "readbyte"))));
        t["readbyteunsigned"] = t["readbyte"]; t["peek"] = t["readbyte"];
        Fn(t, "readbytesigned", a => D((sbyte)MemDom(a, 1, "readbytesigned").Read(Int(a, 0, "readbytesigned"))));
        Fn(t, "readword", a => { var d = MemDom(a, 1, "readword"); int ad = Int(a, 0, "readword"); return D(d.Read(ad) | (d.Read(ad + 1) << 8)); });
        t["readwordunsigned"] = t["readword"];
        Fn(t, "readwordsigned", a => { var d = MemDom(a, 1, "readwordsigned"); int ad = Int(a, 0, "readwordsigned"); return D((short)(d.Read(ad) | (d.Read(ad + 1) << 8))); });
        Fn(t, "readwordbe", a => { var d = MemDom(a, 1, "readwordbe"); int ad = Int(a, 0, "readwordbe"); return D((d.Read(ad) << 8) | d.Read(ad + 1)); });
        Fn(t, "readdword", a => { var d = MemDom(a, 1, "readdword"); int ad = Int(a, 0, "readdword"); return D((uint)(d.Read(ad) | (d.Read(ad + 1) << 8) | (d.Read(ad + 2) << 16) | (d.Read(ad + 3) << 24))); });
        Fn(t, "readbyterange", a =>
        {
            var d = MemDom(a, 2, "readbyterange");
            int ad = Int(a, 0, "readbyterange"), n = Math.Clamp(Int(a, 1, "readbyterange"), 0, 0x10000);
            var r = NewTable();
            for (int i = 0; i < n; i++) r[i + 1] = D(d.Read(ad + i));
            return DynValue.NewTable(r);
        });
        Fn(t, "writebyte", a => { MemWrite(MemDom(a, 2, "writebyte"), Int(a, 0, "writebyte"), Int(a, 1, "writebyte"), 1, "memory.writebyte"); return DynValue.Nil; });
        Fn(t, "writeword", a => { MemWrite(MemDom(a, 2, "writeword"), Int(a, 0, "writeword"), Int(a, 1, "writeword"), 2, "memory.writeword"); return DynValue.Nil; });
        Fn(t, "writebyterange", a =>
        {
            var d = MemDom(a, 2, "writebyterange");
            RequireWritable("memory.writebyterange");
            int ad = Int(a, 0, "writebyterange");
            var tb = a[1].Type == DataType.Table ? a[1].Table : throw BadArg(1, "writebyterange", "table", a[1]);
            for (int i = 1; i <= tb.Length; i++) MemWrite(d, ad + i - 1, (int)(tb.Get(i).CastToNumber() ?? 0), 1, "memory.writebyterange");
            return DynValue.Nil;
        });
        Fn(t, "getregister", a => GetRegister(Str(a, 0, "getregister")));
        Fn(t, "setregister", a => { SetRegister(Str(a, 0, "setregister"), Int(a, 1, "setregister")); return DynValue.Nil; });

        // registerwrite(addr, [len,] fn)  fn(addr, value)
        Fn(t, "registerwrite", a => { Range(a, "registerwrite", out long lo, out long hi, out var fn, out int cpu); AddHook(ref _wr, 2, lo, hi, fn, cpu); return DynValue.Nil; });
        Fn(t, "registerread", a => { Range(a, "registerread", out long lo, out long hi, out var fn, out int cpu); AddHook(ref _rd, 1, lo, hi, fn, cpu); return DynValue.Nil; });
        Fn(t, "registerexec", a => { Range(a, "registerexec", out long lo, out long hi, out var fn, out int cpu); AddExec(lo, hi, fn, cpu); return DynValue.Nil; });
        t["registerrun"] = t["registerexec"]; t["registerexecute"] = t["registerexec"];
    }

    void Wr(int addr, int v)
    {
        if (_nes.IsLoaded) _nes.Poke((ushort)(addr & 0xFFFF), (byte)v);
    }

    /// <summary>FCEUX's (addr, [len,] fn, [cpu]): the range, the function and the processor (another system's cpuType name or
    /// number; the main processor when left out).</summary>
    void Range(CallbackArguments a, string fn, out long lo, out long hi, out DynValue f, out int cpu)
    {
        lo = (long)Math.Floor(Num(a, 0, fn));
        var second = a[1];
        int next;
        if (second.Type == DataType.Number)
        {
            long len = Math.Max(1, (long)second.Number);
            hi = lo + len - 1;
            f = a[2];
            next = 3;
        }
        else { hi = lo; f = second; next = 2; }
        if (!f.IsNil() && f.Type != DataType.Function && f.Type != DataType.ClrFunction)
            throw new ScriptRuntimeException($"bad argument to '{fn}' (function expected, got {f.Type.ToLuaTypeString()})");
        cpu = CpuArg(a[next], "memory." + fn); // LuaHost.Hooks.cs
    }

    void RegisterPpu(Table g)
    {
        var p = NewTable();
        g["ppu"] = p;
        Fn(p, "readbyte", a => D(_nes.IsLoaded ? _nes.Ppu.PeekVram((ushort)Int(a, 0, "readbyte")) : 0));
        Fn(p, "readpalette", a => D(_nes.Ppu.PaletteRam[Ppu.PaletteIndex((ushort)(0x3F00 + Int(a, 0, "readpalette")))]));
        Fn(p, "getregisters", a =>
        {
            var pp = _nes.Ppu; var t = NewTable();
            t["ctrl"] = D(pp.Ctrl); t["mask"] = D(pp.Mask); t["status"] = D(pp.Status); t["v"] = D(pp.V); t["t"] = D(pp.T);
            t["finex"] = D(pp.FineX); t["scanline"] = D(pp.Scanline); t["dot"] = D(pp.Dot);
            t["scrollx"] = D(pp.FrameScrollX); t["scrolly"] = D(pp.FrameScrollY); t["oamaddr"] = D(pp.OamAddr);
            return DynValue.NewTable(t);
        });
        Fn(p, "spritesize", a => D((_nes.Ppu.Ctrl & 0x20) != 0 ? 16 : 8));

        var o = NewTable();
        g["oam"] = o;
        Fn(o, "readbyte", a => D(_nes.Ppu.Oam[Int(a, 0, "readbyte") & 255]));
        Fn(o, "read", a => DynValue.NewTable(Sprite(Math.Clamp(Int(a, 0, "read"), 0, 63))));
        o["sprite"] = o["read"];
        Fn(o, "sprites", a =>
        {
            var r = NewTable();
            for (int i = 0; i < 64; i++) r[i + 1] = DynValue.NewTable(Sprite(i));
            return DynValue.NewTable(r);
        });
        Fn(o, "count", a => D(64));
    }

    Table Sprite(int i)
    {
        var oam = _nes.Ppu.Oam;
        int rawY = oam[i * 4], tile = oam[i * 4 + 1], attr = oam[i * 4 + 2], x = oam[i * 4 + 3];
        int h = (_nes.Ppu.Ctrl & 0x20) != 0 ? 16 : 8;
        var t = NewTable();
        t["index"] = D(i); t["x"] = D(x); t["y"] = D(rawY + 1); t["rawy"] = D(rawY); t["tile"] = D(tile); t["attr"] = D(attr);
        t["palette"] = D(attr & 3); t["behind"] = B((attr & 0x20) != 0); t["flipx"] = B((attr & 0x40) != 0); t["flipy"] = B((attr & 0x80) != 0);
        t["w"] = D(8); t["h"] = D(h);
        t["visible"] = B(rawY < 0xEF);
        return t;
    }

    static readonly string[] PadKeys = { "A", "B", "select", "start", "up", "down", "left", "right" };

    void RegisterJoypad(Table g)
    {
        var j = NewTable();
        g["joypad"] = j;
        Fn(j, "read", a =>
        {
            int port = Math.Clamp(Int(a, 0, "read", 1), 1, 4);
            byte b = _nes.Pads[port - 1].Buttons;
            var t = NewTable();
            for (int i = 0; i < 8; i++) { t[PadKeys[i]] = B((b & (1 << i)) != 0); t[PadKeys[i].ToLowerInvariant()] = t[PadKeys[i]]; }
            return DynValue.NewTable(t);
        });
        j["get"] = j["read"]; j["readimmediate"] = j["read"]; j["getimmediate"] = j["read"];
        Fn(j, "readbyte", a => D(_nes.Pads[Math.Clamp(Int(a, 0, "readbyte", 1), 1, 4) - 1].Buttons));
        Fn(j, "set", a =>
        {
            if (_env.NetplayActive) throw new ScriptRuntimeException("joypad.set is disabled during netplay");
            if (_env.WriteBlocked() is { } why) throw new ScriptRuntimeException("joypad.set is " + why);
            int port = Math.Clamp(Int(a, 0, "set"), 1, 4);
            var tb = a[1].Type == DataType.Table ? a[1].Table : throw BadArg(1, "set", "table", a[1]);
            foreach (var pair in tb.Pairs)
            {
                if (pair.Key.Type != DataType.String) continue;
                int bit = Array.FindIndex(PadKeys, k => string.Equals(k, pair.Key.String, StringComparison.OrdinalIgnoreCase));
                if (bit < 0 || pair.Value.IsNil()) continue;
                uint m = 1u << (bit + (port - 1) * 8);
                _padMask |= m;
                if (pair.Value.CastToBool()) _padBits |= m; else _padBits &= ~m;
            }
            return DynValue.Nil;
        });
        Alias(j, "write", "set");
    }

    static void Alias(Table t, string alias, string of) => t[alias] = t[of];

    void RegisterSavestate(Table g)
    {
        var t = NewTable();
        g["savestate"] = t;
        Fn(t, "create", a => { int id = a[0].IsNil() ? _nextState++ : Int(a, 0, "create"); _nextState = Math.Max(_nextState, id + 1); return D(id); });
        t["object"] = t["create"];
        Fn(t, "save", a =>
        {
            if (!Core.IsLoaded) throw new ScriptRuntimeException("no ROM loaded");
            int id = Int(a, 0, "save");
            _states[id] = Core.SaveState();
            foreach (var f in _onSave.ToArray()) CallFn(f, false, D(id));
            return DynValue.Nil;
        });
        Fn(t, "load", a =>
        {
            RequireWritable("savestate.load");
            if (_inBus) throw new ScriptRuntimeException("savestate.load cannot be used from memory/exec hooks");
            var why = _env.StateLoadBlocked();
            if (why != null) throw new ScriptRuntimeException("savestate.load: " + why);
            int id = Int(a, 0, "load");
            if (!_states.TryGetValue(id, out var data)) throw new ScriptRuntimeException("savestate.load: that state was never saved");
            Core.LoadState(data);
            _env.StateLoaded();
            foreach (var f in _onLoad.ToArray()) CallFn(f, false, D(id));
            return DynValue.Nil;
        });
        Fn(t, "has", a => B(_states.ContainsKey(Int(a, 0, "has"))));
    }

    // ------------------------------------------------------------------ gui

    void Add(OverlayKind kind, float x1, float y1, float x2, float y2, uint color, uint outline = 0, float size = 1, string? text = null, uint back = 0, HudAnchor anchor = HudAnchor.None)
    {
        _target.Add(new OverlayCmd
        {
            Kind = kind, Space = anchor != HudAnchor.None ? OverlaySpace.Hud : _space, Anchor = anchor,
            X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Color = color, Outline = outline, Size = size, Text = text, Back = back,
        });
    }

    static HudAnchor ParseAnchor(string s) => s.ToLowerInvariant().Replace("-", "").Replace("_", "").Replace(" ", "") switch
    {
        "tl" or "topleft" or "lefttop" => HudAnchor.TopLeft,
        "tr" or "topright" or "righttop" => HudAnchor.TopRight,
        "bl" or "bottomleft" or "leftbottom" => HudAnchor.BottomLeft,
        "br" or "bottomright" or "rightbottom" => HudAnchor.BottomRight,
        "t" or "top" or "topcenter" => HudAnchor.Top,
        "b" or "bottom" or "bottomcenter" => HudAnchor.Bottom,
        "c" or "center" or "centre" or "middle" => HudAnchor.Center,
        _ => throw new ScriptRuntimeException("unknown hud anchor '" + s + "' (tl, tr, bl, br, top, bottom, center)"),
    };

    void RegisterGui(Table g)
    {
        var t = NewTable();
        g["gui"] = t;
        const uint White = 0xFFFFFFFF, Black = 0xFF000000;

        RegisterFont(t); // LuaHost.Font.cs: gui.font, smooth text
        Fn(t, "text", a =>
        {
            if (SmoothText(a, "text", false)) return DynValue.Nil;
            float x = (float)Num(a, 0, "text"), y = (float)Num(a, 1, "text");
            string s = Str(a, 2, "text");
            uint fg = Col(a, 3, "text", White);
            uint bg = a[4].IsNil() ? ApplyOpacity(Black) : Col(a, 4, "text", 0);
            float size = (float)Num(a, 5, "text", _space != OverlaySpace.Nes ? 2 : 1);
            Add(OverlayKind.Text, x, y, 0, 0, fg, bg, size, s);
            return DynValue.Nil;
        });
        Fn(t, "textbox", a =>
        {
            if (SmoothText(a, "textbox", true)) return DynValue.Nil;
            float x = (float)Num(a, 0, "textbox"), y = (float)Num(a, 1, "textbox");
            string s = Str(a, 2, "textbox");
            uint fg = Col(a, 3, "textbox", White);
            uint back = Col(a, 4, "textbox", 0xB0000000);
            float size = (float)Num(a, 5, "textbox", _space != OverlaySpace.Nes ? 2 : 1);
            Add(OverlayKind.Text, x, y, 0, 0, fg, 0, size, s, back);
            return DynValue.Nil;
        });
        // hud(anchor, text, [fg], [outline], [size]) / hudbox(anchor, text, [fg], [back], [size]): in-picture anchored, stacking, high-res text
        Fn(t, "hud", a =>
        {
            if (SmoothHud(a, "hud", false)) return DynValue.Nil;
            var an = ParseAnchor(Str(a, 0, "hud"));
            string s = Str(a, 1, "hud");
            uint fg = Col(a, 2, "hud", White);
            uint bg = a[3].IsNil() ? ApplyOpacity(Black) : Col(a, 3, "hud", 0);
            Add(OverlayKind.Text, (float)Num(a, 5, "hud", 0), (float)Num(a, 6, "hud", 0), 0, 0, fg, bg, (float)Num(a, 4, "hud", 1), s, 0, an);
            return DynValue.Nil;
        });
        Fn(t, "hudbox", a =>
        {
            if (SmoothHud(a, "hudbox", true)) return DynValue.Nil;
            var an = ParseAnchor(Str(a, 0, "hudbox"));
            string s = Str(a, 1, "hudbox");
            uint fg = Col(a, 2, "hudbox", White);
            uint back = Col(a, 3, "hudbox", 0xB0000000);
            Add(OverlayKind.Text, (float)Num(a, 5, "hudbox", 0), (float)Num(a, 6, "hudbox", 0), 0, 0, fg, 0, (float)Num(a, 4, "hudbox", 1), s, back, an);
            return DynValue.Nil;
        });
        Fn(t, "measure", a =>
        {
            if (SmoothMeasure(a) is { } m) return m;
            OverlayRenderer.Measure(Str(a, 0, "measure"), out int cols, out int lines);
            float size = (float)Num(a, 1, "measure", 1);
            return DynValue.NewTuple(D((cols * Font5x7.Advance - 1) * size), D((lines * Font5x7.LineHeight - 1) * size));
        });

        Fn(t, "box", a => { Box(a, "box", false); return DynValue.Nil; });
        t["rect"] = t["box"]; t["drawbox"] = t["box"];
        // BizHawk style: rectangle(x, y, w, h, [line], [fill])
        Fn(t, "drawrect", a =>
        {
            float x = (float)Num(a, 0, "drawrect"), y = (float)Num(a, 1, "drawrect"), w = (float)Num(a, 2, "drawrect"), h = (float)Num(a, 3, "drawrect");
            Add(OverlayKind.Rect, x, y, x + w - 1, y + h - 1, Col(a, 5, "drawrect", 0), Col(a, 4, "drawrect", White));
            return DynValue.Nil;
        });
        t["drawRectangle"] = t["drawrect"];
        Fn(t, "line", a =>
        {
            Add(OverlayKind.Line, (float)Num(a, 0, "line"), (float)Num(a, 1, "line"), (float)Num(a, 2, "line"), (float)Num(a, 3, "line"), Col(a, 4, "line", White), 0, (float)Num(a, 5, "line", 1));
            return DynValue.Nil;
        });
        Fn(t, "pixel", a => { Add(OverlayKind.Pixel, (float)Num(a, 0, "pixel"), (float)Num(a, 1, "pixel"), 0, 0, Col(a, 2, "pixel", White)); return DynValue.Nil; });
        t["setpixel"] = t["pixel"]; t["drawpixel"] = t["pixel"];
        // circle(x, y, r, [fill], [outline])
        Fn(t, "circle", a =>
        {
            uint outline = Col(a, 4, "circle", 0);
            uint fill = Col(a, 3, "circle", 0);
            if (a.Count == 4 && fill != 0 && outline == 0) { outline = fill; fill = 0; } // gui.circle(x,y,r,color) = outline only (FCEUX)
            Add(OverlayKind.Circle, (float)Num(a, 0, "circle"), (float)Num(a, 1, "circle"), (float)Num(a, 2, "circle"), 0, fill, outline, (float)Num(a, 5, "circle", 1));
            return DynValue.Nil;
        });
        Fn(t, "opacity", a => { _opacity = (float)Math.Clamp(Num(a, 0, "opacity"), 0, 1); return DynValue.Nil; });
        Fn(t, "space", a =>
        {
            if (!a[0].IsNil())
                _space = Str(a, 0, "space").ToLowerInvariant() switch
                {
                    "nes" or "game" => OverlaySpace.Nes,
                    "screen" or "view" or "window" => OverlaySpace.Screen,
                    _ => throw new ScriptRuntimeException("gui.space: use \"nes\" or \"screen\""),
                };
            return DynValue.NewString(_space == OverlaySpace.Nes ? "nes" : "screen");
        });
        Fn(t, "persist", a => { _persist = a[0].IsNil() || a[0].CastToBool(); return DynValue.Nil; });
        Fn(t, "clear", a => { _draw.Clear(); return DynValue.Nil; });
        t["cleartext"] = t["clear"]; t["clearscreen"] = t["clear"];
        Fn(t, "parsecolor", a =>
        {
            if (!TryParseColor(a[0], out uint c)) throw new ScriptRuntimeException("unknown color");
            return D(c);
        });
        Fn(t, "getpixel", a =>
        {
            uint c = PicturePixel(Int(a, 0, "getpixel"), Int(a, 1, "getpixel"), "getpixel");
            return DynValue.NewTuple(D((c >> 16) & 255), D((c >> 8) & 255), D(c & 255));
        });
        Fn(t, "screenwidth", a => D(PictureWidth));
        Fn(t, "screenheight", a => D(PictureHeight));

        // graph(id, value, x, y, w, h, [min], [max], [color], [label])
        Fn(t, "graph", a => { GraphCall(a); return DynValue.Nil; });
        Fn(t, "graphreset", a => { if (a[0].IsNil()) _graphs.Clear(); else _graphs.Remove(Str(a, 0, "graphreset")); return DynValue.Nil; });
        RegisterMargins(t); // LuaHost.Margins.cs: gui.margin, gui.reserve
    }

    void Box(CallbackArguments a, string fn, bool _)
    {
        float x1 = (float)Num(a, 0, fn), y1 = (float)Num(a, 1, fn), x2 = (float)Num(a, 2, fn), y2 = (float)Num(a, 3, fn);
        uint fill = Col(a, 4, fn, 0), outline = a[5].IsNil() ? ApplyOpacity(a[4].IsNil() ? 0xFFFFFFFF : (fill | 0xFF000000)) : Col(a, 5, fn, 0);
        if (a[4].IsNil() && a[5].IsNil()) { fill = 0; outline = ApplyOpacity(0xFFFFFFFF); }
        Add(OverlayKind.Rect, x1, y1, x2, y2, fill, outline, (float)Num(a, 6, fn, 1));
    }

    void GraphCall(CallbackArguments a)
    {
        const string fn = "graph";
        string id = Str(a, 0, fn);
        float value = (float)Num(a, 1, fn);
        float x = (float)Num(a, 2, fn), y = (float)Num(a, 3, fn), w = (float)Num(a, 4, fn), h = (float)Num(a, 5, fn);
        float min = (float)Num(a, 6, fn, 0), max = (float)Num(a, 7, fn, 255);
        uint color = Col(a, 8, fn, 0xFF40FF40);
        string? label = a[9].IsNil() ? null : Str(a, 9, fn);
        if (w < 2 || h < 2) throw new ScriptRuntimeException("graph: width and height must be at least 2");
        if (max <= min) max = min + 1;
        int n = Math.Clamp((int)w, 2, 2000);
        if (!_graphs.TryGetValue(id, out var gr)) _graphs[id] = gr = new Graph();
        if (gr.Data.Length != n) { var nd = new float[n]; int keep = Math.Min(gr.Count, n); Array.Copy(gr.Data, gr.Count - keep, nd, 0, keep); gr.Data = nd; gr.Count = keep; }
        if (gr.LastFrame == _frameIndex && gr.Count > 0) gr.Data[gr.Count - 1] = value;
        else
        {
            if (gr.Count == n) { Array.Copy(gr.Data, 1, gr.Data, 0, n - 1); gr.Count--; }
            gr.Data[gr.Count++] = value;
        }
        gr.LastFrame = _frameIndex;

        Add(OverlayKind.Rect, x, y, x + w - 1, y + h - 1, ApplyOpacity(0xB0000000), ApplyOpacity(0x90FFFFFF));
        if (min < 0 && max > 0)
        {
            float zy = y + (h - 1) * (1 - (0 - min) / (max - min));
            Add(OverlayKind.Line, x + 1, zy, x + w - 2, zy, ApplyOpacity(0x60FFFFFF), 0, 1);
        }
        float Y(float v) => y + 1 + (h - 3) * (1 - Math.Clamp((v - min) / (max - min), 0, 1));
        float step = (w - 2) / Math.Max(1, n - 1);
        for (int i = 1; i < gr.Count; i++)
            Add(OverlayKind.Line, x + 1 + (i - 1) * step, Y(gr.Data[i - 1]), x + 1 + i * step, Y(gr.Data[i]), color, 0, 1);
        string txt = (label != null ? label + " " : "") + value.ToString("0.##", CultureInfo.InvariantCulture);
        Add(OverlayKind.Text, x + 2, y + 2, 0, 0, color, ApplyOpacity(0xFF000000), 1, txt);
    }
}
