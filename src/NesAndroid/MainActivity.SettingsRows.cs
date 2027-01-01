using NesCore;
using NesCore.Display;

namespace NesAndroid;

/// <summary>
/// The Settings screen's rows that are not a system's (MainActivity.Settings.cs): Video (what the Display screen held), Video output,
/// On-screen display, Sound, Speed and rewind, Enhancements, Input, the NES page, Saves and states, Recording, Library and folders,
/// Achievements, VR, Debugging and Interface. Each row is one <c>Bind</c> call with the model's key (SettingsPages.cs); the
/// systems' pages bind theirs in their own files (BindSystemRows).
/// </summary>
public partial class MainActivity
{
    // ------------------------------------------------------------ video

    /// <summary>A change to the display options: kept, then drawn at once.</summary>
    void EditDisplay(Action<DisplayOptions> change)
    {
        var o = _host.UserDisplay.Clone();
        change(o);
        o = o.Normalize();
        DisplayPrefs.Save(this, o);
        _host.ApplyDisplay(o);
        UpdatePictureArea();
    }

    static DisplayOptions DisplayDefault => DisplayPrefs.Default;

    void BindVideoRows()
    {
        var d = () => _host.UserDisplay;
        Bind("aspect", () => Choice(RL, ["Square 1:1", "NTSC 8:7", "4:3 stretch"], () => (int)d().Aspect, i => EditDisplay(o => o.Aspect = (AspectMode)i), help: RT),
            reset: () => EditDisplay(o => o.Aspect = DisplayDefault.Aspect));
        Bind("integer", () => Toggle(RL, () => d().IntegerScaling, on => EditDisplay(o => o.IntegerScaling = on), help: RT),
            reset: () => EditDisplay(o => o.IntegerScaling = DisplayDefault.IntegerScaling));
        Bind("signal", () =>
        {
            Choice(RL, ["RGB", "S-Video", "Composite", "RF"], () => (int)d().Signal, i => EditDisplay(o => o.Signal = (SignalMode)i), help: RT);
            Caption(() => "The cable between the console and the TV. S-Video softens the colour; composite adds colour bleed, rainbow fringes and dot crawl; "
                + "RF adds the aerial's noise. The signal is decoded on the CPU every frame: the heaviest option, best on a fast phone.");
        }, reset: () => EditDisplay(o => o.Signal = DisplayDefault.Signal));
        Bind("merge", () => Toggle(RL, () => d().NtscMergeFields, on => EditDisplay(o => o.NtscMergeFields = on), () => d().Signal is SignalMode.Composite or SignalMode.Rf, RT),
            reset: () => EditDisplay(o => o.NtscMergeFields = DisplayDefault.NtscMergeFields));
        bool Knobs() => d().Signal != SignalMode.Rgb;
        Bind("hue", () => Slider(RL, () => d().SignalHue, v => EditDisplay(o => o.SignalHue = v), -45, 45, "°", RT), reset: () => EditDisplay(o => o.SignalHue = DisplayDefault.SignalHue),
            off: () => Knobs() ? null : "S-Video, composite and RF only.");
        Bind("saturation", () => Slider(RL, () => d().SignalSaturation, v => EditDisplay(o => o.SignalSaturation = v), 0, 200, help: RT),
            reset: () => EditDisplay(o => o.SignalSaturation = DisplayDefault.SignalSaturation), off: () => Knobs() ? null : "S-Video, composite and RF only.");
        Bind("sharpness", () => Slider(RL, () => d().SignalSharpness, v => EditDisplay(o => o.SignalSharpness = v), help: RT),
            reset: () => EditDisplay(o => o.SignalSharpness = DisplayDefault.SignalSharpness), off: () => Knobs() ? null : "S-Video, composite and RF only.");
        FilterMode[] filters = [FilterMode.Nearest, FilterMode.Smooth, FilterMode.Scanlines, FilterMode.Crt, FilterMode.SharpBilinear];
        Bind("filter", () => Choice(RL, ["Nearest", "Smooth", "Scanlines", "CRT", "Sharp bilinear"], () => Array.IndexOf(filters, d().Filter),
            i => EditDisplay(o => o.Filter = filters[i]), perRow: 3, help: RT), reset: () => EditDisplay(o => o.Filter = DisplayDefault.Filter));
        bool Crt() => d().Filter == FilterMode.Crt;
        bool Lines() => d().Filter is FilterMode.Crt or FilterMode.Scanlines;
        Bind("curvature", () => Toggle(RL + " (OpenGL)", () => d().CrtCurvature, on => EditDisplay(o => o.CrtCurvature = on), help: RT),
            reset: () => EditDisplay(o => o.CrtCurvature = DisplayDefault.CrtCurvature), off: () => Crt() ? null : "CRT filter only.");
        Bind("scanlines", () => Slider(RL, () => d().ScanlineStrength, v => EditDisplay(o => o.ScanlineStrength = v), help: RT),
            reset: () => EditDisplay(o => o.ScanlineStrength = DisplayDefault.ScanlineStrength), off: () => Lines() ? null : "Scanlines and CRT filters only.");
        Bind("bloom", () => Slider(RL, () => d().CrtBloom, v => EditDisplay(o => o.CrtBloom = v), help: RT),
            reset: () => EditDisplay(o => o.CrtBloom = DisplayDefault.CrtBloom), off: () => Crt() ? null : "CRT filter only.");
        Bind("mask", () => Slider(RL, () => d().CrtMaskStrength, v => EditDisplay(o => o.CrtMaskStrength = v), help: RT),
            reset: () => EditDisplay(o => o.CrtMaskStrength = DisplayDefault.CrtMaskStrength), off: () => Crt() ? null : "CRT filter only.");
        Bind("masktype", () => Choice(RL, ["Auto", "Aperture grille", "Slot", "Dot (shadow mask)", "None"], () => (int)d().CrtMaskType,
            i => EditDisplay(o => o.CrtMaskType = (CrtMaskChoice)i), perRow: 3, help: RT),
            reset: () => EditDisplay(o => o.CrtMaskType = DisplayDefault.CrtMaskType), off: () => Crt() ? null : "CRT filter only.");
        Bind("rotation", () => Choice(RL, ["None", "90°", "180°", "270°"], () => (int)d().Rotation, i => EditDisplay(o => o.Rotation = (PictureRotation)i), help: RT),
            reset: () => EditDisplay(o => o.Rotation = DisplayDefault.Rotation));
        Bind("tube", () =>
        {
            Choice(RL, ["Standing", "On its side"], () => (int)d().Tube, i => EditDisplay(o => o.Tube = (TubeOrientation)i), help: RT);
            Caption(() => "On its side, the scanlines and the phosphor mask run down the screen, as on the monitor of a vertical arcade cabinet.");
        }, reset: () => EditDisplay(o => o.Tube = DisplayDefault.Tube), off: () => Lines() ? null : "Scanlines and CRT filters only.");
        Bind("top", () =>
        {
            Label("Overscan crop (pixels)");
            CropRow(RL, () => d().CropTop, v => EditDisplay(o => o.CropTop = v));
        }, reset: () => EditDisplay(o => o.CropTop = DisplayDefault.CropTop));
        Bind("bottom", () => CropRow(RL, () => d().CropBottom, v => EditDisplay(o => o.CropBottom = v)), reset: () => EditDisplay(o => o.CropBottom = DisplayDefault.CropBottom));
        Bind("left", () => CropRow(RL, () => d().CropLeft, v => EditDisplay(o => o.CropLeft = v)), reset: () => EditDisplay(o => o.CropLeft = DisplayDefault.CropLeft));
        Bind("right", () =>
        {
            CropRow(RL, () => d().CropRight, v => EditDisplay(o => o.CropRight = v));
            Row(PanelButton("TV-like: crop 8 top and bottom", () => EditDisplay(o => { o.CropTop = o.CropBottom = 8; o.CropLeft = o.CropRight = 0; })),
                PanelButton("No crop", () => EditDisplay(o => o.CropTop = o.CropBottom = o.CropLeft = o.CropRight = 0)));
        }, reset: () => EditDisplay(o => o.CropRight = DisplayDefault.CropRight));
        TvFrameStyle[] frames = [TvFrameStyle.None, TvFrameStyle.WoodConsole, TvFrameStyle.SilverPortable, TvFrameStyle.BlackTv, TvFrameStyle.Arcade,
            TvFrameStyle.HandheldBrick, TvFrameStyle.HandheldPocket, TvFrameStyle.HandheldWide, TvFrameStyle.HandheldTiny];
        Bind("tvframe", () => Choice(RL, ["None", "70s wood", "80s silver", "90s black", "Arcade", "Brick handheld", "Pocket", "Wide", "Tiny"],
            () => Array.IndexOf(frames, d().TvFrame), i => EditDisplay(o => o.TvFrame = frames[i]), perRow: 3, help: RT),
            reset: () => EditDisplay(o => o.TvFrame = DisplayDefault.TvFrame));
        Bind("glass", () => Toggle(RL, () => d().TvGlass, on => EditDisplay(o => o.TvGlass = on), help: RT), reset: () => EditDisplay(o => o.TvGlass = DisplayDefault.TvGlass));
        Bind("handheld", () =>
        {
            Choice(RL, ["Auto", "None", "Same as TV", "Brick", "Pocket", "Wide", "Tiny"], () => (int)d().HandheldFrame,
                i => EditDisplay(o => o.HandheldFrame = (HandheldFrameChoice)i), perRow: 4, help: RT);
            Caption(() => "Auto: the grey brick for Game Boy games, the pocket handheld for Game Boy Color, the wide one for Game Boy Advance, the tiny one for "
                + "Pokémon Mini. The handheld's LCD replaces the Scanlines and CRT filters; a rotated picture has no handheld frame.");
        }, reset: () => EditDisplay(o => o.HandheldFrame = DisplayDefault.HandheldFrame));
        Bind("shell", () => Choice(RL, ["Indigo", "Red", "Sea blue", "Yellow", "Lime", "Clear purple", "Clear smoke"], () => (int)d().HandheldShell,
            i => EditDisplay(o => o.HandheldShell = (HandheldShell)i), perRow: 4, help: RT), reset: () => EditDisplay(o => o.HandheldShell = DisplayDefault.HandheldShell));
        Bind("backlight", () => Toggle(RL, () => d().HandheldBacklight, on => EditDisplay(o => o.HandheldBacklight = on), help: RT),
            reset: () => EditDisplay(o => o.HandheldBacklight = DisplayDefault.HandheldBacklight));
        Bind("gbpalette", () => Choice(RL, ["Greyscale", "Classic green"], () => (int)d().GameBoyPalette, i => EditDisplay(o => o.GameBoyPalette = (GameBoyPalette)i), help: RT),
            reset: () => EditDisplay(o => o.GameBoyPalette = DisplayDefault.GameBoyPalette));

        // the NES's palette (MainActivity.Palette.cs): the list, a .pal file, the generated NTSC palette's knobs
        Bind("nes-palette", () =>
        {
            var palNames = Palettes.Names.Take(Palettes.HasCustom ? Palettes.Custom + 1 : Palettes.Custom).ToArray();
            Dropdown(RL, palNames, () => Palettes.ActiveId, SelectPalette, help: RT);
        }, [PrefPalette], reset: () => Palettes.Select(Palettes.Default));
        Bind("pal-file", () => Row(PanelButton("Load .pal file…", Leave(PickPalFile))));
        Bind("ntsc-hue", () => NtscSlider(RL, n => n.Hue, (n, v) => n with { Hue = v }, -180, 180, "°", 1), [PrefNtsc], reset: ResetNtsc);
        Bind("ntsc-saturation", () => NtscSlider(RL, n => n.Saturation, (n, v) => n with { Saturation = v }, 0, 200, "%", 100), [PrefNtsc], reset: ResetNtsc);
        Bind("ntsc-brightness", () => NtscSlider(RL, n => n.Brightness, (n, v) => n with { Brightness = v }, -50, 50, "%", 100), [PrefNtsc], reset: ResetNtsc);
        Bind("ntsc-contrast", () => NtscSlider(RL, n => n.Contrast, (n, v) => n with { Contrast = v }, 50, 150, "%", 100), [PrefNtsc], reset: ResetNtsc);
        Bind("ntsc-gamma", () => NtscSlider(RL, n => n.Gamma, (n, v) => n with { Gamma = v }, 50, 250, "%", 100), [PrefNtsc], reset: ResetNtsc);
        Bind("ntsc-preview", NtscPreview);

        // the 3-D glasses games' view (NES and Master System): MainActivity.Cardboard.cs
        Bind("glasses", () =>
        {
            Choice(RL, ["Off", "Anaglyph", "Left eye", "Side by side", "Cross-eye"], () => Math.Max(0, Array.IndexOf(GlassesKeys, Store.GetString(PrefGlassesView, "off"))), i =>
            {
                i = Math.Clamp(i, 0, GlassesKeys.Length - 1);
                Store.Edit()!.PutString(PrefGlassesView, GlassesKeys[i])!.Apply();
                _host.SetGlassesView(i == 0 ? null : (StereoView)(i - 1));
            }, perRow: 3);
            Caption(() => GlassesHint + (_host.GlassesActive ? " This game is driving its 3-D glasses now." : ""));
        }, [PrefGlassesView]);
        Bind("cutout", () => Toggle(RL, () => GameLayout.SafeZone, SetSafeZone, help: RT), [PrefSafeZone]);

        // Video output: the renderer and the pacing
        Bind("renderer", () => Choice(RL, ["OpenGL ES (GPU shaders)", "Canvas (fallback)"], () => DisplayPrefs.LoadGl(this) ? 0 : 1, i =>
        {
            DisplayPrefs.SaveGl(this, i == 0);
            _host.UseGl = i == 0;
        }, help: RT), ["renderer_gl"]);
        Bind("sync", () => Toggle("Lock to display refresh (smooth, audio rate control)", () => DisplayPrefs.LoadVsync(this), on =>
        {
            DisplayPrefs.SaveVsync(this, on);
            _host.VsyncLock = on;
            UpdateRefresh();
        }, help: RT), ["vsync_lock"]);
    }

    /// <summary>An overscan edge: the pixels hidden, with − and +.</summary>
    void CropRow(string label, Func<int> get, Action<int> set) =>
        Stepper(label, () => get().ToString(System.Globalization.CultureInfo.InvariantCulture),
            () => set(Math.Max(0, get() - 1)), () => set(Math.Min(DisplayOptions.MaxCrop, get() + 1)), RT);

    /// <summary>A knob of the generated NTSC palette (the model's scale: the slider's value over <paramref name="scale"/>); a change
    /// selects the NTSC palette, as the old NTSC adjust dialog did.</summary>
    void NtscSlider(string label, Func<NtscParams, double> get, Func<NtscParams, double, NtscParams> with, int min, int max, string unit, int scale) =>
        Slider(label, () => (int)Math.Round(get(Palettes.NtscSettings) * scale), v =>
        {
            Palettes.NtscSettings = with(Palettes.NtscSettings, v / (double)scale);
            Palettes.Select(Palettes.Ntsc);
            SavePalettePrefs();
        }, min, max, unit, RT);

    /// <summary>The NTSC palette's 64 colours as the knobs above make them (the model's preview row), redrawn with every change.</summary>
    void NtscPreview()
    {
        Label(RL, RT);
        var pic = new Debug.PictureView(this) { ContentDescription = RL };
        uint[] shown = [];
        OnRefresh(() =>
        {
            var colours = Palettes.Swatch(Palettes.Ntsc, Palettes.NtscSettings);
            if (!colours.SequenceEqual(shown)) { shown = colours; pic.Show(colours, NtscPreviewColumns, colours.Length / NtscPreviewColumns); }
        });
        AddPanelView(pic, new LinearLayout.LayoutParams(-1, (int)(64 * _md)) { TopMargin = _mp4 });
    }

    /// <summary>The swatches on a line, as the model's PreviewColumns (16 hues, 4 brightnesses).</summary>
    const int NtscPreviewColumns = 16;

    void ResetNtsc()
    {
        Palettes.NtscSettings = NtscParams.Default;
        if (Palettes.ActiveId == Palettes.Ntsc) Palettes.Select(Palettes.Ntsc);
    }

    // ------------------------------------------------------------ OSD, sound, speed, enhancements, input

    void BindPlayRows()
    {
        Bind("show-fps", () => Toggle(RL, () => _showFps, SetShowFps, help: RT), [PrefFps]);
        Bind("slowdown-flash", () => Toggle(SlowdownMark.MenuText, () => _host.Slowdown.Enabled, SetSlowdownMark, help: SlowdownMark.MenuTip), [PrefSlowdownMark]);
        Bind("slowdown-counts", () =>
        {
            Label(RL, RT);
            Caption(() => "So far: " + _host.Slowdown.Summary); // the desktop's wording; the counts are this host's (NesCore.Pacing.SlowdownMonitor)
        });
        Bind("osd-frame", () => OsdRow(OsdItems.FrameCounter, RL), [PrefOsd]);
        Bind("osd-lag", () => OsdRow(OsdItems.LagCounter, RL + " (red on a lag frame)"), [PrefOsd]);
        Bind("osd-input", () => OsdRow(OsdItems.InputDisplay, RL), [PrefOsd]);
        Bind("osd-rerecords", () => OsdRow(OsdItems.Rerecords, RL), [PrefOsd]);
        Bind("osd-movie", () => OsdRow(OsdItems.MovieMode, RL + " (REC / PLAY)"), [PrefOsd]);
        Bind("idmode", () =>
        {
            Choice(RL, ["Text", "Diagram"], () => (int)_host.InputDisplay.Options.Mode, i => SetInputDisplay(_host.InputDisplay.Options with { Mode = (InputDisplayMode)i }),
                help: "Shown while On-screen display > Input display is on.");
            int[] players = [1, 3, 0xFF];
            Choice("Input display players", ["Player 1", "Players 1-2", "All"], () => Array.IndexOf(players, _host.InputDisplay.Options.Players & 0xFF),
                i => SetInputDisplay(_host.InputDisplay.Options with { Players = players[i] }));
        }, [PrefInputDisplay]);
        Bind("idcorner", () => Choice(RL, ["Top left", "Top right", "Bottom left", "Bottom right"], () => (int)_host.InputDisplay.Options.Corner,
            i => SetInputDisplay(_host.InputDisplay.Options with { Corner = (InputDisplayCorner)i }), perRow: 2), [PrefInputDisplay]);
        Bind("idsize", () => Choice(RL, ["Small", "Medium", "Large"], () => (int)_host.InputDisplay.Options.Size,
            i => SetInputDisplay(_host.InputDisplay.Options with { Size = (InputDisplaySize)i })), [PrefInputDisplay]);
        int[] opacities = [100, 75, 50, 25];
        Bind("idopacity", () => Choice(RL, Array.ConvertAll(opacities, v => v + "%"), () => Array.IndexOf(opacities, _host.InputDisplay.Options.Opacity),
            i => SetInputDisplay(_host.InputDisplay.Options with { Opacity = opacities[i] })), [PrefInputDisplay]);
        Bind("tas-bar", () => Toggle(RL, () => _tasBar?.Visibility == Android.Views.ViewStates.Visible, on => SetTasBar(on, persist: true), help: RT), [PrefTasBar],
            reset: () => SetTasBar(false, persist: false));

        // Sound
        Bind("stereo", () =>
        {
            Choice(RL, ["Stereo", "Mono"], () => _host.StereoAudio ? 0 : 1, i => SetStereoAudio(i == 0));
            Caption(SoundHint);
        }, [PrefStereoAudio]);
        var volumes = NesCore.Audio.MasterVolume.Choices;
        Bind("volume", () => Dropdown(RL, Array.ConvertAll(volumes, NesCore.Audio.MasterVolume.ChoiceName), () => Array.IndexOf(volumes, _host.Volume),
            i => SetVolume(volumes[i], _host.Muted, false), help: NesCore.Audio.MasterVolume.MenuTip), [PrefVolume]);
        Bind("mute", () => Toggle(NesCore.Audio.MasterVolume.MuteText, () => _host.Muted, on => SetVolume(_host.Volume, on, false), help: NesCore.Audio.MasterVolume.MuteTip),
            [PrefMuted]);
        Bind("pitch", () => Toggle(RL, () => _host.PitchCorrectAudio, SetPitchAudio, help: RT), [PrefPitchAudio]);

        // Speed and rewind (the same lists in the three apps: NesCore/Pacing/SpeedChoices.cs)
        int[] speeds = NesCore.Pacing.SpeedChoices.Speeds;
        Bind("speed", () => Choice(RL, Array.ConvertAll(speeds, NesCore.Pacing.SpeedChoices.SpeedShortName), () => Array.IndexOf(speeds, _host.SpeedPercent),
            i => { if (speeds[i] is > 0 and < 100 && HardcoreBlocked("Slow motion")) return; SetGameSpeed(speeds[i]); }, perRow: 4, help: RT),
            [PrefSpeed], off: () => _host.NetplayActive ? SettingsPages.OffNetplay : null);
        int[] ffs = NesCore.Pacing.SpeedChoices.FastForward;
        Bind("ff-speed", () => Choice(RL + " (hold)", Array.ConvertAll(ffs, NesCore.Pacing.SpeedChoices.FastForwardName), () => Array.IndexOf(ffs, _host.FastForwardPercent),
            i => SetFastForward(ffs[i]), perRow: 5, help: RT), [PrefFfSpeed], off: () => _host.NetplayActive ? SettingsPages.OffNetplay : null);
        int[] skips = NesCore.Pacing.SpeedChoices.Frameskip;
        Bind("frameskip", () => Choice(RL, Array.ConvertAll(skips, NesCore.Pacing.SpeedChoices.FrameskipName), () => Array.IndexOf(skips, _host.FrameSkip),
            i => SetFrameSkip(skips[i]), perRow: 6, help: "Frames skipped between the frames shown. Auto: only when the phone falls behind."), [PrefSkip]);
        Bind("pal60", () =>
        {
            Toggle(RL, () => _host.Netplay is { Role: NetplayRole.Client } g ? g.Pal60 : _host.Pal60, SetPal60, help: RT);
            Caption(() => "PAL (50 Hz) games run 20% faster, as smooth as 60 Hz ones; the music keeps its pitch.");
        }, [PrefPal60], off: () => _host.Netplay is { Role: NetplayRole.Client } ? SettingsPages.SetByHost : null);
        Bind("run-ahead", () =>
        {
            Choice(RL + " (frames)", ["Off", "1", "2", "3", "4"], () => _host.RunAhead, SetRunAhead);
            Caption(() => RunAheadHint);
        }, [PrefRunAhead]);
        Bind("rewind-on", () => Toggle(RL + " (hold the rewind button)", () => _host.RewindEnabled, SetRewind, help: RT), [PrefRewind]);
        Bind("rewind-speed", () => Choice(RL, RewindBuffer.Speeds.Select(RewindPlan.SpeedName).ToArray(), () => Array.IndexOf(RewindBuffer.Speeds, _host.RewindSpeed), SetRewindSpeed,
            help: "Frames stepped back per frame shown. Holding fast-forward while rewinding goes 4 times faster."), [PrefRewindSpeed],
            off: () => _host.RewindEnabled ? null : "Turn rewind on first.");
        Bind("rewind-length", () =>
        {
            Choice(RL, RewindBuffer.Lengths.Select(RewindPlan.LengthName).ToArray(), () => Array.IndexOf(RewindBuffer.Lengths, _host.RewindSeconds), SetRewindSeconds,
                help: "How far back rewind can go. Longer takes more memory; the line below says how much for this game.");
            Caption(() => _host.RewindEnabled ? _host.RewindMemoryText(_host.RewindSeconds) : "");
        }, [PrefRewindSeconds], off: () => _host.RewindEnabled ? null : "Turn rewind on first.");

        // Enhancements: the NES's, then each family's (MainActivity.Enhancements.cs)
        Bind("reduce-slowdown", () =>
        {
            Choice(NesCore.Systems.Enhancements.OverclockMenuText.Replace("&", "", StringComparison.Ordinal), ["Off", "Adaptive", "+25%", "+50%", "+100%"],
                () => (int)_host.ReduceSlowdown, SetReduceSlowdown, perRow: 5, help: RT);
            Caption(() => ReduceSlowdownHint);
        }, [PrefReduceSlowdown], off: () => _host.Hardcore ? SettingsPages.OffHardcore : null);
        Bind("sprite-limit", () => Toggle(RL, () => _host.RemoveSpriteLimit, SetRemoveSpriteLimit, help: RT), [PrefNoSpriteLimit]);
        BindEnhancementRows();

        // Input
        Bind("controllers", () =>
        {
            Row(PanelButton(RL + "…", Leave(OpenControllerSetup)));
            Caption(GamepadInput.Summary);
        });
        var devNames = Enumerable.Range(0, 5).Select(i => DevName((PortDevice)i)).ToArray();
        string? FourScoreOff() => _host.Nes.InputConfig.FourScore ? "Four Score is plugged into both ports (4 controllers)." : null;
        Bind("nes-port1", () => Dropdown(RL, devNames, () => (int)_host.Nes.InputConfig.Port1, i => SetPortDevice(1, (PortDevice)i), help: RT), [PrefPort1, PrefZapper],
            off: FourScoreOff, reset: () => LoadInputPrefs(Store));
        Bind("nes-port2", () => Dropdown(RL, devNames, () => (int)_host.Nes.InputConfig.Port2, i => SetPortDevice(2, (PortDevice)i), help: RT), [PrefPort2],
            off: FourScoreOff);
        Bind("nes-expansion", () => Choice(RL, ExpansionNames, () => (int)_host.Nes.InputConfig.Expansion, i => SetExpansion((ExpansionDevice)i), perRow: 2, help: RT), [PrefExp]);
        Bind("four-score", () => Toggle(RL, () => _host.Nes.InputConfig.FourScore, SetFourScore, help: RT), [PrefFourScore]);
        Bind("auto-devices", () => Toggle(RL, () => _autoDev, SetAutoDevices,
            help: "On: the game's header or name picks the devices (Zapper, paddle, Four Score). Off: your own choice."), [PrefAutoDev]);
        BindPortRows(); // MainActivity.Ports.cs
        Bind("turbo", () => Stepper(RL, () => _turboRate + " / s", () => StepTurboRate(-1), () => StepTurboRate(1), RT), [PrefTurbo]);
        Bind("touch-dpad", () => Choice(RL, ["8-way (diagonals)", "4-way"], () => _controls.FourWay ? 1 : 0, i => SetFourWay(i == 1), help: RT), [PrefFourWay]);
        Bind("turbo-buttons", () => Toggle(RL, () => _showTurbo, SetShowTurbo, help: RT), [PrefShowTurbo]);
        Bind("kbd-opacity", () => Slider(RL, () => (int)Math.Round(_kbView.Opacity * 100), v =>
        {
            _kbView.Opacity = v / 100f;
            _kbView.Invalidate();
            Store.Edit()!.PutFloat(PrefKbOpacity, _kbView.Opacity)!.Apply();
        }, 20, 100, help: RT), [PrefKbOpacity]);

        // the NES page
        var cpuRevs = ConsoleRevisions.AllCpu;
        var ppuRevs = ConsoleRevisions.AllPpu;
        Bind("nes-cpu", () =>
        {
            Dropdown(RL, cpuRevs.Select(ConsoleRevisions.Name).ToArray(), () => Array.IndexOf(cpuRevs, _host.CpuRevisionSetting),
                i => { _host.CpuRevisionSetting = cpuRevs[i]; SaveConsolePrefs(); });
            Caption(() => _host.CpuRevisionSetting == CpuRevision.Auto ? "" : ConsoleRevisions.Describe(_host.CpuRevisionSetting));
        }, [PrefCpuRev]);
        Bind("nes-ppu", () =>
        {
            Dropdown(RL, ppuRevs.Select(ConsoleRevisions.Name).ToArray(), () => Array.IndexOf(ppuRevs, _host.PpuRevisionSetting),
                i => { _host.PpuRevisionSetting = ppuRevs[i]; SaveConsolePrefs(); });
            Caption(() => ConsoleRevisions.Describe(_host.PpuRevisionSetting));
        }, [PrefPpuRev]);
        Region?[] regions = [null, Region.Ntsc, Region.Pal, Region.Dendy];
        Bind("nes-region", () => Choice(RL + " (with Auto revisions)", ["Auto", "NTSC", "PAL", "Dendy"], () => Array.IndexOf(regions, _host.RegionSetting),
            i => { _host.RegionSetting = regions[i]; SaveConsolePrefs(); }), [PrefRegion]);
        Bind("nes-suggested", () =>
        {
            Toggle(RL + " (Vs. System, Dendy)", () => _host.UseSuggestedRevisions, on => { _host.UseSuggestedRevisions = on; SaveConsolePrefs(); });
            Caption(() => _host.ConsoleSummary());
        }, [PrefSuggestedRev]);
        Bind("fds-bios", () => Choice(RL, ["Auto", "Built-in", "Original only", "Library"], () => (int)FdsBios.Choice, i =>
        {
            if (!LibraryFirmwareOk(i == 3, "fds")) return;
            FdsBios.Choice = (FdsBiosChoice)i;
            Store.Edit()!.PutInt(PrefFdsBios, i)!.Apply();
        }, help: RT), [PrefFdsBios]);
        Bind("fds-bios-set", () =>
        {
            var bios = PanelButton("Set disksys.rom…", Leave(OpenBiosPicker));
            OnRefresh(() => bios.Text = _host.HasBios ? "Set disksys.rom… (set)" : "Set disksys.rom…");
            Row(bios);
        });
        Bind("vs-dip-1", () => DipRow(0));
        Bind("vs-dip-2", () => DipRow(1));
        Bind("vs-dip-3", () => DipRow(2));
        Bind("vs-dip-4", () => DipRow(3));
        Bind("vs-dip-5", () => DipRow(4));
        Bind("vs-dip-6", () => DipRow(5));
        Bind("vs-dip-7", () => DipRow(6));
        Bind("vs-dip-8", () => DipRow(7));
        Bind("oam", () => Toggle(RL + " (accurate sprite glitches)", () => _host.EmulateOamCorruption, SetOamCorruption, help: RT), [PrefOamCorruption]);
        Bind("hd-pack", () =>
        {
            Toggle(RL, () => _host.UseHdPacks, SetHdPacks, help: RT);
            Caption(() => _host.HdPack is { } hd ? $"HD pack active: {hd.Scale}x, {hd.Pack.Tiles.Count} tiles, {hd.LastRenderMs:0.0} ms/frame" : _host.HdPackStatus ?? "");
        }, [PrefHdPacks]);
    }

    /// <summary>A Vs. System DIP switch of the running game (its board's eight switches; what each does depends on the game).</summary>
    void DipRow(int bit)
    {
        Toggle(RL, () => VsBoard() is { } vs && (vs.Dip & (1 << bit)) != 0, on =>
        {
            if (VsBoard() is not { } vs) return;
            vs.Dip = (byte)(on ? vs.Dip | (1 << bit) : vs.Dip & ~(1 << bit));
        }, () => VsBoard() != null, RT);
        if (bit == 7) Caption(() => VsBoard() == null ? "Vs. System games only: the switches of the running game's board." : "");
    }

    VsSystem? VsBoard() => _host.IsLoaded && _host.NesActive ? _host.Nes.Vs : null;

    void OsdRow(OsdItems item, string label) =>
        Toggle(label, () => (_host.Osd & item) != 0, on => SetOsd(on ? _host.Osd | item : _host.Osd & ~item), help: RT);

    // ------------------------------------------------------------ saves, recording, library, achievements, VR, debugging, interface

    void BindOtherRows()
    {
        BindAutoStateSettings(); // MainActivity.AutoStates.cs
        Bind("rewind-in-states", () =>
        {
            Toggle(RL, () => _host.RewindInStates, SetRewindInStates, () => _host.RewindEnabled,
                help: "A save state also stores the rewind history, so after loading it you can rewind past the save point.");
            Caption(() => _host.RewindEnabled && _host.RewindInStates ? _host.RewindStateText() : "");
        }, [PrefRewindStates], off: () => _host.RewindEnabled ? null : "Turn rewind on first.");
        Bind("saves-zip", () => Row(PanelButton("Export all saves (.zip)…", Leave(() => BatteryTransfer.Start(this, _host, BatteryTransfer.ReqExportAll))),
            PanelButton("Import all saves (.zip)…", Leave(() => BatteryTransfer.Start(this, _host, BatteryTransfer.ReqImportAll)))));
        BindSyncRows(); // MainActivity.Sync.cs
        BindVideoRecordingRows(); // MainActivity.Video.cs
        Bind("library-folder", () =>
        {
            Row(PanelButton("Library…", Leave(OpenLibrary)));
            Caption(() => "The library's folders are chosen in the library itself (its Add folder button).");
        });

        Bind("ra-login", () =>
        {
            Caption(RaStatus);
            var raLogin = PanelButton("Log in…", RaLoginOrOut);
            OnRefresh(() => raLogin.Text = _host.Achievements?.IsLoggedIn == true ? "Log out" : "Log in…");
            Row(raLogin, PanelButton("Switch user…", RaSwitchUser, () => _host.Achievements?.IsLoggedIn == true));
        });
        Bind("ra-hardcore", () =>
        {
            Toggle(RL, () => _host.Achievements?.HardcoreEnabled == true, SetRaHardcore, help: RT);
            Caption(() => NesCore.Achievements.HardcoreRules.Caption);
        });

        Bind("vr-settings", () =>
        {
            Row(PanelButton("Cardboard viewer…", Leave(ShowCardboardSettings)));
            Caption(() => "The viewer's lenses and the virtual screen's size. Viewer: " + ViewerName(ViewerProfile) + ".");
        }, [PrefCardboardParams, PrefCardboardSize]);
        Bind("anaglyph-split", () =>
        {
            Choice(RL, ["Off", "Auto", "Split"], () => (int)_host.AnaglyphSetting, i =>
            {
                _host.AnaglyphSetting = (AnaglyphMode)Math.Clamp(i, 0, 2);
                Store.Edit()!.PutInt(PrefAnaglyph, (int)_host.AnaglyphSetting)!.Apply();
            }, help: RT);
            Caption(() => "Some games draw their own 3-D mode for red / blue paper glasses (the US Rad Racer: press Select while racing). "
                + "Split gives each eye its colour's picture in the Cardboard view, in grey, in any game. Auto does it only for the games "
                + "it knows: the US Rad Racer while its 3-D mode is on, The 3-D Battles of WorldRunner always."
                + (_host.AnaglyphShown ? " Splitting now." : ""));
        }, [PrefAnaglyph]);

        Bind("strict", () => Toggle(RL, () => _host.StrictMode, on =>
        {
            if (!_host.SetStrictMode(on, out var err) && err != null) Toast.MakeText(this, err, ToastLength.Long)!.Show();
        }, help: RT), off: () => _host.Hardcore ? SettingsPages.OffHardcore : _host.NetplayActive ? SettingsPages.OffNetplay : null,
            reset: () => _host.SetStrictMode(false, out _));
        Bind("pause-in-menu", () => Toggle(RL, () => _pauseInMenu, SetPauseInMenu, help: RT), [PrefMenuPause],
            off: () => _host.NetplayActive ? "Netplay: the game keeps running while the menu is open (pausing one side would stall the other player)." : null);
    }

    /// <summary>The systems' pages (each in its system's file).</summary>
    void BindSystemRows()
    {
        BindGameBoyRows(); // MainActivity.GameBoy.cs
        BindConsoleRows(); // Super NES ... 32X, Sega CD (MainActivity.Consoles.cs)
        BindCommodoreRows(); // MainActivity.Commodore.cs
        BindMsxRows(); // MainActivity.Msx.cs
        BindTownsRows(); // MainActivity.FmTowns.cs
        BindAtari8Rows(); // MainActivity.Atari8.cs
        BindN64Rows(); // MainActivity.Nintendo64.cs
        BindSaturnRows(); // MainActivity.Saturn.cs
    }
}
