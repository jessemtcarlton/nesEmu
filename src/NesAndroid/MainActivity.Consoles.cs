using Android.Content;
using GbaCore;
using NesCore.Audio;

namespace NesAndroid;

/// <summary>Settings > Super NES (video standard), Game Boy Advance (BIOS: Auto / built-in / the user's gba_bios.bin, imported
/// with the file picker into the app's files), Master System / Game Gear (video standard, region, FM unit), Virtual Boy (how
/// the two eyes are shown) and Pokémon Mini (BIOS like the GBA's, shaking the phone as the shock sensor, the rumble motor on the
/// vibrator), and what the activity changes for the running console (on-screen controls).</summary>
public partial class MainActivity
{
    // request codes are unique across MainActivity's partial files (RequestSyncTree is 95, BatteryTransfer 76-79)
    const int RequestGbaBios = 94, RequestMarsBios = 93, RequestPmBios = 100;
    const string PrefPmBios = "pm_bios", PrefPmShake = "pm_shake", PrefPmRumble = "pm_rumble";
    const string PrefSuperFxTiming = "snes_superfx_timing", PrefSnesInterp = "snes_interpolation";
    const string PrefSnesRegion = "snes_region", PrefGbaBios = "gba_bios", PrefSmsVideo = "sms_video", PrefSmsRegion = "sms_region", PrefSmsFm = "sms_fm", PrefVbDisplay = "vb_display";
    const string PrefMarsBios = "mars_bios", PrefMdRegion = "md_region", PrefMdSix = "md_six", PrefMdLowPass = "md_lowpass", PrefMdLadder = "md_ladder";
    static readonly string[] MdRegionKeys = ["auto", "usa", "japan", "europe"];
    const string PrefPceRegion = "pce_region", PrefPceTap = "pce_tap", PrefPceSix = "pce_six";
    static readonly string[] PceRegionKeys = ["auto", "pce", "tg16"];
    /// <summary>The Virtual Boy display modes (NesCore.Display.StereoView order) as stored in the preferences.</summary>
    static readonly string[] VbDisplayKeys = ["anaglyph", "left", "sidebyside", "crosseye"];

    void LoadSnesGbaPrefs()
    {
        _host.SnesRegionSetting = Store.GetString(PrefSnesRegion, "auto") switch { "ntsc" => false, "pal" => true, _ => null };
        SnesCore.SnesSuperFx.DefaultTiming = (SnesCore.SuperFxTiming)Math.Clamp(Store.GetInt(PrefSuperFxTiming, 0), 0, 1);
        SnesCore.SnesDsp.DefaultInterpolation = SampleInterpolator.FromNumber(Store.GetInt(PrefSnesInterp, 0));
        GbaBiosFile.Mode = (GbaBiosMode)Math.Clamp(Store.GetInt(PrefGbaBios, 0), 0, 3);
        LoadAddOnPrefs();
        MdCore.MarsBiosFile.Mode = (MdCore.MarsBiosMode)Math.Clamp(Store.GetInt(PrefMarsBios, 0), 0, 3);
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
        LoadSegaCdPrefs(); // MainActivity.SegaCd.cs
        LoadPs1Prefs(); // MainActivity.PlayStation.cs
        LoadEnhancementPrefs(); // MainActivity.Enhancements.cs
        _host.PceTurboGrafxSetting = Store.GetString(PrefPceRegion, "auto") switch { "pce" => false, "tg16" => true, _ => null };
        _host.PceMultitapSetting = Store.GetBoolean(PrefPceTap, true);
        _host.PceSixButtonSetting = Store.GetBoolean(PrefPceSix, false);
        if (_controls != null) _controls.SixButtons = _host.RunningSystem == NesCore.Systems.ConsoleSystem.Saturn || SixButtonsFor(_host.RunningSystem); // null while the activity starts
        _host.SetVbDisplayMode((NesCore.Display.StereoView)Math.Max(0, Array.IndexOf(VbDisplayKeys, Store.GetString(PrefVbDisplay, "anaglyph"))));
        LoadStereoPrefs(); // MainActivity.Cardboard.cs
        PmCore.PmBios.Mode = (PmCore.PmBiosMode)Math.Clamp(Store.GetInt(PrefPmBios, 0), 0, 3);
        _host.PmShakeSetting = Store.GetBoolean(PrefPmShake, true);
        _host.PmRumbleSetting = Store.GetBoolean(PrefPmRumble, true);
    }

    /// <summary>Six-button pads for the running console's on-screen buttons (the Mega Drive's or the PC Engine's setting).</summary>
    bool SixButtonsFor(NesCore.Systems.ConsoleSystem s) =>
        NesCore.Systems.RomFiles.IsPcEngineFamily(s) ? _host.PceSixButtonSetting : _host.MdSixButtonSetting;

    void BuildConsoleRows()
    {
        // the running platform's own commands (the Atari consoles' switches: difficulty, TV type)
        if (_host.RunningPlatform is { Commands.Count: > 0 } platform)
        {
            Section(MenuScope.PlatformCommands, platform.Name);
            foreach (var command in platform.Commands)
                Row(PanelButton(command.Label, () =>
                {
                    if (_host.RunPluginCommand(command) is { } why) Toast.MakeText(this, why, ToastLength.Short)!.Show();
                    else Toast.MakeText(this, command.Label + ": done", ToastLength.Short)!.Show();
                }));
        }
    }

    /// <summary>Settings: the Super NES, Game Boy Advance, Master System / Game Gear, Virtual Boy, Pokémon Mini, Mega Drive, PC Engine
    /// and 32X pages (the Sega CD's: MainActivity.SegaCd.cs; the add-on rows: MainActivity.SnesAddOn.cs).</summary>
    void BindConsoleRows()
    {
        string[] standards = ["Auto", "NTSC (60 Hz)", "PAL (50 Hz)"];
        Bind("snes-region", () =>
        {
            Choice(RL, standards, () => _host.SnesRegionSetting switch { false => 1, true => 2, _ => 0 }, SetSnesRegion);
            Caption(() => "Auto: the one the cartridge was made for.");
        }, [PrefSnesRegion]);
        Bind("snes-superfx", () =>
        {
            Choice(RL, ["Match emulators", "Match documentation"], () => (int)SnesCore.SnesSuperFx.DefaultTiming, SetSuperFxTiming);
            Caption(() => "Emulators: as Mesen and bsnes. Documentation: as Nintendo's manual. Only Super FX games.");
        }, [PrefSuperFxTiming]);
        BindAddOnRows(); // MainActivity.SnesAddOn.cs
        Bind("snes-interp", () => Choice(RL, SampleInterpolator.Names, () => (int)SnesCore.SnesDsp.DefaultInterpolation, i =>
        {
            Store.Edit()!.PutInt(PrefSnesInterp, i)!.Apply();
            SnesCore.SnesDsp.DefaultInterpolation = SampleInterpolator.FromNumber(i); // output only: a running game hears it at once
        }, help: SampleInterpolator.Tip), [PrefSnesInterp],
            reset: () => SnesCore.SnesDsp.DefaultInterpolation = SampleInterpolator.FromNumber(Store.GetInt(PrefSnesInterp, 0)));

        Bind("gba-bios", () =>
        {
            Choice(RL, ["Auto", "Built-in", "gba_bios.bin", "Library"], () => (int)GbaBiosFile.Mode, i => { if (LibraryFirmwareOk(i == 3, "gba")) SetGbaBiosMode((GbaBiosMode)i); });
            Caption(() => "Auto: your gba_bios.bin when imported, else BeamRacer's built-in BIOS.");
        }, [PrefGbaBios]);
        Bind("gba-bios-set", () =>
        {
            var pick = PanelButton("Set gba_bios.bin…", Leave(PickGbaBios));
            OnRefresh(() => pick.Text = "Set gba_bios.bin" + (_host.HasGbaBios ? " (set)" : "") + "…");
            Row(pick);
        });

        Bind("sms-video", () =>
        {
            Choice(RL, standards, () => _host.SmsPalSetting switch { false => 1, true => 2, _ => 0 }, i => SetSega(PrefSmsVideo, i, "ntsc", "pal"));
            Caption(() => "Auto: PAL for European releases.");
        }, [PrefSmsVideo]);
        Bind("sms-region", () =>
        {
            Choice(RL, ["Auto", "Japan", "Export"], () => _host.SmsJapanSetting switch { true => 1, false => 2, _ => 0 }, i => SetSega(PrefSmsRegion, i, "japan", "export"));
            Caption(() => "Auto: the region by the game.");
        }, [PrefSmsRegion]);
        Bind("sms-fm", () =>
        {
            Toggle(RL + " (Japanese consoles)", () => _host.SmsFmSetting, v =>
            {
                Store.Edit()!.PutBoolean(PrefSmsFm, v)!.Apply();
                LoadSnesGbaPrefs();
                if (_host.SmsActive) RestartConsole();
            });
            Caption(() => "Plays FM music in the Japanese games that support it.");
        }, [PrefSmsFm]);

        Bind("vb-display", () =>
        {
            Choice(RL, ["Anaglyph", "Left eye", "Side by side", "Cross-eye"], () => (int)_host.VbDisplayModeSetting, i =>
            {
                Store.Edit()!.PutString(PrefVbDisplay, VbDisplayKeys[Math.Clamp(i, 0, VbDisplayKeys.Length - 1)])!.Apply();
                _host.SetVbDisplayMode((NesCore.Display.StereoView)Math.Clamp(i, 0, VbDisplayKeys.Length - 1));
            }, perRow: 2);
            Caption(() => "Anaglyph: both eyes in one picture for red / cyan glasses. Left eye: one eye in red on black. Side by side and "
                + "cross-eye: both pictures next to each other (twice as wide) for parallel or crossed viewing.");
        }, [PrefVbDisplay], reset: () => _host.SetVbDisplayMode(NesCore.Display.StereoView.Anaglyph));

        Bind("pm-bios", () =>
        {
            Choice(RL, ["Auto", "Built-in", "bios.min", "Library"], () => (int)PmCore.PmBios.Mode, i => { if (LibraryFirmwareOk(i == 3, "pm")) SetPmBiosMode((PmCore.PmBiosMode)i); });
            Caption(() => "Auto: your bios.min when set, else BeamRacer's built-in BIOS.");
        }, [PrefPmBios]);
        Bind("pm-bios-set", () =>
        {
            var pickPm = PanelButton("Set the BIOS file (bios.min)…", Leave(PickPmBios));
            OnRefresh(() => pickPm.Text = "Set the BIOS file (bios.min)" + (_host.HasPmBios ? " (set)" : "") + "…");
            Row(pickPm);
        });
        Bind("pm-shake", () =>
        {
            Toggle(RL, () => _host.PmShakeSetting, v => { Store.Edit()!.PutBoolean(PrefPmShake, v)!.Apply(); _host.PmShakeSetting = v; }, help: RT);
            Caption(() => (_host.Motion?.Available == false ? "This device has no accelerometer: use the SHAKE button. " : "")
                + "Games with a shock sensor react to a firm flick of the phone or the on-screen SHAKE button (a controller key can be bound in Controllers).");
        }, [PrefPmShake]);
        Bind("pm-rumble", () => Toggle("Rumble on the phone's vibrator", () => _host.PmRumbleSetting, v =>
        {
            Store.Edit()!.PutBoolean(PrefPmRumble, v)!.Apply();
            _host.PmRumbleSetting = v;
        }), [PrefPmRumble]);

        Bind("md-region", () =>
        {
            Choice(RL, ["Auto", "USA (60 Hz)", "Japan (60 Hz)", "Europe (50 Hz)"], () => Math.Max(0, Array.IndexOf(MdRegionKeys, Store.GetString(PrefMdRegion, "auto"))),
                i => { Store.Edit()!.PutString(PrefMdRegion, MdRegionKeys[Math.Clamp(i, 0, 3)])!.Apply(); MdChanged(true); }, perRow: 2);
            Caption(() => "Auto: the console the game's header allows (its file name's region first, then USA, Japan, Europe). The 32X and the Sega CD use it too.");
        }, [PrefMdRegion]);
        Bind("md-six", () =>
        {
            Toggle(RL, () => _host.MdSixButtonSetting, v => { Store.Edit()!.PutBoolean(PrefMdSix, v)!.Apply(); MdChanged(true); });
            Caption(() => "Three-button pads suit the few games that misread a six-button pad.");
        }, [PrefMdSix]);
        Bind("md-lowpass", () => Toggle(RL, () => _host.MdLowPassSetting, v => { Store.Edit()!.PutBoolean(PrefMdLowPass, v)!.Apply(); MdChanged(false); }), [PrefMdLowPass],
            reset: () => MdChanged(false));
        Bind("md-ladder", () => Toggle(RL, () => _host.MdLadderSetting, v => { Store.Edit()!.PutBoolean(PrefMdLadder, v)!.Apply(); MdChanged(false); }), [PrefMdLadder],
            reset: () => MdChanged(false));

        Bind("pce-region", () =>
        {
            Choice(RL, ["Auto", "PC Engine (Japan)", "TurboGrafx-16 (USA)"], () => Math.Max(0, Array.IndexOf(PceRegionKeys, Store.GetString(PrefPceRegion, "auto"))),
                i => { Store.Edit()!.PutString(PrefPceRegion, PceRegionKeys[Math.Clamp(i, 0, 2)])!.Apply(); PceChanged(); });
            Caption(() => "Auto: a \"(Japan)\" game on a PC Engine, others on a TurboGrafx-16.");
        }, [PrefPceRegion]);
        Bind("pce-multitap", () => Toggle(RL, () => _host.PceMultitapSetting, v => { Store.Edit()!.PutBoolean(PrefPceTap, v)!.Apply(); PceChanged(); }), [PrefPceTap]);
        Bind("pce-six", () =>
        {
            Toggle(RL, () => _host.PceSixButtonSetting, v => { Store.Edit()!.PutBoolean(PrefPceSix, v)!.Apply(); PceChanged(); });
            Caption(() => "Six-button pads add III-VI for the games that use them; two-button pads suit every game.");
        }, [PrefPceSix]);

        Bind("32x-bios", () =>
        {
            Choice(RL, ["Auto", "Built-in", "Original files", "Library"], () => (int)MdCore.MarsBiosFile.Mode, i => { if (LibraryFirmwareOk(i == 3, "32x")) SetMarsBiosMode((MdCore.MarsBiosMode)i); });
            Caption(() => "Auto: your three 32X BIOS files (32X_G_BIOS.BIN, 32X_M_BIOS.BIN, 32X_S_BIOS.BIN) when imported, else BeamRacer's built-in ones. "
                + "The 32X uses the Mega Drive's settings too.");
        }, [PrefMarsBios]);
        Bind("32x-bios-set", () =>
        {
            var mpick = PanelButton("Import the 32X BIOS files…", Leave(PickMarsBios));
            OnRefresh(() => mpick.Text = "Import the 32X BIOS files" + (_host.HasMarsBios ? " (set)" : "") + "…");
            Row(mpick);
        });
        BindSegaCdRows(); // MainActivity.SegaCd.cs
        BindPs1Rows(); // MainActivity.PlayStation.cs
    }

    void SetPmBiosMode(PmCore.PmBiosMode m)
    {
        if (m == PmCore.PmBiosMode.Original && !_host.HasPmBios) { PickPmBios(); return; } // nothing to run it with yet
        PmCore.PmBios.Mode = m;
        Store.Edit()!.PutInt(PrefPmBios, (int)m)!.Apply();
        if (_host.PmActive) RestartConsole();
    }

    void PickPmBios()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestPmBios); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void SetMarsBiosMode(MdCore.MarsBiosMode m)
    {
        if (m == MdCore.MarsBiosMode.Original && !_host.HasMarsBios) { PickMarsBios(); return; } // nothing to run it with yet
        MdCore.MarsBiosFile.Mode = m;
        Store.Edit()!.PutInt(PrefMarsBios, (int)m)!.Apply();
        if (_host.RunningSystem == NesCore.Systems.ConsoleSystem.Sega32X) RestartConsole();
    }

    void PickMarsBios()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.PutExtra(Intent.ExtraAllowMultiple, true);
        try { StartActivityForResult(intent, RequestMarsBios); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    /// <summary>The picked 32X BIOS files (one to three at a time; each is told apart by its size).</summary>
    bool HandleMarsBiosResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestMarsBios) return false;
        if (resultCode != Result.Ok || data == null) return true;
        var uris = new List<Android.Net.Uri>();
        if (data.ClipData is { } clip) for (int i = 0; i < clip.ItemCount; i++) { if (clip.GetItemAt(i)?.Uri is { } u) uris.Add(u); }
        else if (data.Data != null) uris.Add(data.Data);
        try
        {
            foreach (var u in uris) _host.SetMarsBiosPart(ReadUri(u));
            Toast.MakeText(this, _host.HasMarsBios ? "32X BIOS set" : "32X BIOS: some of the three files are still missing", ToastLength.Short)!.Show();
            if (_host.RunningSystem == NesCore.Systems.ConsoleSystem.Sega32X && MdCore.MarsBiosFile.Mode != MdCore.MarsBiosMode.BuiltIn) RestartConsole();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "32X BIOS: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }

    /// <summary>A Mega Drive setting changed: the console and pads re-insert a running game, the sound options apply at once.</summary>
    void MdChanged(bool reload)
    {
        LoadSnesGbaPrefs();
        if (!_host.MdActive) return;
        if (reload) RestartConsole();
        else _host.ApplyMdSound();
    }

    /// <summary>A PC Engine setting changed: a running game is re-inserted.</summary>
    void PceChanged()
    {
        LoadSnesGbaPrefs();
        if (_host.PceActive) RestartConsole();
    }

    /// <summary>A Master System / Game Gear choice: 0 = auto, 1 / 2 = the two values.</summary>
    void SetSega(string pref, int i, string one, string two)
    {
        Store.Edit()!.PutString(pref, i switch { 1 => one, 2 => two, _ => "auto" })!.Apply();
        LoadSnesGbaPrefs();
        if (_host.SmsActive) RestartConsole();
    }

    void SetSuperFxTiming(int i)
    {
        SnesCore.SnesSuperFx.DefaultTiming = (SnesCore.SuperFxTiming)Math.Clamp(i, 0, 1);
        Store.Edit()!.PutInt(PrefSuperFxTiming, i)!.Apply();
        if (_host.SnesActive && _host.Snes.SuperFx != null) RestartConsole();
    }

    void SetSnesRegion(int i)
    {
        _host.SnesRegionSetting = i switch { 1 => false, 2 => true, _ => null };
        Store.Edit()!.PutString(PrefSnesRegion, i switch { 1 => "ntsc", 2 => "pal", _ => "auto" })!.Apply();
        if (_host.SnesActive) RestartConsole();
    }

    void SetGbaBiosMode(GbaBiosMode m)
    {
        if (m == GbaBiosMode.Original && !_host.HasGbaBios) { PickGbaBios(); return; } // nothing to run it with yet
        GbaBiosFile.Mode = m;
        Store.Edit()!.PutInt(PrefGbaBios, (int)m)!.Apply();
        if (_host.GbaActive) RestartConsole();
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
            if (_host.GbaActive && GbaBiosFile.Mode != GbaBiosMode.BuiltIn) RestartConsole();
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
            if (_host.PmActive && PmCore.PmBios.Mode != PmCore.PmBiosMode.BuiltIn) RestartConsole();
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
        var sys = NesCore.Systems.ConsoleSystems.InputFamily(_host.RunningSystem); // the 32X is played on the Mega Drive's pads
        // the Saturn on the Mega Drive layout with six buttons (TouchControlsView.Saturn)
        _controls.Saturn = sys == NesCore.Systems.ConsoleSystem.Saturn;
        _controls.SixButtons = _controls.Saturn || SixButtonsFor(sys);
        // the PlayStation on the Super NES layout: its diamond and L / R are Cross / Circle / Square / Triangle and L1 / R1 (TouchControlsView.Ps1Bits)
        _controls.Ps1 = sys == NesCore.Systems.ConsoleSystem.PlayStation;
        // the Nintendo 64 on the Virtual Boy layout: the left d-pad is the stick, the right one the C buttons, L the Z trigger
        _controls.N64 = sys == NesCore.Systems.ConsoleSystem.Nintendo64;
        _controls.ConsoleLayout = _controls.Ps1 ? NesCore.Systems.ConsoleSystem.SuperNes : _controls.N64 ? NesCore.Systems.ConsoleSystem.VirtualBoy
            : _controls.Saturn ? NesCore.Systems.ConsoleSystem.MegaDrive : sys;
        if (GamepadInput.Ready) GamepadInput.Router.System = sys;
        // controllers claim players 3 and 4 with the NES's Four Score, or on the PC Engine with its multitap
        // and on the other consoles with as many players as the plugged devices take (two without a multitap; up to 8 with two)
        GamepadInput.PlayerCount = sys == NesCore.Systems.ConsoleSystem.PcEngine ? (_host.PceMultitapSetting ? 4 : 2)
            : _host.NesActive ? _host.Nes.InputConfig.PlayerCount : Math.Clamp(_host.CorePorts, 2, GamepadInput.MaxSlots);
        if (!_host.NesActive) { _controls.ZapperMode = _controls.PaddleMode = _controls.PowerPadMode = false; _controls.Invalidate(); }
        // another console's light gun or mouse (EmulatorHost.Devices.cs): a tap aims and fires, a drag moves the mouse
        _controls.Devices = _host.Devices;
        _controls.DeviceGunMode = _host.TouchDrives(NesCore.Systems.InputDeviceKind.LightGun);
        // a drag moves a mouse, a trackball or a dial (its X), and sets a paddle (its X across the picture)
        _controls.DeviceMouseMode = !_controls.DeviceGunMode && (_host.TouchDrives(NesCore.Systems.InputDeviceKind.Mouse)
            || _host.TouchDrives(NesCore.Systems.InputDeviceKind.Trackball) || _host.TouchDrives(NesCore.Systems.InputDeviceKind.Dial));
        _controls.DeviceAxisMode = !_controls.DeviceGunMode && !_controls.DeviceMouseMode && !_host.PaddleTiltSetting
            && _host.TouchDrives(NesCore.Systems.InputDeviceKind.Axis);
    }

    /// <summary>The message for a game the cores cannot run (null: not one of those).</summary>
    static string? UnsupportedGameMessage(Exception ex) => ex switch
    {
        SnesCore.SnesUnsupportedChipException c => "This Super NES game cannot run in BeamRacer yet: " + c.Message + ".",
        GbaUnsupportedCartException g => "This Game Boy Advance cartridge cannot run in BeamRacer: " + g.Message,
        SnesCore.SnesAddOnBiosMissingException b => $"The Sufami Turbo / Satellaview BIOS is set to Original, and no {SnesCore.SnesAddOnBios.Name(b.AddOn)} BIOS was imported. Import it in Settings (Super NES), or choose Auto or Built-in.",
        GbaBiosMissingException => "The Game Boy Advance BIOS is set to gba_bios.bin, and none was set. Set it in Settings (Game Boy Advance > Set gba_bios.bin), or choose Auto or Built-in.",
        PmCore.PmBiosMissingException => "The Pokémon Mini BIOS is set to bios.min, and none was set. Set it in Settings (Pokémon Mini > Set the BIOS file (bios.min)), or choose Auto or Built-in.",
        MdCore.McdBiosMissingException => "The Sega CD BIOS is set to the original files, and none was imported for this disc's region. Import it in Settings (Sega CD > Import a Sega CD BIOS), or choose Auto or Built-in.",
        MdCore.MarsBiosMissingException => "The 32X BIOS is set to the original files, and they were not all imported. Import them in Settings (32X > Import the 32X BIOS files), or choose Auto or Built-in.",
        _ => null,
    };
}
