using AtariCore;
using CommodoreCore;
using FmTownsCore;
using MsxCore;
using NesCore;
using NesCore.Display;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// One run of the app: the settings (the same settings.json as the Windows app), the platform (Avalonia keys, SDL sound and
/// controllers), the emulation host and the plugins. The window and the headless selftest both start from here.
/// </summary>
sealed class AppSession : IDisposable
{
    public Settings Settings { get; }
    public AvaloniaPlatform Platform { get; }
    public EmulatorHost Host { get; }
    /// <summary>The bindings in effect (keys and controller buttons, hotkeys).</summary>
    public InputMap Map { get; private set; } = InputMap.Defaults();

    /// <summary>New bindings in effect and kept in the settings (the Controllers window's OK).</summary>
    public void SetMap(InputMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        Map = map.Clone();
        Settings.InputMap = Map.ToSettings();
        Host.Input.Resolver = new InputResolver(Map);
    }
    /// <summary>The on-screen display items shown (View &gt; On-screen display); the input display's choice goes to the host.</summary>
    public NesCore.OsdItems Osd
    {
        get => _osd;
        set { _osd = value; Host.InputDisplay.UserEnabled = (value & NesCore.OsdItems.InputDisplay) != 0; }
    }
    NesCore.OsdItems _osd;

    /// <summary>The NES input setup the user chose (Input menu); a game's suggestion replaces it only while that game runs.</summary>
    public NesCore.InputConfig ManualInput { get; set; }

    /// <summary>The save-state slot the Save / Load state commands use (0-9).</summary>
    public int Slot { get; set; } = 1;

    AppSession(Settings settings, AvaloniaPlatform platform, EmulatorHost host) { Settings = settings; Platform = platform; Host = host; }

    /// <summary>Loads the settings and plugins and starts the host. A test run (<paramref name="testRun"/>) keeps every file it
    /// writes in a throwaway folder, never writes settings.json, never asks about plugins and never drives a controller's motors
    /// or lights; <paramref name="audio"/> replaces the sound device (the selftest's capture).</summary>
    public static AppSession Create(bool testRun, Func<int, IHostAudio>? audio = null)
    {
        if (testRun) Settings.TestDir = Path.Combine(Path.GetTempPath(), "BeamRacer-avalonia-test-" + Environment.ProcessId);
        var settings = testRun ? new Settings() : Settings.Load();
        settings.NoSave = testRun;
        HostStartup.ApplyFirmwareChoices(settings);
        // a plugin the user has not decided on is left for the Windows app's question (no trust dialog here yet)
        HostStartup.LoadPlugins(settings, typeof(AppSession).Assembly, testRun, approveAll: false, _ => null);
        var platform = new AvaloniaPlatform(allowDeviceOutput: !testRun, audio);
        var host = new EmulatorHost(platform);
        var session = new AppSession(settings, platform, host);
        session.ApplySettings();
        host.Start();
        return session;
    }

    /// <summary>The host's options from the settings, as the Windows window sets them next to its menu items.</summary>
    void ApplySettings()
    {
        var s = Settings;
        var h = Host;
        Map = InputMap.FromSettings(s.InputMap);
        HdPackModel.Init(h, s); // the remembered packs and the use setting, as the Windows app's View > HD pack
        h.Input.Resolver = new InputResolver(Map);
        h.SpeedPercent = s.Speed;
        h.Sync = (EmulatorHost.SyncMode)Math.Clamp(s.SyncMode, 0, 3);
        h.FastForwardPercent = s.FastForwardSpeed;
        h.FrameSkip = s.FrameSkip;
        h.PitchCorrectAudio = s.PitchCorrectAudio;
        h.RewindEnabled = s.RewindEnabled;
        h.RewindSpeed = s.RewindSpeed = NesCore.RewindBuffer.ValidSpeed(s.RewindSpeed);
        h.RewindSeconds = s.RewindSeconds = NesCore.RewindBuffer.ValidLength(s.RewindSeconds);
        h.RewindInStates = s.RewindInStates;
        h.Pal60 = s.Pal60;
        h.ShowSlowdownIndicator = s.ShowSlowdownIndicator;
        h.AutoStateOnClose = s.AutoStateOnClose;
        h.AutoSave.IntervalMinutes = Array.IndexOf(NesCore.AutoStates.IntervalChoices, s.AutoSaveMinutes) >= 0 ? s.AutoSaveMinutes : NesCore.AutoStates.DefaultIntervalMinutes;
        h.RemoveSpriteLimit = s.RemoveSpriteLimit;
        h.EmulateOamCorruption = s.EmulateOamCorruption;
        h.UseSuggestedRevisions = s.UseSuggestedRevisions;
        h.GbBootIntro = s.GameBoyBootIntro;
        h.SmsFmSetting = s.SmsFm;
        h.SmsPhaserSetting = s.SmsPhaser;
        h.MdSixButtonSetting = s.MdSixButton;
        h.MdLowPassSetting = s.MdLowPass;
        h.MdLadderSetting = s.MdLadder;
        h.McdCartRamSetting = s.McdCartRam;
        h.PceSixButtonSetting = s.PceSixButton;
        h.PceMultitapSetting = s.PceMultitap;
        h.PmRumbleSetting = s.PmRumble;
        h.GwArtworkFolderSetting = s.GwArtworkFolder;
        h.GwLibraryFolder = () => s.Library.EffectiveFolder;
        h.C64SwapJoysticksSetting = s.C64SwapJoysticks;
        h.CbmBorderSetting = s.CbmBorder;
        var enh = NesCore.Systems.EnhancementSet.Empty;
        foreach (var f in NesCore.Systems.EnhancementSet.All)
            enh = enh.With(f, NesCore.Systems.Enhancements.Parse(s.Enhancements.GetValueOrDefault(NesCore.Systems.EnhancementSet.Key(f))));
        h.EnhancementSettings = enh;
        h.MsxFmSetting = s.MsxFm;
        h.MsxMouseSetting = s.MsxMouse;
        h.TownsMouseSetting = s.TownsMouse;
        h.PlatformSettings = s.PlatformSettings;
        NesEmu.SystemMenusModel.ApplySettings(s, h); // the per-system choices the Emulation menu sets (models, revisions, regions, ROM files)
        h.StereoAudio = s.StereoAudio;
        h.Volume = NesCore.Audio.MasterVolume.Clamp(s.Volume);
        h.Muted = s.Muted;
        // the NES palette the Windows app chose, or the Next / Previous NES palette hotkeys (a .pal file the Windows app loaded too)
        int palette = s.PaletteId;
        if (palette == NesCore.Palettes.Custom)
        {
            try { NesCore.Palettes.LoadPal(File.ReadAllBytes(s.PaletteFile)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException) { palette = NesCore.Palettes.Default; }
        }
        if (palette >= 0 && palette <= NesCore.Palettes.Custom) NesCore.Palettes.Select(palette);
        h.RunAhead = Math.Clamp(s.RunAhead, 0, 4);
        h.ReduceSlowdown = (SlowdownReduction)Math.Clamp(s.ReduceSlowdown, 0, (int)SlowdownReduction.Fixed100);
        h.InputDisplay.Options = s.InputDisplay;
        KeyboardMenuModel.Apply(h, s); // symbolic typing (Input > Type characters)
        h.KeyboardBindingsFor = id => Settings.KeyboardMaps.TryGetValue(id, out var t) ? NesCore.KeyboardBindings.Parse(t) : null; // the Keyboard tab's PC keys
        ManualInput = InputSetup.Manual(s);
        h.SetInputConfig(ManualInput);
        InputSetup.SetTurbo(h, s, s.TurboRate);
        Osd = HudText.FromSettings(s);
        // the per-system model and firmware choices, mapped as the Windows window maps them (MainForm.Consoles.cs, .Msx.cs,
        // .Commodore.cs, .FmTowns.cs); to move into BeamRacer.Host with the Windows window's copies (docs/AVALONIA.md)
        h.SufamiSlotBPath = s.SufamiSlotB.Length > 0 ? s.SufamiSlotB : null;
        h.SmsPalSetting = s.SmsVideo switch { "ntsc" => false, "pal" => true, _ => null };
        h.SmsJapanSetting = s.SmsRegion switch { "japan" => true, "export" => false, _ => null };
        h.MdRegionSetting = s.MdRegion switch { "japan" => MdCore.MdRegion.Japan, "usa" => MdCore.MdRegion.Usa, "europe" => MdCore.MdRegion.Europe, _ => null };
        h.PceTurboGrafxSetting = s.PceRegion switch { "pce" => false, "tg16" => true, _ => null };
        h.CbmPalSetting = s.CbmVideo switch { "pal" => true, "ntsc" => false, _ => null };
        h.CbmFirmwareSetting = s.CbmFirmware switch { "builtin" => CbmFirmwareChoice.BuiltIn, "original" => CbmFirmwareChoice.Original, _ => CbmFirmwareChoice.Auto };
        h.MsxModelSetting = s.MsxMachine switch { "msx1" => MsxModel.Msx1, "msx2" => MsxModel.Msx2, _ => null };
        h.MsxRegionSetting = s.MsxRegion switch { "japan" => MsxRegion.Japan, "europe" => MsxRegion.Europe, "usa" => MsxRegion.Usa, _ => null };
        h.MsxPalSetting = s.MsxVideo switch { "50" => true, "60" => false, _ => null };
        h.MsxFirmwareSetting = s.MsxFirmware switch { "builtin" => MsxFirmwareChoice.BuiltIn, "original" or "library" => MsxFirmwareChoice.Original, _ => MsxFirmwareChoice.Auto };
        h.TownsFirmwareSetting = s.TownsFirmware is "original" or "library" ? TownsFirmwareChoice.Original : TownsFirmwareChoice.Auto;
        ApplyAtari8Settings();
    }

    /// <summary>The Atari 400/800/XL/XE choices (model, video standard, OS), mapped as the Windows window's MainForm.Atari8.cs.</summary>
    public void ApplyAtari8Settings()
    {
        var s = Settings;
        var h = Host;
        h.A8ModelSetting = s.A8Model switch { "800" => Atari8Model.Atari800, "xe" => Atari8Model.Xe, _ => Atari8Model.Xl };
        h.A8PalSetting = s.A8Video switch { "pal" => true, "ntsc" => false, _ => null };
        h.A8PreferOriginal = s.A8Firmware != "builtin";
        string fw = s.A8Firmware;
        h.A8Roms = () => fw == "library" ? Atari8RomFiles.LibraryRoms() : Atari8RomFiles.Read(s.A8Roms) ?? Atari8RomFiles.LibraryRoms();
    }

    /// <summary>The display options in effect for the running game (the settings', fitted to its system).</summary>
    public DisplayOptions View => Host.OptionsForRunning(Settings.Display);

    /// <summary>RetroAchievements badge and user picture caches (AppCommands.InitAchievements; null before).</summary>
    public NesCore.Achievements.RaImageCache? RaBadges { get; set; }
    public NesCore.Achievements.RaImageCache? RaAvatars { get; set; }

    public void Dispose()
    {
        Host.Achievements?.Dispose();
        RaBadges?.Dispose();
        RaAvatars?.Dispose();
        Host.Dispose();
        Platform.Dispose();
    }
}
