using NesCore.Display;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>What the window must do for a command (dialogs and the status line); the selftest passes a stand-in.</summary>
interface IAppUi
{
    /// <summary>The Open game dialog; <paramref name="asSystem"/> opens the file as that system (a raw cartridge dump).</summary>
    void OpenGameDialog(NesCore.Systems.ConsoleSystem? asSystem = null);
    /// <summary>The library window; <paramref name="systemsIfMany"/> opens it on its Systems view when it holds more than one system.</summary>
    void ShowLibrary(bool systemsIfMany = false);

    /// <summary>Input &gt; Controllers, buttons and hotkeys.</summary>
    void ShowControllers();
    /// <summary>Input &gt; Datach barcode: the barcode window (Datach games).</summary>
    void ShowBarcode();
    /// <summary>File &gt; Memory cards: the memory card manager (MemoryCardsWindow).</summary>
    void ShowMemoryCards();
    /// <summary>The Settings window (File &gt; Settings…) at a page by its id (SettingsModel.Pages; null: the running system's page, else the first).</summary>
    void ShowSettings(string? pageId);
    /// <summary>Emulation &gt; Game Boy &gt; Tilt controls.</summary>
    void ShowTiltControls();
    /// <summary>The help window at a page ("manual/controls.md#players"; "" = the contents).</summary>
    void ShowHelp(string target);
    /// <summary>The clipboard's text, or null when it holds none (Input &gt; Paste text into the machine).</summary>
    Task<string?> ClipboardText();
    /// <summary>View &gt; Fullscreen: the picture alone on the screen (the menu shows while the mouse is at the top edge).</summary>
    void ToggleFullscreen();
    /// <summary>Fullscreen now.</summary>
    bool IsFullscreen { get; }
    /// <summary>Help &gt; Licences… and Help &gt; Plugins….</summary>
    void ShowInfo(InfoWindow window);
    void Exit();
    /// <summary>A short message in the status line.</summary>
    void Status(string text);
    /// <summary>Asks for the Game &amp; Watch artwork folder (the folder of .mgw files) and keeps it.</summary>
    void ChooseGwArtworkFolder();
    /// <summary>Tools &gt; Run a Lua script: asks for a .lua file and runs it (<see cref="AppCommands.RunLua"/>).</summary>
    void OpenLuaDialog();
    /// <summary>A message the user must see (a game that cannot open), with an OK button.</summary>
    void Warn(string title, string text);
    /// <summary>A yes / no question; true for yes.</summary>
    Task<bool> Ask(string title, string text);
    /// <summary>A file to open, or null; <paramref name="folder"/> is where the dialog starts (null: its own choice).</summary>
    Task<string?> PickFile(string title, IReadOnlyList<(string Name, string[] Patterns)> types, string? folder);

    /// <summary>Tools &gt; RetroAchievements &gt; Log in: the login window (on OK, <see cref="AppCommands.RaLoggedIn"/>).</summary>
    void ShowRaLogin();
    /// <summary>Tools &gt; RetroAchievements &gt; Achievements &amp; leaderboards.</summary>
    void ShowAchievements();
    /// <summary>Netplay &gt; Host game (true) or Join game.</summary>
    void ShowNetplay(bool host);
    /// <summary>Netplay &gt; Statistics.</summary>
    void ShowNetplayStats();

    /// <summary>Opens a tool or debug window (one of each; Cheats as a dialog).</summary>
    void ShowTool(ToolWindow tool);
    /// <summary>A folder (null: cancelled).</summary>
    Task<string?> PickFolder(string title);
    /// <summary>Opens a web page in the browser.</summary>
    Task<bool> OpenUrl(string url);
    /// <summary>A file to write (null: cancelled), with a suggested name.</summary>
    Task<string?> PickSaveFile(string title, (string Name, string[] Patterns) type, string suggestedName);
    /// <summary>Shows a folder in the file manager.</summary>
    void OpenFolder(string path);
    /// <summary>Renders <paramref name="movie"/> to <paramref name="path"/> with the progress window; the error, or null when written.</summary>
    Task<string?> RenderMovie(NesCore.Movie movie, string path, string movieName);

    /// <summary>The game view's HDR line (Settings &gt; Video output &gt; HDR status).</summary>
    string HdrStatus { get; }
    /// <summary>The renderer settings changed (the Direct3D 11 view on or off, the HDR choices): the game view follows.</summary>
    void RendererSettingsChanged();
    /// <summary>What draws the game now: "Direct3D 11 (adapter)", "GPU shaders (Skia)" or "CPU filters".</summary>
    string RendererName { get; }
    /// <summary>The VR settings window (Settings &gt; VR &gt; VR settings).</summary>
    void ShowVrSettings();
}

/// <summary>
/// The app's commands, for the menus and the hotkeys: one place for both, with no window types. Every command does what the
/// Windows app's command of the same name does through the same host call.
/// </summary>
sealed partial class AppCommands(AppSession session, IAppUi ui)
{
    public AppSession Session => session;
    public IAppUi Ui => ui;
    EmulatorHost Host => session.Host;
    /// <summary>Slow motion's speed (percent), as the Windows app's default.</summary>
    const int SlowMotionPercent = 50;

    /// <summary>
    /// Opens a game (with an IPS / UPS / BPS <paramref name="patch"/>; <paramref name="asSystem"/>: the console to run a raw dump
    /// on), as the Windows app's OpenRom: the recent files, the play history or the remembered patched game, and a message that
    /// says why a game cannot run. False when it did not open (the running game keeps running).
    /// </summary>
    public bool OpenGame(string path, NesCore.Systems.ConsoleSystem? asSystem = null, string? patch = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        string name = Path.GetFileName(path);
        SyncBeforeLoad(path, patch); // the newest battery save and states from the sync folder (AppCommands.Battery.cs)
        try { Host.LoadRom(path, patch, asSystem); }
        catch (InvalidDataException e) when (patch != null)
        {
            ui.Warn("BeamRacer - patch does not fit", $"The patch \"{Path.GetFileName(patch)}\" could not be applied to \"{name}\":\n\n{e.Message}\n\n" +
                "Patches are made for one exact version of a game (region, revision, with or without the 16-byte header); check the patch's readme." +
                (Host.IsLoaded ? "\n\nThe current game keeps running unchanged." : ""));
            return false;
        }
        catch (SnesCore.SnesUnsupportedChipException e)
        {
            ui.Warn("BeamRacer - enhancement chip not supported", "This Super NES game cannot run in BeamRacer yet.\n\n" + e.Message + ".");
            return false;
        }
        catch (Exception e) when (e is NesCore.FdsBiosMissingException or GbaCore.GbaBiosMissingException or SnesCore.SnesAddOnBiosMissingException
                                     or PmCore.PmBiosMissingException or MdCore.MarsBiosMissingException or MdCore.McdBiosMissingException
                                     || (e is InvalidDataException && e.Message is Ps1Core.Ps1BiosFile.MissingMessage or SaturnCore.SaturnBiosFile.MissingMessage))
        {
            // as the Windows app: the BIOS is set to "original only" and none was found, so ask for the file, then open the game again
            _ = LocateBiosAndOpen(e, path, asSystem, patch);
            return false;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException
                                     or ArgumentException or GbaCore.GbaUnsupportedCartException)
        {
            if (e is FileNotFoundException or DirectoryNotFoundException) { session.Settings.RemoveRecent(path, patch); session.Settings.Save(); }
            ui.Warn("BeamRacer", $"Could not load \"{name}\"{(patch != null ? " with the patch \"" + Path.GetFileName(patch) + "\"" : "")}:\n\n{e.Message}");
            return false;
        }
        AutoSelectDevices(); // AppCommands.Input.cs
        SyncInBackground(null); // the previous game's battery save was flushed by the load
        session.Settings.AddRecent(path, patch);
        if (patch != null) session.Settings.RememberPatched(path, patch, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        else LibraryText.RecordPlayed(session.Settings, path);
        session.Settings.Save();
        ui.Status(Host.PatchStatus ?? "Loaded " + (patch != null ? session.Settings.DisplayName(path, patch) : name));
        _ = OfferResume();
        return true;
    }

    /// <summary>After a game opened: its "on close" auto state is loaded, offered or left alone by File &gt; Auto states &gt; Resume
    /// when a game opens (not when states cannot be loaded now: hardcore, netplay, a movie, a music file), as the Windows app.</summary>
    async Task OfferResume()
    {
        var s = session.Settings;
        if (s.AutoResume == "never" || Host.AutoStatePath(0) is not { } path || !File.Exists(path)) return;
        if (Host.Hardcore || Host.NetplayActive || Host.Movies.Active || Host.Nsf != null) return;
        if (s.AutoResume != "always")
        {
            DateTime when = File.GetLastWriteTime(path);
            if (!await ui.Ask("BeamRacer - resume", $"Resume where you left off?\n\nThis game was closed on {when.ToString("f", System.Globalization.CultureInfo.CurrentCulture)}. " +
                    "No starts it from power on; the auto state stays in File > Auto states.\n\n(File > Auto states > Resume when a game opens: Ask, Always or Never)").ConfigureAwait(true))
                return;
        }
        LoadAutoState(0);
    }

    /// <summary>A game needs a BIOS the settings say must be the original, and none was found: the system's Set … BIOS question
    /// and file dialog (SystemMenusModel, as the Windows app asks), then the game opens again when one was installed.</summary>
    async Task LocateBiosAndOpen(Exception missing, string path, NesCore.Systems.ConsoleSystem? asSystem, string? patch)
    {
        var m = AppMenus.SystemModel(this);
        bool installed = missing switch
        {
            NesCore.FdsBiosMissingException => await m.LocateFdsBios(true).ConfigureAwait(true),
            GbaCore.GbaBiosMissingException => await m.LocateGbaBios(true).ConfigureAwait(true),
            SnesCore.SnesAddOnBiosMissingException s => await m.LocateAddOnBios(s.AddOn, true).ConfigureAwait(true),
            PmCore.PmBiosMissingException => await m.LocatePmBios(true).ConfigureAwait(true),
            MdCore.MarsBiosMissingException => await m.LocateMarsBios(true).ConfigureAwait(true),
            MdCore.McdBiosMissingException => await m.LocateMcdBios(true, missing.Message).ConfigureAwait(true),
            InvalidDataException when missing.Message == SaturnCore.SaturnBiosFile.MissingMessage => await m.LocateSaturnBios(missing.Message).ConfigureAwait(true),
            InvalidDataException => await m.LocatePs1Bios(missing.Message).ConfigureAwait(true), // the PlayStation's
            _ => false,
        };
        if (installed) OpenGame(path, asSystem, patch);
    }

    /// <summary>File &gt; Recent games: the list, newest first (a patched game as its ROM and patch), with whether each is there.</summary>
    public List<(string Rom, string? Patch, string Label, bool Exists)> RecentGames()
    {
        var list = new List<(string, string?, string, bool)>();
        foreach (var item in session.Settings.RecentFiles.ToList())
        {
            var (rom, patch) = NesCore.Library.PatchedGame.DecodeRecent(item);
            bool exists = File.Exists(rom) && (patch == null || File.Exists(patch));
            list.Add((rom, patch, patch == null ? Path.GetFileName(rom) : session.Settings.DisplayName(rom, patch), exists));
        }
        return list;
    }

    /// <summary>File &gt; Recent games &gt; Clear the list.</summary>
    public void ClearRecent()
    {
        session.Settings.RecentFiles.Clear();
        session.Settings.Save();
        ui.Status("Recent games cleared");
    }

    /// <summary>File &gt; Close game: the host ends everything of the game (auto state, saves...); then the library opens, on its
    /// Systems view when it holds more than one system, as in the Windows app.</summary>
    public void CloseGame(bool toLibrary = true)
    {
        if (!Host.IsLoaded) return;
        string? note = Host.CloseGame();
        ui.Status(note ?? "Game closed");
        if (toLibrary) ui.ShowLibrary(true);
    }

    public void SaveState()
    {
        try { Host.SaveState(session.Slot); ui.Status($"Saved state {session.Slot}"); SyncInBackground(Host.RomName); } // AppCommands.Battery.cs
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

    public void LoadAutoState() => LoadAutoState(0);

    /// <summary>Loads one of the game's auto states (0: on close, 1.. the periodic ones; File &gt; Auto states).</summary>
    public void LoadAutoState(int index)
    {
        DateTime? when = Host.AutoStatePath(index) is { } p && File.Exists(p) ? File.GetLastWriteTime(p) : null;
        try { Host.LoadAutoState(index); ui.Status("Loaded " + NesCore.AutoStates.Label(index, when)); }
        catch (Exception e) when (e is InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException) { ui.Status("Auto state: " + e.Message); }
    }

    public void SelectSlot(int slot)
    {
        session.Slot = Math.Clamp(slot, 0, 9);
        ui.Status($"State slot {session.Slot}" + (Host.HasState(session.Slot) ? "" : " (empty)"));
    }

    /// <summary>View &gt; Renderer &gt; Sync: how frames are paced (lock to the display refresh: the window's vblank clock).</summary>
    public void SetSync(EmulatorHost.SyncMode mode)
    {
        Host.Sync = mode;
        session.Settings.SyncMode = (int)mode;
        session.Settings.Save();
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
        string path = LibraryText.ScreenshotPath(Host.RomName, false); // the name the library's preview reads back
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

    /// <summary>Changes a display option (the picture follows at the next frame).</summary>
    /// <summary>View &gt; Renderer: the shader path (true; only where Skia has a GPU) or the CPU filters.</summary>
    public void SetRenderer(bool gpu)
    {
        Set(s => s.SkiaShaders = gpu);
        ui.Status("Renderer: " + (!gpu ? "CPU filters" : GpuPicture.NoGpu ? "GPU shaders asked for, but Skia has no GPU here: the CPU filters draw" : "GPU shaders (Skia)"));
    }

    /// <summary>Display settings: the options as a whole (live while the window is open; saved when <paramref name="save"/>).</summary>
    public void SetDisplayOptions(DisplayOptions o, bool save)
    {
        ArgumentNullException.ThrowIfNull(o);
        session.Settings.Display = o.Clone().Normalize();
        Host.SetGbPalette(o.GameBoyPalette == GameBoyPalette.ClassicGreen);
        if (save) session.Settings.Save();
    }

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
            case Hotkey.FrameAdvance: FrameAdvancePressed(); break;
            case Hotkey.FrameRewind: FrameRewindPressed(); break;
            case Hotkey.KeyboardCapture: ToggleKeyboardCapture(); break;
            case Hotkey.ToggleFamilyKeyboard: ToggleKeyboardKey(); break; // a computer's capture, else the Family BASIC keyboard mode
            case Hotkey.PasteText: _ = PasteToMachine(); break;
            case Hotkey.Fullscreen: ui.ToggleFullscreen(); break;
            case Hotkey.Reset: Reset(); break;
            case Hotkey.PowerCycle: PowerCycle(); break;
            case Hotkey.SaveState: SaveState(); break;
            case Hotkey.LoadState: LoadState(); break;
            case Hotkey.NextSlot: SelectSlot((session.Slot + 1) % 10); break;
            case Hotkey.PreviousSlot: SelectSlot((session.Slot + 9) % 10); break;
            case >= Hotkey.Slot0 and <= Hotkey.Slot9: SelectSlot(h - Hotkey.Slot0); break;
            case Hotkey.Screenshot or Hotkey.ScreenshotFiltered: Screenshot(); break;
            case Hotkey.CloseGame: CloseGame(); break;
            case Hotkey.RecordVideo: ToggleVideoHotkey(); break;
            case Hotkey.TasEditor: if (Host.MusicMode) ui.Status(TasProject.NotForMusic); else ui.ShowTool(ToolWindow.Tas); break;
            case Hotkey.LoadAutoState: LoadAutoState(); break;
            case Hotkey.PlayMovieFromStart: PlayMovieFromStart(); break;
            case Hotkey.ToggleReadOnly: ui.Status(Host.ToggleReadOnly()); break;
            case Hotkey.CycleTurboRate:
                int at = Array.IndexOf(InputSetup.TurboRates, session.Settings.TurboRate);
                SetTurbo(InputSetup.TurboRates[(at + 1) % InputSetup.TurboRates.Length]);
                break;
            case >= Hotkey.ToggleLayer1 and <= Hotkey.ToggleLayer8: { string t; lock (Host.EmuLock) t = Host.Layers.Toggle(Host.Core, h - Hotkey.ToggleLayer1); ui.Status(t); break; }
            case Hotkey.ResetLayers: { string t; lock (Host.EmuLock) t = Host.Layers.ResetAll(Host.Core); ui.Status(t); break; } // AppMenus.Layers.cs
            case Hotkey.SwitchDiskSide: if (Host.DiskSides > 0) Host.NextDiskSide(); break;
            case Hotkey.ToggleFrameCounter: ToggleOsd(NesCore.OsdItems.FrameCounter); break;
            case Hotkey.ToggleLagCounter: ToggleOsd(NesCore.OsdItems.LagCounter); break;
            case Hotkey.ToggleInputDisplay: ToggleOsd(NesCore.OsdItems.InputDisplay); break;
            case Hotkey.ToggleRerecordCount: ToggleOsd(NesCore.OsdItems.Rerecords); break;
            case Hotkey.ToggleMovieMode: ToggleOsd(NesCore.OsdItems.MovieMode); break;
            case Hotkey.ToggleInputDisplayMode:
                var io = session.Settings.InputDisplay;
                SetInputDisplay(io with { Mode = io.Mode == NesCore.InputDisplayMode.Text ? NesCore.InputDisplayMode.Diagram : NesCore.InputDisplayMode.Text });
                if ((session.Osd & NesCore.OsdItems.InputDisplay) == 0) ToggleOsd(NesCore.OsdItems.InputDisplay); // switching the look shows it
                break;
            case Hotkey.FastForward or Hotkey.Rewind or Hotkey.VsCoin1 or Hotkey.VsCoin2 or Hotkey.VsService or Hotkey.Microphone or Hotkey.PokemonMiniShake
                or Hotkey.ArcadeCoin3 or Hotkey.ArcadeCoin4 or Hotkey.ArcadeTest or Hotkey.ArcadeTilt:
                break; // held: the emulation thread reads them
            default:
                if (!RunSoundOrCycleHotkey(h)) ui.Status(h + ": not in the cross-platform app yet"); // AppCommands.Sound.cs
                break;
        }
    }
}
