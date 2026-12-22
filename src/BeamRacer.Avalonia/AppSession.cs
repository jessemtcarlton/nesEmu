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
        h.Input.Resolver = new InputResolver(Map);
        h.SpeedPercent = s.Speed;
        h.FastForwardPercent = s.FastForwardSpeed;
        h.FrameSkip = s.FrameSkip;
        h.PitchCorrectAudio = s.PitchCorrectAudio;
        h.RewindEnabled = s.RewindEnabled;
        h.Pal60 = s.Pal60;
        h.ShowSlowdownIndicator = s.ShowSlowdownIndicator;
        h.AutoStateOnClose = s.AutoStateOnClose;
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
        h.C64SwapJoysticksSetting = s.C64SwapJoysticks;
        h.CbmBorderSetting = s.CbmBorder;
        h.MsxFmSetting = s.MsxFm;
        h.MsxMouseSetting = s.MsxMouse;
        h.TownsMouseSetting = s.TownsMouse;
        h.PlatformSettings = s.PlatformSettings;
    }

    /// <summary>The display options in effect for the running game (the settings', fitted to its system).</summary>
    public DisplayOptions View => Host.OptionsForRunning(Settings.Display);

    public void Dispose()
    {
        Host.Dispose();
        Platform.Dispose();
    }
}
