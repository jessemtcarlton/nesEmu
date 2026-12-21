using Android.Content;
using GbaCore;

namespace NesAndroid;

/// <summary>Menu > Super NES (video standard), Game Boy Advance (BIOS: Auto / built-in / the user's gba_bios.bin, imported
/// with the file picker into the app's files) and Master System / Game Gear (video standard, region, FM unit), and what the
/// activity changes for the running console (on-screen controls).</summary>
public partial class MainActivity
{
    const int RequestGbaBios = 95;
    const string PrefSnesRegion = "snes_region", PrefGbaBios = "gba_bios", PrefSmsVideo = "sms_video", PrefSmsRegion = "sms_region", PrefSmsFm = "sms_fm";
    const string PrefMdRegion = "md_region", PrefMdSix = "md_six", PrefMdLowPass = "md_lowpass", PrefMdLadder = "md_ladder";
    static readonly string[] MdRegionKeys = ["auto", "usa", "japan", "europe"];

    void LoadSnesGbaPrefs()
    {
        _host.SnesRegionSetting = Store.GetString(PrefSnesRegion, "auto") switch { "ntsc" => false, "pal" => true, _ => null };
        GbaBiosFile.Mode = (GbaBiosMode)Math.Clamp(Store.GetInt(PrefGbaBios, 0), 0, 2);
        _host.SmsPalSetting = Store.GetString(PrefSmsVideo, "auto") switch { "ntsc" => false, "pal" => true, _ => null };
        _host.SmsJapanSetting = Store.GetString(PrefSmsRegion, "auto") switch { "japan" => true, "export" => false, _ => null };
        _host.SmsFmSetting = Store.GetBoolean(PrefSmsFm, true);
        _host.MdRegionSetting = Store.GetString(PrefMdRegion, "auto") switch
        {
            "usa" => MdCore.MdRegion.Usa, "japan" => MdCore.MdRegion.Japan, "europe" => MdCore.MdRegion.Europe, _ => null,
        };
        _host.MdSixButtonSetting = Store.GetBoolean(PrefMdSix, true);
        _host.MdLowPassSetting = Store.GetBoolean(PrefMdLowPass, true);
        _host.MdLadderSetting = Store.GetBoolean(PrefMdLadder, true);
        if (_controls != null) _controls.SixButtons = _host.MdSixButtonSetting; // null while the activity starts
    }

    void BuildConsoleRows()
    {
        // the running platform's own commands (the Atari consoles' switches: difficulty, TV type)
        if (_host.RunningPlatform is { Commands.Count: > 0 } platform)
        {
            Section(platform.Name);
            foreach (var command in platform.Commands)
                Row(PanelButton(command.Label, () =>
                {
                    if (_host.RunPluginCommand(command) is { } why) Toast.MakeText(this, why, ToastLength.Short)!.Show();
                    else Toast.MakeText(this, command.Label + ": done", ToastLength.Short)!.Show();
                }));
        }
        Section("Super NES");
        Choice("Video standard", new[] { "Auto", "NTSC (60 Hz)", "PAL (50 Hz)" },
            () => _host.SnesRegionSetting switch { false => 1, true => 2, _ => 0 }, SetSnesRegion, () => !_host.NetplayActive);
        Caption(() => "Auto: the one the cartridge was made for. A change restarts a running Super NES game.");

        Section("Game Boy Advance");
        Choice("BIOS", new[] { "Auto", "Built-in", "gba_bios.bin" }, () => (int)GbaBiosFile.Mode, i => SetGbaBiosMode((GbaBiosMode)i), () => !_host.NetplayActive);
        var pick = PanelButton("Import gba_bios.bin…", Leave(PickGbaBios));
        _panelRefresh.Add(() => pick.Text = "Import gba_bios.bin" + (_host.HasGbaBios ? " (set)" : "") + "…");
        Row(pick);
        Caption(() => "Auto: your gba_bios.bin when imported, else BeamRacer's built-in BIOS. A change restarts a running GBA game.");

        Section("Master System / Game Gear");
        Choice("Video standard", new[] { "Auto", "NTSC (60 Hz)", "PAL (50 Hz)" },
            () => _host.SmsPalSetting switch { false => 1, true => 2, _ => 0 }, i => SetSega(PrefSmsVideo, i, "ntsc", "pal"), () => !_host.NetplayActive);
        Choice("Console region", new[] { "Auto", "Japan", "Export" },
            () => _host.SmsJapanSetting switch { true => 1, false => 2, _ => 0 }, i => SetSega(PrefSmsRegion, i, "japan", "export"), () => !_host.NetplayActive);
        Toggle("FM sound unit (Japanese consoles)", () => _host.SmsFmSetting, v =>
        {
            Store.Edit()!.PutBoolean(PrefSmsFm, v)!.Apply();
            LoadSnesGbaPrefs();
            if (_host.SmsActive) _host.ApplyConsoleSettings();
        }, () => !_host.NetplayActive);
        Caption(() => "Auto: PAL for European releases, the region by the game. The FM unit plays FM music in Japanese games that support it. A change restarts a running game.");

        Section("Mega Drive / Genesis");
        Choice("Console", new[] { "Auto", "USA (60 Hz)", "Japan (60 Hz)", "Europe (50 Hz)" },
            () => Math.Max(0, Array.IndexOf(MdRegionKeys, Store.GetString(PrefMdRegion, "auto"))),
            i => { Store.Edit()!.PutString(PrefMdRegion, MdRegionKeys[Math.Clamp(i, 0, 3)])!.Apply(); MdChanged(true); }, () => !_host.NetplayActive);
        Toggle("Six-button pads", () => _host.MdSixButtonSetting, v => { Store.Edit()!.PutBoolean(PrefMdSix, v)!.Apply(); MdChanged(true); }, () => !_host.NetplayActive);
        Toggle("Low-pass filter (Model 1 sound)", () => _host.MdLowPassSetting, v => { Store.Edit()!.PutBoolean(PrefMdLowPass, v)!.Apply(); MdChanged(false); });
        Toggle("Ladder effect (Model 1 FM)", () => _host.MdLadderSetting, v => { Store.Edit()!.PutBoolean(PrefMdLadder, v)!.Apply(); MdChanged(false); });
        Caption(() => "Auto: the console the game's header allows (its file name's region first, then USA, Japan, Europe). Three-button pads suit the few games that misread a six-button pad. Console and pads restart a running game.");
    }

    /// <summary>A Mega Drive setting changed: the console and pads re-insert a running game, the sound options apply at once.</summary>
    void MdChanged(bool reload)
    {
        LoadSnesGbaPrefs();
        if (!_host.MdActive) return;
        if (reload) _host.ApplyConsoleSettings();
        else _host.ApplyMdSound();
    }

    /// <summary>A Master System / Game Gear choice: 0 = auto, 1 / 2 = the two values.</summary>
    void SetSega(string pref, int i, string one, string two)
    {
        Store.Edit()!.PutString(pref, i switch { 1 => one, 2 => two, _ => "auto" })!.Apply();
        LoadSnesGbaPrefs();
        if (_host.SmsActive) _host.ApplyConsoleSettings();
    }

    void SetSnesRegion(int i)
    {
        _host.SnesRegionSetting = i switch { 1 => false, 2 => true, _ => null };
        Store.Edit()!.PutString(PrefSnesRegion, i switch { 1 => "ntsc", 2 => "pal", _ => "auto" })!.Apply();
        if (_host.SnesActive) _host.ApplyConsoleSettings();
    }

    void SetGbaBiosMode(GbaBiosMode m)
    {
        if (m == GbaBiosMode.Original && !_host.HasGbaBios) { PickGbaBios(); return; } // nothing to run it with yet
        GbaBiosFile.Mode = m;
        Store.Edit()!.PutInt(PrefGbaBios, (int)m)!.Apply();
        if (_host.GbaActive) _host.ApplyConsoleSettings();
    }

    void PickGbaBios()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestGbaBios); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleGbaBiosResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestGbaBios) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            _host.SetGbaBios(ReadUri(data.Data));
            Toast.MakeText(this, "Game Boy Advance BIOS set", ToastLength.Short)!.Show();
            if (_host.GbaActive && GbaBiosFile.Mode != GbaBiosMode.BuiltIn) _host.ApplyConsoleSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "GBA BIOS: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }

    /// <summary>After a game was loaded (any way): the on-screen and controller buttons of its console; the NES's light gun,
    /// paddle and mat modes only for NES games.</summary>
    void ApplyConsoleControls()
    {
        var sys = _host.RunningSystem;
        _controls.SixButtons = _host.MdSixButtonSetting;
        _controls.ConsoleLayout = sys;
        if (GamepadInput.Ready) GamepadInput.Router.System = sys;
        if (!_host.NesActive) { _controls.ZapperMode = _controls.PaddleMode = _controls.PowerPadMode = false; _controls.Invalidate(); }
    }

    /// <summary>The message for a game the cores cannot run (null: not one of those).</summary>
    static string? UnsupportedGameMessage(Exception ex) => ex switch
    {
        SnesCore.SnesUnsupportedChipException c => "This Super NES game cannot run in BeamRacer yet: " + c.Message + ".",
        GbaUnsupportedCartException g => "This Game Boy Advance cartridge cannot run in BeamRacer: " + g.Message,
        GbaBiosMissingException => "The Game Boy Advance BIOS is set to gba_bios.bin, and none was imported. Import it in the menu (Game Boy Advance > Import gba_bios.bin), or choose Auto or Built-in.",
        _ => null,
    };
}
