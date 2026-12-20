using Android.Content;
using GbaCore;

namespace NesAndroid;

/// <summary>Menu > Super NES (video standard), Game Boy Advance (BIOS: Auto / built-in / the user's gba_bios.bin, imported
/// with the file picker into the app's files), Master System / Game Gear (video standard, region, FM unit), Virtual Boy (how
/// the two eyes are shown) and Pokémon Mini (BIOS like the GBA's, shaking the phone as the shock sensor, the rumble motor on the
/// vibrator), and what the activity changes for the running console (on-screen controls).</summary>
public partial class MainActivity
{
    const int RequestGbaBios = 95, RequestPmBios = 93;
    const string PrefPmBios = "pm_bios", PrefPmShake = "pm_shake", PrefPmRumble = "pm_rumble";
    const string PrefSnesRegion = "snes_region", PrefGbaBios = "gba_bios", PrefSmsVideo = "sms_video", PrefSmsRegion = "sms_region", PrefSmsFm = "sms_fm", PrefVbDisplay = "vb_display";
    /// <summary>The Virtual Boy display modes (VbCore.VbDisplayMode order) as stored in the preferences.</summary>
    static readonly string[] VbDisplayKeys = ["anaglyph", "left", "sidebyside", "crosseye"];

    void LoadSnesGbaPrefs()
    {
        _host.SnesRegionSetting = Store.GetString(PrefSnesRegion, "auto") switch { "ntsc" => false, "pal" => true, _ => null };
        GbaBiosFile.Mode = (GbaBiosMode)Math.Clamp(Store.GetInt(PrefGbaBios, 0), 0, 2);
        LoadAddOnPrefs();
        _host.SmsPalSetting = Store.GetString(PrefSmsVideo, "auto") switch { "ntsc" => false, "pal" => true, _ => null };
        _host.SmsJapanSetting = Store.GetString(PrefSmsRegion, "auto") switch { "japan" => true, "export" => false, _ => null };
        _host.SmsFmSetting = Store.GetBoolean(PrefSmsFm, true);
        _host.SetVbDisplayMode((VbCore.VbDisplayMode)Math.Max(0, Array.IndexOf(VbDisplayKeys, Store.GetString(PrefVbDisplay, "anaglyph"))));
        PmCore.PmBios.Mode = (PmCore.PmBiosMode)Math.Clamp(Store.GetInt(PrefPmBios, 0), 0, 2);
        _host.PmShakeSetting = Store.GetBoolean(PrefPmShake, true);
        _host.PmRumbleSetting = Store.GetBoolean(PrefPmRumble, true);
    }

    void BuildConsoleRows()
    {
        Section("Super NES");
        Choice("Video standard", new[] { "Auto", "NTSC (60 Hz)", "PAL (50 Hz)" },
            () => _host.SnesRegionSetting switch { false => 1, true => 2, _ => 0 }, SetSnesRegion, () => !_host.NetplayActive);
        Caption(() => "Auto: the one the cartridge was made for. A change restarts a running Super NES game.");
        BuildAddOnRows(); // MainActivity.SnesAddOn.cs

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

        Section("Virtual Boy");
        Choice("Display", new[] { "Anaglyph", "Left eye", "Side by side", "Cross-eye" }, () => (int)_host.VbDisplayModeSetting, i =>
        {
            Store.Edit()!.PutString(PrefVbDisplay, VbDisplayKeys[Math.Clamp(i, 0, VbDisplayKeys.Length - 1)])!.Apply();
            _host.SetVbDisplayMode((VbCore.VbDisplayMode)Math.Clamp(i, 0, VbDisplayKeys.Length - 1));
        }, () => true, 2);
        Caption(() => "Anaglyph: both eyes in one picture for red / cyan glasses. Left eye: one eye in red on black. Side by side and "
            + "cross-eye: both pictures next to each other (twice as wide) for parallel or crossed viewing. Takes effect at once.");

        Section("Pokémon Mini");
        Choice("BIOS", new[] { "Auto", "Built-in", "bios.min" }, () => (int)PmCore.PmBios.Mode, i => SetPmBiosMode((PmCore.PmBiosMode)i), () => !_host.NetplayActive);
        var pickPm = PanelButton("Import bios.min…", Leave(PickPmBios));
        _panelRefresh.Add(() => pickPm.Text = "Import bios.min" + (_host.HasPmBios ? " (set)" : "") + "…");
        Row(pickPm);
        Caption(() => "Auto: your bios.min when imported, else BeamRacer's built-in BIOS. A change restarts a running Pokémon Mini game.");
        Toggle("Shake the phone to shake the game", () => _host.PmShakeSetting, v =>
        {
            Store.Edit()!.PutBoolean(PrefPmShake, v)!.Apply();
            _host.PmShakeSetting = v;
        });
        Toggle("Rumble on the phone's vibrator", () => _host.PmRumbleSetting, v =>
        {
            Store.Edit()!.PutBoolean(PrefPmRumble, v)!.Apply();
            _host.PmRumbleSetting = v;
        });
        Caption(() => (_host.Motion?.Available == false ? "This device has no accelerometer: use the SHAKE button. " : "")
            + "Games with a shock sensor react to a firm flick of the phone or the on-screen SHAKE button (a controller key can be bound in Controllers).");
    }

    void SetPmBiosMode(PmCore.PmBiosMode m)
    {
        if (m == PmCore.PmBiosMode.Original && !_host.HasPmBios) { PickPmBios(); return; } // nothing to run it with yet
        PmCore.PmBios.Mode = m;
        Store.Edit()!.PutInt(PrefPmBios, (int)m)!.Apply();
        if (_host.PmActive) _host.ApplyConsoleSettings();
    }

    void PickPmBios()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestPmBios); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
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
        if (requestCode == RequestPmBios) return HandlePmBiosResult(resultCode, data);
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

    bool HandlePmBiosResult(Result resultCode, Intent? data)
    {
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            _host.SetPmBios(ReadUri(data.Data));
            Toast.MakeText(this, "Pokémon Mini BIOS set", ToastLength.Short)!.Show();
            if (_host.PmActive && PmCore.PmBios.Mode != PmCore.PmBiosMode.BuiltIn) _host.ApplyConsoleSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "Pokémon Mini BIOS: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }

    /// <summary>After a game was loaded (any way): the on-screen and controller buttons of its console; the NES's light gun,
    /// paddle and mat modes only for NES games.</summary>
    void ApplyConsoleControls()
    {
        var sys = _host.RunningSystem;
        _controls.ConsoleLayout = sys;
        if (GamepadInput.Ready) GamepadInput.Router.System = sys;
        if (!_host.NesActive) { _controls.ZapperMode = _controls.PaddleMode = _controls.PowerPadMode = false; _controls.Invalidate(); }
    }

    /// <summary>The message for a game the cores cannot run (null: not one of those).</summary>
    static string? UnsupportedGameMessage(Exception ex) => ex switch
    {
        SnesCore.SnesUnsupportedChipException c => "This Super NES game cannot run in BeamRacer yet: " + c.Message + ".",
        GbaUnsupportedCartException g => "This Game Boy Advance cartridge cannot run in BeamRacer: " + g.Message,
        SnesCore.SnesAddOnBiosMissingException b => $"The Sufami Turbo / Satellaview BIOS is set to Original, and no {SnesCore.SnesAddOnBios.Name(b.AddOn)} BIOS was imported. Import it in the menu (Super NES), or choose Auto or Built-in.",
        GbaBiosMissingException => "The Game Boy Advance BIOS is set to gba_bios.bin, and none was imported. Import it in the menu (Game Boy Advance > Import gba_bios.bin), or choose Auto or Built-in.",
        PmCore.PmBiosMissingException => "The Pokémon Mini BIOS is set to bios.min, and none was imported. Import it in the menu (Pokémon Mini > Import bios.min), or choose Auto or Built-in.",
        _ => null,
    };
}
