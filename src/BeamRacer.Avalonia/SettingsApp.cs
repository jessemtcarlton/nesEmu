using NesEmu;
using B = NesEmu.BatterySyncModel;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// What the Settings window's model (<see cref="SettingsModel.IApp"/>) needs from this app: its dialogs and status line, the
/// windows its button rows open, and the settings this app applies itself after a row changed them (the on-screen display's
/// items, the Game Boy camera, hardcore mode, the debug servers, the sync folder). The model has set and saved the settings
/// already when <see cref="Changed"/> is called.
/// </summary>
sealed class SettingsApp(AppCommands c) : SettingsModel.IApp
{
    AppSession S => c.Session;

    public void Status(string text) => c.Ui.Status(text);
    public void Warn(string title, string text) => c.Ui.Warn(title, text);
    public Task<bool> Ask(string title, string text) => c.Ui.Ask(title, text);
    public Task<string?> PickFile(string title, IReadOnlyList<(string Name, string[] Patterns)> types) => c.Ui.PickFile(title, types, null);
    // one file at a time here (IAppUi picks one), as the Emulation menu's 32X item does
    public async Task<IReadOnlyList<string>?> PickFiles(string title, IReadOnlyList<(string Name, string[] Patterns)> types) =>
        await c.Ui.PickFile(title, types, null).ConfigureAwait(true) is { } file ? new[] { file } : null;
    public Task<string?> PickFolder(string title) => c.Ui.PickFolder(title);
    public void SystemChanged() => c.RefreshPointer();
    public string HotkeyText(Hotkey hotkey) => S.Map.HotkeyText(hotkey);
    public string HdrStatus => c.Ui.HdrStatus; // the Direct3D 11 view's line (Windows), or why there is none

    /// <summary>The NES's devices changed (the model stored them as the user's choice): the session's copy and the mouse follow.</summary>
    public void RefreshPointer()
    {
        S.ManualInput = InputSetup.Manual(S.Settings);
        c.RefreshPointer();
    }

    public void Changed(SettingRow? row)
    {
        var s = S.Settings;
        switch (row?.Key)
        {
            case null: // Cancel or Reset this page: anything may have changed
                S.ManualInput = InputSetup.Manual(s);
                S.Osd = HudText.FromSettings(s);
                c.ApplySensors();
                c.ApplyHardcoreSetting();
                DebugServers();
                // strict hardware mode lives in the host's debug tools, which the model's Cancel does not touch
                if (S.Host.StrictMode != s.StrictHardware && !S.Host.SetStrictMode(s.StrictHardware, out _)) { s.StrictHardware = S.Host.StrictMode; s.Save(); }
                c.RefreshPointer();
                c.Ui.RendererSettingsChanged();
                break;
            case var k when k.StartsWith("osd-", StringComparison.Ordinal):
                S.Osd = HudText.FromSettings(s);
                break;
            case "gb-camera":
                c.ApplySensors();
                break;
            case "ra-hardcore":
                c.ApplyHardcoreSetting();
                break;
            case "ide-server" or "gdb-server":
                DebugServers();
                break;
            case "renderer":
                c.Ui.Status("Renderer: " + (!s.SkiaShaders ? "CPU filters" : GpuPicture.NoGpu ? "GPU shaders asked for, but Skia has no GPU here: the CPU filters draw" : "GPU shaders (Skia)"));
                break;
            case "renderer-d3d":
                c.Ui.RendererSettingsChanged();
                c.Ui.Status(s.Direct3DView ? "Renderer: the Direct3D 11 game view (Skia draws if it cannot start)" : "Renderer: Skia (" + c.Ui.RendererName + ")");
                break;
            case "hdr" or "hdr-nits":
                c.Ui.RendererSettingsChanged();
                break;
            case "sync-folder" when s.SyncFolder is { } folder:
                if (B.SetSyncFolder(s, folder) is { } refusal) { s.SyncFolder = null; s.Save(); c.Ui.Warn("BeamRacer", refusal); }
                else _ = c.SyncNow();
                break;
            default:
                break; // the picture, the FPS line, the library and the DATs are read where they are used
        }
    }

    /// <summary>The IDE debug server and the GDB server as the settings now ask (started or stopped; refused in hardcore mode and netplay).</summary>
    void DebugServers()
    {
        var h = S.Host;
        var s = S.Settings;
        if (s.DebugServer != (h.DapPort != 0)) c.Ui.Status(IdeToolsModel.ToggleDap(h, s));
        if (s.GdbServer != (h.GdbPort != 0)) c.Ui.Status(IdeToolsModel.ToggleGdb(h, s));
        // a refused start leaves the server off: the setting says so too
        if (s.DebugServer != (h.DapPort != 0) || s.GdbServer != (h.GdbPort != 0))
        {
            s.DebugServer = h.DapPort != 0;
            s.GdbServer = h.GdbPort != 0;
            s.Save();
        }
    }

    public void Open(string key)
    {
        var h = S.Host;
        switch (key)
        {
            case "controllers": c.Ui.ShowControllers(); break;
            case "gb-tilt": c.Ui.ShowTiltControls(); break;
            case "sync-now": _ = c.SyncNow(); break;
            case "sync-stop": c.Ui.Status(B.StopSync(S.Settings)); break;
            case "plugins": c.Ui.ShowInfo(InfoWindow.Plugins); break;
            case "vr-settings": c.Ui.ShowVrSettings(); break;
            case "ra-login":
                if (h.Achievements == null) c.Ui.Status("RetroAchievements is not available");
                else if (h.Achievements.IsLoggedIn) c.Ui.ShowAchievements(); // its buttons log out and switch user
                else c.Ui.ShowRaLogin();
                break;
            default: c.Ui.Status(key + ": not in the cross-platform app yet"); break;
        }
    }
}
