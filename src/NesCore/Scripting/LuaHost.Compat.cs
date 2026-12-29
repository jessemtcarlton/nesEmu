using System.Globalization;
using System.Text;
using MoonSharp.Interpreter;

namespace NesCore.Scripting;

// Compatibility layer: BizHawk (mainmemory, memory domains, event.*, client.*, console.*, bizstring, memorysavestate,
// gui.draw*, joypad "P1 A" names) and older FCEUX names (FCEU.*, AND/OR/XOR/BIT/SHIFT, gui.register, gui.drawline...,
// savestate.registersave/registerload, input/zapper stubs (movie.* and the lag functions are in LuaHost.Tas.cs), require/dofile from the script folder).
public sealed partial class LuaHost
{
    sealed class Domain
    {
        public string Name = "";
        /// <summary>The memory space's own name ("wram") on systems other than the NES.</summary>
        public string Raw = "";
        public int Size;
        public Func<int, byte> Read = _ => 0;
        public Action<int, byte>? Write;
    }

    sealed class EventReg { public string Id = "", Name = ""; public Action Remove = () => { }; }

    readonly Dictionary<string, EventReg> _events = new();
    readonly List<DynValue> _onSave = new(), _onLoad = new();
    DynValue _guiFn = DynValue.Nil;
    readonly Dictionary<string, byte[]> _memStates = new();
    Domain[] _domains = Array.Empty<Domain>();
    Domain _domain = null!;
    Domain? _mainDomain;
    bool _warnedImage;

    void ResetCompat()
    {
        _events.Clear(); _onSave.Clear(); _onLoad.Clear(); _guiFn = DynValue.Nil; _memStates.Clear();
        _warnedImage = false;
    }

    /// <summary>Frame start bookkeeping (lag frames are tracked by the core: Nes.LagFrame / LagCount, see LuaHost.Tas.cs).</summary>
    void CompatBeforeFrame() { }

    /// <summary>Frame end bookkeeping.</summary>
    void CompatAfterFrame() { }

    void RunGuiFn() { if (!_guiFn.IsNil() && _script != null) CallFn(_guiFn); }

    void RegisterCompat(Table g)
    {
        var emu = (Table)g["emu"];
        var mem = (Table)g["memory"];
        var gui = (Table)g["gui"];
        var joy = (Table)g["joypad"];
        var ss = (Table)g["savestate"];

        // ---------------------------------------------------------------- Lua 5.0/5.1 leftovers, FCEUX globals
        var math = (Table)g["math"];
        if (math.Get("mod").IsNil()) math["mod"] = math["fmod"];
        var table = (Table)g["table"];
        if (table.Get("getn").IsNil()) table["getn"] = DynValue.NewCallback((c, a) => D(a[0].Type == DataType.Table ? a[0].Table.Length : 0));
        if (table.Get("maxn").IsNil())
            table["maxn"] = DynValue.NewCallback((c, a) =>
            {
                double m = 0;
                if (a[0].Type == DataType.Table) foreach (var k in a[0].Table.Keys) if (k.Type == DataType.Number && k.Number > m) m = k.Number;
                return D(m);
            });
        // Lua 5.1 table.remove: out-of-range positions return nothing instead of raising an error (FCEUX scripts rely on it)
        _script!.DoString(@"
            local rawremove = table.remove
            table.remove = function(t, pos)
              local n = #t
              if pos == nil then if n == 0 then return nil end return rawremove(t) end
              if n == 0 or pos < 1 or pos > n then return nil end
              return rawremove(t, pos)
            end", null, "compat");
        g["AND"] = DynValue.NewCallback((c, a) => { long r = -1; for (int i = 0; i < a.Count; i++) r &= (long)Num(a, i, "AND"); return D(r & 0xFFFFFFFF); });
        g["OR"] = DynValue.NewCallback((c, a) => { long r = 0; for (int i = 0; i < a.Count; i++) r |= (long)Num(a, i, "OR"); return D(r & 0xFFFFFFFF); });
        g["XOR"] = DynValue.NewCallback((c, a) => { long r = 0; for (int i = 0; i < a.Count; i++) r ^= (long)Num(a, i, "XOR"); return D(r & 0xFFFFFFFF); });
        g["BIT"] = DynValue.NewCallback((c, a) => D(1L << Math.Clamp(Int(a, 0, "BIT"), 0, 31)));
        g["SHIFT"] = DynValue.NewCallback((c, a) =>
        {
            long v = (long)Num(a, 0, "SHIFT") & 0xFFFFFFFF; int n = Int(a, 1, "SHIFT");
            return D(n >= 0 ? v >> Math.Min(n, 63) : (v << Math.Min(-n, 63)) & 0xFFFFFFFF);
        });
        // load / loadstring from strings (no file access)
        g["loadstring"] = DynValue.NewCallback((c, a) =>
        {
            try { return _script!.LoadString(Lua53.Translate(Str(a, 0, "loadstring")), null, a[1].IsNil() ? "loadstring" : Str(a, 1, "loadstring")); }
            catch (SyntaxErrorException ex) { return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(ex.DecoratedMessage ?? ex.Message)); }
        });
        // load(chunk, [name], [mode], [env]): a string or a function that returns the pieces; Lua 5.3 operators translated
        g["load"] = DynValue.NewCallback((c, a) =>
        {
            string code;
            if (a[0].Type == DataType.String) code = a[0].String;
            else if (a[0].Type is DataType.Function or DataType.ClrFunction)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < 1 << 20; i++)
                {
                    var piece = c.GetScript().Call(a[0]);
                    if (piece.Type != DataType.String || piece.String.Length == 0) break;
                    sb.Append(piece.String);
                }
                code = sb.ToString();
            }
            else throw BadArg(0, "load", "string", a[0]);
            string name = a[1].Type == DataType.String ? a[1].String : "load";
            try { return _script!.LoadString(Lua53.Translate(code), a[3].Type == DataType.Table ? a[3].Table : null, name); }
            catch (SyntaxErrorException ex) { return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(ex.DecoratedMessage ?? ex.Message)); }
        });
        // require / dofile: only modules next to the script (frontend decides; e.g. FCEUX's x_functions.lua)
        var loaded = NewTable();
        var package = g.Get("package").Type == DataType.Table ? g.Get("package").Table : NewTable();
        package["loaded"] = loaded;
        g["package"] = package;
        g["require"] = DynValue.NewCallback((c, a) =>
        {
            string name = Str(a, 0, "require");
            var have = loaded.Get(name);
            if (!have.IsNil()) return have;
            string code = _env.ReadModule(name) ?? throw new ScriptRuntimeException($"module '{name}' not found (only .lua files in the script's folder can be required)");
            var r = _script!.DoString(Lua53.Translate(code), null, name);
            var val = r.IsNil() || r.IsVoid() ? DynValue.True : r;
            loaded[name] = val;
            return val;
        });
        g["dofile"] = DynValue.NewCallback((c, a) =>
        {
            string name = Str(a, 0, "dofile");
            string code = _env.ReadModule(name) ?? throw new ScriptRuntimeException($"cannot open '{name}' (only files in the script's folder)");
            return _script!.DoString(Lua53.Translate(code), null, name);
        });

        // ---------------------------------------------------------------- emu (FCEUX / BizHawk extras)
        g["FCEU"] = emu;
        Fn(emu, "yield", a =>
        {
            if (!_inMain) throw new ScriptRuntimeException("emu.yield() can only be called from the script's main body");
            return DynValue.NewYieldReq(new[] { DynValue.NewString(FrameTag) });
        });
        Fn(emu, "getsystemid", a => DynValue.NewString(BizSystemId(Core.System)));
        Fn(emu, "getdisplaytype", a => DynValue.NewString(OnNes ? (_nes.Cart?.Region == Region.Pal ? "PAL" : "NTSC") : Core.FrameRate < 55 ? "PAL" : "NTSC"));
        Fn(emu, "totalexecutedcycles", a => D(_nes.CycleCount));
        Fn(emu, "softreset", a => { RequireWritable("emu.softreset"); Core.Reset(); return DynValue.Nil; });
        Fn(emu, "poweron", a => { RequireWritable("emu.poweron"); Core.PowerOn(); return DynValue.Nil; });
        foreach (var noop in new[] { "limitframerate", "minimizeframeskip", "setrenderplanes", "frameskip", "displayvsync", "setrenderplanes" })
            Fn(emu, noop, a => DynValue.Nil);
        Fn(emu, "emulating", a => B(Core.IsLoaded));

        // ---------------------------------------------------------------- memory domains (BizHawk)
        BuildDomains();
        RegisterBizMemory(mem, null);
        Fn(mem, "usememorydomain", a =>
        {
            var d = FindDomain(Str(a, 0, "usememorydomain"));
            if (d == null) return B(false);
            _domain = d; return B(true);
        });
        Fn(mem, "getcurrentmemorydomain", a => DynValue.NewString(_domain.Name));
        Fn(mem, "getcurrentmemorydomainsize", a => D(_domain.Size));
        Fn(mem, "getmemorydomainsize", a => D((a[0].IsNil() ? _domain : FindDomain(Str(a, 0, "getmemorydomainsize")) ?? throw new ScriptRuntimeException("unknown memory domain")).Size));
        Fn(mem, "getmemorydomainlist", a =>
        {
            var t = NewTable();
            for (int i = 0; i < _domains.Length; i++) t.Set(D(i), DynValue.NewString(_domains[i].Name));
            return DynValue.NewTable(t);
        });
        mem["register"] = mem["registerwrite"]; // FCEUX 2.0 name
        var main = NewTable();
        g["mainmemory"] = main;
        var mainDom = OnNes ? _domains[0] : _mainDomain ?? _domain; // BizHawk: the console's main RAM
        RegisterBizMemory(main, mainDom);
        Fn(main, "getname", a => DynValue.NewString(mainDom.Name));
        Fn(main, "getcurrentmemorydomainsize", a => D(mainDom.Size));

        // ---------------------------------------------------------------- event (BizHawk)
        var ev = NewTable();
        g["event"] = ev;
        Fn(ev, "onframestart", a => DynValue.NewString(AddListEvent(_before, Callable(a, 0, "onframestart"), OptName(a, 1))));
        Fn(ev, "onframeend", a => DynValue.NewString(AddListEvent(_after, Callable(a, 0, "onframeend"), OptName(a, 1))));
        Fn(ev, "oninputpoll", a => DynValue.NewString(AddListEvent(_before, Callable(a, 0, "oninputpoll"), OptName(a, 1))));
        Fn(ev, "onexit", a => DynValue.NewString(AddListEvent(_exit, Callable(a, 0, "onexit"), OptName(a, 1))));
        Fn(ev, "onloadstate", a => DynValue.NewString(AddListEvent(_onLoad, Callable(a, 0, "onloadstate"), OptName(a, 1))));
        Fn(ev, "onsavestate", a => DynValue.NewString(AddListEvent(_onSave, Callable(a, 0, "onsavestate"), OptName(a, 1))));
        Fn(ev, "onmemorywrite", a => DynValue.NewString(AddBusEvent(a, "onmemorywrite", 2)));
        Fn(ev, "onmemoryread", a => DynValue.NewString(AddBusEvent(a, "onmemoryread", 1)));
        Fn(ev, "onmemoryexecute", a => DynValue.NewString(AddBusEvent(a, "onmemoryexecute", 0)));
        Fn(ev, "onmemoryexecuteany", a => DynValue.NewString(AddExecAll(a)));
        Fn(ev, "unregisterbyid", a =>
        {
            if (!_events.Remove(Str(a, 0, "unregisterbyid"), out var r)) return B(false);
            r.Remove(); return B(true);
        });
        Fn(ev, "unregisterbyname", a =>
        {
            string n = Str(a, 0, "unregisterbyname");
            var hit = _events.Values.Where(e => e.Name == n).ToList();
            foreach (var e in hit) { _events.Remove(e.Id); e.Remove(); }
            return B(hit.Count > 0);
        });
        Fn(ev, "availableScopes", a => { var t = NewTable(); t.Set(D(0), DynValue.NewString("System Bus")); return DynValue.NewTable(t); });

        // ---------------------------------------------------------------- client (BizHawk basics)
        var client = NewTable();
        g["client"] = client;
        Fn(client, "pause", a => { _env.Paused = true; return DynValue.Nil; });
        Fn(client, "unpause", a => { _env.Paused = false; return DynValue.Nil; });
        Fn(client, "togglepause", a => { _env.Paused = !_env.Paused; return DynValue.Nil; });
        Fn(client, "ispaused", a => B(_env.Paused));
        Fn(client, "screenwidth", a => D(PictureWidth));
        Fn(client, "screenheight", a => D(PictureHeight));
        client["bufferwidth"] = client["screenwidth"]; client["bufferheight"] = client["screenheight"];
        Fn(client, "getversion", a => DynValue.NewString("BeamRacer"));
        Fn(client, "speedmode", a => { _env.SpeedPercent = Math.Clamp(Int(a, 0, "speedmode"), 0, 1000); return DynValue.Nil; });
        Fn(client, "getwindowsize", a => D(1));
        foreach (var noop in new[] { "frameskip", "SetGameExtraPadding", "SetClientExtraPadding", "clearautohold", "displaymessages", "setwindowsize", "enablerewind" })
            Fn(client, noop, a => DynValue.Nil);
        client["reboot_core"] = emu["poweron"];

        // ---------------------------------------------------------------- console (BizHawk)
        var console = NewTable();
        g["console"] = console;
        Fn(console, "log", a => { Print(JoinArgs(a, " ")); return DynValue.Nil; });
        console["writeline"] = console["log"];
        Fn(console, "write", a => { Print(JoinArgs(a, "")); return DynValue.Nil; });
        Fn(console, "clear", a => { ClearConsole(); return DynValue.Nil; });
        Fn(console, "getluafunctionslist", a => DynValue.NewString(""));

        // ---------------------------------------------------------------- bizstring
        var bs = NewTable();
        g["bizstring"] = bs;
        Fn(bs, "hex", a => DynValue.NewString(((long)Num(a, 0, "hex")).ToString("X", CultureInfo.InvariantCulture)));
        Fn(bs, "binary", a => DynValue.NewString(Convert.ToString((long)Num(a, 0, "binary"), 2)));
        Fn(bs, "octal", a => DynValue.NewString(Convert.ToString((long)Num(a, 0, "octal"), 8)));
        Fn(bs, "trim", a => DynValue.NewString(Str(a, 0, "trim").Trim()));
        Fn(bs, "toupper", a => DynValue.NewString(Str(a, 0, "toupper").ToUpperInvariant()));
        Fn(bs, "tolower", a => DynValue.NewString(Str(a, 0, "tolower").ToLowerInvariant()));
        Fn(bs, "replace", a => DynValue.NewString(Str(a, 0, "replace").Replace(Str(a, 1, "replace"), Str(a, 2, "replace"))));
        Fn(bs, "substring", a => { string s = Str(a, 0, "substring"); int p = Math.Clamp(Int(a, 1, "substring"), 0, s.Length); return DynValue.NewString(s.Substring(p, Math.Clamp(Int(a, 2, "substring"), 0, s.Length - p))); });
        Fn(bs, "remove", a => { string s = Str(a, 0, "remove"); int p = Math.Clamp(Int(a, 1, "remove"), 0, s.Length); return DynValue.NewString(s.Remove(p, Math.Clamp(Int(a, 2, "remove"), 0, s.Length - p))); });
        Fn(bs, "contains", a => B(Str(a, 0, "contains").Contains(Str(a, 1, "contains"), StringComparison.Ordinal)));
        Fn(bs, "startswith", a => B(Str(a, 0, "startswith").StartsWith(Str(a, 1, "startswith"), StringComparison.Ordinal)));
        Fn(bs, "endswith", a => B(Str(a, 0, "endswith").EndsWith(Str(a, 1, "endswith"), StringComparison.Ordinal)));
        Fn(bs, "pad_start", a => DynValue.NewString(Str(a, 0, "pad_start").PadLeft(Int(a, 1, "pad_start"), a[2].IsNil() ? ' ' : Str(a, 2, "pad_start").FirstOrDefault(' '))));
        Fn(bs, "pad_end", a => DynValue.NewString(Str(a, 0, "pad_end").PadRight(Int(a, 1, "pad_end"), a[2].IsNil() ? ' ' : Str(a, 2, "pad_end").FirstOrDefault(' '))));
        Fn(bs, "split", a =>
        {
            var t = NewTable(); int i = 1;
            foreach (var part in Str(a, 0, "split").Split(a[1].IsNil() ? "," : Str(a, 1, "split"))) t.Set(D(i++), DynValue.NewString(part));
            return DynValue.NewTable(t);
        });

        // ---------------------------------------------------------------- joypad (BizHawk "P1 A" names, (buttons, port) order)
        Fn(joy, "get", a =>
        {
            if (!a[0].IsNil()) return DynValue.NewTable(PadTable(Math.Clamp(Int(a, 0, "get"), 1, 4), ""));
            var t = NewTable();
            for (int p = 1; p <= 2; p++) foreach (var pair in PadTable(p, $"P{p} ", capsOnly: true).Pairs) t[pair.Key] = pair.Value;
            return DynValue.NewTable(t);
        });
        joy["getimmediate"] = joy["get"];
        Fn(joy, "read", a => DynValue.NewTable(PadTable(Math.Clamp(Int(a, 0, "read", 1), 1, 4), "")));
        joy["readimmediate"] = joy["read"];
        Fn(joy, "getdown", a => { var t = NewTable(); foreach (var p in PadTable(Math.Clamp(Int(a, 0, "getdown", 1), 1, 4), "").Pairs) if (p.Value.CastToBool()) t[p.Key] = DynValue.True; return DynValue.NewTable(t); });
        Fn(joy, "getup", a => { var t = NewTable(); foreach (var p in PadTable(Math.Clamp(Int(a, 0, "getup", 1), 1, 4), "").Pairs) if (!p.Value.CastToBool()) t[p.Key] = DynValue.True; return DynValue.NewTable(t); });
        Fn(joy, "set", a => { JoypadSet(a); return DynValue.Nil; });
        joy["write"] = joy["set"];
        Fn(joy, "setanalog", a => DynValue.Nil);

        // ---------------------------------------------------------------- savestate slots, callbacks; memorysavestate
        Fn(ss, "saveslot", a =>
        {
            int slot = Int(a, 0, "saveslot");
            string? err;
            _hostStateOp = true;
            try { err = _env.SaveSlot(slot); } finally { _hostStateOp = false; }
            if (err != null) throw new ScriptRuntimeException("savestate.saveslot: " + err);
            foreach (var f in _onSave.ToArray()) CallFn(f, false, D(slot));
            return DynValue.Nil;
        });
        Fn(ss, "loadslot", a =>
        {
            RequireWritable("savestate.loadslot");
            if (_inBus) throw new ScriptRuntimeException("savestate.loadslot cannot be used from memory/exec hooks");
            int slot = Int(a, 0, "loadslot");
            string? err;
            _hostStateOp = true;
            try { err = _env.LoadSlot(slot); } finally { _hostStateOp = false; }
            if (err != null) throw new ScriptRuntimeException("savestate.loadslot: " + err);
            foreach (var f in _onLoad.ToArray()) CallFn(f, false, D(slot));
            return B(true);
        });
        Fn(ss, "registersave", a => { if (a[0].IsNil()) _onSave.Clear(); else _onSave.Add(Callable(a, 0, "registersave")); return DynValue.Nil; });
        Fn(ss, "registerload", a => { if (a[0].IsNil()) _onLoad.Clear(); else _onLoad.Add(Callable(a, 0, "registerload")); return DynValue.Nil; });
        var ms = NewTable();
        g["memorysavestate"] = ms;
        Fn(ms, "savecorestate", a =>
        {
            if (!Core.IsLoaded) throw new ScriptRuntimeException("no ROM loaded");
            string id = Guid.NewGuid().ToString();
            _memStates[id] = Core.SaveState();
            return DynValue.NewString(id);
        });
        Fn(ms, "loadcorestate", a =>
        {
            RequireWritable("memorysavestate.loadcorestate");
            if (_inBus) throw new ScriptRuntimeException("loadcorestate cannot be used from memory/exec hooks");
            var why = _env.StateLoadBlocked();
            if (why != null) throw new ScriptRuntimeException("loadcorestate: " + why);
            if (!_memStates.TryGetValue(Str(a, 0, "loadcorestate"), out var data)) throw new ScriptRuntimeException("loadcorestate: unknown state id");
            Core.LoadState(data);
            _env.StateLoaded();
            return DynValue.Nil;
        });
        Fn(ms, "removestate", a => { _memStates.Remove(Str(a, 0, "removestate")); return DynValue.Nil; });
        Fn(ms, "clearstatesfromram", a => { _memStates.Clear(); return DynValue.Nil; });

        // ---------------------------------------------------------------- gui (BizHawk draw*, FCEUX lower-case and register)
        const uint White = 0xFFFFFFFF;
        Fn(gui, "drawText", a => { DrawText(a, "drawText"); return DynValue.Nil; });
        gui["drawString"] = gui["drawText"]; gui["drawtext"] = gui["text"];
        Fn(gui, "pixelText", a =>
        {
            float x = (float)Num(a, 0, "pixelText"), y = (float)Num(a, 1, "pixelText");
            string s = Str(a, 2, "pixelText");
            uint fg = Col(a, 3, "pixelText", White);
            uint back = a[4].IsNil() ? ApplyOpacity(0xFF000000) : Col(a, 4, "pixelText", 0);
            Add(OverlayKind.Text, x, y, 0, 0, fg, 0, 1, s, back);
            return DynValue.Nil;
        });
        Fn(gui, "drawBox", a =>
        {
            float x1 = (float)Num(a, 0, "drawBox"), y1 = (float)Num(a, 1, "drawBox"), x2 = (float)Num(a, 2, "drawBox"), y2 = (float)Num(a, 3, "drawBox");
            Add(OverlayKind.Rect, Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2), Col(a, 5, "drawBox", 0), Col(a, 4, "drawBox", White));
            return DynValue.Nil;
        });
        Fn(gui, "drawLine", a =>
        {
            Add(OverlayKind.Line, (float)Num(a, 0, "drawLine"), (float)Num(a, 1, "drawLine"), (float)Num(a, 2, "drawLine"), (float)Num(a, 3, "drawLine"), Col(a, 4, "drawLine", White), 0, 1);
            return DynValue.Nil;
        });
        gui["drawline"] = gui["line"];
        gui["drawPixel"] = gui["pixel"];
        Fn(gui, "drawEllipse", a =>
        {
            float x = (float)Num(a, 0, "drawEllipse"), y = (float)Num(a, 1, "drawEllipse"), w = (float)Num(a, 2, "drawEllipse"), h = (float)Num(a, 3, "drawEllipse");
            Add(OverlayKind.Circle, x + w / 2, y + h / 2, (w + h) / 4, 0, Col(a, 5, "drawEllipse", 0), Col(a, 4, "drawEllipse", White), 1);
            return DynValue.Nil;
        });
        Fn(gui, "drawPolygon", a =>
        {
            var pts = a[0].Type == DataType.Table ? a[0].Table : throw BadArg(0, "drawPolygon", "table", a[0]);
            float ox = (float)Num(a, 1, "drawPolygon", 0), oy = (float)Num(a, 2, "drawPolygon", 0);
            uint c = Col(a, 3, "drawPolygon", White);
            var list = new List<(float, float)>();
            foreach (var pair in pts.Pairs.OrderBy(p => p.Key.CastToNumber() ?? 0))
            {
                if (pair.Value.Type != DataType.Table) continue;
                var p = pair.Value.Table;
                var px = p.Get(1); var py = p.Get(2);
                if (px.IsNil()) { px = p.Get("x"); py = p.Get("y"); }
                list.Add(((float)(px.CastToNumber() ?? 0) + ox, (float)(py.CastToNumber() ?? 0) + oy));
            }
            for (int i = 0; i < list.Count && list.Count > 1; i++)
            {
                var (x1, y1) = list[i]; var (x2, y2) = list[(i + 1) % list.Count];
                Add(OverlayKind.Line, x1, y1, x2, y2, c, 0, 1);
            }
            return DynValue.Nil;
        });
        Fn(gui, "drawAxis", a =>
        {
            float x = (float)Num(a, 0, "drawAxis"), y = (float)Num(a, 1, "drawAxis"), s = (float)Num(a, 2, "drawAxis");
            uint c = Col(a, 3, "drawAxis", White);
            Add(OverlayKind.Line, x - s, y, x + s, y, c, 0, 1);
            Add(OverlayKind.Line, x, y - s, x, y + s, c, 0, 1);
            return DynValue.Nil;
        });
        Fn(gui, "drawImage", a => { WarnImage(); return DynValue.Nil; });
        gui["drawImageRegion"] = gui["drawImage"];
        Fn(gui, "clearGraphics", a => { _draw.Clear(); return DynValue.Nil; });
        foreach (var noop in new[] { "clearImageCache", "defaultForeground", "defaultBackground", "defaultTextBackground", "defaultPixelFont", "DrawNew", "DrawFinish", "gdoverlay", "savescreenshot" })
            Fn(gui, noop, a => DynValue.Nil);
        Fn(gui, "use_surface", a =>
        {
            string s = Str(a, 0, "use_surface").ToLowerInvariant();
            _space = s == "client" ? OverlaySpace.Screen : OverlaySpace.Nes;
            return DynValue.Nil;
        });
        Fn(gui, "addmessage", a => { Print(Str(a, 0, "addmessage")); return DynValue.Nil; });
        Fn(gui, "popup", a => { Print(Str(a, 0, "popup")); return DynValue.NewString("ok"); });
        gui["message"] = gui["addmessage"];
        Fn(gui, "transparency", a => { _opacity = (float)Math.Clamp(1 - Num(a, 0, "transparency") / 4, 0, 1); return DynValue.Nil; });
        Fn(gui, "register", a => { _guiFn = a[0].IsNil() ? DynValue.Nil : Callable(a, 0, "register"); return DynValue.Nil; });
        // BizHawk gui.text(x, y, msg, [color], [anchor]): with an anchor string, x/y are offsets from that corner
        var origText = gui.Get("text");
        Fn(gui, "text", a =>
        {
            if (a.Count >= 5 && a[4].Type == DataType.String && !TryParseColor(a[4], out _))
            {
                var an = ParseAnchor(a[4].String);
                Add(OverlayKind.Text, (float)Num(a, 0, "text"), (float)Num(a, 1, "text"), 0, 0, Col(a, 3, "text", White), ApplyOpacity(0xFF000000), 1, Str(a, 2, "text"), 0, an);
                return DynValue.Nil;
            }
            return origText.Callback.ClrCallback(null!, a);
        });

        // ---------------------------------------------------------------- stubs: input, zapper, sound (movie.*: LuaHost.Tas.cs)
        var input = NewTable();
        g["input"] = input;
        Fn(input, "get", a =>
        {
            var m = _env.Mouse; var t = NewTable();
            t["xmouse"] = D(Math.Max(0, m.X)); t["ymouse"] = D(Math.Max(0, m.Y));
            if (m.Left) t["leftclick"] = B(true);
            if (m.Right) t["rightclick"] = B(true);
            if (m.Middle) t["middleclick"] = B(true);
            return DynValue.NewTable(t);
        });
        input["read"] = input["get"];
        Fn(input, "getmouse", a =>
        {
            var m = _env.Mouse; var t = NewTable();
            t["X"] = D(Math.Max(0, m.X)); t["Y"] = D(Math.Max(0, m.Y)); t["Left"] = B(m.Left); t["Right"] = B(m.Right); t["Middle"] = B(m.Middle); t["Wheel"] = D(0);
            return DynValue.NewTable(t);
        });
        Fn(input, "update", a => DynValue.Nil);
        var zapper = NewTable();
        g["zapper"] = zapper;
        Fn(zapper, "read", a =>
        {
            var z = _nes.Zapper; var t = NewTable();
            t["x"] = D(z.AimX); t["y"] = D(z.AimY); t["fire"] = D(z.TriggerPulled ? 1 : 0); t["z"] = t["fire"];
            return DynValue.NewTable(t);
        });
        var sound = NewTable();
        g["sound"] = sound;
        Fn(sound, "get", a => DynValue.NewTable(SoundTable()));

        var rom = NewTable();
        g["rom"] = rom;
        Fn(rom, "readbyte", a =>
        {
            var prg = _nes.Cart?.Prg; int ad = Int(a, 0, "readbyte") - 16; // FCEUX: offset in the .nes file (after the 16-byte header)
            return D(prg != null && ad >= 0 && ad < prg.Length ? prg[ad] : 0);
        });
        Fn(rom, "readbytesigned", a => { var prg = _nes.Cart?.Prg; int ad = Int(a, 0, "readbytesigned") - 16; return D(prg != null && ad >= 0 && ad < prg.Length ? (sbyte)prg[ad] : 0); });
        Fn(rom, "gethash", a => DynValue.NewString((_nes.Cart?.PrgChrCrc ?? 0).ToString("x8", CultureInfo.InvariantCulture)));
    }

    // ------------------------------------------------------------------ sound.get (FCEUX layout, from the APU debug snapshot)

    static readonly System.Text.RegularExpressions.Regex PerRx = new(@"per (\d+)"), DutyRx = new(@"duty ([\d.]+)%"), AddrRx = new(@"addr \$([0-9A-F]{4})"), LenRx = new(@"len (\d+)");

    Table SoundTable()
    {
        var info = _nes.Apu.GetChannelInfo();
        Table Ch(ApuChannelInfo c, double maxVol)
        {
            var t = NewTable();
            t["volume"] = D(c.Active ? Math.Clamp(c.Volume / maxVol, 0, 1) : 0);
            t["frequency"] = D(c.Hz);
            t["midikey"] = D(c.Hz > 0 ? 69 + 12 * Math.Log2(c.Hz / 440.0) : 0);
            var regs = NewTable();
            var pm = PerRx.Match(c.Detail ?? "");
            regs["frequency"] = D(pm.Success ? int.Parse(pm.Groups[1].Value, CultureInfo.InvariantCulture) : 0);
            regs["volume"] = D(c.Volume);
            t["regs"] = regs;
            return t;
        }
        var rp = NewTable();
        for (int i = 0; i < 2; i++)
        {
            var t = Ch(info[i], 15);
            var dm = DutyRx.Match(info[i].Detail ?? "");
            t["duty"] = D(dm.Success ? dm.Groups[1].Value switch { "12.5" => 0, "25" => 1, "50" => 2, _ => 3 } : 0);
            rp[i == 0 ? "square1" : "square2"] = t;
        }
        rp["triangle"] = Ch(info[2], 15);
        var noise = Ch(info[3], 15);
        noise["short"] = B((info[3].Detail ?? "").Contains("short"));
        rp["noise"] = noise;
        var dpcm = Ch(info[4], 127);
        var am = AddrRx.Match(info[4].Detail ?? ""); var lm = LenRx.Match(info[4].Detail ?? "");
        dpcm["dmcaddress"] = D(am.Success ? int.Parse(am.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0);
        dpcm["dmcsize"] = D(lm.Success ? int.Parse(lm.Groups[1].Value, CultureInfo.InvariantCulture) : 0);
        dpcm["dmcloop"] = B((info[4].Detail ?? "").Contains("loop"));
        dpcm["dmcseed"] = D(info[4].Volume);
        rp["dpcm"] = dpcm;
        var t0 = NewTable();
        t0["rp2a03"] = rp;
        return t0;
    }

    // ------------------------------------------------------------------ memory domains

    void BuildDomains()
    {
        if (!OnNes) { BuildCoreDomains(); return; } // the running core's memory spaces (LuaHost.Systems.cs)
        var list = new List<Domain>
        {
            new() { Name = "RAM", Size = 0x800, Read = a => _nes.Ram[a & 0x7FF], Write = (a, v) => _nes.Ram[a & 0x7FF] = v },
            new() { Name = "System Bus", Size = 0x10000, Read = a => Rd(a), Write = (a, v) => Wr(a, v) },
            new() { Name = "WRAM", Size = 0x2000, Read = a => Rd(0x6000 + (a & 0x1FFF)), Write = (a, v) => Wr(0x6000 + (a & 0x1FFF), v) },
            new() { Name = "PPU Bus", Size = 0x4000, Read = a => _nes.IsLoaded ? _nes.Ppu.PeekVram((ushort)(a & 0x3FFF)) : (byte)0 },
            new() { Name = "CIRAM (nametables)", Size = 0x800, Read = a => _nes.IsLoaded ? _nes.Ppu.PeekVram((ushort)(0x2000 + (a & 0x7FF))) : (byte)0 },
            new() { Name = "PALRAM", Size = 0x20, Read = a => _nes.Ppu.PaletteRam[a & 0x1F], Write = (a, v) => _nes.Ppu.PaletteRam[a & 0x1F] = (byte)(v & 0x3F) },
            new() { Name = "OAM", Size = 0x100, Read = a => _nes.Ppu.Oam[a & 0xFF], Write = (a, v) => _nes.Ppu.Oam[a & 0xFF] = v },
            new() { Name = "PRG ROM", Size = Math.Max(1, _nes.Cart?.Prg.Length ?? 1), Read = a => _nes.Cart?.Prg is { Length: > 0 } p ? p[(int)((uint)a % (uint)p.Length)] : (byte)0 },
        };
        _domains = list.ToArray();
        _domain = _domains[1]; // System Bus: what FCEUX-style memory.* sees
    }

    Domain? FindDomain(string name)
    {
        string n = name.Trim();
        if (!OnNes)
        {
            if (n.Equals("Main RAM", StringComparison.OrdinalIgnoreCase)) return _mainDomain;
            if (n.Equals("bus", StringComparison.OrdinalIgnoreCase) || n.Equals("cpu", StringComparison.OrdinalIgnoreCase)) n = "System Bus";
            if (n.Equals("CARTRAM", StringComparison.OrdinalIgnoreCase) || n.Equals("Battery RAM", StringComparison.OrdinalIgnoreCase) || n.Equals("SAVE", StringComparison.OrdinalIgnoreCase)) n = "SRAM";
            return _domains.FirstOrDefault(d => d.Name.Equals(n, StringComparison.OrdinalIgnoreCase) || d.Raw.Equals(n, StringComparison.OrdinalIgnoreCase));
        }
        if (n.Equals("Battery RAM", StringComparison.OrdinalIgnoreCase) || n.Equals("PRG RAM", StringComparison.OrdinalIgnoreCase) || n.Equals("SRAM", StringComparison.OrdinalIgnoreCase)) n = "WRAM";
        if (n.Equals("Main RAM", StringComparison.OrdinalIgnoreCase)) n = "RAM";
        if (n.Equals("CIRAM", StringComparison.OrdinalIgnoreCase)) n = "CIRAM (nametables)";
        return _domains.FirstOrDefault(d => d.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>BizHawk read_/write_ functions on a table; <paramref name="fixedDomain"/> null = the current domain or the optional domain argument.</summary>
    void RegisterBizMemory(Table t, Domain? fixedDomain)
    {
        Domain Dom(CallbackArguments a, int i, string fn)
        {
            if (fixedDomain != null) return fixedDomain;
            if (a[i].IsNil()) return _domain;
            return FindDomain(Str(a, i, fn)) ?? throw new ScriptRuntimeException($"{fn}: unknown memory domain '{a[i].ToPrintString()}'");
        }
        long ReadN(Domain d, int addr, int n, bool be)
        {
            long v = 0;
            for (int i = 0; i < n; i++)
            {
                long b = d.Read(addr + i);
                v |= b << ((be ? n - 1 - i : i) * 8);
            }
            return v;
        }
        void WriteN(Domain d, int addr, int n, bool be, long v, string fn)
        {
            RequireWritable(fn);
            if (d.Write == null) throw new ScriptRuntimeException($"{fn}: memory domain '{d.Name}' is read-only");
            for (int i = 0; i < n; i++) d.Write(addr + i, (byte)(v >> ((be ? n - 1 - i : i) * 8)));
        }
        foreach (var (bits, n) in new[] { (8, 1), (16, 2), (24, 3), (32, 4) })
        {
            foreach (bool be in new[] { false, true })
            {
                if (n == 1 && be) continue;
                string suffix = n == 1 ? "" : be ? "_be" : "_le";
                string ru = $"read_u{bits}{suffix}", rs = $"read_s{bits}{suffix}", wu = $"write_u{bits}{suffix}", ws = $"write_s{bits}{suffix}";
                int nn = n; bool bb = be; int sh = 64 - bits;
                Fn(t, ru, a => D(ReadN(Dom(a, 1, ru), Int(a, 0, ru), nn, bb)));
                Fn(t, rs, a => D((ReadN(Dom(a, 1, rs), Int(a, 0, rs), nn, bb) << sh) >> sh));
                Fn(t, wu, a => { WriteN(Dom(a, 2, wu), Int(a, 0, wu), nn, bb, (long)Num(a, 1, wu), "memory." + wu); return DynValue.Nil; });
                t[ws] = t[wu];
            }
        }
        if (fixedDomain != null)
        {
            Fn(t, "readbyte", a => D(fixedDomain.Read(Int(a, 0, "readbyte"))));
            Fn(t, "writebyte", a => { WriteN(fixedDomain, Int(a, 0, "writebyte"), 1, false, Int(a, 1, "writebyte"), "mainmemory.writebyte"); return DynValue.Nil; });
            Fn(t, "readbyterange", a =>
            {
                int ad = Int(a, 0, "readbyterange"), n = Math.Clamp(Int(a, 1, "readbyterange"), 0, 0x10000);
                var r = NewTable();
                for (int i = 0; i < n; i++) r.Set(D(i), D(fixedDomain.Read(ad + i))); // BizHawk: zero-based (number keys via Set: the int indexer does not make Lua numbers)
                return DynValue.NewTable(r);
            });
            Fn(t, "writebyterange", a =>
            {
                var tb = a[0].Type == DataType.Table ? a[0].Table : throw BadArg(0, "writebyterange", "table", a[0]);
                foreach (var p in tb.Pairs)
                    if (p.Key.CastToNumber() is double k) WriteN(fixedDomain, (int)k, 1, false, (long)(p.Value.CastToNumber() ?? 0), "mainmemory.writebyterange");
                return DynValue.Nil;
            });
        }
        Fn(t, "read_bytes_as_array", a =>
        {
            var d = Dom(a, 2, "read_bytes_as_array"); int ad = Int(a, 0, "read_bytes_as_array"), n = Math.Clamp(Int(a, 1, "read_bytes_as_array"), 0, 0x10000);
            var r = NewTable();
            for (int i = 0; i < n; i++) r[i + 1] = D(d.Read(ad + i));
            return DynValue.NewTable(r);
        });
    }

    // ------------------------------------------------------------------ events

    static string? OptName(CallbackArguments a, int i) => a[i].Type == DataType.String ? a[i].String : null;

    string NewEvent(string? name, Action remove)
    {
        var e = new EventReg { Id = Guid.NewGuid().ToString(), Name = name ?? "", Remove = remove };
        _events[e.Id] = e;
        return e.Id;
    }

    string AddListEvent(List<DynValue> list, DynValue fn, string? name)
    {
        // a private copy, so removal finds this exact registration even when the same function is registered twice
        var wrapper = fn.Clone();
        list.Add(wrapper);
        return NewEvent(name, () => { int i = list.FindIndex(x => ReferenceEquals(x, wrapper)); if (i >= 0) list.RemoveAt(i); });
    }

    /// <summary>event.onmemorywrite/read/execute(fn, [address], [name], [scope]); a nil address = every address. The scope is
    /// BizHawk's: the bus (processor) to watch; here a cpuType name ("spc", "z80"), or on the NES a memory domain.</summary>
    string AddBusEvent(CallbackArguments a, string fnName, int bit)
    {
        RequireBusHooks("event." + fnName);
        var fn = Callable(a, 0, fnName);
        int cpu = 0;
        if (a[3].Type == DataType.String && !OnNes) cpu = CpuArg(a[3], "event." + fnName);
        long max = CpuMaxAddress(cpu);
        long lo = 0, hi = max;
        if (!a[1].IsNil()) { lo = hi = Math.Clamp((long)Math.Floor(Num(a, 1, fnName)), 0, max); }
        string? name = OptName(a, 2);
        if (a[3].Type == DataType.String && OnNes)
        {
            var d = FindDomain(a[3].String);
            if (d?.Name == "WRAM") { lo += 0x6000; hi = Math.Min(hi + 0x6000, 0x7FFF); }
            else if (d != null && d.Name != "System Bus" && d.Name != "RAM") throw new ScriptRuntimeException($"{fnName}: only the System Bus / RAM / WRAM domains can be hooked");
        }
        var h = new Hook { Lo = lo, Hi = hi, Cpu = cpu, Fn = fn, Style = HookStyle.Biz };
        if (bit == 0) { _ex = _ex.Append(h).ToArray(); RebuildExec(); }
        else if (bit == 1) { _rd = _rd.Append(h).ToArray(); RebuildRw(1); }
        else { _wr = _wr.Append(h).ToArray(); RebuildRw(2); }
        return NewEvent(name, () => RemoveHook(h));
    }

    string AddExecAll(CallbackArguments a)
    {
        RequireBusHooks("event.onmemoryexecuteany");
        var fn = Callable(a, 0, "onmemoryexecuteany");
        int cpu = a[2].Type == DataType.String && !OnNes ? CpuArg(a[2], "event.onmemoryexecuteany") : 0;
        var h = new Hook { Lo = 0, Hi = CpuMaxAddress(cpu), Cpu = cpu, Fn = fn };
        _ex = _ex.Append(h).ToArray(); RebuildExec();
        return NewEvent(OptName(a, 1), () => RemoveHook(h));
    }

    void RemoveHook(Hook h)
    {
        if (_ex.Contains(h)) { _ex = _ex.Where(x => x != h).ToArray(); RebuildExec(); }
        if (_rd.Contains(h)) { _rd = _rd.Where(x => x != h).ToArray(); RebuildRw(1); }
        if (_wr.Contains(h)) { _wr = _wr.Where(x => x != h).ToArray(); RebuildRw(2); }
    }

    // ------------------------------------------------------------------ joypad helpers

    static readonly string[] BizButtons = { "A", "B", "Select", "Start", "Up", "Down", "Left", "Right" };

    /// <summary>Buttons of a port: FCEUX keys (A B select start up down left right), BizHawk capitalised keys, optional "P1 " prefix.</summary>
    Table PadTable(int port, string prefix, bool capsOnly = false)
    {
        if (!OnNes) return CorePadTable(port, prefix, capsOnly); // the system's own button names (LuaHost.Systems.cs)
        byte b = _nes.Pads[port - 1].Buttons;
        var t = NewTable();
        for (int i = 0; i < 8; i++)
        {
            var v = B((b & (1 << i)) != 0);
            t[prefix + BizButtons[i]] = v;
            if (!capsOnly) { t[PadKeys[i]] = v; t[PadKeys[i].ToLowerInvariant()] = v; }
        }
        return t;
    }

    /// <summary>joypad.set(port, buttons) (FCEUX) or joypad.set(buttons, [port]) (BizHawk, keys may be "P1 A").</summary>
    void JoypadSet(CallbackArguments a)
    {
        if (_env.NetplayActive) throw new ScriptRuntimeException("joypad.set is disabled during netplay");
        if (_env.WriteBlocked() is { } why) throw new ScriptRuntimeException("joypad.set is " + why);
        if (!OnNes) { CoreJoypadSet(a); return; } // LuaHost.Systems.cs
        Table tb; int port;
        if (a[0].Type == DataType.Table) { tb = a[0].Table; port = a[1].IsNil() ? 1 : Math.Clamp(Int(a, 1, "set"), 1, 4); }
        else { port = Math.Clamp(Int(a, 0, "set"), 1, 4); tb = a[1].Type == DataType.Table ? a[1].Table : throw BadArg(1, "set", "table", a[1]); }
        foreach (var pair in tb.Pairs)
        {
            if (pair.Key.Type != DataType.String || pair.Value.IsNil()) continue;
            string key = pair.Key.String.Trim();
            int p = port;
            if (key.Length > 3 && (key[0] == 'P' || key[0] == 'p') && char.IsDigit(key[1]) && key[2] == ' ')
            {
                p = Math.Clamp(key[1] - '0', 1, 4);
                key = key[3..];
            }
            int bit = Array.FindIndex(PadKeys, k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            if (bit < 0) continue;
            uint m = 1u << (bit + (p - 1) * 8);
            _padMask |= m;
            if (pair.Value.CastToBool()) _padBits |= m; else _padBits &= ~m;
        }
    }

    // ------------------------------------------------------------------ gui helpers

    /// <summary>BizHawk gui.drawText(x, y, message, [forecolor], [backcolor], [fontsize], [fontfamily], [fontstyle], [horizalign], [vertalign]).</summary>
    void DrawText(CallbackArguments a, string fn)
    {
        float x = (float)Num(a, 0, fn), y = (float)Num(a, 1, fn);
        string s = Str(a, 2, fn);
        uint fg = Col(a, 3, fn, 0xFFFFFFFF);
        uint back = Col(a, 4, fn, 0);
        float size = a[5].IsNil() ? 1 : (float)Math.Max(0.5, Math.Round(Num(a, 5, fn) / 12 * 2) / 2);
        OverlayRenderer.Measure(s, out int cols, out int lines);
        float w = (cols * Font5x7.Advance - 1) * size, h = (lines * Font5x7.LineHeight - 1) * size;
        string ha = a[8].Type == DataType.String ? a[8].String.ToLowerInvariant() : "left";
        string va = a[9].Type == DataType.String ? a[9].String.ToLowerInvariant() : "top";
        if (ha is "center" or "middle") x -= w / 2; else if (ha == "right") x -= w;
        if (va is "center" or "middle") y -= h / 2; else if (va == "bottom") y -= h;
        if (back != 0) Add(OverlayKind.Text, x, y, 0, 0, fg, 0, size, s, back);
        else Add(OverlayKind.Text, x, y, 0, 0, fg, ApplyOpacity(0xFF000000), size, s);
    }

    void WarnImage()
    {
        if (_warnedImage) return;
        _warnedImage = true;
        Print("Note: gui.drawImage is not supported (scripts cannot read image files); the call is ignored.");
    }

    static string JoinArgs(CallbackArguments a, string sep)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < a.Count; i++)
        {
            if (i > 0) sb.Append(sep);
            sb.Append(Dump(a[i], 0));
        }
        return sb.ToString();
    }

    /// <summary>console.log-style value text: tables shallowly listed as "key": value.</summary>
    static string Dump(DynValue v, int depth)
    {
        if (v.Type != DataType.Table) return v.Type == DataType.String ? v.String : v.ToPrintString();
        if (depth > 0) return "table";
        var sb = new StringBuilder();
        foreach (var p in v.Table.Pairs)
        {
            sb.Append('"').Append(p.Key.ToPrintString()).Append("\": ").Append(Dump(p.Value, depth + 1)).Append('\n');
        }
        return sb.Length == 0 ? "{}" : sb.ToString().TrimEnd('\n');
    }
}
