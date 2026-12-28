using MoonSharp.Interpreter;
using NesCore.Systems;

namespace NesCore.Scripting;

// The Mesen / Mesen 2 functions that need more than memory and drawing: execution control through the debugger (stop, resume,
// step, execute, breakExecution, rewind, codeBreak), keyboard / mouse, labels and address conversion, access counters, CDL,
// cheats, the script data folder, setPpuState, spriteZeroHit and PPU memory callbacks. Everything here installs its hooks only
// while a script uses it; with no script (or a script that does not call these) the emulator runs exactly as before.
public sealed partial class LuaHost
{
    /// <summary>emu.stop(exitCode) was called: the code (null otherwise). Frontends may show it; Mesen's test runner exits with it.</summary>
    public int? ExitCode { get; private set; }
    bool _stopRequested;
    const string StopTag = "emu.stop";

    // debugger
    int _dbgAcquires; // AcquireDebugger calls to balance with ReleaseDebugger
    bool _dbgAcquired, _dbgAttachedByUs, _luaBreakPending, _luaBroke, _cdlStarted;
    readonly List<DynValue> _onCodeBreak = new(), _onSprite0 = new();
    int _pendingRewind;

    // labels when no debugger is attached
    Symbols? _ownSymbols;
    Cartridge? _ownSymbolsCart;

    // cheats added by the script (removed by clearCheats and when the script stops)
    readonly List<Cheat> _scriptCheats = new();

    // PPU memory callbacks ($2007 accesses)
    Hook[] _ppuRd = Array.Empty<Hook>(), _ppuWr = Array.Empty<Hook>();

    // drawing surface: 0 = console screen, 1 = script HUD (Mesen 2: drawn at scale x the console resolution)
    int _surface, _hudScale = 2;
    float SurfK => _surface == 1 ? 1f / _hudScale : 1f;

    // access counters: null = not counting (zero cost)
    sealed class CounterSet
    {
        public readonly long[] Read, Write, Exec, ReadStamp, WriteStamp, ExecStamp;
        public CounterSet(int n) { Read = new long[n]; Write = new long[n]; Exec = new long[n]; ReadStamp = new long[n]; WriteStamp = new long[n]; ExecStamp = new long[n]; }
    }
    sealed class Counters { public CounterSet Cpu = new(0x10000), Ram = new(0x800), Prg = new(1), Work = new(1); }
    Counters? _counters;
    int _insPc = -1, _insEnd = -1;
    static readonly bool[] AllExec = Enumerable.Repeat(true, 0x10000).ToArray();

    void ResetMesen2()
    {
        _stopRequested = false;
        _nes.DebugBreakHook = null;
        _nes.Ppu.Sprite0Hook = null;
        _nes.Ppu.VramHook = null;
        _onCodeBreak.Clear(); _onSprite0.Clear();
        _ppuRd = _ppuWr = Array.Empty<Hook>();
        _pendingRewind = 0;
        if (_cdlStarted && _nes.Debugger is { } d) d.StopCdl();
        _cdlStarted = false;
        if (_dbgAcquired)
        {
            _dbgAcquired = false;
            // a stop the script asked for (pending or reached, never resumed) is continued: nobody else may be watching
            if (_nes.Debugger is { } dd && (_luaBreakPending || (_luaBroke && dd.Broken))) dd.Continue();
            for (int i = 0; i < _dbgAcquires; i++) _env.ReleaseDebugger(_nes, _dbgAttachedByUs);
        }
        _luaBreakPending = _luaBroke = _dbgAttachedByUs = false;
        _dbgAcquires = 0;
        if (_scriptCheats.Count > 0) { foreach (var c in _scriptCheats) _nes.Cheats.Items.Remove(c); _nes.Cheats.Changed(); _scriptCheats.Clear(); }
        _counters = null; _insPc = _insEnd = -1;
        _surface = 0; _hudScale = 2;
        _ownSymbols = null; _ownSymbolsCart = null;
    }

    /// <summary>Things a script needs from its first frame (found in its source): access counting and the code/data logger.</summary>
    void PrepareMesen2(string code)
    {
        if (code.Contains("AccessCounters", StringComparison.Ordinal)) EnsureCounters();
        if (code.Contains("getCdlData", StringComparison.Ordinal) && _nes.IsLoaded) EnsureCdl();
    }

    /// <summary>emu.stop: ends the script once the running Lua code returns (called after every Lua entry point).</summary>
    bool StopIfRequested()
    {
        if (!_stopRequested || _script == null) return false;
        _stopRequested = false;
        Print($"emu.stop({ExitCode}): script ended, emulation stopped.");
        Stop(true);
        return true;
    }

    // ------------------------------------------------------------------ registration

    void RegisterMesen2(Table emu)
    {
        emu["stepType"] = StrictEnum("stepType", new[] { ("step", 0), ("stepOut", 1), ("stepOver", 2), ("cpuCycleStep", 3), ("ppuStep", 4),
            ("ppuScanline", 5), ("ppuFrame", 6), ("specificScanline", 7), ("runToNmi", 8), ("runToIrq", 9) },
            "step, stepOut, stepOver, cpuCycleStep, ppuStep, ppuScanline, ppuFrame, specificScanline, runToNmi, runToIrq (no stepBack)");
        emu["executeCountType"] = StrictEnum("executeCountType", new[] { ("cpuCycles", 0), ("ppuCycles", 1), ("cpuInstructions", 2) }, "cpuCycles, ppuCycles, cpuInstructions");
        emu["counterType"] = StrictEnum("counterType", new[] { ("readCount", 0), ("writeCount", 1), ("execCount", 2), ("lastReadClock", 3),
            ("lastWriteClock", 4), ("lastExecClock", 5) }, "readCount, writeCount, execCount, lastReadClock, lastWriteClock, lastExecClock");
        emu["counterMemType"] = StrictEnum("counterMemType", new[] { ("nesRam", MInternalRam), ("prgRom", MPrgRom), ("workRam", MWorkRam), ("videoRam", MPpu) },
            "nesRam, prgRom, workRam, videoRam");
        emu["cheatType"] = StrictEnum("cheatType", CheatTypes.Select(t => (t.Name, t.Value)),
            "cheat types: nesGameGenie, nesProActionRocky, nesCustom; " + string.Join(", ", CheatTypes.Skip(3).Select(t => t.Name)));

        // ---- execution control
        Fn(emu, "stop", a =>
        {
            ExitCode = Int(a, 0, "stop", 0);
            _stopRequested = true;
            _env.StopEmulation(ExitCode.Value);
            throw new ScriptRuntimeException(StopTag);
        });
        Fn(emu, "breakExecution", a =>
        {
            RequireLoaded("breakExecution");
            var d = AcquireDbg();
            LuaBreakRequested();
            d.RequestBreak();
            return DynValue.Nil;
        });
        Fn(emu, "resume", a =>
        {
            _luaBreakPending = _luaBroke = false;
            if (_nes.Debugger is { Broken: true } d) d.Continue();
            UpdateBreakHook();
            return DynValue.Nil;
        });
        Fn(emu, "step", a =>
        {
            // Mesen 2: emu.step(count, stepType, [cpuType])
            int count = Int(a, 0, "step");
            int type = Int(a, 1, "step", 0);
            if (count <= 0) throw new ScriptRuntimeException("emu.step: count must be >= 1");
            RequireLoaded("step");
            var d = AcquireDbg();
            LuaBreakRequested();
            switch (type)
            {
                case 0: d.StepCount(StepUnit.Instructions, count); break;
                case 1: d.StepOut(); break;
                case 2: d.StepOver(); break;
                case 3: d.StepCount(StepUnit.CpuCycles, count); break;
                case 4: d.StepCount(StepUnit.PpuDots, count); break;
                case 5: d.StepCount(StepUnit.Scanlines, count); break;
                case 6: d.StepCount(StepUnit.Frames, count); break;
                case 7: d.StepCount(StepUnit.SpecificScanline, count); break;
                case 8: d.StepCount(StepUnit.RunToNmi, 1); break;
                case 9: d.StepCount(StepUnit.RunToIrq, 1); break;
                default: throw new ScriptRuntimeException("emu.step: invalid step type " + type);
            }
            return DynValue.Nil;
        });
        Fn(emu, "execute", a =>
        {
            // Mesen 0.9: emu.execute(count, executeCountType) runs that many cycles / instructions, then breaks
            int count = Int(a, 0, "execute");
            int type = Int(a, 1, "execute", 2);
            if (count <= 0) throw new ScriptRuntimeException("emu.execute: count must be >= 1");
            RequireLoaded("execute");
            var unit = type switch
            {
                0 => StepUnit.CpuCycles, 1 => StepUnit.PpuDots, 2 => StepUnit.Instructions,
                _ => throw new ScriptRuntimeException("emu.execute: invalid count type " + type),
            };
            var d = AcquireDbg();
            LuaBreakRequested();
            d.StepCount(unit, count);
            return DynValue.Nil;
        });
        Fn(emu, "rewind", a =>
        {
            int sec = Int(a, 0, "rewind");
            if (sec <= 0) throw new ScriptRuntimeException("emu.rewind: seconds must be >= 1");
            RequireWritable("emu.rewind");
            if (_inBus) { _pendingRewind = sec; return DynValue.Nil; } // memory callback: at the end of the frame
            if (_env.Rewind(sec) is { } why) throw new ScriptRuntimeException("emu.rewind: " + why);
            return DynValue.Nil;
        });

        // ---- input
        Fn(emu, "isKeyPressed", a =>
        {
            string name = Str(a, 0, "isKeyPressed");
            int vk = MesenKeys.Lookup(name);
            if (vk == 0) throw new ScriptRuntimeException("emu.isKeyPressed: invalid key name '" + name + "'");
            return B(_env.IsKeyDown(vk));
        });
        Fn(emu, "getMouseState", a =>
        {
            var m = _env.Mouse;
            var t = NewTable();
            t["x"] = D(m.X); t["y"] = D(m.Y);
            t["relativeX"] = D(m.X < 0 ? -1 : m.X / (double)Ppu.Width); t["relativeY"] = D(m.Y < 0 ? -1 : m.Y / (double)Ppu.Height);
            t["left"] = B(m.Left); t["middle"] = B(m.Middle); t["right"] = B(m.Right);
            return DynValue.NewTable(t);
        });

        // ---- debug info
        Fn(emu, "getLabelAddress", a =>
        {
            string label = Str(a, 0, "getLabelAddress");
            if (label.Length == 0) throw new ScriptRuntimeException("emu.getLabelAddress: label cannot be empty");
            var syms = _nes.Debugger?.Symbols ?? OwnSymbols();
            var s = syms?.FindByName(label) ?? syms?.FindByName(label + "+0");
            if (s == null) return DynValue.Nil;
            if (s.PrgOffset >= 0) return AddrTable(s.PrgOffset, MPrgRom, s.Address);
            var abs = ToAbsolute(s.Address);
            return abs is { } x ? AddrTable(x.Off, x.Type, s.Address) : AddrTable(s.Address, MCpu, s.Address);
        });
        Fn(emu, "convertAddress", a => ConvertAddress(a, "convertAddress"));
        Fn(emu, "getAddressInfo", a => ConvertAddress(a, "getAddressInfo"));
        Fn(emu, "getPrgRomOffset", a => D(_nes.IsLoaded && Int(a, 0, "getPrgRomOffset") is var ad and >= 0 and <= 0xFFFF ? _nes.Mapper.CpuToPrgOffset((ushort)ad) : -1));
        Fn(emu, "getChrRomOffset", a => D(_nes.IsLoaded && Int(a, 0, "getChrRomOffset") is var ad and >= 0 and < 0x2000 ? _nes.Mapper.PpuToChrOffset((ushort)ad) : -1));
        Fn(emu, "getAccessCounters", a => GetAccessCounters(a));
        Fn(emu, "resetAccessCounters", a => { if (_counters == null) EnsureCounters(); else _counters = NewCounters(); return DynValue.Nil; });
        Fn(emu, "getCdlData", a =>
        {
            int mt = Int(a, 0, "getCdlData") & 0xFF;
            RequireLoaded("getCdlData");
            var cdl = EnsureCdl();
            byte[]? src = mt == MPrgRom ? cdl.Prg : mt == MChrRom && _nes.Cart is { ChrIsRam: false } ? cdl.Chr : null;
            if (src == null) throw new ScriptRuntimeException("emu.getCdlData: this memory type does not support CDL data (prgRom and chrRom do)");
            var t = NewTable();
            for (int i = 0; i < src.Length; i++) t.Set(D(i), D(src[i]));
            return DynValue.NewTable(t);
        });

        // ---- cheats
        Fn(emu, "addCheat", a =>
        {
            RequireWritable("emu.addCheat");
            string code; int type;
            if (a[0].Type == DataType.Number && a.Count >= 2) { type = Int(a, 0, "addCheat"); code = Str(a, 1, "addCheat"); } // Mesen 2: (cheatType, code)
            else { code = Str(a, 0, "addCheat"); type = Int(a, 1, "addCheat", -1); }                                          // Mesen 0.9: (code)
            var c = (OnNes ? ParseMesenCheat(code.Trim(), type) : ParseCoreCheat(code.Trim(), type))
                ?? throw new ScriptRuntimeException("emu.addCheat: invalid cheat code '" + code + "'");
            c.Description = "Lua script" + (ScriptName != null ? " (" + ScriptName + ")" : "");
            c.Transient = true;
            _nes.Cheats.Items.Add(c);
            _nes.Cheats.Changed();
            _scriptCheats.Add(c);
            return DynValue.Nil;
        });
        Fn(emu, "clearCheats", a =>
        {
            foreach (var c in _scriptCheats) _nes.Cheats.Items.Remove(c);
            _scriptCheats.Clear();
            _nes.Cheats.Changed();
            return DynValue.Nil;
        });

        // ---- files
        Fn(emu, "getScriptDataFolder", a =>
        {
            string? root = _env.DataFolder;
            if (string.IsNullOrEmpty(root)) return DynValue.NewString("");
            string name = Path.GetFileNameWithoutExtension(ScriptName ?? "script");
            foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
            if (name.Length == 0) name = "script";
            string dir = Path.Combine(root, "LuaScriptData", name);
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex) { throw new ScriptRuntimeException("emu.getScriptDataFolder: " + ex.Message); }
            return DynValue.NewString(dir);
        });

        // ---- PPU state
        Fn(emu, "setPpuState", a =>
        {
            var t = a[0].Type == DataType.Table ? a[0].Table : throw BadArg(0, "setPpuState", "table", a[0]);
            RequireWritable("emu.setPpuState");
            SetPpuState(k => NumOrBool(t.Get(k)) ?? (t.Get("state").Type == DataType.Table ? NumOrBool(t.Get("state").Table.Get(k)) : null)
                              ?? NumOrBool(t.Get("ppu." + k)));
            return DynValue.Nil;
        });
    }

    void RequireLoaded(string fn)
    {
        if (!_nes.IsLoaded) throw new ScriptRuntimeException("emu." + fn + ": no ROM loaded");
    }

    // ------------------------------------------------------------------ debugger / execution control

    Debugger AcquireDbg()
    {
        if (!_dbgAcquired || _nes.Debugger == null)
        {
            _dbgAttachedByUs |= _nes.Debugger == null;
            _env.AcquireDebugger(_nes);
            _dbgAcquired = true;
            _dbgAcquires++;
        }
        return _nes.Debugger!;
    }

    void LuaBreakRequested()
    {
        _luaBreakPending = true;
        UpdateBreakHook();
    }

    void UpdateBreakHook() => _nes.DebugBreakHook = _script != null && (_onCodeBreak.Count > 0 || _luaBreakPending) ? OnDebugBreak : null;

    /// <summary>The debugger stopped (any reason): codeBreak callbacks, which may resume it (emu.resume / emu.step).</summary>
    void OnDebugBreak()
    {
        if (_script == null) return;
        bool ours = _luaBreakPending;
        _luaBreakPending = false;
        if (ours) _luaBroke = true;
        foreach (var f in _onCodeBreak.ToArray()) { if (_script == null) break; CallFn(f); }
        if (_script != null) Publish();
        UpdateBreakHook();
        if (ours && _nes.Debugger is { Broken: true } && !_luaBreakPending) _env.ScriptBreak();
    }

    /// <summary>Runs at the end of AfterFrame: a rewind requested from a memory callback.</summary>
    void ApplyPendingRewind()
    {
        if (_pendingRewind <= 0 || _script == null) return;
        int s = _pendingRewind; _pendingRewind = 0;
        if (_env.Rewind(s) is { } why) Print("emu.rewind: " + why);
    }

    // ------------------------------------------------------------------ events: spriteZeroHit

    void UpdateSprite0Hook() => _nes.Ppu.Sprite0Hook = _onSprite0.Count > 0 ? OnSprite0 : null;

    void OnSprite0()
    {
        if (_script == null || _inBus || !Running || _env.NetplayActive) return;
        _inBus = true;
        try { foreach (var f in _onSprite0.ToArray()) { if (_script == null || !CallFn(f)) break; } }
        finally { _inBus = false; }
    }

    // ------------------------------------------------------------------ PPU memory callbacks

    void RebuildPpuHooks() => _nes.Ppu.VramHook = _ppuRd.Length > 0 || _ppuWr.Length > 0 ? OnVram : null;

    void OnVram(ushort addr, byte value, bool write)
    {
        if (_script == null || _inBus || !Running || _env.NetplayActive) return;
        var list = write ? _ppuWr : _ppuRd;
        _inBus = true;
        try
        {
            foreach (var h in list)
            {
                if (addr < h.Lo || addr > h.Hi) continue;
                if (!CallFn(h.Fn, false, D(addr - h.Offset), D(value))) break;
            }
        }
        finally { _inBus = false; }
    }

    int AddPpuMemory(DynValue f, bool write, int lo, int hi, int memType)
    {
        int offset = memType switch
        {
            MPpu or MChrRom or MChrRam => 0,
            MNametable => 0x2000,
            MPalette => 0x3F00,
            _ => throw new ScriptRuntimeException("emu.addMemoryCallback: PPU callbacks take PPU memory, CHR, nametable or palette addresses"),
        };
        lo = Math.Clamp(lo + offset, 0, 0x3FFF); hi = Math.Clamp(hi + offset, lo, 0x3FFF);
        var h = new Hook { Lo = (ushort)lo, Hi = (ushort)hi, Fn = f, Style = HookStyle.Mesen, Offset = offset };
        if (write) _ppuWr = _ppuWr.Append(h).ToArray(); else _ppuRd = _ppuRd.Append(h).ToArray();
        RebuildPpuHooks();
        return MesenRef(() =>
        {
            _ppuRd = _ppuRd.Where(x => x != h).ToArray(); _ppuWr = _ppuWr.Where(x => x != h).ToArray();
            RebuildPpuHooks();
        });
    }

    // ------------------------------------------------------------------ labels / address conversion

    Symbols? OwnSymbols()
    {
        var cart = _nes.Cart;
        if (cart == null || string.IsNullOrEmpty(cart.Path)) return null;
        if (_ownSymbols == null || _ownSymbolsCart != cart)
        {
            _ownSymbols = new Symbols(_nes);
            _ownSymbolsCart = cart;
            try { _ownSymbols.LoadForRom(cart.Path); } catch { }
        }
        return _ownSymbols;
    }

    /// <summary>CPU address -> (offset, memory type) of the memory it reaches now: internal RAM, PRG RAM (work / save RAM) or PRG ROM.</summary>
    (int Off, int Type)? ToAbsolute(int addr)
    {
        if (!_nes.IsLoaded || (uint)addr > 0xFFFF) return null;
        if (addr < 0x2000) return (addr & 0x7FF, MInternalRam);
        if (addr is >= 0x6000 and < 0x8000)
        {
            int n = _nes.Mapper.SaveRam.Length;
            if (n == 0 || _nes.Cart is not { HasPrgRam: true }) return null;
            return ((addr - 0x6000) % n, _nes.Cart.HasBattery ? MSaveRam : MWorkRam);
        }
        if (addr >= 0x8000)
        {
            int off = _nes.Mapper.CpuToPrgOffset((ushort)addr);
            return off >= 0 ? (off, MPrgRom) : null;
        }
        return null;
    }

    /// <summary>Offset in internal RAM / PRG RAM / PRG ROM -> the CPU address that currently reaches it, or -1.</summary>
    int ToRelative(int off, int type)
    {
        if (!_nes.IsLoaded) return -1;
        switch (type)
        {
            case MInternalRam: return off is >= 0 and < 0x800 ? off : -1;
            case MWorkRam: case MSaveRam: return _nes.Cart is { HasPrgRam: true } && off >= 0 && off < Math.Min(0x2000, _nes.Mapper.SaveRam.Length) ? 0x6000 + off : -1;
            case MPrgRom:
                for (int a = 0x8000; a <= 0xFFFF; a++) if (_nes.Mapper.CpuToPrgOffset((ushort)a) == off) return a;
                return -1;
            case MChrRom:
                for (int a = 0; a < 0x2000; a++) if (_nes.Mapper.PpuToChrOffset((ushort)a) == off) return a;
                return -1;
        }
        return -1;
    }

    /// <summary>Mesen 2 address table {address, memType}; also usable as a number (Mesen 0.9 returned the CPU address).</summary>
    DynValue AddrTable(int address, int memType, int cpuAddr)
    {
        var t = NewTable();
        t["address"] = D(address); t["memType"] = D(memType);
        if (cpuAddr >= 0)
        {
            var mt = NewTable();
            mt["__nesaddr"] = D(cpuAddr);
            static double N(DynValue v) => v.Type == DataType.Table && v.Table.MetaTable?.RawGet("__nesaddr") is { Type: DataType.Number } n ? n.Number : v.CastToNumber() ?? double.NaN;
            mt["__add"] = DynValue.NewCallback((c, a) => D(N(a[0]) + N(a[1])));
            mt["__sub"] = DynValue.NewCallback((c, a) => D(N(a[0]) - N(a[1])));
            mt["__eq"] = DynValue.NewCallback((c, a) => B(N(a[0]) == N(a[1])));
            mt["__lt"] = DynValue.NewCallback((c, a) => B(N(a[0]) < N(a[1])));
            mt["__le"] = DynValue.NewCallback((c, a) => B(N(a[0]) <= N(a[1])));
            mt["__concat"] = DynValue.NewCallback((c, a) => DynValue.NewString((a[0].Type == DataType.Table ? N(a[0]).ToString(System.Globalization.CultureInfo.InvariantCulture) : a[0].ToPrintString()) + (a[1].Type == DataType.Table ? N(a[1]).ToString(System.Globalization.CultureInfo.InvariantCulture) : a[1].ToPrintString())));
            mt["__tostring"] = DynValue.NewCallback((c, a) => DynValue.NewString(cpuAddr.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            t.MetaTable = mt;
        }
        return DynValue.NewTable(t);
    }

    DynValue ConvertAddress(CallbackArguments a, string fn)
    {
        int addr = Int(a, 0, fn);
        int mt = a[1].IsNil() ? MCpu : Int(a, 1, fn) & 0xFF;
        if ((uint)mt >= (uint)_mDomains.Length) throw new ScriptRuntimeException($"emu.{fn}: invalid memory type {mt}");
        if (addr < 0 || addr >= Math.Max(1, _mDomains[mt].Size)) throw new ScriptRuntimeException($"emu.{fn}: address is out of range");
        switch (mt)
        {
            case MCpu:
            {
                var abs = ToAbsolute(addr);
                return abs is { } x ? AddrTable(x.Off, x.Type, addr) : DynValue.Nil;
            }
            case MPpu:
            {
                int off = _nes.IsLoaded && addr < 0x2000 ? _nes.Mapper.PpuToChrOffset((ushort)addr) : -1;
                return off >= 0 ? AddrTable(off, MChrRom, -1) : DynValue.Nil;
            }
            case MChrRom:
            {
                int rel = ToRelative(addr, mt);
                return rel >= 0 ? AddrTable(rel, MPpu, -1) : DynValue.Nil;
            }
            default:
            {
                int rel = ToRelative(addr, mt);
                return rel >= 0 ? AddrTable(rel, MCpu, rel) : DynValue.Nil;
            }
        }
    }

    // ------------------------------------------------------------------ access counters

    Counters NewCounters()
    {
        var c = new Counters();
        if (_nes.IsLoaded)
        {
            c.Prg = new CounterSet(Math.Max(1, _nes.Cart?.Prg.Length ?? 1));
            c.Work = new CounterSet(Math.Max(1, _nes.Mapper.SaveRam.Length));
        }
        return c;
    }

    void EnsureCounters()
    {
        if (_counters != null) return;
        _counters = NewCounters();
        UpdateHooks();
    }

    (CounterSet Set, int Off) CounterFor(int addr)
    {
        var c = _counters!;
        if (addr < 0x2000) return (c.Ram, addr & 0x7FF);
        if (addr is >= 0x6000 and < 0x8000 && _nes.Cart is { HasPrgRam: true } && c.Work.Read.Length > 1) return (c.Work, (addr - 0x6000) % c.Work.Read.Length);
        if (addr >= 0x8000 && _nes.IsLoaded)
        {
            int off = _nes.Mapper.CpuToPrgOffset((ushort)addr);
            if ((uint)off < (uint)c.Prg.Read.Length) return (c.Prg, off);
        }
        return (c.Cpu, addr & 0xFFFF);
    }

    void CountAccess(ushort addr, bool write)
    {
        if (!write && addr >= _insPc && addr < _insEnd) return; // opcode / operand fetch: counted as execution
        var (s, o) = CounterFor(addr);
        long now = _nes.MasterClock;
        if (write) { s.Write[o]++; s.WriteStamp[o] = now; }
        else { s.Read[o]++; s.ReadStamp[o] = now; }
    }

    void CountExec(ushort pc)
    {
        int len = Disassembler.Length(_nes.Peek(pc));
        long now = _nes.MasterClock;
        for (int i = 0; i < len; i++)
        {
            var (s, o) = CounterFor((pc + i) & 0xFFFF);
            s.Exec[o]++; s.ExecStamp[o] = now;
        }
        _insPc = pc; _insEnd = pc + len;
    }

    DynValue GetAccessCounters(CallbackArguments a)
    {
        // Mesen 2: emu.getAccessCounters(memType, counterType); 0-based table with one entry per byte
        int mt = Int(a, 0, "getAccessCounters") & 0xFF, ct = Int(a, 1, "getAccessCounters", 0);
        if ((uint)mt >= (uint)_mDomains.Length) throw new ScriptRuntimeException("emu.getAccessCounters: invalid memory type " + mt);
        if ((uint)ct > 5) throw new ScriptRuntimeException("emu.getAccessCounters: invalid counter type " + ct);
        EnsureCounters();
        static long[] Pick(CounterSet s, int ct) => ct switch { 0 => s.Read, 1 => s.Write, 2 => s.Exec, 3 => s.ReadStamp, 4 => s.WriteStamp, _ => s.ExecStamp };
        var c = _counters!;
        var t = NewTable();
        int size = _mDomains[mt].Size;
        switch (mt)
        {
            case MCpu:
                for (int i = 0; i < 0x10000; i++) { var (s, o) = CounterFor(i); t.Set(D(i), D(Pick(s, ct)[o])); }
                break;
            case MInternalRam: { var arr = Pick(c.Ram, ct); for (int i = 0; i < 0x800; i++) t.Set(D(i), D(arr[i])); break; }
            case MPrgRom: { var arr = Pick(c.Prg, ct); for (int i = 0; i < size; i++) t.Set(D(i), D(i < arr.Length ? arr[i] : 0)); break; }
            case MWorkRam: case MSaveRam: { var arr = Pick(c.Work, ct); for (int i = 0; i < size; i++) t.Set(D(i), D(i < arr.Length ? arr[i] : 0)); break; }
            default: for (int i = 0; i < size; i++) t.Set(D(i), D(0)); break; // PPU-side memory is not counted
        }
        return DynValue.NewTable(t);
    }

    // ------------------------------------------------------------------ CDL

    Cdl EnsureCdl()
    {
        var d = AcquireDbg();
        if (d.Cdl == null || !d.CdlLogging) { d.StartCdl(); _cdlStarted = true; }
        return d.Cdl!;
    }

    // ------------------------------------------------------------------ cheats

    /// <summary>emu.cheatType: Mesen's three NES types, then BeamRacer's own for the other systems (each names the devices of one
    /// system family; the code's own shape picks the format, as in the Cheats window).</summary>
    static readonly (string Name, int Value, CheatFamily Family)[] CheatTypes =
    [
        ("nesGameGenie", 0, CheatFamily.Nes), ("nesProActionRocky", 1, CheatFamily.Nes), ("nesCustom", 2, CheatFamily.Nes),
        ("gbGameGenie", 10, CheatFamily.GameBoy), ("gbGameShark", 11, CheatFamily.GameBoy),
        ("snesGameGenie", 12, CheatFamily.SuperNes), ("snesProActionReplay", 13, CheatFamily.SuperNes),
        ("gbaCodeBreaker", 14, CheatFamily.GameBoyAdvance), ("gbaGameShark", 15, CheatFamily.GameBoyAdvance),
        ("genesisGameGenie", 16, CheatFamily.MegaDrive), ("genesisProActionReplay", 17, CheatFamily.MegaDrive),
        ("smsGameGenie", 18, CheatFamily.Sms), ("smsProActionReplay", 19, CheatFamily.Sms),
        ("custom", 20, CheatFamily.Raw),
    ];

    /// <summary>A code of the running system other than the NES: type -1 (none given) or a type of its family, or
    /// <c>custom</c> (the raw ADDR=VV / ADDR:VV forms, on every system).</summary>
    Cheat? ParseCoreCheat(string code, int type)
    {
        var sys = Core.System;
        if (type >= 0)
        {
            int i = Array.FindIndex(CheatTypes, t => t.Value == type);
            if (i < 0) throw new ScriptRuntimeException("emu.addCheat: invalid cheat type " + type);
            var fam = CheatTypes[i].Family;
            if (fam == CheatFamily.Raw && code.IndexOfAny([':', '=']) < 0) return null;
            if (fam != CheatFamily.Raw && fam != CheatCodes.FamilyOf(sys))
                throw new ScriptRuntimeException($"emu.addCheat: {CheatTypes[i].Name} codes are not for the {ConsoleSystems.Name(sys)}");
        }
        return CheatCodes.TryParse(sys, code, out var c, out _) ? c : null;
    }

    /// <summary>Mesen cheat code -> our cheat: type 0 Game Genie, 1 Pro Action Rocky, 2 custom "AAAA:VV[:CC]", -1 = guess.</summary>
    static Cheat? ParseMesenCheat(string code, int type)
    {
        string? text = null;
        switch (type)
        {
            case 0: if ((code.Length == 6 || code.Length == 8) && code.All(char.IsLetter)) text = code; break;
            case 1: if (CheatSet.TryDecodeProActionRocky(code, out var raw)) text = raw; break;
            case 2:
            {
                var p = code.Split(':');
                if (p.Length is 2 or 3 && p[0].Length == 4 && p.Skip(1).All(x => x.Length == 2)
                    && int.TryParse(p[0], System.Globalization.NumberStyles.HexNumber, null, out int ad)
                    && int.TryParse(p[1], System.Globalization.NumberStyles.HexNumber, null, out int v))
                {
                    int cmp = p.Length == 3 && int.TryParse(p[2], System.Globalization.NumberStyles.HexNumber, null, out int cc) ? cc : -1;
                    text = ad >= 0x8000 ? (cmp >= 0 ? $"{ad:X4}?{cmp:X2}:{v:X2}" : $"{ad:X4}:{v:X2}") : $"{ad:X4}={v:X2}";
                }
                break;
            }
            case -1:
                if (code.Length == 8 && code.All(Uri.IsHexDigit) && CheatSet.TryDecodeProActionRocky(code, out var par)) text = par;
                else text = code;
                break;
            default: throw new ScriptRuntimeException("emu.addCheat: invalid cheat type " + type + " (NES: emu.cheatType.nesGameGenie, nesProActionRocky, nesCustom)");
        }
        return text != null && CheatSet.TryParse(text, out var c, out _) ? c : null;
    }

    // ------------------------------------------------------------------ PPU state

    static double? NumOrBool(DynValue v) => v.Type == DataType.Boolean ? (v.Boolean ? 1 : 0) : v.CastToNumber();

    void SetPpuState(Func<string, double?> get)
    {
        var p = _nes.Ppu;
        if (get("control") is double ctrl) p.Ctrl = (byte)ctrl;
        if (get("mask") is double mask) p.SetMaskRaw((byte)mask);
        if (get("status") is double st) p.Status = (byte)(((byte)st & 0xE0) | (p.Status & 0x1F));
        if ((get("videoRamAddr") ?? get("v")) is double v) p.V = (ushort)((int)v & 0x7FFF);
        if ((get("tmpVideoRamAddr") ?? get("t")) is double t) p.T = (ushort)((int)t & 0x7FFF);
        if ((get("xScroll") ?? get("fineX")) is double fx) p.FineX = (byte)((int)fx & 7);
        if (get("writeToggle") is double w) p.W = w != 0;
        if (get("spriteRamAddr") is double oa) p.OamAddr = (byte)oa;
    }
}
