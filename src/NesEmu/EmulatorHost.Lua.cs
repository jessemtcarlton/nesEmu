using NesCore.Scripting;

namespace NesEmu;

public sealed partial class EmulatorHost
{
    /// <summary>Lua scripting (see scripts/README.md). Start/Stop under <see cref="EmuLock"/>; its Overlay is thread-safe to read.</summary>
    public readonly LuaHost Lua;

    sealed class LuaEnv : LuaEnvironment
    {
        readonly EmulatorHost _h;
        public LuaEnv(EmulatorHost h) { _h = h; }
        public override bool NetplayActive => _h.Netplay != null;
        public override bool Paused { get => _h.Paused; set => _h.Paused = value; }
        public override int SpeedPercent { get => _h.SpeedPercent; set => _h.SpeedPercent = value; }
        public override string RomName => _h.RomName;
        public override string? StateLoadBlocked() => _h.Movies.Active || _h.Tas != null ? "not available while a movie is recording or playing (or in the TAS editor)" : null;
        public override LuaMovieInfo? Movie => _h.LuaMovie();
        public override void StateLoaded()
        {
            _h.ResetRewind();
            lock (_h.FrontLock) { Buffer.BlockCopy(_h.Nes.Ppu.FrameBuffer, 0, _h.Front, 0, _h.Front.Length * 4); _h.CopyFrontExtras(); }
            _h.ClearAudio();
        }
    }

    /// <summary>Loads and runs a Lua script file (restarting it if already running). Returns false when it failed to start (see console).</summary>
    public bool RunLuaScript(string path)
    {
        string code;
        try { code = File.ReadAllText(path); }
        catch (Exception ex) { Lua.Print("Cannot read script: " + ex.Message); return false; }
        bool ok;
        lock (EmuLock) ok = Lua.Start(code, Path.GetFileName(path));
        FrameReady?.Invoke(); // repaint even when paused
        return ok;
    }

    public void StopLuaScript()
    {
        lock (EmuLock) Lua.Stop();
        FrameReady?.Invoke();
    }
}
