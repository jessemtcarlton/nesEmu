using System.Diagnostics;
using MoonSharp.Interpreter;

namespace NesCore.Scripting;

/// <summary>What the Lua host needs from the frontend (all members are called on the emulation thread under the emulation lock).</summary>
public class LuaEnvironment
{
    /// <summary>Netplay is active: memory writes, joypad.set, state loads and bus hooks are disabled.</summary>
    public virtual bool NetplayActive => false;
    public virtual bool Paused { get; set; }
    /// <summary>Emulation speed percent (0 = unlimited).</summary>
    public virtual int SpeedPercent { get; set; } = 100;
    /// <summary>Called after a script loaded a save state (reset rewind, refresh the front buffer, flush audio).</summary>
    public virtual void StateLoaded() { }
    /// <summary>Returns null when loading a save state from a script is allowed, otherwise the reason.</summary>
    public virtual string? StateLoadBlocked() => null;
    /// <summary>Returns null when scripts may write memory / set input (memory.write*, joypad.set), otherwise the reason
    /// (RetroAchievements hardcore mode).</summary>
    public virtual string? WriteBlocked() => null;
    /// <summary>Currently loaded ROM's file name without extension (emu.romname()).</summary>
    public virtual string RomName => "";
    /// <summary>The active movie / TAS editor project (movie.* functions), or null.</summary>
    public virtual LuaMovieInfo? Movie => null;
    /// <summary>Saves the numbered save-state slot (savestate.saveslot, BizHawk). Returns null on success, else the reason.</summary>
    public virtual string? SaveSlot(int slot) => "save-state slots are not available here";
    /// <summary>Loads the numbered save-state slot (savestate.loadslot). Returns null on success, else the reason.</summary>
    public virtual string? LoadSlot(int slot) => "save-state slots are not available here";
    /// <summary>Source of a module for require / dofile (e.g. "x_functions" -> x_functions.lua next to the script), or null.</summary>
    public virtual string? ReadModule(string name) => null;

    // ---- Mesen API extras (LuaHost.Mesen2.cs). Defaults suit a headless host (tests).

    /// <summary>The debugger scripts use (emu.breakExecution / step / execute / resume, codeBreak, getCdlData): the frontend's shared one,
    /// attached if needed, so a debugger window sees the same state. Called under the emulation lock.</summary>
    public virtual Debugger AcquireDebugger(Nes nes)
    {
        if (nes.Debugger == null) nes.AttachDebugger(new Debugger(nes));
        return nes.Debugger!;
    }
    /// <summary>The script stopped and no longer needs the debugger it acquired; <paramref name="attachedByScript"/>: no debugger was
    /// attached before the script asked for one.</summary>
    public virtual void ReleaseDebugger(Nes nes, bool attachedByScript)
    {
        if (attachedByScript && nes.Debugger is { } d) { if (d.Broken) d.Continue(); nes.DetachDebugger(); }
    }
    /// <summary>A script made the debugger stop (emu.breakExecution / step / execute): show the debugger so the user can resume.</summary>
    public virtual void ScriptBreak() { }
    /// <summary>emu.stop(exitCode): the script asks to stop the emulation (Mesen stops the game; frontends pause it).</summary>
    public virtual void StopEmulation(int exitCode) { Paused = true; }
    /// <summary>emu.rewind(seconds): returns null on success, otherwise the reason.</summary>
    public virtual string? Rewind(int seconds) => "rewind is not available here";
    /// <summary>Is the key down (Windows virtual-key code; see <see cref="MesenKeys"/>)? Only while the emulator has the focus.</summary>
    public virtual bool IsKeyDown(int vk) => false;
    /// <summary>Mouse over the game picture: X/Y in NES pixels (-1 when outside), buttons.</summary>
    public virtual LuaMouse Mouse => new(-1, -1, false, false, false);
    /// <summary>The app's data folder (emu.getScriptDataFolder() creates LuaScriptData/&lt;script&gt; in it), or null.</summary>
    public virtual string? DataFolder => null;
    /// <summary>Scripts may open files with io.open / io.lines (Mesen's "allow access to I/O and OS functions"). Off unless the
    /// host turns it on: a script could then read and write any file the user can.</summary>
    public virtual bool AllowFileAccess => false;

    // ---- input display (LuaHost.InputDisplay.cs)

    /// <summary>The front end's input display (inputdisplay.get / set change its look while the script runs), or null: the script
    /// then has one of its own that nothing shows.</summary>
    public virtual InputDisplay? InputDisplay => null;
    /// <summary>The running console, whose input layout input.layout() and inputdisplay.* use; null = the NES.</summary>
    public virtual Systems.IConsoleCore? Core => null;
    /// <summary>The front end's layer switches (layers.* change them as View > Layers does), or null: the script then has its own,
    /// which still change the running core's picture.</summary>
    public virtual Systems.LayerSettings? Layers => null;

    /// <summary>Helper for frontends: reads <paramref name="name"/> (or name + ".lua") from <paramref name="dir"/>, refusing paths outside it.</summary>
    public static string? ReadModuleFrom(string? dir, string name)
    {
        if (string.IsNullOrEmpty(dir) || string.IsNullOrWhiteSpace(name)) return null;
        try
        {
            string root = Path.GetFullPath(dir);
            foreach (var cand in new[] { name, name.Replace('.', Path.DirectorySeparatorChar) + ".lua", name + ".lua" })
            {
                string full = Path.GetFullPath(Path.Combine(root, cand));
                if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(full)) return File.ReadAllText(full);
            }
        }
        catch { }
        return null;
    }
}

/// <summary>Mouse state for scripts (emu.getMouseState, input.get): position in NES pixels (-1 = not over the picture), buttons,
/// and the position in the view's output pixels (the overlay's pixels, bars included; -1 = outside the view or not reported)
/// for gui.mouse and the bars' m:mouse().</summary>
public readonly record struct LuaMouse(int X, int Y, bool Left, bool Right, bool Middle, int ViewX = -1, int ViewY = -1);

/// <summary>
/// Lua scripting host (MoonSharp, Lua 5.2 dialect with the Lua 5.3 operators rewritten by <see cref="Lua53"/>, FCEUX/BizHawk-flavoured API; see scripts/README in the repo).
/// Threading: every member except <see cref="Overlay"/>, <see cref="Running"/> and the console accessors must be called
/// on the emulation thread / under the host's emulation lock. The script's main body is a coroutine resumed once per frame.
/// </summary>
public sealed partial class LuaHost : IBusHooks
{
    const string FrameTag = "\u0001frame";
    const int ConsoleMax = 2000;

    readonly Nes _nes;
    readonly LuaEnvironment _env;
    Script? _script;
    DynValue? _main;
    bool _inMain;
    readonly OverlayBuilder _draw = new();
    long _used;                 // Stopwatch ticks of Lua execution so far this frame
    long _frameIndex;           // host frames since Start (graph de-duplication)

    /// <summary>Per-frame Lua time budget (infinite loop watchdog), milliseconds.</summary>
    public int FrameBudgetMs { get; set; } = 250;
    /// <summary>Lua VM instructions between watchdog checks.</summary>
    public int AutoYieldInstructions { get; set; } = 4000;

    /// <summary>Latest drawing, safe to read from any thread.</summary>
    public volatile OverlayFrame Overlay = OverlayFrame.Empty;
    public volatile bool Running;
    public string? ScriptName { get; private set; }
    public string? LastError { get; private set; }
    /// <summary>True when the last stop was caused by an error.</summary>
    public bool Failed => LastError != null;
    /// <summary>The script's main body has run to its end and the script lives on in its callbacks (the way Mesen scripts run).</summary>
    public bool MainFinished => Running && _main?.Coroutine.State == CoroutineState.Dead;

    /// <summary>A console line was produced (may be raised on the emulation thread).</summary>
    public event Action<string>? ConsoleLine;
    /// <summary>Running/stopped state changed.</summary>
    public event Action? StateChanged;

    readonly List<string> _console = new();
    public int ConsoleVersion { get; private set; }

    public LuaHost(Nes nes, LuaEnvironment env) { _nes = nes; _env = env; _target = _draw; }

    public string[] ConsoleSnapshot() { lock (_console) return _console.ToArray(); }
    public void ClearConsole() { lock (_console) { _console.Clear(); ConsoleVersion++; } }

    public void Print(string line)
    {
        lock (_console)
        {
            _console.Add(line);
            if (_console.Count > ConsoleMax) _console.RemoveRange(0, _console.Count - ConsoleMax);
            ConsoleVersion++;
        }
        ConsoleLine?.Invoke(line);
    }

    // ------------------------------------------------------------------ lifecycle

    /// <summary>Compiles and starts a script. Runs the main body up to its first emu.frameadvance(). Returns false (and prints the error) on failure.</summary>
    public bool Start(string code, string name)
    {
        Stop(false);
        LastError = null;
        ExitCode = null;
        ScriptName = name;
        _draw.Clear();
        _used = 0; _frameIndex = 0;
        _target = _draw;
        try
        {
            _script = new Script(CoreModules.Preset_SoftSandbox);
            _script.Options.DebugPrint = s => Print(s);
            _script.Options.CheckThreadAccess = false;
            RegisterApi();
            RegisterTas(_script.Globals); // LuaHost.Tas.cs
            PrepareSystem(_script.Globals); // LuaHost.Systems.cs: the running console; the NES-only functions off the NES
            var fn = _script.LoadString(Lua53.Translate(code), null, name); // Lua 5.3 operators (Lua53.cs)
            PrepareMesen2(code);          // LuaHost.Mesen2.cs
            _main = _script.CreateCoroutine(fn);
            _main.Coroutine.AutoYieldCounter = AutoYieldInstructions;
        }
        catch (InterpreterException ex) { Fail(ex); return false; }
        catch (Exception ex) { Fail(ex); return false; }
        Running = true;
        StateChanged?.Invoke();
        RunMain();
        Publish();
        FlushCanvases();
        return Running || LastError == null;
    }

    /// <summary>Stops the script (runs registerexit callbacks, removes hooks, clears the overlay).</summary>
    public void Stop() => Stop(true);

    void Stop(bool announce)
    {
        bool was = _script != null;
        if (_script != null && _exit.Count > 0 && LastError == null)
        {
            foreach (var f in _exit.ToArray()) CallFn(f, noFail: true);
        }
        _script = null; _main = null;
        _before.Clear(); _after.Clear(); _exit.Clear();
        _wr = _rd = Array.Empty<Hook>(); _ex = Array.Empty<Hook>();
        Array.Clear(_rw); Array.Clear(_execMask); _execCount = 0;
        _graphs.Clear(); _states.Clear(); ResetCompat(); ResetMesen(); CloseCanvases(); CloseFiles();
        if (was) ScriptMargins.ClearReserve(); // gui.reserve: the picture gets its room back
        if (was) ScriptInputDisplay.ClearScript(); // the user's input display look comes back
        _padMask = _padBits = 0;
        _frameEdits.Clear();
        ClearCorePads();
        ResetKeyboard();
        UpdateHooks();
        bool wasRunning = Running;
        Running = false;
        Overlay = OverlayFrame.Empty;
        _draw.Clear();
        if (was && announce) Print("Script stopped.");
        if (wasRunning || was) StateChanged?.Invoke();
    }

    void Fail(Exception ex)
    {
        if (StopIfRequested()) return; // emu.stop: not an error
        string msg = ex is InterpreterException ie ? (ie.DecoratedMessage ?? ie.Message) : ex.GetType().Name + ": " + ex.Message;
        Print("Lua error: " + msg);
        LastError = msg;
        // keep whatever was drawn so far visible? no: errors stop the script and clear its overlay
        _failing = true;
        try { Stop(false); } finally { _failing = false; }
        Print("Script stopped due to an error.");
    }
    bool _failing;

    // ------------------------------------------------------------------ frame integration

    /// <summary>Call before Nes.ApplyInput/RunFrame: runs registerbefore callbacks and applies joypad.set overrides.</summary>
    public PortInput BeforeFrame(PortInput input)
    {
        if (_script == null || StopIfSystemChanged()) return input;
        _used = 0; _frameIndex++; _ownFrames++;
        UpdatePictureScale();
        if (!OnNes) FollowCoreCpus(); // another game's processors get the hooks (LuaHost.Hooks.cs)
        if (!_persist) _draw.Clear();
        CompatBeforeFrame();
        foreach (var f in _before.ToArray()) { if (_script == null) break; CallFn(f); }
        foreach (var f in _inputPolled.ToArray()) { if (_script == null) break; CallFn(f, false, D(0)); } // Mesen inputPolled: emu.setInput applies to this frame
        if (_padMask != 0)
        {
            for (int i = 0; i < 4; i++)
            {
                byte m = (byte)(_padMask >> (i * 8)), b = (byte)(_padBits >> (i * 8));
                if (m == 0) continue;
                input[i] = (byte)((input[i] & ~m) | b);
            }
            _padMask = _padBits = 0;
        }
        input = ApplyCorePads(input); // another system's buttons (LuaHost.Systems.cs)
        input = ApplyFrameEdits(input); // input.set / input.plug (LuaHost.Devices.cs)
        return ApplyScriptKeys(input); // LuaHost.Keyboard.cs
    }

    /// <summary>Call after a completed Nes.RunFrame: runs registerafter callbacks, resumes the script's main body and publishes the overlay.</summary>
    public void AfterFrame()
    {
        if (_script == null || StopIfSystemChanged()) return;
        CountCoreLag(); // LuaHost.SystemApi.cs
        CompatAfterFrame();
        foreach (var f in _after.ToArray()) { if (_script == null) break; CallFn(f); }
        RunGuiFn();
        if (_script != null) RunMain();
        ApplyPendingRewind();
        Publish();
        FlushCanvases();
    }

    void Publish()
    {
        if (_script == null && !_failing) { Overlay = OverlayFrame.Empty; return; }
        int timed = AddTimedDraws(); // Mesen draws with a frame count / delay (LuaHost.Mesen.cs)
        if (_draw.Count == 0) Overlay = OverlayFrame.Empty;
        else
        {
            var snap = _draw.Snapshot(CoreFrameCount());
            ScaleToFront(snap.Cmds); // picture pixels to the host's front pixels (LuaHost.Systems.cs)
            Overlay = snap;
        }
        _draw.RemoveLast(timed);
        if (_draw.Overflowed) { Print("Warning: too many draw calls in one frame (limit " + OverlayBuilder.MaxCommands + ")"); }
    }

    // ------------------------------------------------------------------ running Lua

    bool IsFrameYield(DynValue r) => r.Type == DataType.String && r.String == FrameTag;

    void RunMain()
    {
        if (_main == null) return;
        var co = _main.Coroutine;
        if (co.State == CoroutineState.Dead) return;
        _inMain = true;
        try
        {
            var r = Drive(co, null);
            if (co.State == CoroutineState.Dead) { /* body finished: callbacks keep working */ }
            StopIfRequested(); // emu.stop caught by a pcall
        }
        catch (InterpreterException ex) { Fail(ex); }
        catch (Exception ex) { Fail(ex); }
        finally { _inMain = false; }
    }

    /// <summary>Resumes <paramref name="co"/> until it finishes or yields for a frame, auto-yields count against the frame budget.</summary>
    DynValue Drive(Coroutine co, DynValue[]? args)
    {
        long budget = FrameBudgetMs * Stopwatch.Frequency / 1000;
        long t0 = Stopwatch.GetTimestamp();
        DynValue r = args == null ? co.Resume() : co.Resume(args);
        while (true)
        {
            long now = Stopwatch.GetTimestamp();
            _used += now - t0; t0 = now;
            if (co.State == CoroutineState.Dead || IsFrameYield(r)) return r;
            if (_used > budget)
                throw new ScriptRuntimeException($"script used more than {FrameBudgetMs} ms in one frame without calling emu.frameadvance() (infinite loop?)");
            r = co.Resume();
        }
    }

    /// <summary>Calls a Lua function (event callback) in its own coroutine; returns false on error (script is stopped).</summary>
    bool CallFn(DynValue fn, bool noFail = false, params DynValue[] args) => CallFnCore(fn, noFail, args) != null;

    /// <summary>Calls a Lua function and returns its first result (Nil when it returned nothing), or null on error (script is stopped).</summary>
    DynValue? CallFnValue(DynValue fn, params DynValue[] args) => CallFnCore(fn, false, args);

    DynValue? CallFnCore(DynValue fn, bool noFail, DynValue[] args)
    {
        if (_script == null) return null;
        try
        {
            var co = _script.CreateCoroutine(fn);
            co.Coroutine.AutoYieldCounter = AutoYieldInstructions;
            var r = Drive(co.Coroutine, args);
            if (IsFrameYield(r)) throw new ScriptRuntimeException("emu.frameadvance() can only be called from the script's main body");
            if (r.Type == DataType.Tuple) r = r.Tuple.Length > 0 ? r.Tuple[0] : DynValue.Nil;
            if (!noFail && StopIfRequested()) return null; // emu.stop caught by a pcall
            return r ?? DynValue.Nil;
        }
        catch (InterpreterException ex) { if (!noFail) Fail(ex); else if (!_stopRequested) Print("Lua error: " + (ex.DecoratedMessage ?? ex.Message)); return null; }
        catch (Exception ex) { if (!noFail) Fail(ex); return null; }
    }
}
