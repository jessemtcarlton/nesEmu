using System.Text;
using MoonSharp.Interpreter;

namespace NesCore.Scripting;

// Mesen / Mesen 2 (MesenCE) Lua API on the shared `emu` table, written from Mesen's public API documentation: memory access by
// memory type (emu.memType, old and new names), event callbacks (emu.eventType), memory callbacks (emu.callbackType /
// emu.memCallbackType), drawing with Mesen's colour format (ARGB with inverted alpha: 0x00 = opaque, 0xFF = transparent), state,
// input, save states and misc helpers. Mesen's names are camelCase, so they never collide with the FCEUX / BizHawk names; emu.reset
// exists in both and does the same thing. Unsupported Mesen functions raise "... is not supported in NesEmu".
public sealed partial class LuaHost
{
    sealed class TimedDraw { public OverlayCmd Cmd; public long From, To; }

    readonly List<TimedDraw> _timed = new();
    readonly List<DynValue> _inputPolled = new(), _onReset = new();
    readonly Dictionary<int, Action> _mesenRefs = new();
    readonly Dictionary<int, byte[]> _mesenSlots = new();
    int _mesenRef;
    Domain[] _mDomains = Array.Empty<Domain>();
    /// <summary>Set while a script's own save/load of a host slot runs (the host's Notify* must not fire the callbacks twice).</summary>
    bool _hostStateOp;

    // Mesen event types (values as in Mesen 0.9; Mesen 2 uses the same names)
    const int EvReset = 0, EvNmi = 1, EvIrq = 2, EvStartFrame = 3, EvEndFrame = 4, EvCodeBreak = 5, EvStateLoaded = 6, EvStateSaved = 7,
              EvInputPolled = 8, EvSpriteZeroHit = 9, EvScriptEnded = 10;

    // memory type -> domain index in _mDomains
    const int MCpu = 0, MPpu = 1, MPalette = 2, MOam = 3, MSecOam = 4, MPrgRom = 5, MChrRom = 6, MChrRam = 7, MWorkRam = 8, MSaveRam = 9,
              MInternalRam = 10, MNametable = 11;

    static readonly (string Name, int Domain)[] MemTypeNames =
    {
        // Mesen 0.9.x
        ("cpu", MCpu), ("ppu", MPpu), ("palette", MPalette), ("oam", MOam), ("secondaryOam", MSecOam), ("prgRom", MPrgRom),
        ("chrRom", MChrRom), ("chrRam", MChrRam), ("workRam", MWorkRam), ("saveRam", MSaveRam), ("cpuDebug", MCpu), ("ppuDebug", MPpu),
        // Mesen 2 / MesenCE (NES memory types)
        ("nesMemory", MCpu), ("nesPpuMemory", MPpu), ("nesPaletteRam", MPalette), ("nesSpriteRam", MOam), ("nesSecondarySpriteRam", MSecOam),
        ("nesPrgRom", MPrgRom), ("nesChrRom", MChrRom), ("nesChrRam", MChrRam), ("nesWorkRam", MWorkRam), ("nesSaveRam", MSaveRam),
        ("nesInternalRam", MInternalRam), ("nesNametableRam", MNametable), ("nesDebug", MCpu), ("nesPpuDebug", MPpu), ("nesMemoryDebug", MCpu),
        // short forms
        ("internalRam", MInternalRam), ("nametableRam", MNametable), ("spriteRam", MOam), ("paletteRam", MPalette), ("secondarySpriteRam", MSecOam),
    };

    void ResetMesen()
    {
        _timed.Clear(); _inputPolled.Clear(); _onReset.Clear(); _mesenRefs.Clear(); _mesenSlots.Clear();
        _hostStateOp = false;
    }

    // ------------------------------------------------------------------ host notifications

    /// <summary>The frontend reset / power-cycled the console (call under the emulation lock): runs Mesen reset callbacks.</summary>
    public void NotifyReset()
    {
        if (_script == null || _hostStateOp) return;
        foreach (var f in _onReset.ToArray()) { if (_script == null) break; CallFn(f); }
        Publish();
    }

    /// <summary>The frontend saved a state (slot) (under the emulation lock): runs stateSaved / onsavestate / registersave callbacks.</summary>
    public void NotifyStateSaved(int slot)
    {
        if (_script == null || _hostStateOp) return;
        foreach (var f in _onSave.ToArray()) { if (_script == null) break; CallFn(f, false, D(slot)); }
    }

    /// <summary>The frontend loaded a state (under the emulation lock): runs stateLoaded / onloadstate / registerload callbacks.</summary>
    public void NotifyStateLoaded(int slot)
    {
        if (_script == null || _hostStateOp) return;
        foreach (var f in _onLoad.ToArray()) { if (_script == null) break; CallFn(f, false, D(slot)); }
        Publish();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Converts a Mesen colour (0xAARRGGBB with inverted alpha: 0 = opaque) to ours; strings / tables use our formats.</summary>
    static uint MesenColor(DynValue v, uint def, string fn, int i)
    {
        if (v.IsNil()) return def;
        if (v.Type == DataType.Number)
        {
            uint u = (uint)(long)v.Number;
            return ((255 - (u >> 24)) << 24) | (u & 0xFFFFFF);
        }
        if (TryParseColor(v, out uint c)) return c;
        throw new ScriptRuntimeException($"bad argument #{i + 1} to '{fn}' (color expected)");
    }

    static ScriptRuntimeException NotSupported(string name, string? why = null) =>
        new("emu." + name + " is not supported in NesEmu" + (why != null ? " (" + why + ")" : ""));

    /// <summary>A lookup table (emu.memType ...) whose unknown keys raise a clear error instead of returning nil.</summary>
    Table StrictEnum(string tableName, IEnumerable<(string, int)> values, string hint)
    {
        var t = NewTable();
        foreach (var (k, v) in values) t[k] = D(v);
        var mt = NewTable();
        mt["__index"] = DynValue.NewCallback((ctx, a) =>
        {
            string key = a[1].ToPrintString();
            throw new ScriptRuntimeException($"emu.{tableName}.{key} is not supported in NesEmu ({hint})");
        });
        t.MetaTable = mt;
        return t;
    }

    int MesenRef(Action remove)
    {
        int id = ++_mesenRef;
        _mesenRefs[id] = remove;
        return id;
    }

    void AddMesenDraw(in OverlayCmd cmd, CallbackArguments a, int fcIndex, string fn)
    {
        int frames = Math.Max(1, Int(a, fcIndex, fn, 1)), delay = Math.Max(0, Int(a, fcIndex + 1, fn, 0));
        if (delay == 0) _draw.Add(cmd);
        if (delay == 0 && frames == 1) return;
        long from = _frameIndex + (delay == 0 ? 1 : delay);
        long to = _frameIndex + delay + frames - 1;
        if (to >= from) _timed.Add(new TimedDraw { Cmd = cmd, From = from, To = to });
    }

    /// <summary>Adds the Mesen draws (frame count / delay) that are visible this frame to the draw list; returns how many were added.</summary>
    int AddTimedDraws()
    {
        if (_timed.Count == 0) return 0;
        long f = _frameIndex;
        _timed.RemoveAll(t => t.To < f);
        int before = _draw.Count;
        foreach (var t in _timed) if (t.From <= f) _draw.Add(t.Cmd);
        return _draw.Count - before;
    }

    static OverlayCmd MCmd(OverlayKind k, float x1, float y1, float x2, float y2, uint color, uint outline = 0, uint back = 0, string? text = null) => new()
    {
        Kind = k, Space = OverlaySpace.Nes, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Color = color, Outline = outline, Back = back, Size = 1, Text = text,
    };

    /// <summary>Wraps text to <paramref name="maxWidth"/> pixels (Mesen 2 drawString / measureString maxWidth), at spaces where possible.</summary>
    static string Wrap(string s, int maxWidth)
    {
        int maxCols = Math.Max(1, (maxWidth + 1) / Font5x7.Advance);
        if (maxWidth <= 0) return s;
        var sb = new StringBuilder();
        foreach (var line in s.Replace("\r", "").Split('\n'))
        {
            if (sb.Length > 0) sb.Append('\n');
            string rest = line;
            while (rest.Length > maxCols)
            {
                int cut = rest.LastIndexOf(' ', maxCols);
                if (cut <= 0) cut = maxCols;
                sb.Append(rest, 0, cut).Append('\n');
                rest = rest[cut..].TrimStart(' ');
            }
            sb.Append(rest);
        }
        return sb.ToString();
    }

    void BuildMesenDomains()
    {
        var empty = new Domain { Name = "empty", Size = 0 };
        Domain Arr(string name, Func<byte[]?> arr, bool writable, byte mask = 0xFF) => new()
        {
            Name = name,
            Size = arr()?.Length ?? 0,
            Read = i => arr() is { } b && (uint)i < (uint)b.Length ? b[i] : (byte)0,
            Write = writable ? (i, v) => { if (arr() is { } b && (uint)i < (uint)b.Length) b[i] = (byte)(v & mask); } : null,
        };
        var cart = _nes.Cart;
        _mDomains = new Domain[12];
        _mDomains[MCpu] = new Domain { Name = "cpu", Size = 0x10000, Read = Rd, Write = (i, v) => Wr(i, v) };
        _mDomains[MPpu] = new Domain
        {
            Name = "ppu", Size = 0x4000,
            Read = i => _nes.IsLoaded && (uint)i < 0x4000 ? _nes.Ppu.PeekVram((ushort)i) : (byte)0,
            Write = (i, v) =>
            {
                if (!_nes.IsLoaded || (uint)i >= 0x4000) return;
                if (i >= 0x3F00) _nes.Ppu.PaletteRam[Ppu.PaletteIndex((ushort)i)] = (byte)(v & 0x3F);
                else _nes.Mapper.PpuPoke((ushort)i, v);
            },
        };
        _mDomains[MPalette] = Arr("palette", () => _nes.Ppu.PaletteRam, true, 0x3F);
        _mDomains[MOam] = Arr("oam", () => _nes.Ppu.Oam, true);
        _mDomains[MSecOam] = Arr("secondaryOam", () => _nes.Ppu.SecondaryOam, true);
        _mDomains[MPrgRom] = Arr("prgRom", () => _nes.Cart?.Prg, true);
        _mDomains[MChrRom] = cart != null && !cart.ChrIsRam ? Arr("chrRom", () => _nes.Cart?.Chr, true) : empty;
        _mDomains[MChrRam] = cart != null && cart.ChrIsRam ? Arr("chrRam", () => _nes.Cart?.Chr, true) : empty;
        // Mesen splits PRG RAM into work RAM and battery-backed save RAM; here both names reach the cartridge's PRG RAM
        _mDomains[MWorkRam] = cart != null && cart.HasPrgRam ? Arr("workRam", () => _nes.IsLoaded ? _nes.Mapper.SaveRam : null, true) : empty;
        _mDomains[MSaveRam] = _mDomains[MWorkRam];
        _mDomains[MInternalRam] = Arr("internalRam", () => _nes.Ram, true);
        _mDomains[MNametable] = Arr("nametableRam", () => _nes.IsLoaded ? _nes.Mapper.Ciram : null, true);
    }

    Domain MDomain(CallbackArguments a, int i, string fn)
    {
        if (a[i].IsNil()) return _mDomains[MCpu];
        int t = Int(a, i, fn);
        if ((uint)t >= (uint)_mDomains.Length) throw new ScriptRuntimeException($"emu.{fn}: unknown memory type {t}");
        return _mDomains[t];
    }

    long MRead(Domain d, int addr, int n)
    {
        long v = 0;
        for (int k = 0; k < n; k++) v |= (long)d.Read(addr + k) << (k * 8);
        return v;
    }

    void MWrite(Domain d, int addr, int n, long v, string fn)
    {
        RequireWritable("emu." + fn);
        if (d.Write == null) throw new ScriptRuntimeException($"emu.{fn}: this memory type is read-only");
        for (int k = 0; k < n; k++) d.Write(addr + k, (byte)(v >> (k * 8)));
    }

    // ------------------------------------------------------------------ registration

    void RegisterMesen(Table g)
    {
        var emu = (Table)g["emu"];
        BuildMesenDomains();

        emu["memType"] = StrictEnum("memType", MemTypeNames, "NES memory types: cpu/nesMemory, ppu/nesPpuMemory, palette, oam/spriteRam, secondaryOam, prgRom, chrRom, chrRam, workRam, saveRam, internalRam, nametableRam");
        emu["eventType"] = StrictEnum("eventType", new[] { ("reset", EvReset), ("nmi", EvNmi), ("irq", EvIrq), ("startFrame", EvStartFrame), ("endFrame", EvEndFrame),
            ("codeBreak", EvCodeBreak), ("stateLoaded", EvStateLoaded), ("stateSaved", EvStateSaved), ("inputPolled", EvInputPolled),
            ("spriteZeroHit", EvSpriteZeroHit), ("scriptEnded", EvScriptEnded) }, "events: reset nmi irq startFrame endFrame stateLoaded stateSaved inputPolled scriptEnded");
        var cbTypes = new[] { ("read", 0), ("write", 1), ("exec", 2), ("cpuRead", 0), ("cpuWrite", 1), ("cpuExec", 2), ("ppuRead", 3), ("ppuWrite", 4) };
        emu["callbackType"] = StrictEnum("callbackType", cbTypes, "read, write, exec");
        emu["memCallbackType"] = StrictEnum("memCallbackType", cbTypes, "cpuRead, cpuWrite, cpuExec");
        emu["cpuType"] = StrictEnum("cpuType", new[] { ("nes", 0), ("cpu", 0) }, "NesEmu only has the NES CPU");
        emu["drawSurface"] = StrictEnum("drawSurface", new[] { ("consoleScreen", 0), ("scriptHud", 1) }, "consoleScreen, scriptHud");

        // ---- memory
        Fn(emu, "read", a => { var d = MDomain(a, 1, "read"); long v = MRead(d, Int(a, 0, "read"), 1); return D(a[2].CastToBool() ? (sbyte)v : v); });
        Fn(emu, "readWord", a => { var d = MDomain(a, 1, "readWord"); long v = MRead(d, Int(a, 0, "readWord"), 2); return D(a[2].CastToBool() ? (short)v : v); });
        Fn(emu, "readDword", a => { var d = MDomain(a, 1, "readDword"); long v = MRead(d, Int(a, 0, "readDword"), 4); return D(a[2].CastToBool() ? (int)v : v); });
        emu["read16"] = emu["readWord"]; emu["read32"] = emu["readDword"]; emu["readDWord"] = emu["readDword"]; emu["read8"] = emu["read"];
        Fn(emu, "write", a => { MWrite(MDomain(a, 2, "write"), Int(a, 0, "write"), 1, (long)Num(a, 1, "write"), "write"); return DynValue.Nil; });
        Fn(emu, "writeWord", a => { MWrite(MDomain(a, 2, "writeWord"), Int(a, 0, "writeWord"), 2, (long)Num(a, 1, "writeWord"), "writeWord"); return DynValue.Nil; });
        Fn(emu, "writeDword", a => { MWrite(MDomain(a, 2, "writeDword"), Int(a, 0, "writeDword"), 4, (long)Num(a, 1, "writeDword"), "writeDword"); return DynValue.Nil; });
        emu["write16"] = emu["writeWord"]; emu["write32"] = emu["writeDword"]; emu["writeDWord"] = emu["writeDword"]; emu["write8"] = emu["write"];
        Fn(emu, "getMemorySize", a => D(MDomain(a, 0, "getMemorySize").Size));

        // ---- callbacks
        Fn(emu, "addEventCallback", a => D(AddMesenEvent(Callable(a, 0, "addEventCallback"), Int(a, 1, "addEventCallback"))));
        Fn(emu, "removeEventCallback", a => RemoveMesenRef(a));
        Fn(emu, "addMemoryCallback", a => D(AddMesenMemory(a)));
        Fn(emu, "removeMemoryCallback", a => RemoveMesenRef(a));

        // ---- drawing (NES pixels, same frame as gui.*)
        const uint White = 0xFFFFFFFF;
        Fn(emu, "drawString", a =>
        {
            float x = (float)Num(a, 0, "drawString"), y = (float)Num(a, 1, "drawString");
            string s = Str(a, 2, "drawString");
            uint fg = MesenColor(a[3], White, "drawString", 3), bg = MesenColor(a[4], 0, "drawString", 4);
            s = Wrap(s, Int(a, 5, "drawString", 0));
            AddMesenDraw(MCmd(OverlayKind.Text, x, y, 0, 0, fg, 0, bg, s), a, 6, "drawString");
            return DynValue.Nil;
        });
        Fn(emu, "drawRectangle", a =>
        {
            float x = (float)Num(a, 0, "drawRectangle"), y = (float)Num(a, 1, "drawRectangle"), w = (float)Num(a, 2, "drawRectangle"), h = (float)Num(a, 3, "drawRectangle");
            uint c = MesenColor(a[4], White, "drawRectangle", 4);
            bool fill = a[5].CastToBool();
            if (w <= 0 || h <= 0) return DynValue.Nil;
            AddMesenDraw(MCmd(OverlayKind.Rect, x, y, x + w - 1, y + h - 1, fill ? c : 0, fill ? 0 : c), a, 6, "drawRectangle");
            return DynValue.Nil;
        });
        Fn(emu, "drawLine", a =>
        {
            uint c = MesenColor(a[4], White, "drawLine", 4);
            AddMesenDraw(MCmd(OverlayKind.Line, (float)Num(a, 0, "drawLine"), (float)Num(a, 1, "drawLine"), (float)Num(a, 2, "drawLine"), (float)Num(a, 3, "drawLine"), c), a, 5, "drawLine");
            return DynValue.Nil;
        });
        Fn(emu, "drawPixel", a =>
        {
            uint c = MesenColor(a[2], White, "drawPixel", 2);
            AddMesenDraw(MCmd(OverlayKind.Pixel, (float)Num(a, 0, "drawPixel"), (float)Num(a, 1, "drawPixel"), 0, 0, c), a, 3, "drawPixel");
            return DynValue.Nil;
        });
        Fn(emu, "clearScreen", a => { _draw.Clear(); _timed.Clear(); return DynValue.Nil; });
        Fn(emu, "selectDrawSurface", a => DynValue.Nil); // one surface: the game picture (the HUD surface draws there too)
        Fn(emu, "getDrawSurfaceSize", a => ScreenSize());
        Fn(emu, "getScreenSize", a => ScreenSize());
        Fn(emu, "measureString", a =>
        {
            string s = Wrap(Str(a, 0, "measureString"), Int(a, 1, "measureString", 0));
            OverlayRenderer.Measure(s, out int cols, out int lines);
            var t = NewTable();
            t["width"] = D(cols == 0 ? 0 : cols * Font5x7.Advance - 1); t["height"] = D(lines * Font5x7.LineHeight - 1);
            return DynValue.NewTable(t);
        });
        Fn(emu, "getPixel", a =>
        {
            int x = Int(a, 0, "getPixel"), y = Int(a, 1, "getPixel");
            if ((uint)x >= Ppu.Width || (uint)y >= Ppu.Height) return D(0);
            return D(_nes.Ppu.FrameBuffer[y * Ppu.Width + x] & 0xFFFFFF);
        });
        Fn(emu, "getScreenBuffer", a =>
        {
            var fb = _nes.Ppu.FrameBuffer;
            var vals = new DynValue[fb.Length];
            for (int i = 0; i < fb.Length; i++) vals[i] = D(fb[i] & 0xFFFFFF);
            return DynValue.NewTable(_script!, vals);
        });
        Fn(emu, "setScreenBuffer", a =>
        {
            var t = a[0].Type == DataType.Table ? a[0].Table : throw BadArg(0, "setScreenBuffer", "table", a[0]);
            var px = new uint[Ppu.Width * Ppu.Height];
            for (int i = 0; i < px.Length; i++)
            {
                var v = t.Get(i + 1);
                px[i] = v.Type == DataType.Number ? MesenColor(v, 0, "setScreenBuffer", 0) : 0;
            }
            _draw.Add(new OverlayCmd { Kind = OverlayKind.Image, Space = OverlaySpace.Nes, X1 = 0, Y1 = 0, X2 = Ppu.Width, Y2 = Ppu.Height, Pixels = px, ImageW = Ppu.Width, ImageH = Ppu.Height });
            return DynValue.Nil;
        });

        // ---- state / input
        Fn(emu, "getState", a => DynValue.NewTable(MesenState()));
        Fn(emu, "setState", a =>
        {
            var t = a[0].Type == DataType.Table ? a[0].Table : throw BadArg(0, "setState", "table", a[0]);
            RequireWritable("emu.setState");
            SetMesenState(t);
            return DynValue.Nil;
        });
        Fn(emu, "getInput", a =>
        {
            int port = Math.Clamp(Int(a, 0, "getInput", 0), 0, 3);
            byte b = _nes.Pads[port].Buttons;
            var t = NewTable();
            for (int i = 0; i < 8; i++) t[PadKeys[i].ToLowerInvariant()] = B((b & (1 << i)) != 0);
            return DynValue.NewTable(t);
        });
        Fn(emu, "setInput", a =>
        {
            if (_env.NetplayActive) throw new ScriptRuntimeException("emu.setInput is disabled during netplay");
            if (_env.WriteBlocked() is { } why) throw new ScriptRuntimeException("emu.setInput is " + why);
            // Mesen 2: setInput(input, port, [subport]); Mesen 0.9: setInput(port, input)
            Table t; int port;
            if (a[0].Type == DataType.Table) { t = a[0].Table; port = Int(a, 1, "setInput", 0); }
            else { port = Int(a, 0, "setInput"); t = a[1].Type == DataType.Table ? a[1].Table : throw BadArg(1, "setInput", "table", a[1]); }
            port = Math.Clamp(port, 0, 3);
            foreach (var pair in t.Pairs)
            {
                if (pair.Key.Type != DataType.String || pair.Value.IsNil()) continue;
                int bit = Array.FindIndex(PadKeys, k => string.Equals(k, pair.Key.String, StringComparison.OrdinalIgnoreCase));
                if (bit < 0) continue;
                uint m = 1u << (bit + port * 8);
                _padMask |= m;
                if (pair.Value.CastToBool()) _padBits |= m; else _padBits &= ~m;
            }
            return DynValue.Nil;
        });

        // ---- misc
        Fn(emu, "log", a => { Print(JoinArgs(a, " ")); return DynValue.Nil; });
        Fn(emu, "displayMessage", a =>
        {
            string cat = a.Count >= 2 ? Str(a, 0, "displayMessage") : "Script";
            string text = a.Count >= 2 ? Str(a, 1, "displayMessage") : Str(a, 0, "displayMessage");
            Print("[" + cat + "] " + text);
            return DynValue.Nil;
        });
        Fn(emu, "getLogWindowLog", a => DynValue.NewString(string.Join("\n", ConsoleSnapshot())));
        Fn(emu, "getRomInfo", a =>
        {
            var c = _nes.Cart; var t = NewTable();
            t["name"] = DynValue.NewString(_env.RomName);
            t["path"] = DynValue.NewString(c?.Path ?? "");
            t["fileName"] = DynValue.NewString(c != null ? Path.GetFileName(c.Path) : "");
            t["prgChrCrc32Hash"] = D(c?.Crc ?? 0);
            t["format"] = DynValue.NewString(c == null ? "" : c.IsFds ? "Fds" : c.IsNsf ? "Nsf" : c.IsNes20 ? "iNes2" : "iNes");
            t["isChrRam"] = B(c?.ChrIsRam ?? false);
            t["mapperId"] = D(c?.MapperNumber ?? 0);
            t["hasBattery"] = B(c?.HasBattery ?? false);
            t["consoleType"] = DynValue.NewString("Nes");
            return DynValue.NewTable(t);
        });
        Fn(emu, "reset", a =>
        {
            RequireWritable("emu.reset");
            _nes.Reset();
            foreach (var f in _onReset.ToArray()) { if (_script == null) break; CallFn(f); }
            return DynValue.Nil;
        });
        Fn(emu, "breakExecution", a =>
        {
            var dbg = _nes.Debugger ?? throw NotSupported("breakExecution", "open the debugger window first: breaking needs an attached debugger");
            dbg.RequestBreak();
            return DynValue.Nil;
        });
        Fn(emu, "takeScreenshot", a =>
        {
            var fb = _nes.Ppu.FrameBuffer;
            var px = new uint[fb.Length];
            for (int i = 0; i < px.Length; i++) px[i] = fb[i] | 0xFF000000;
            using var ms = new MemoryStream();
            Display.PngWriter.Write(ms, px, Ppu.Width, Ppu.Height);
            return DynValue.NewString(BytesToLua(ms.ToArray()));
        });
        Fn(emu, "saveSavestate", a =>
        {
            if (!_nes.IsLoaded) throw new ScriptRuntimeException("no ROM loaded");
            return DynValue.NewString(BytesToLua(_nes.SaveState()));
        });
        Fn(emu, "loadSavestate", a => { LoadMesenState(LuaToBytes(Str(a, 0, "loadSavestate")), "loadSavestate"); return B(true); });
        Fn(emu, "saveSavestateAsync", a =>
        {
            if (!_nes.IsLoaded) throw new ScriptRuntimeException("no ROM loaded");
            _mesenSlots[Int(a, 0, "saveSavestateAsync")] = _nes.SaveState();
            return DynValue.Nil;
        });
        Fn(emu, "loadSavestateAsync", a =>
        {
            if (!_mesenSlots.TryGetValue(Int(a, 0, "loadSavestateAsync"), out var d)) return B(false);
            LoadMesenState(d, "loadSavestateAsync");
            return B(true);
        });
        Fn(emu, "getSavestateData", a => _mesenSlots.TryGetValue(Int(a, 0, "getSavestateData"), out var d) ? DynValue.NewString(BytesToLua(d)) : DynValue.NewString(""));
        Fn(emu, "clearSavestateData", a => { _mesenSlots.Remove(Int(a, 0, "clearSavestateData")); return DynValue.Nil; });

        foreach (var (name, why) in new[]
        {
            ("stop", "the frontend owns the emulator"), ("resume", "use the debugger window"), ("execute", "use the debugger window"),
            ("step", "use the debugger window"), ("rewind", "use the rewind hotkey"), ("isKeyPressed", "scripts cannot read the keyboard"),
            ("getMouseState", "scripts cannot read the mouse over the game; canvases have GetMouseX/GetMouseY"),
            ("getLabelAddress", null), ("convertAddress", null), ("getAddressInfo", null), ("getPrgRomOffset", null),
            ("getAccessCounters", null), ("resetAccessCounters", null), ("getCdlData", null), ("addCheat", "use Tools > Cheats"),
            ("clearCheats", "use Tools > Cheats"), ("getScriptDataFolder", "scripts have no file access"), ("setPpuState", null),
        })
        {
            string n = name; string? w = why;
            Fn(emu, n, a => throw NotSupported(n, w));
        }
    }

    DynValue ScreenSize()
    {
        var t = NewTable();
        t["width"] = D(Ppu.Width); t["height"] = D(Ppu.Height);
        return DynValue.NewTable(t);
    }

    static string BytesToLua(byte[] b)
    {
        var sb = new StringBuilder(b.Length);
        foreach (byte x in b) sb.Append((char)x);
        return sb.ToString();
    }

    static byte[] LuaToBytes(string s)
    {
        var b = new byte[s.Length];
        for (int i = 0; i < s.Length; i++) b[i] = (byte)s[i];
        return b;
    }

    void LoadMesenState(byte[] data, string fn)
    {
        RequireWritable("emu." + fn);
        if (_inBus) throw new ScriptRuntimeException("emu." + fn + " cannot be used from memory callbacks");
        if (_env.StateLoadBlocked() is { } why) throw new ScriptRuntimeException("emu." + fn + ": " + why);
        try { _nes.LoadState(data); }
        catch (Exception ex) { throw new ScriptRuntimeException("emu." + fn + ": not a valid save state (" + ex.Message + ")"); }
        _env.StateLoaded();
        foreach (var f in _onLoad.ToArray()) { if (_script == null) break; CallFn(f, false, D(-1)); }
    }

    // ------------------------------------------------------------------ events

    int AddMesenEvent(DynValue fn, int type)
    {
        switch (type)
        {
            case EvStartFrame: return ListRef(_before, fn);
            case EvEndFrame: return ListRef(_after, fn);
            case EvInputPolled: return ListRef(_inputPolled, fn);
            case EvScriptEnded: return ListRef(_exit, fn);
            case EvStateLoaded: return ListRef(_onLoad, fn);
            case EvStateSaved: return ListRef(_onSave, fn);
            case EvReset: return ListRef(_onReset, fn);
            case EvNmi:
            case EvIrq:
            {
                // fired when the CPU fetches the interrupt vector ($FFFA NMI, $FFFE IRQ/BRK); makes the bus report accesses while registered
                ushort vec = type == EvNmi ? (ushort)0xFFFA : (ushort)0xFFFE;
                var h = new Hook { Lo = vec, Hi = vec, Fn = fn, Style = HookStyle.Event };
                _rd = _rd.Append(h).ToArray(); RebuildRw(1);
                return MesenRef(() => RemoveHook(h));
            }
            case EvCodeBreak: throw new ScriptRuntimeException("emu.eventType.codeBreak is not supported in NesEmu");
            case EvSpriteZeroHit: throw new ScriptRuntimeException("emu.eventType.spriteZeroHit is not supported in NesEmu");
        }
        throw new ScriptRuntimeException("emu.addEventCallback: unknown event type " + type);
    }

    int ListRef(List<DynValue> list, DynValue fn)
    {
        var wrapper = fn.Clone();
        list.Add(wrapper);
        return MesenRef(() => { int i = list.FindIndex(x => ReferenceEquals(x, wrapper)); if (i >= 0) list.RemoveAt(i); });
    }

    DynValue RemoveMesenRef(CallbackArguments a)
    {
        if (a[0].Type != DataType.Number) return B(false);
        int id = (int)a[0].Number;
        if (!_mesenRefs.Remove(id, out var rm)) return B(false);
        rm();
        return B(true);
    }

    /// <summary>emu.addMemoryCallback(fn, type, start, [end], [cpuType], [memType]): fn(address, value) after the access
    /// (exec: before the instruction, value = opcode). Address ranges are CPU addresses, or offsets in internal RAM / work RAM.</summary>
    int AddMesenMemory(CallbackArguments a)
    {
        const string fn = "addMemoryCallback";
        var f = Callable(a, 0, fn);
        int type = Int(a, 1, fn);
        int lo = Int(a, 2, fn), hi = a[3].IsNil() ? lo : Int(a, 3, fn);
        if (hi < lo) (lo, hi) = (hi, lo);
        int offset = 0;
        if (!a[5].IsNil())
        {
            int mt = Int(a, 5, fn);
            switch (mt)
            {
                case MCpu: break;
                case MInternalRam: if (hi > 0x7FF) throw new ScriptRuntimeException($"emu.{fn}: internal RAM addresses are $0000-$07FF"); break;
                case MWorkRam: case MSaveRam:
                    if (hi > 0x1FFF) throw new ScriptRuntimeException($"emu.{fn}: work RAM callbacks cover the $6000-$7FFF window ($0000-$1FFF)");
                    offset = 0x6000; break;
                default: throw new ScriptRuntimeException($"emu.{fn} is not supported in NesEmu for this memory type (CPU memory, internal RAM and work RAM only)");
            }
        }
        lo = Math.Clamp(lo + offset, 0, 0xFFFF); hi = Math.Clamp(hi + offset, lo, 0xFFFF);
        var h = new Hook { Lo = (ushort)lo, Hi = (ushort)hi, Fn = f, Style = HookStyle.Mesen, Offset = offset };
        switch (type)
        {
            case 0: _rd = _rd.Append(h).ToArray(); RebuildRw(1); break;
            case 1: _wr = _wr.Append(h).ToArray(); RebuildRw(2); break;
            case 2: _ex = _ex.Append(h).ToArray(); RebuildExec(); break;
            case 3: case 4: throw new ScriptRuntimeException($"emu.{fn}: PPU memory callbacks are not supported in NesEmu");
            default: throw new ScriptRuntimeException($"emu.{fn}: unknown callback type {type}");
        }
        return MesenRef(() => RemoveHook(h));
    }

    // ------------------------------------------------------------------ state

    Table MesenState()
    {
        var c = _nes.Cpu; var p = _nes.Ppu;
        var t = NewTable();
        var cpu = NewTable();
        cpu["a"] = D(c.A); cpu["x"] = D(c.X); cpu["y"] = D(c.Y); cpu["sp"] = D(c.SP); cpu["pc"] = D(c.PC);
        cpu["status"] = D(c.P); cpu["ps"] = D(c.P); cpu["cycleCount"] = D(_nes.CycleCount);
        var ppu = NewTable();
        ppu["frameCount"] = D(p.FrameCount); ppu["scanline"] = D(p.Scanline); ppu["cycle"] = D(p.Dot);
        ppu["control"] = D(p.Ctrl); ppu["mask"] = D(p.Mask); ppu["status"] = D(p.Status);
        ppu["videoRamAddr"] = D(p.V); ppu["tmpVideoRamAddr"] = D(p.T); ppu["xScroll"] = D(p.FineX); ppu["spriteRamAddr"] = D(p.OamAddr);
        t["cpu"] = cpu; t["ppu"] = ppu;
        t["frameCount"] = D(p.FrameCount);
        t["masterClock"] = D(_nes.MasterClock);
        t["region"] = DynValue.NewString(_nes.Region.ToString());
        // Mesen 2 style flat keys
        foreach (var pair in cpu.Pairs) t["cpu." + pair.Key.String] = pair.Value;
        foreach (var pair in ppu.Pairs) t["ppu." + pair.Key.String] = pair.Value;
        return t;
    }

    void SetMesenState(Table t)
    {
        var c = _nes.Cpu;
        double? Get(string sub, string key)
        {
            var v = t.Get(sub + "." + key);
            if (v.IsNil() && t.Get(sub).Type == DataType.Table) v = t.Get(sub).Table.Get(key);
            return v.CastToNumber();
        }
        if (Get("cpu", "a") is double a) c.A = (byte)a;
        if (Get("cpu", "x") is double x) c.X = (byte)x;
        if (Get("cpu", "y") is double y) c.Y = (byte)y;
        if (Get("cpu", "sp") is double sp) c.SP = (byte)sp;
        if (Get("cpu", "pc") is double pc) c.PC = (ushort)pc;
        if ((Get("cpu", "ps") ?? Get("cpu", "status")) is double ps) c.P = (byte)ps;
    }
}
