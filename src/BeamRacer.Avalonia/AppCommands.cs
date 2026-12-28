using NesCore.Display;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>What the window must do for a command (dialogs and the status line); the selftest passes a stand-in.</summary>
interface IAppUi
{
    /// <summary>The Open game dialog; <paramref name="asSystem"/> opens the file as that system (a raw cartridge dump).</summary>
    void OpenGameDialog(NesCore.Systems.ConsoleSystem? asSystem = null);
    void ShowLibrary();
    /// <summary>The help window at a page ("manual/controls.md#players"; "" = the contents).</summary>
    void ShowHelp(string target);
    void Exit();
    /// <summary>A short message in the status line.</summary>
    void Status(string text);
    /// <summary>Asks for the Game &amp; Watch artwork folder (the folder of .mgw files) and keeps it.</summary>
    void ChooseGwArtworkFolder();
    /// <summary>Tools &gt; Run a Lua script: asks for a .lua file and runs it (<see cref="AppCommands.RunLua"/>).</summary>
    void OpenLuaDialog();
}

/// <summary>
/// The app's commands, for the menus and the hotkeys: one place for both, with no window types. Every command does what the
/// Windows app's command of the same name does through the same host call.
/// </summary>
sealed class AppCommands(AppSession session, IAppUi ui)
{
    public AppSession Session => session;
    public IAppUi Ui => ui;
    EmulatorHost Host => session.Host;
    /// <summary>Slow motion's speed (percent), as the Windows app's default.</summary>
    const int SlowMotionPercent = 50;

    public void OpenGame(string path, NesCore.Systems.ConsoleSystem? asSystem = null)
    {
        try
        {
            Host.LoadRom(path, null, asSystem);
            session.Settings.AddRecent(path);
            session.Settings.Save();
            ui.Status("Loaded " + Path.GetFileName(path));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            ui.Status("Could not open the game: " + e.Message);
        }
    }

    public void CloseGame()
    {
        if (!Host.IsLoaded) return;
        string? note = Host.CloseGame();
        ui.Status(note ?? "Game closed");
    }

    public void SaveState()
    {
        try { Host.SaveState(session.Slot); ui.Status($"Saved state {session.Slot}"); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { ui.Status("Save state: " + e.Message); }
    }

    public void LoadState()
    {
        try
        {
            if (!Host.HasState(session.Slot)) { ui.Status($"State {session.Slot} is empty"); return; }
            Host.LoadState(session.Slot);
            ui.Status($"Loaded state {session.Slot}");
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException) { ui.Status("Load state: " + e.Message); }
    }

    public void LoadAutoState()
    {
        try { Host.LoadAutoState(0); ui.Status("Loaded the auto state"); }
        catch (Exception e) when (e is InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException) { ui.Status("Auto state: " + e.Message); }
    }

    public void SelectSlot(int slot)
    {
        session.Slot = Math.Clamp(slot, 0, 9);
        ui.Status($"State slot {session.Slot}" + (Host.HasState(session.Slot) ? "" : " (empty)"));
    }

    public void TogglePause() { Host.SetPausedSynced(!Host.Paused); ui.Status(Host.Paused ? "Paused" : "Running"); }
    public void Reset() { Host.Reset(); ui.Status("Reset"); }
    public void PowerCycle() { Host.PowerCycle(); ui.Status("Power cycle"); }
    public void FrameAdvance() { if (!Host.Paused) Host.SetPausedSynced(true); Host.StepFrame(); }

    public void ToggleFastForward()
    {
        Host.FastForwardLocked = !Host.FastForwardLocked;
        ui.Status(Host.FastForwardLocked ? "Fast-forward on" : "Fast-forward off");
    }

    public void ToggleSlowMotion() => SetSpeed(Host.SpeedPercent is > 0 and < 100 ? 100 : SlowMotionPercent);

    public void SetSpeed(int percent)
    {
        Host.SpeedPercent = session.Settings.Speed = percent;
        session.Settings.Save();
        ui.Status(percent == 0 ? "Speed: unlimited" : percent == 100 ? "Normal speed" : $"Speed {percent}%");
    }

    public void Screenshot()
    {
        if (!Host.IsLoaded) return;
        var (w, h) = Host.FrameSource;
        var px = new uint[w * h];
        lock (Host.FrontLock)
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) px[y * w + x] = 0xFF000000u | (uint)Host.Front[y * NesCore.Ppu.Width + x];
        Directory.CreateDirectory(Settings.ScreenshotDir);
        string path = Path.Combine(Settings.ScreenshotDir, $"{Host.RomName}-{DateTime.Now:yyyyMMdd-HHmmss}.png");
        try { PngWriter.Save(path, px, w, h); ui.Status("Screenshot: " + path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ui.Status("Screenshot: " + e.Message); }
    }

    /// <summary>The last script run from Tools (Restart runs it again).</summary>
    public string? LuaPath { get; private set; }

    /// <summary>Tools &gt; Run a Lua script: runs the file on the running game, any system (LuaHost.Systems.cs), as the Windows
    /// app's Lua window does; the script's console lines that report errors go to the status line.</summary>
    public void RunLua(string path)
    {
        if (Host.Hardcore) { ui.Status("Lua scripting is off in RetroAchievements hardcore mode"); return; }
        LuaPath = path;
        Host.Lua.ClearConsole();
        bool ok = Host.RunLuaScript(path);
        var lines = Host.Lua.ConsoleSnapshot();
        ui.Status(ok ? "Lua: running " + Path.GetFileName(path) : "Lua: " + (lines.Length > 0 ? lines[^1] : "the script did not start"));
    }

    /// <summary>Tools &gt; Stop the Lua script.</summary>
    public void StopLua()
    {
        Host.StopLuaScript();
        ui.Status("Lua: stopped");
    }

    /// <summary>Tools &gt; Restart the Lua script.</summary>
    public void RestartLua() { if (LuaPath != null) RunLua(LuaPath); }

    /// <summary>Changes a setting, saves settings.json and applies it to the host.</summary>
    public void Set(Action<Settings> change, Action<EmulatorHost, Settings>? apply = null)
    {
        ArgumentNullException.ThrowIfNull(change);
        change(session.Settings);
        apply?.Invoke(Host, session.Settings);
        session.Settings.Save();
    }

    /// <summary>Emulation &gt; Game &amp; Watch artwork folder: searched first for a game's .mgw package, from the next start of a
    /// game (empty: the game's folder and the library only), as in the Windows app.</summary>
    public void SetGwArtworkFolder(string path)
    {
        Set(x => x.GwArtworkFolder = path, (h, x) => h.GwArtworkFolderSetting = x.GwArtworkFolder);
        ui.Status(path.Length > 0 ? "Game & Watch artwork from " + path + " (at the next start of a game)" : "Game & Watch artwork: the game's folder and the library only");
    }

    /// <summary>Changes an Atari computer setting; a running Atari computer power-cycles into it, as in the Windows app.</summary>
    public void SetAtari8(Action<Settings> change)
    {
        Set(change);
        session.ApplyAtari8Settings();
        if (Host.A8Active) Host.ApplyConsoleSettings();
    }

    /// <summary>Changes a display option (the picture follows at the next frame).</summary>
    public void SetDisplay(Action<DisplayOptions> change) => Set(s => { ArgumentNullException.ThrowIfNull(change); change(s.Display); s.Display.Normalize(); });

    /// <summary>
    /// A hotkey pressed (a key in the window, or a controller button polled by the window's timer). Held hotkeys (fast forward,
    /// rewind, Vs. coins, microphone) are read by the emulation thread itself. Hotkeys of features the app does not have yet
    /// say so in the status line.
    /// </summary>
    public void RunHotkey(Hotkey h)
    {
        switch (h)
        {
            case Hotkey.ToggleFastForward: ToggleFastForward(); break;
            case Hotkey.ToggleSlowMotion: ToggleSlowMotion(); break;
            case Hotkey.Pause: TogglePause(); break;
            case Hotkey.FrameAdvance: FrameAdvance(); break;
            case Hotkey.Reset: Reset(); break;
            case Hotkey.PowerCycle: PowerCycle(); break;
            case Hotkey.SaveState: SaveState(); break;
            case Hotkey.LoadState: LoadState(); break;
            case Hotkey.NextSlot: SelectSlot((session.Slot + 1) % 10); break;
            case Hotkey.PreviousSlot: SelectSlot((session.Slot + 9) % 10); break;
            case >= Hotkey.Slot0 and <= Hotkey.Slot9: SelectSlot(h - Hotkey.Slot0); break;
            case Hotkey.Screenshot or Hotkey.ScreenshotFiltered: Screenshot(); break;
            case Hotkey.CloseGame: CloseGame(); break;
            case Hotkey.LoadAutoState: LoadAutoState(); break;
            case >= Hotkey.ToggleLayer1 and <= Hotkey.ToggleLayer8: { string t; lock (Host.EmuLock) t = Host.Layers.Toggle(Host.Core, h - Hotkey.ToggleLayer1); ui.Status(t); break; }
            case Hotkey.ResetLayers: { string t; lock (Host.EmuLock) t = Host.Layers.ResetAll(Host.Core); ui.Status(t); break; } // AppMenus.Layers.cs
            case Hotkey.SwitchDiskSide: if (Host.DiskSides > 0) Host.NextDiskSide(); break;
            case Hotkey.FastForward or Hotkey.Rewind or Hotkey.VsCoin1 or Hotkey.VsCoin2 or Hotkey.VsService or Hotkey.Microphone or Hotkey.PokemonMiniShake:
                break; // held: the emulation thread reads them
            default: ui.Status(h + ": not in the cross-platform app yet"); break;
        }
    }
}
