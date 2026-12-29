using MoonSharp.Interpreter;
using NesCore.Systems;

namespace NesCore.Scripting;

// Lua on every system. The running console comes from LuaEnvironment.Core (the NES when the host gives none). On another system:
// memory.* and the BizHawk domains are the core's memory spaces (IConsoleCore.Memory), joypad.* uses the system's own button names
// (input.layout()), savestates are the core's own, gui.* draws in the core's picture pixels, and the NES-only functions (ppu.*,
// oam.*, the 6502 registers, the Mesen API's NES parts) raise "only on the NES". Bus hooks (registerwrite / read / exec) need a
// core that offers them (IScriptHookCore); elsewhere they raise "not on this system". A script stops when the system changes.
public sealed partial class LuaHost
{
    ConsoleSystem _system = ConsoleSystem.Nes;
    /// <summary>Core picture pixels to overlay (front buffer) pixels: below 1 where the host narrows the picture (Mega Drive H40, hi-res).</summary>
    float _picSx = 1, _picSy = 1;
    /// <summary>joypad.set overrides for the next frame on another system: button mask and values per port.</summary>
    readonly uint[] _corePadMask = new uint[8], _corePadBits = new uint[8];
    bool _corePadSet;
    long _ownFrames;

    /// <summary>The console the script runs on.</summary>
    IConsoleCore Core => _env.Core ?? _nes;
    /// <summary>The script runs on the NES (the NES-only API works).</summary>
    bool OnNes => Core is Nes;
    /// <summary>The system the running script was started on (it is stopped when another system's game takes over).</summary>
    public ConsoleSystem ScriptSystem => _system;

    /// <summary>Frames since power on: the NES's PPU frame counter, a cartridge core's own, else frames this script has seen.</summary>
    long CoreFrameCount() => Core switch
    {
        Nes n => n.Ppu.FrameCount,
        ICartridgeCore c => c.FrameCount,
        _ => _ownFrames,
    };

    int PictureWidth => OnNes ? Ppu.Width : Core.FrameWidth;
    int PictureHeight => OnNes ? Ppu.Height : Core.FrameHeight;

    /// <summary>A pixel of the core's last picture (0xAARRGGBB), in its own pixels.</summary>
    uint PicturePixel(int x, int y, string fn)
    {
        if (OnNes)
        {
            if ((uint)x >= Ppu.Width || (uint)y >= Ppu.Height) throw new ScriptRuntimeException(fn + ": coordinates out of range");
            return _nes.Ppu.FrameBuffer[y * Ppu.Width + x];
        }
        var c = Core;
        int w = c.FrameWidth, h = c.FrameHeight;
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) throw new ScriptRuntimeException(fn + ": coordinates out of range");
        var fb = c.FrameBuffer;
        int i = y * w + x;
        return i < fb.Length ? fb[i] : 0;
    }

    /// <summary>Called at Start: the system, the picture scale and (off the NES) the NES-only functions replaced.</summary>
    void PrepareSystem(Table g)
    {
        _system = Core.System;
        _ownFrames = 0;
        ClearCorePads();
        UpdatePictureScale();
        if (!OnNes) RestrictToSystem(g);
    }

    void ClearCorePads()
    {
        Array.Clear(_corePadMask); Array.Clear(_corePadBits); _corePadSet = false;
    }

    /// <summary>The host shows a Super NES or wide picture (Mega Drive, PC Engine, computers) at 256 front pixels across and an
    /// interlaced one at half height (EmulatorHost.CoreSource); the overlay is drawn in those front pixels.</summary>
    void UpdatePictureScale()
    {
        _picSx = _picSy = 1;
        if (OnNes) return;
        var c = Core;
        int w = c.FrameWidth, h = c.FrameHeight;
        if (w <= 0 || h <= 0) return;
        if (c.System == ConsoleSystem.SuperNes || RomFiles.HasWidePicture(c.System) || (c is PluginConsoleCore && (w > Ppu.Width || h > Ppu.Height)))
        {
            _picSx = Ppu.Width / (float)w;
            _picSy = h > Ppu.Height ? 0.5f : 1;
        }
    }

    /// <summary>True (and the script stopped) when another system's game is running than the one the script started on.</summary>
    bool StopIfSystemChanged()
    {
        if (_script == null || Core.System == _system) return false;
        string from = ConsoleSystems.Name(_system), to = ConsoleSystems.Name(Core.System);
        Print($"The system changed ({from} to {to}): the script was written for {from}.");
        Stop(true);
        return true;
    }

    /// <summary>The host is about to load a game of <paramref name="next"/> (under the emulation lock): a script written for
    /// another system stops; one for the same system carries on with the new game (its memory domains are found again).</summary>
    public void GameLoading(ConsoleSystem next)
    {
        if (_script == null) { Stop(); return; }
        if (next != _system)
        {
            Print($"A {ConsoleSystems.Name(next)} game was loaded: the script was written for {ConsoleSystems.Name(_system)}.");
            Stop(true);
            return;
        }
        RefreshDomainsLater();
        ClearCorePads();
    }

    /// <summary>Overlay commands in picture pixels, moved into front pixels where the host narrows the picture.</summary>
    void ScaleToFront(OverlayCmd[] cmds)
    {
        if (_picSx == 1 && _picSy == 1) return;
        for (int i = 0; i < cmds.Length; i++)
        {
            ref var c = ref cmds[i];
            if (c.Space != OverlaySpace.Nes) continue;
            c.X1 *= _picSx; c.Y1 *= _picSy;
            if (c.Kind == OverlayKind.Circle) c.X2 *= Math.Min(_picSx, _picSy);
            else if (c.Kind is OverlayKind.Rect or OverlayKind.Line) { c.X2 *= _picSx; c.Y2 *= _picSy; }
            else if (c.Kind == OverlayKind.Image) { c.X2 *= _picSx; c.Y2 *= _picSy; }
            else if (c.Kind == OverlayKind.Text && c.Font == 2) c.Size *= _picSy; // smooth text's em is in picture pixels
        }
    }

    // ------------------------------------------------------------------ the NES-only API

    /// <summary>Tables that are the NES's own: every function in them raises "only on the NES" on another system.</summary>
    static readonly string[] NesTables = ["ppu", "oam", "debugger", "zapper", "sound", "rom", "barcode"];

    /// <summary>NES-only functions in shared tables.</summary>
    static readonly (string Table, string Name)[] NesFunctions =
    [
        ("emu", "getregisters"), ("emu", "totalexecutedcycles"), ("emu", "lagcount"), ("emu", "setlagflag"), ("emu", "setislagged"),
        ("memory", "getregister"), ("memory", "setregister"),
    ];

    /// <summary>Mesen API functions that work on every system (drawing, log, keys and mouse, the data folder); the rest of
    /// the Mesen API (emu.* with camelCase names) reads NES memory types, the 6502 and the NES PPU.</summary>
    static readonly HashSet<string> MesenGeneric = new(StringComparer.Ordinal)
    {
        "drawString", "drawRectangle", "drawLine", "drawPixel", "clearScreen", "selectDrawSurface", "measureString", "log",
        "displayMessage", "getLogWindowLog", "stop", "isKeyPressed", "getMouseState", "getScriptDataFolder", "rewind",
        "removeEventCallback", "addEventCallback", "addCheat", "clearCheats", "cheatType",
    };

    void RestrictToSystem(Table g)
    {
        string sys = ConsoleSystems.Name(Core.System);
        DynValue Stub(string name) => DynValue.NewCallback((c, a) =>
            throw new ScriptRuntimeException($"{name} is only on the NES (this script runs on {sys})"));
        foreach (var tn in NesTables)
        {
            if (g.Get(tn).Type != DataType.Table) continue;
            var t = g.Get(tn).Table;
            foreach (var k in t.Keys.ToArray())
                if (k.Type == DataType.String && t.Get(k).Type is DataType.ClrFunction) t[k.String] = Stub(tn + "." + k.String);
        }
        foreach (var (tn, name) in NesFunctions)
            if (g.Get(tn).Type == DataType.Table && !g.Get(tn).Table.Get(name).IsNil()) g.Get(tn).Table[name] = Stub(tn + "." + name);
        var emu = g.Get("emu").Table;
        foreach (var k in emu.Keys.ToArray())
        {
            if (k.Type != DataType.String) continue;
            string n = k.String;
            // Mesen's names are camelCase with a capital inside; FCEUX / BizHawk names are lower case
            bool mesen = n.Any(char.IsUpper) || n is "read" or "write" or "reset" or "step" or "execute" or "resume" or "stop" or "rewind" or "log";
            if (!mesen || MesenGeneric.Contains(n)) continue;
            if (n == "reset") continue; // emu.reset: the console's reset on every system
            emu[n] = Stub("emu." + n);
        }
        // Mesen's events: the frame, input, reset and state events work everywhere; nmi / irq / code break / sprite 0 are the NES's
        emu["addEventCallback"] = DynValue.NewCallback((c, a) =>
        {
            int type = Int(a, 1, "addEventCallback");
            if (type is EvNmi or EvIrq or EvCodeBreak or EvSpriteZeroHit)
                throw new ScriptRuntimeException($"emu.addEventCallback: this event is only on the NES (this script runs on {sys})");
            return D(AddMesenEvent(Callable(a, 0, "addEventCallback"), type));
        });
    }

    /// <summary>Hooks on the bus (registerwrite / read / exec, event.onmemory*, Mesen memory callbacks) need the core's support.</summary>
    void RequireBusHooks(string fn)
    {
        if (OnNes || Core is IScriptHookCore) return;
        throw new ScriptRuntimeException($"{fn}: memory and execution hooks are not on {ConsoleSystems.Name(Core.System)} (read memory each frame instead)");
    }

    /// <summary>The core other than the NES that this host's hooks are attached to, or null.</summary>
    IScriptHookCore? _hookCore;

    /// <summary>Where bus hooks go: the NES's hook slot or the core's (IScriptHookCore).</summary>
    void AttachHooks(bool any)
    {
        var want = any && !OnNes ? Core as IScriptHookCore : null;
        if (_hookCore != null && !ReferenceEquals(_hookCore, want))
        {
            if (ReferenceEquals(_hookCore.ScriptHooks, this)) { _hookCore.ScriptHooks = null; _hookCore.ScriptHooksChanged(); }
            _hookCore = null;
        }
        if (want != null)
        {
            _hookCore = want;
            want.ScriptHooks = this; want.ScriptHooksChanged();
            return;
        }
        if (any && OnNes) { if (!ReferenceEquals(_nes.Hooks, this)) _nes.Hooks = this; _nes.HooksChanged(); }
        else if (ReferenceEquals(_nes.Hooks, this)) _nes.Hooks = null;
    }

    /// <summary>Peek / poke of an address on the bus the hooks watch (Mesen write callbacks returning a value).</summary>
    byte HookPeek(int addr) => OnNes ? Rd(addr) : (Core.FindMemory(MemoryKind.Bus)?.Peek(addr & 0xFFFF) ?? 0);

    // ------------------------------------------------------------------ memory domains of another system

    /// <summary>BizHawk-style domain names for the core's memory spaces (case-insensitive; the space's own name works too).</summary>
    static string DomainName(MemorySpace m) => m.Name switch
    {
        "bus" or "cpu" => "System Bus",
        "aram" => "APURAM",
        "save" or "cartram" => "SRAM",
        _ => m.Name.ToUpperInvariant(),
    };

    void BuildCoreDomains()
    {
        var core = Core;
        var spaces = core.Memory;
        var list = new List<Domain>();
        foreach (var m in spaces)
        {
            if (m.Kind == MemoryKind.Achievements) continue; // the RetroAchievements map: the same bytes as the domains above
            string raw = m.Name;
            var cached = m;
            var cachedFrom = spaces;
            MemorySpace Live()
            {   // the list is rebuilt when a game is loaded: find the space again by name (one reference compare otherwise)
                var now = Core.Memory;
                if (ReferenceEquals(now, cachedFrom)) return cached;
                cachedFrom = now;
                foreach (var s in now) if (s.Name == raw) { cached = s; break; }
                return cached;
            }
            list.Add(new Domain
            {
                Name = DomainName(m), Raw = raw, Size = m.Size,
                Read = a => Live().Peek(a),
                Write = m.CanWrite ? (a, v) => Live().Poke(a, v) : null,
            });
        }
        if (list.Count == 0) list.Add(new Domain { Name = "System Bus", Raw = "bus", Size = 0 });
        _domains = list.ToArray();
        _domain = _domains.FirstOrDefault(d => d.Raw is "bus" or "cpu") ?? _domains[0];
        _mainDomain = MainDomainOf(spaces) ?? _domain;
    }

    bool _refreshDomains;
    void RefreshDomainsLater() => _refreshDomains = true;

    /// <summary>BizHawk's mainmemory: the console's work RAM.</summary>
    Domain? MainDomainOf(IReadOnlyList<MemorySpace> spaces)
    {
        foreach (var m in spaces)
            if (m.Kind == MemoryKind.WorkRam) return _domains.FirstOrDefault(d => d.Raw == m.Name);
        return null;
    }

    /// <summary>The domain a memory.* call reads: its optional domain argument, else the current domain.</summary>
    Domain MemDom(CallbackArguments a, int i, string fn)
    {
        if (_refreshDomains && !OnNes) { _refreshDomains = false; string cur = _domain.Raw; BuildCoreDomains(); _domain = _domains.FirstOrDefault(d => d.Raw == cur) ?? _domain; }
        if (a[i].IsNil()) return _domain;
        return FindDomain(Str(a, i, fn)) ?? throw new ScriptRuntimeException($"memory.{fn}: unknown memory domain '{a[i].ToPrintString()}' (memory.getmemorydomainlist() lists them)");
    }

    void MemWrite(Domain d, int addr, int value, int bytes, string fn)
    {
        RequireWritable(fn);
        if (d.Write == null) throw new ScriptRuntimeException($"{fn}: memory domain '{d.Name}' is read-only");
        for (int i = 0; i < bytes; i++) d.Write(addr + i, (byte)(value >> (8 * i)));
    }

    /// <summary>BizHawk's emu.getsystemid() names.</summary>
    static string BizSystemId(ConsoleSystem s) => s switch
    {
        ConsoleSystem.Nes => "NES", ConsoleSystem.SuperNes => "SNES", ConsoleSystem.GameBoy => "GB", ConsoleSystem.GameBoyColor => "GBC",
        ConsoleSystem.GameBoyAdvance => "GBA", ConsoleSystem.MegaDrive => "GEN", ConsoleSystem.Sega32X => "32X", ConsoleSystem.SegaCd => "GEN",
        ConsoleSystem.MasterSystem => "SMS", ConsoleSystem.GameGear => "GG", ConsoleSystem.Sg1000 => "SG", ConsoleSystem.PcEngine => "PCE",
        ConsoleSystem.SuperGrafx => "SGX", ConsoleSystem.PcEngineCd => "PCECD", ConsoleSystem.VirtualBoy => "VB",
        ConsoleSystem.PokemonMini => "PokeMini", _ => SystemId(s).ToUpperInvariant(),
    };

    // ------------------------------------------------------------------ joypad on another system

    /// <summary>A port's buttons by the system's own names (input.layout()), each also lower case, with an optional "P1 " prefix.</summary>
    Table CorePadTable(int port, string prefix, bool capsOnly)
    {
        var core = Core;
        var layout = core.Input;
        var t = NewTable();
        if (port < 1 || port > layout.Ports.Count) return t;
        uint b = core.IsLoaded ? core.GetPortButtons(port - 1) : 0;
        var names = layout.Ports[port - 1].Buttons;
        for (int i = 0; i < names.Count; i++)
        {
            var v = B((b & (1u << i)) != 0);
            t[prefix + names[i]] = v;
            if (!capsOnly) t[names[i].ToLowerInvariant()] = v;
        }
        return t;
    }

    /// <summary>joypad.set on another system: (port, buttons) or (buttons, [port]); keys are the layout's names, any case, optional "P1 ".</summary>
    void CoreJoypadSet(CallbackArguments a)
    {
        var layout = Core.Input;
        int ports = Math.Min(layout.Ports.Count, _corePadMask.Length);
        Table tb; int port;
        if (a[0].Type == DataType.Table) { tb = a[0].Table; port = a[1].IsNil() ? 1 : Int(a, 1, "set"); }
        else { port = Int(a, 0, "set"); tb = a[1].Type == DataType.Table ? a[1].Table : throw BadArg(1, "set", "table", a[1]); }
        foreach (var pair in tb.Pairs)
        {
            if (pair.Key.Type != DataType.String || pair.Value.IsNil()) continue;
            string key = pair.Key.String.Trim();
            int p = port;
            if (key.Length > 3 && (key[0] == 'P' || key[0] == 'p') && char.IsDigit(key[1]) && key[2] == ' ') { p = key[1] - '0'; key = key[3..]; }
            if (p < 1 || p > ports) throw new ScriptRuntimeException($"joypad.set: {ConsoleSystems.Name(Core.System)} has {ports} port(s)");
            var names = layout.Ports[p - 1].Buttons;
            int bit = -1;
            for (int i = 0; i < names.Count; i++) if (string.Equals(names[i], key, StringComparison.OrdinalIgnoreCase)) { bit = i; break; }
            if (bit < 0) throw new ScriptRuntimeException($"joypad.set: no button '{key}' on {layout.Ports[p - 1].Name} (input.layout() lists them: {string.Join(", ", names)})");
            uint m = 1u << bit;
            _corePadMask[p - 1] |= m;
            if (pair.Value.CastToBool()) _corePadBits[p - 1] |= m; else _corePadBits[p - 1] &= ~m;
            _corePadSet = true;
        }
    }

    /// <summary>Applies joypad.set overrides to a frame of another system (the host's input is already in the core's layout).</summary>
    PortInput ApplyCorePads(PortInput input)
    {
        if (!_corePadSet || OnNes) return input;
        var layout = Core.Input;
        var f = input.ToFrame();
        for (int p = 0; p < Math.Min(layout.Ports.Count, _corePadMask.Length); p++)
        {
            uint m = _corePadMask[p];
            if (m == 0) continue;
            uint b = layout.GetButtons(f, p);
            layout.SetButtons(ref f, p, (b & ~m) | (_corePadBits[p] & m));
        }
        ClearCorePads();
        return PortInput.FromFrame(f);
    }
}
