using NesCore.Scripting;

namespace NesEmu;

public sealed partial class EmulatorHost
{
    /// <summary>Lua scripting (see scripts/README.md). Start/Stop under <see cref="EmuLock"/>; its Overlay is thread-safe to read.</summary>
    public readonly LuaHost Lua;
    /// <summary>Folder of the running script: require / dofile load modules from here only.</summary>
    string? _luaDir;

    sealed class LuaEnv : LuaEnvironment
    {
        readonly EmulatorHost _h;
        public LuaEnv(EmulatorHost h) { _h = h; }
        public override NesCore.InputDisplay? InputDisplay => _h.InputDisplay; // inputdisplay.* (LuaHost.InputDisplay.cs)
        public override NesCore.Systems.IConsoleCore? Core => _h.Core;
        public override NesCore.Systems.LayerSettings? Layers => _h.Layers;
        public override bool NetplayActive => _h.Netplay != null;
        public override bool Paused { get => _h.Paused; set => _h.Paused = value; }
        public override int SpeedPercent { get => _h.SpeedPercent; set => _h.SpeedPercent = value; }
        public override string RomName => _h.RomName;
        public override string? StateLoadBlocked() => _h.Hardcore ? "disabled in RetroAchievements hardcore mode"
            : _h.Movies.Active || _h.Tas != null ? "not available while a movie is recording or playing (or in the TAS editor)" : null;
        public override string? WriteBlocked() => _h.Hardcore ? "disabled in RetroAchievements hardcore mode" : null;
        public override LuaMovieInfo? Movie => _h.LuaMovie();
        public override string? SaveSlot(int slot)
        {
            if (slot < 0 || slot > 9) return "slots are 0-9";
            try { _h.SaveState(slot); return null; } catch (Exception ex) { return ex.Message; }
        }
        public override string? LoadSlot(int slot)
        {
            if (slot < 0 || slot > 9) return "slots are 0-9";
            if (StateLoadBlocked() is { } why) return why;
            try { _h.LoadState(slot); return null; } catch (Exception ex) { return ex.Message; }
        }
        public override string? ReadModule(string name) => ReadModuleFrom(_h._luaDir, name);
        public override void StateLoaded()
        {
            _h.ResetRewind();
            _h.Achievements?.OnStateLoaded();
            lock (_h.FrontLock) _h.CopyCoreFrame();
            _h.ClearAudio();
        }
        // ---- Mesen extras (debugger, rewind, keyboard / mouse, data folder)
        public override NesCore.Debugger AcquireDebugger(NesCore.Nes nes) => Viewers.DebuggerHub.Acquire(_h); // shared with the debugger window
        public override void ReleaseDebugger(NesCore.Nes nes, bool attachedByScript) => Viewers.DebuggerHub.Release(_h);
        public override void ScriptBreak() => _h.LuaBreak?.Invoke();
        public override void StopEmulation(int exitCode)
        {
            _h.Paused = true;
            _h.Notice?.Invoke("Lua script stopped the emulation (emu.stop, exit code " + exitCode + ")");
        }
        public override string? Rewind(int seconds) => _h.LuaRewind(seconds);
        public override bool IsKeyDown(int vk) => _h.Input.AppActive() && _h.Input.KeyState.Down(vk);
        public override LuaMouse Mouse
        {
            get
            {
                long m = Interlocked.Read(ref _h._luaMouse), v = Interlocked.Read(ref _h._luaMouseView);
                return new((short)m, (short)(m >> 16), (m & (1L << 32)) != 0, (m & (1L << 33)) != 0, (m & (1L << 34)) != 0, (int)v, (int)(v >> 32));
            }
        }
        public override string? DataFolder => Settings.DataDir;
    }

    /// <summary>A script stopped the emulation in the debugger (emu.breakExecution / step / execute): raised on the emulation thread.</summary>
    public event Action? LuaBreak;
    /// <summary>Mouse over the game picture for scripts: x (16 bits) | y (16 bits) | buttons (bit 32 left, 33 right, 34 middle); x = y = -1 outside.</summary>
    long _luaMouse = 0xFFFF_FFFF;
    /// <summary>The pointer in the view's output pixels for gui.mouse and the bars: x (low 32 bits) | y (high 32 bits); -1, -1 outside.</summary>
    long _luaMouseView = -1;

    /// <summary>The display reports the pointer (UI thread): position in NES pixels (-1 when outside the picture), buttons, and
    /// the position in the view's output pixels, the overlay's own (-1 when outside the view).</summary>
    public void SetLuaMouse(int x, int y, bool left, bool right, bool middle, int viewX = -1, int viewY = -1)
    {
        long m = (ushort)(short)x | ((long)(ushort)(short)y << 16) | (left ? 1L << 32 : 0) | (right ? 1L << 33 : 0) | (middle ? 1L << 34 : 0);
        Interlocked.Exchange(ref _luaMouse, m);
        Interlocked.Exchange(ref _luaMouseView, (uint)viewX | ((long)viewY << 32));
    }

    /// <summary>Loads and runs a Lua script file (restarting it if already running). Returns false when it failed to start (see console).</summary>
    public bool RunLuaScript(string path)
    {
        string code;
        try { code = File.ReadAllText(path); }
        catch (Exception ex) { Lua.Print("Cannot read script: " + ex.Message); return false; }
        _luaDir = Path.GetDirectoryName(Path.GetFullPath(path));
        bool ok;
        lock (EmuLock) ok = Lua.Start(code, Path.GetFileName(path));
        FrameReady?.Invoke(); // repaint even when paused
        return ok;
    }

    /// <summary>Runs script text that has no file (the editor's untitled buffer); <paramref name="dir"/> is the folder for require, if any.</summary>
    public bool RunLuaCode(string code, string name, string? dir)
    {
        _luaDir = dir;
        bool ok;
        lock (EmuLock) ok = Lua.Start(code, name);
        FrameReady?.Invoke();
        return ok;
    }

    public void StopLuaScript()
    {
        lock (EmuLock) Lua.Stop();
        FrameReady?.Invoke();
    }
}
