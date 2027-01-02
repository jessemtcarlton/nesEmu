using System.Globalization;
using NesCore;
using NesCore.Display;
using NesCore.Pacing;
using NesCore.Systems;
using NesCore.Video;

namespace NesEmu;

// The rows and the pages (docs/site/ux-audit.md, "One Settings window": the page table). A row on a system's page that the
// Emulation menu also has is that menu's own item (SystemMenusModel, by its Row key): one copy of the code.
public sealed partial class SettingsModel
{
    // ------------------------------------------------------------------ row makers

    /// <summary>A row from the Emulation menu's items with this Row key, in <paramref name="tree"/>: a choice row (its radio items),
    /// a switch (one checked item) or a button (one action).</summary>
    static SettingRow FromMenu(string key, string label, SettingRowKind kind, Func<SystemMenusModel, SettingsMenuItem> tree, ConsoleSystem[]? systems,
        bool restarts = false, string? entry = null, string? partOf = null, SettingLimits limits = SettingLimits.None, SettingApps apps = SettingApps.All,
        bool saved = true, string words = "", string tip = "") => new()
    {
        Key = key, Label = label, Kind = kind, Systems = systems, Restarts = restarts, Entry = entry, PartOf = partOf, Limits = limits, Apps = apps,
        Saved = saved && kind != SettingRowKind.Button, Words = words, Tip = tip, Tree = tree,
        GetValue = kind == SettingRowKind.Button ? null : m =>
        {
            var items = m.MenuItems(tree, key);
            return kind == SettingRowKind.Switch ? (items.Count > 0 && items[0].Item.Checked ? 1 : 0) : items.FindIndex(i => i.Item.Checked);
        },
        SetValue = kind == SettingRowKind.Button ? null : (m, v) =>
        {
            var items = m.MenuItems(tree, key);
            if (kind == SettingRowKind.Switch) { if (items.Count > 0) items[0].Item.Click?.Invoke(); }
            else if (v >= 0 && v < items.Count) items[v].Item.Click?.Invoke();
        },
        Run = kind == SettingRowKind.Button ? m => { var items = m.MenuItems(tree, key); if (items.Count > 0) items[0].Item.Click?.Invoke(); } : null,
        ChoicesOf = kind == SettingRowKind.Choice ? m => [.. m.MenuItems(tree, key).Select(i => MenuNames.Plain(i.Item.Text))] : null,
        ChoiceOn = kind == SettingRowKind.Choice ? (m, i) => { var items = m.MenuItems(tree, key); return i >= 0 && i < items.Count && items[i].Item.Enabled; } : null,
        Off = m => m.MenuOff(tree, key),
    };

    /// <summary>A Controller ports row: port <paramref name="index"/>'s choices (SystemMenusModel.Ports.cs), on the desktop apps.</summary>
    static SettingRow PortRow(ConsoleSystem system, int index, Func<SystemMenusModel, SettingsMenuItem> tree, ConsoleSystem[] systems, string partOf) =>
        FromMenu(SystemMenusModel.PortRow(system, index), SystemMenusModel.PortPlugs(system)[index].Port + " device", SettingRowKind.Choice, tree, systems,
            partOf: partOf, apps: SettingApps.Desktop, words: "controller mouse light gun multitap");

    static SettingRow Switch(string key, string label, string tip, Func<SettingsModel, bool> get, Action<SettingsModel, bool> set, ConsoleSystem[]? systems = null,
        string? entry = null, string? partOf = null, SettingLimits limits = SettingLimits.None, SettingApps apps = SettingApps.Desktop, bool appApplies = false,
        bool restarts = false, string words = "", Func<SettingsModel, string?>? off = null) => new()
    {
        Key = key, Label = label, Kind = SettingRowKind.Switch, Tip = tip, Systems = systems, Entry = entry, PartOf = partOf, Limits = limits, Apps = apps,
        AppApplies = appApplies, Restarts = restarts, Words = words, Off = off,
        GetValue = m => get(m) ? 1 : 0, SetValue = (m, v) => set(m, v != 0),
    };

    static SettingRow Pick(string key, string label, string tip, string[] choices, Func<SettingsModel, int> get, Action<SettingsModel, int> set, ConsoleSystem[]? systems = null,
        string? entry = null, string? partOf = null, SettingLimits limits = SettingLimits.None, SettingApps apps = SettingApps.Desktop, bool appApplies = false,
        string words = "", Func<SettingsModel, int, bool>? choiceOn = null, Func<SettingsModel, string?>? off = null) => new()
    {
        Key = key, Label = label, Kind = SettingRowKind.Choice, Tip = tip, FixedChoices = choices, Systems = systems, Entry = entry, PartOf = partOf, Limits = limits,
        Apps = apps, AppApplies = appApplies, Words = words, ChoiceOn = choiceOn, Off = off, GetValue = get, SetValue = set,
    };

    /// <summary>A choice among <paramref name="values"/> kept in one setting (the index of the value; -1 when the setting holds another).</summary>
    static SettingRow PickOf<T>(string key, string label, string tip, T[] values, Func<T, string> name, Func<SettingsModel, T> get, Action<SettingsModel, T> set,
        ConsoleSystem[]? systems = null, string? entry = null, string? partOf = null, SettingLimits limits = SettingLimits.None, SettingApps apps = SettingApps.Desktop,
        bool appApplies = false, string words = "", Func<SettingsModel, T, bool>? valueOn = null, Func<SettingsModel, string?>? off = null) =>
        Pick(key, label, tip, [.. values.Select(name)], m => Array.IndexOf(values, get(m)), (m, i) => set(m, values[i]), systems, entry, partOf, limits, apps, appApplies, words,
            valueOn == null ? null : (m, i) => i >= 0 && i < values.Length && valueOn(m, values[i]), off);

    /// <summary>Why a row of the Direct3D 11 view is greyed out in the cross-platform app.</summary>
    const string WindowsOnly = "Windows only.", Direct3DDraws = "Off while the Direct3D 11 game view is on: it always draws with the shaders.",
        NeedsDirect3D = "Needs the Direct3D 11 game view.";

    /// <summary>The HDR rows: the Windows app always has its Direct3D view; the cross-platform app only on Windows with the view on.</summary>
    static string? HdrOff(SettingsModel m) =>
        m.App != SettingApps.Avalonia ? null : !OperatingSystem.IsWindows() ? WindowsOnly : m.S.Direct3DView ? null : NeedsDirect3D;

    static SettingRow Slider(string key, string label, string tip, int min, int max, string unit, Func<SettingsModel, int> get, Action<SettingsModel, int> set,
        ConsoleSystem[]? systems = null, string? entry = null, string? partOf = null, SettingApps apps = SettingApps.Desktop, bool appApplies = false, int step = 1,
        SettingRowKind kind = SettingRowKind.Slider, string words = "", Func<SettingsModel, string?>? off = null) => new()
    {
        Key = key, Label = label, Kind = kind, Tip = tip, Min = min, Max = max, Step = step, Unit = unit, Systems = systems, Entry = entry, PartOf = partOf,
        Apps = apps, AppApplies = appApplies, Words = words, Off = off, GetValue = get, SetValue = set,
    };

    static SettingRow FileRow(string key, string label, string tip, Func<SettingsModel, string> get, Action<SettingsModel, string> set, Func<SettingsModel, Task<string?>> pick,
        ConsoleSystem[]? systems = null, string? entry = null, string? partOf = null, SettingApps apps = SettingApps.Desktop, bool appApplies = false, string words = "") => new()
    {
        Key = key, Label = label, Kind = SettingRowKind.File, Tip = tip, Systems = systems, Entry = entry, PartOf = partOf, Apps = apps, AppApplies = appApplies, Words = words,
        GetText = get, SetText = set,
        Run = m => _ = PickAndSet(m, key, pick),
    };

    static async Task PickAndSet(SettingsModel m, string key, Func<SettingsModel, Task<string?>> pick)
    {
        if (await pick(m).ConfigureAwait(true) is { Length: > 0 } path) m.SetText(Row(key), path);
    }

    /// <summary>A button that opens one of the app's windows or runs its action (<see cref="IApp.Open"/> with the row's key).</summary>
    static SettingRow Opens(string key, string label, string tip, ConsoleSystem[]? systems = null, string? entry = null, string? partOf = null,
        SettingApps apps = SettingApps.Desktop, SettingLimits limits = SettingLimits.None, string words = "", Func<SettingsModel, string?>? off = null) => new()
    {
        Key = key, Label = label, Kind = SettingRowKind.Button, Tip = tip, Systems = systems, Entry = entry, PartOf = partOf, Apps = apps, Limits = limits, Words = words,
        Saved = false, Off = off, Run = m => m.A.Open(key),
    };

    /// <summary>A read-only line beside its label (<see cref="SettingRowKind.Info"/>): what <paramref name="text"/> says now. It is a
    /// further part of <paramref name="partOf"/>'s entry, the setting it tells about, and is never kept.</summary>
    static SettingRow Info(string key, string label, string tip, Func<SettingsModel, string> text, string partOf, SettingApps apps, ConsoleSystem[]? systems = null,
        string words = "") => new()
    {
        Key = key, Label = label, Kind = SettingRowKind.Info, Tip = tip, PartOf = partOf, Apps = apps, Systems = systems, Saved = false, Words = words, GetText = text,
    };

    /// <summary>A row only the Android app has (its own preferences): the model lists it so the three windows agree; Android binds it by key.</summary>
    static SettingRow AndroidOnly(string key, string label, SettingRowKind kind, string tip, string entry, string[]? choices = null) => new()
    {
        Key = key, Label = label, Kind = kind, Tip = tip, Entry = entry, Apps = SettingApps.Android, Saved = false, FixedChoices = choices,
    };

    /// <summary>A row of the Display settings window (<see cref="DisplaySettingsModel.Rows"/>): the picture options or the input display's look.
    /// <paramref name="label"/> replaces the window's label where it would repeat another row's on the same page.</summary>
    static SettingRow FromDisplay(string key, string? entry, string? partOf, ConsoleSystem[]? systems = null, string words = "", string? label = null)
    {
        var d = DisplaySettingsModel.Find(key);
        return new SettingRow
        {
            Key = key, Label = label ?? (d.Label.Length > 0 ? d.Label : d.Text ?? key), Kind = d.Kind switch
            {
                DisplaySettingsModel.Kind.Choice => SettingRowKind.Choice,
                DisplaySettingsModel.Kind.Check => SettingRowKind.Switch,
                DisplaySettingsModel.Kind.Crop => SettingRowKind.Number,
                _ => SettingRowKind.Slider,
            },
            Tip = d.Tip, FixedChoices = d.Choices, Min = d.Min, Max = d.Kind == DisplaySettingsModel.Kind.Crop ? DisplayOptions.MaxCrop : d.Max,
            Unit = d.Kind == DisplaySettingsModel.Kind.Crop ? " px" : d.Unit, Systems = systems, Entry = entry, PartOf = partOf, Apps = SettingApps.All,
            AppApplies = !d.Input, Words = words,
            GetValue = m => DisplaySettingsModel.Value(d, m.S.Display, m.S.InputDisplay),
            SetValue = (m, v) =>
            {
                if (d.Input)
                {
                    m.S.InputDisplay = d.SetInput!(m.S.InputDisplay, v).Normalize();
                    m.H.InputDisplay.Options = m.S.InputDisplay;
                    return;
                }
                d.Set!(m.S.Display, v);
                m.S.Display.Normalize();
                if (key == "gbpalette") m.H.SetGbPalette(m.S.Display.GameBoyPalette == GameBoyPalette.ClassicGreen);
            },
        };
    }

    // ------------------------------------------------------------------ menu rows' items

    /// <summary>The items with Row key <paramref name="key"/> in the tree, in order, each with the text of the first greyed menu above it (or null).</summary>
    internal List<(SettingsMenuItem Item, string? GreyedAbove)> MenuItems(Func<SystemMenusModel, SettingsMenuItem> tree, string key)
    {
        var list = new List<(SettingsMenuItem, string?)>();
        void Walk(SettingsMenuItem it, string? greyed)
        {
            if (it.Row == key) list.Add((it, greyed));
            if (it.Items == null) return;
            string? below = greyed ?? (it.Enabled ? null : it.Text);
            foreach (var c in it.Items) Walk(c, below);
        }
        Walk(tree(_menus), null);
        return list;
    }

    /// <summary>Why a menu row is greyed out: its menu is greyed ("… - Vs. System games only"), or every item of it is.</summary>
    internal string? MenuOff(Func<SystemMenusModel, SettingsMenuItem> tree, string key)
    {
        var items = MenuItems(tree, key);
        if (items.Count == 0) return Reason(tree(_menus).Text);
        if (items[0].GreyedAbove is { } above) return Reason(above);
        if (items.All(i => !i.Item.Enabled)) return Reason(items[0].Item.Text);
        return null;
    }

    /// <summary>Whether the Emulation menu shows a menu row greyed out now (for the checks: such a row must give a reason).</summary>
    internal static bool MenuGreyed(SettingsModel m, SettingRow row)
    {
        if (row.Tree == null) return false;
        var items = m.MenuItems(row.Tree, row.Key);
        return items.Count == 0 || items[0].GreyedAbove != null || items.All(i => !i.Item.Enabled);
    }

    /// <summary>A greyed menu label's reason ("…  - off in netplay and movies" → "Off in netplay and movies."), or a plain one.</summary>
    internal static string Reason(string text)
    {
        string plain = MenuNames.Plain(text);
        int at = plain.LastIndexOf(" - ", StringComparison.Ordinal);
        if (at < 0) return "Not available now.";
        string why = plain[(at + 3)..].Trim();
        if (why.Length == 0) return "Not available now.";
        why = char.ToUpperInvariant(why[0]) + why[1..];
        return why.EndsWith('.') ? why : why + ".";
    }

    /// <summary>The row's description: its own, else its menu's tip, and "Restarts the game." when a change needs a new console.</summary>
    public string Description(SettingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        string tip = row.Tip;
        if (tip.Length == 0 && row.Tree != null)
        {
            var items = MenuItems(row.Tree, row.Key);
            tip = (items.Count > 0 ? items[0].Item.Tip : null) ?? ParentTip(row.Tree(_menus), row.Key) ?? "";
        }
        if (row.Restarts && !tip.Contains(RestartsText, StringComparison.Ordinal))
        {
            int at = tip.IndexOf("Changing it restarts", StringComparison.Ordinal);
            if (at >= 0) tip = tip[..at].TrimEnd();
            tip = (tip + " " + RestartsText).Trim();
        }
        return tip;
    }

    static string? ParentTip(SettingsMenuItem it, string key)
    {
        if (it.Items == null) return null;
        if (it.Items.Any(c => c.Row == key)) return it.Tip;
        foreach (var c in it.Items) if (ParentTip(c, key) is { } t) return t;
        return null;
    }

    // ------------------------------------------------------------------ the pages

    static List<SettingRow> MakeRows()
    {
        var gb = SystemScope.GameBoy;
        var rows = new List<SettingRow>
        {
            // ---- Video
            Pick("scale", "Window scale", "The window's size: the console's picture times this.", ["1x", "2x", "3x", "4x", "5x"],
                m => Math.Clamp(m.S.Scale, 1, 5) - 1, (m, i) => m.S.Scale = i + 1, entry: "scale", apps: SettingApps.Windows, appApplies: true, words: "size zoom"),
            FromDisplay("aspect", "aspect", null, words: "pixel shape"),
            FromDisplay("integer", "integer", null),
            FromDisplay("signal", "signal", null, words: "composite rgb s-video"),
            FromDisplay("merge", "merge-fields", null),
            FromDisplay("hue", "tv-knobs", null, words: "tint"),
            FromDisplay("saturation", null, "tv-knobs", words: "colour color"),
            FromDisplay("sharpness", null, "tv-knobs"),
            FromDisplay("filter", "filter", null, words: "shader crt scanlines smooth"),
            Switch("curvature", "CRT: curved screen", "The CRT filter's tube bulges like a real screen (the shader path).",
                m => m.S.Display.CrtCurvature, (m, on) => m.S.Display.CrtCurvature = on, entry: "curvature", apps: SettingApps.All, appApplies: true, words: "crt"),
            FromDisplay("scanlines", "scanlines", null),
            FromDisplay("bloom", "bloom", null, words: "glow"),
            FromDisplay("mask", "mask", null, words: "crt aperture"),
            FromDisplay("masktype", null, "mask"),
            FromDisplay("rotation", "rotation", null, words: "vertical tate"),
            FromDisplay("tube", "tube", null),
            FromDisplay("top", "overscan", null, words: "crop"),
            FromDisplay("bottom", null, "overscan", words: "crop"),
            FromDisplay("left", null, "overscan", words: "crop"),
            FromDisplay("right", null, "overscan", words: "crop"),
            FromDisplay("tvframe", "tvframe", null, words: "bezel border"),
            FromDisplay("glass", "glass", null),
            FromDisplay("handheld", "handheld-frame", null, SystemScope.GameBoyHandhelds, "bezel"),
            FromDisplay("shell", "handheld-shell", null, SystemScope.GameBoyHandhelds, "colour color"),
            FromDisplay("backlight", "handheld-backlight", null, SystemScope.GameBoyHandhelds),
            FromDisplay("gbpalette", "gb-colours", null, gb, "green palette"),
            PickOf("nes-palette", "NES palette", "The colours of the NES's picture. Custom: a .pal file you load.", Enumerable.Range(0, Palettes.Names.Length).ToArray(),
                i => Palettes.Names[i], m => m.S.PaletteId, (m, id) => m.SetPalette(id), SystemScope.Nes, "nes-palette", apps: SettingApps.All, words: "colours colors",
                valueOn: (m, id) => id != Palettes.Custom || m.S.PaletteFile.Length > 0),
            FileRow("pal-file", "Palette file (.pal)", "A .pal file of 64 or 512 colours, for the Custom palette.", m => m.S.PaletteFile, (m, path) =>
            {
                m.S.PaletteFile = path;
                if (m.S.PaletteId == Palettes.Custom) m.SetPalette(Palettes.Custom);
            }, m => m.A.PickFile("NES palette (.pal)", [("Palettes", ["*.pal"])]), SystemScope.Nes, "pal-file", apps: SettingApps.All),
            Ntsc("ntsc-hue", "NTSC hue", "ntsc-adjust", null, -180, 180, "°", n => n.NtscHue, (n, v) => n.NtscHue = v, 1),
            Ntsc("ntsc-saturation", "NTSC saturation", null, "ntsc-adjust", 0, 200, "%", n => n.NtscSaturation, (n, v) => n.NtscSaturation = v, 100),
            Ntsc("ntsc-brightness", "NTSC brightness", null, "ntsc-adjust", -50, 50, "%", n => n.NtscBrightness, (n, v) => n.NtscBrightness = v, 100),
            Ntsc("ntsc-contrast", "NTSC contrast", null, "ntsc-adjust", 50, 150, "%", n => n.NtscContrast, (n, v) => n.NtscContrast = v, 100),
            Ntsc("ntsc-gamma", "NTSC gamma", null, "ntsc-adjust", 50, 250, "%", n => n.NtscGamma, (n, v) => n.NtscGamma = v, 100),
            new SettingRow
            {
                Key = "ntsc-preview", Label = "NTSC palette preview", Kind = SettingRowKind.Preview, Tip = "The NES's 64 colours as the NTSC knobs above make them.",
                Systems = SystemScope.Nes, PartOf = "ntsc-adjust", Apps = SettingApps.All, Saved = false, Words = "ntsc adjust palette colours colors swatch",
                GetPreview = m => Palettes.Swatch(Palettes.Ntsc, NtscOf(m.S)), Off = NtscOff,
            }, // as the old NTSC adjust window's strip
            FromMenu("glasses", "3-D glasses games", SettingRowKind.Choice, m => m.Glasses(), SystemScope.Glasses, entry: "glasses", words: "3d stereo anaglyph"),
            AndroidOnly("cutout", "Keep clear of camera cutout & rounded corners", SettingRowKind.Switch, "The picture stays inside the screen's safe area.", "cutout"),

            // ---- Video output
            Pick("renderer", "Renderer", "How the picture is drawn: on the graphics card (shaders, vsync) or by the processor.", ["GPU", "CPU"],
                m => m.App == SettingApps.Avalonia ? (m.S.SkiaShaders ? 0 : 1) : (m.S.Renderer == "GDI" ? 1 : 0),
                (m, i) => { if (m.App == SettingApps.Avalonia) m.S.SkiaShaders = i == 0; else m.S.Renderer = i == 0 ? "D3D11" : "GDI"; },
                entry: "renderer", apps: SettingApps.All, appApplies: true, words: "direct3d d3d gdi skia shaders",
                off: m => m.App == SettingApps.Avalonia && OperatingSystem.IsWindows() && m.S.Direct3DView ? Direct3DDraws : null),
            Switch("renderer-d3d", "Direct3D 11 game view", "Draws the game as the Windows app does: its shaders, HDR and vsync. Off: Skia draws it. Windows only.",
                m => m.S.Direct3DView, (m, on) => m.S.Direct3DView = on, partOf: "renderer", apps: SettingApps.Avalonia, appApplies: true,
                words: "direct3d d3d skia hdr gpu native", off: m => OperatingSystem.IsWindows() ? null : WindowsOnly),
            PickOf("sync", "Sync", "How the emulation keeps time: exact console speed, the display's refresh, a timer or variable refresh.", [.. EmulatorHost.SyncChoices.Select(c => c.Mode)],
                mode => EmulatorHost.SyncChoices.First(c => c.Mode == mode).Name.Replace("Sync: ", "", StringComparison.Ordinal),
                m => (EmulatorHost.SyncMode)m.S.SyncMode, (m, mode) => { m.S.SyncMode = (int)mode; m.H.Sync = mode; }, entry: "sync", apps: SettingApps.All, words: "vsync vrr g-sync freesync pacing"),
            PickOf("hdr", "HDR displays", "On an HDR display: scRGB that looks exactly like SDR, or always 8-bit SDR (Windows Auto HDR may apply).", [0, 1],
                v => v == 0 ? "scRGB that looks like SDR" : "Always 8-bit SDR", m => m.S.HdrOutput, (m, v) => m.S.HdrOutput = v, entry: "hdr", apps: SettingApps.Desktop, appApplies: true,
                off: HdrOff),
            PickOf("hdr-nits", "HDR brightness", "How bright white is on an HDR display; or as Windows shows SDR content.", [0, 80, 120, 160, 200, 240, 280, 320, 400, 480],
                n => n == 0 ? "Match Windows SDR content brightness" : n + " nits", m => m.S.HdrWhiteNits, (m, n) => m.S.HdrWhiteNits = n, partOf: "hdr", apps: SettingApps.Desktop, appApplies: true,
                off: HdrOff),
            Info("hdr-status", "HDR status", "Whether the display takes HDR, and what the picture is sent as now (Direct3D 11 renderer).", m => m.A.HdrStatus, "hdr",
                SettingApps.Desktop, words: "display output scrgb sdr"), // the Direct3D 11 view (both desktop apps on Windows) is the only one with HDR output

            // ---- On-screen display
            Switch("show-fps", "Show FPS", "Frames per second in the corner.", m => m.S.ShowFps, (m, on) => m.S.ShowFps = on, entry: "show-fps", apps: SettingApps.All, appApplies: true),
            Switch("slowdown-flash", MenuNames.Plain(SlowdownMark.MenuText), "A red mark in the corner when the emulation cannot keep up.",
                m => m.S.ShowSlowdownIndicator, (m, on) => m.H.ShowSlowdownIndicator = m.S.ShowSlowdownIndicator = on, entry: "slowdown-flash", apps: SettingApps.All),
            Info("slowdown-counts", "Slowdown counts", "How often the emulation fell behind, lost time and the sound broke up since BeamRacer started.",
                m => "So far: " + m.H.SlowdownSummary, "slowdown-flash", SettingApps.All, words: "slowed dropped frames stutter audio gaps"),
            Osd("osd-frame", "Frame counter", OsdItems.FrameCounter, "osd-toggles", null),
            Osd("osd-lag", "Lag counter", OsdItems.LagCounter, null, "osd-toggles"),
            Osd("osd-input", "Input display", OsdItems.InputDisplay, null, "osd-toggles"),
            Osd("osd-rerecords", "Rerecord count", OsdItems.Rerecords, null, "osd-toggles"),
            Osd("osd-movie", "Movie mode", OsdItems.MovieMode, null, "osd-toggles"),
            FromDisplay("idmode", "input-display-look", null, label: "Input display look"), // "Input display" is the switch above it
            FromDisplay("idcorner", null, "input-display-look"),
            FromDisplay("idsize", null, "input-display-look"),
            FromDisplay("idopacity", null, "input-display-look"),
            AndroidOnly("tas-bar", "Pause / frame-advance bar on screen", SettingRowKind.Switch, "Pause, frame advance and frame rewind buttons over the game.", "tas-bar"),

            // ---- Sound
            Pick("stereo", "Sound", "Mono mixes a stereo system's left and right to the middle, for one speaker.", ["Stereo", "Mono"],
                m => m.S.StereoAudio ? 0 : 1, (m, i) => m.H.StereoAudio = m.S.StereoAudio = i == 0, entry: "stereo", apps: SettingApps.All, words: "mono speaker"),
            Slider("volume", "Volume", "BeamRacer's own volume, beside the system's.", 0, NesCore.Audio.MasterVolume.Max, "%",
                m => m.S.Volume, (m, v) => m.H.Volume = m.S.Volume = NesCore.Audio.MasterVolume.Clamp(v), entry: "volume", apps: SettingApps.All, step: NesCore.Audio.MasterVolume.Step, words: "loud quiet"),
            Switch("mute", "Mute", "No sound; the volume is kept.", m => m.S.Muted, (m, on) => m.H.Muted = m.S.Muted = on, partOf: "volume", apps: SettingApps.All, words: "silent"),
            Switch("pitch", "Pitch-corrected audio at other speeds", "Away from 100% speed the sound keeps its pitch instead of speeding up or slowing down.",
                m => m.S.PitchCorrectAudio, (m, on) => m.H.PitchCorrectAudio = m.S.PitchCorrectAudio = on, entry: "pitch", apps: SettingApps.All),

            // ---- Speed and rewind
            PickOf("speed", "Game speed", "Slow motion below 100%, faster above. Below 100%: off in hardcore mode.", SpeedChoices.Speeds, SpeedChoices.SpeedName,
                m => m.S.Speed, (m, p) => m.H.SpeedPercent = m.S.Speed = p, entry: "speed", apps: SettingApps.All, words: "slow motion fast",
                valueOn: (m, p) => !(m.H.Hardcore && p is > 0 and < 100)),
            PickOf("ff-speed", "Fast-forward speed", "How fast the game runs while the fast-forward key is held or locked.", SpeedChoices.FastForward, SpeedChoices.FastForwardName,
                m => m.S.FastForwardSpeed == 0 ? 0 : m.S.FastForwardSpeed, (m, p) => m.H.FastForwardPercent = m.S.FastForwardSpeed = p, entry: "ff-speed", apps: SettingApps.All, words: "turbo"),
            PickOf("frameskip", "Frameskip", "Frames skipped between the frames shown. Auto: only when the PC falls behind.", SpeedChoices.Frameskip, SpeedChoices.FrameskipName,
                m => m.S.FrameSkip, (m, f) => m.H.FrameSkip = m.S.FrameSkip = f, entry: "frameskip", apps: SettingApps.All),
            Switch("pal60", "Run 50 Hz games at 60 Hz", "PAL games run at the NTSC speed: faster, like a 60 Hz PAL console.",
                m => m.S.Pal60, (m, on) =>
                {
                    m.H.Pal60 = m.S.Pal60 = on;
                    // a netplay host's choice is the session's: every player changes on the same frame (as the old menu item did)
                    if (m.H.Netplay is { Role: NetplayRole.Host } np && m.H.SetSessionSpeed(np.SpeedPercent, on) is { } err) m.A.Status(err);
                }, entry: "pal60", limits: SettingLimits.HostSets, apps: SettingApps.All, words: "pal ntsc"),
            FromMenu("run-ahead", "Run-ahead", SettingRowKind.Choice, m => m.RunAhead(), null, entry: "run-ahead", words: "input lag latency"),
            Switch("rewind-on", "Rewind", "Hold the rewind key to go back in time.", m => m.S.RewindEnabled, (m, on) => m.H.RewindEnabled = m.S.RewindEnabled = on,
                entry: "rewind-on", limits: SettingLimits.Hardcore, apps: SettingApps.All),
            PickOf("rewind-speed", "Rewind speed", "How many times faster than the game rewind goes back.", RewindBuffer.Speeds, s => s + "x",
                m => m.S.RewindSpeed, (m, s) => m.H.RewindSpeed = m.S.RewindSpeed = s, entry: "rewind-speed", apps: SettingApps.All),
            PickOf("rewind-length", "Rewind history length", "How far back rewind can go.", RewindBuffer.Lengths, s => s < 60 ? s + " seconds" : (s / 60) + (s == 60 ? " minute" : " minutes"),
                m => m.S.RewindSeconds, (m, s) => m.H.RewindSeconds = m.S.RewindSeconds = s, entry: "rewind-length", apps: SettingApps.All),

            // ---- Enhancements
            PickOf("reduce-slowdown", "Overclock CPU (NES, reduce slowdown)", "Extra CPU time each frame: NES games slow down less. Off in hardcore mode.",
                Enum.GetValues<SlowdownReduction>(), SlowdownName, m => (SlowdownReduction)m.S.ReduceSlowdown, (m, r) => { m.S.ReduceSlowdown = (int)r; m.H.ReduceSlowdown = r; },
                SystemScope.Nes, "reduce-slowdown", limits: SettingLimits.Hardcore | SettingLimits.Netplay | SettingLimits.Movie, apps: SettingApps.Windows | SettingApps.Android),
            Switch("sprite-limit", "Remove sprite limit (NES, less flicker)", "Draws every sprite past the console's limit: less flicker. Only the picture changes.",
                m => m.S.RemoveSpriteLimit, (m, on) => m.H.RemoveSpriteLimit = m.S.RemoveSpriteLimit = on, SystemScope.Nes, "sprite-limit",
                limits: SettingLimits.Netplay | SettingLimits.Movie, apps: SettingApps.All, words: "flicker"),

            // ---- Input
            Opens("controllers", "Controllers, buttons & hotkeys", "Which keys and pads play, the hotkeys and the computers' keyboards.", entry: "controllers", apps: SettingApps.All,
                words: "keys pads gamepad bindings"),
            Opens("hotkeys", "Hold key = fast-forward", "Fast-forward runs while its hotkey is held; change the key under Hotkeys.", entry: "ff-hold-label", apps: SettingApps.Windows),
            PickOf("nes-port1", "NES port 1", "The device in the NES's first controller port.", Enum.GetValues<PortDevice>(), d => InputSetup.DeviceNames[(int)d],
                m => InputSetup.Manual(m.S).Port1, (m, d) => m.SetInput((ref InputConfig c) => { c.Port1 = d; c.FourScore = false; }), SystemScope.Nes, "nes-ports", apps: SettingApps.All,
                words: "zapper arkanoid power pad"),
            PickOf("nes-port2", "NES port 2", "The device in the NES's second controller port.", Enum.GetValues<PortDevice>(), d => InputSetup.DeviceNames[(int)d],
                m => InputSetup.Manual(m.S).Port2, (m, d) => m.SetInput((ref InputConfig c) => { c.Port2 = d; c.FourScore = false; }), SystemScope.Nes, partOf: "nes-ports", apps: SettingApps.All,
                words: "zapper arkanoid power pad"),
            PickOf("nes-expansion", "Expansion port (Famicom)", "The device in the Famicom's expansion port.", [.. InputSetup.ExpansionNames.Select(e => e.Device)],
                d => InputSetup.ExpansionNames.First(e => e.Device == d).Name, m => InputSetup.Manual(m.S).Expansion, (m, d) => m.SetInput((ref InputConfig c) => c.Expansion = d),
                SystemScope.Nes, "nes-expansion", apps: SettingApps.All, words: "keyboard hyper shot mahjong"),
            Switch("four-score", "Four Score (4 players)", "Four controllers on the NES.", m => InputSetup.Manual(m.S).FourScore, (m, on) => m.SetInput((ref InputConfig c) => c.FourScore = on),
                SystemScope.Nes, "four-score", apps: SettingApps.All, words: "multitap players"),
            Switch("auto-devices", "Choose devices by the game", "Games known to use a light gun, a mouse, a paddle, a keyboard or a multitap get it.",
                m => m.S.AutoDevices, (m, on) => { m.S.AutoDevices = on; m.H.AutoDevicesSetting = on; }, null,
                "auto-devices", apps: SettingApps.All),
            Slider("device-speed", "Paddle and dial speed (keys and pads)", "How fast keys, the d-pad and pad buttons turn a paddle, dial, wheel or spinner (the mouse and sticks move them directly).",
                1, 32, "", m => m.S.DeviceSpeed, (m, v) => { m.S.DeviceSpeed = v; m.H.Devices.AxisSpeed = v; m.H.Devices.DialSpeed = v; },
                entry: "device-speed", apps: SettingApps.All, words: "paddle dial spinner wheel driving trackball sensitivity"),
            Switch("arcade-4way", "4-way joystick (arcade)", "The joystick takes only up, down, left and right, as a 4-way restrictor plate (Pac-Man, Donkey Kong).",
                m => m.S.Arcade4Way, (m, on) => m.H.Arcade4Way = m.S.Arcade4Way = on, null, "arcade-4way", apps: SettingApps.All, words: "jamma restrictor diagonal"),
            AndroidOnly("ports", "Controller ports", SettingRowKind.Button, "What each port of the running game's system holds: pads, mice, light guns, paddles, trackballs.", "ports"),
            AndroidOnly("touch-tilt", "Tilt turns paddles", SettingRowKind.Switch, "Tilting the phone turns a paddle or wheel; off: drag on the picture.", "touch-tilt"),
            PickOf("turbo", "Turbo rate", "Presses per second of a turbo button.", InputSetup.TurboRates, hz => hz + " presses / second",
                m => m.S.TurboRate, (m, hz) => InputSetup.SetTurbo(m.H, m.S, hz), entry: "turbo", apps: SettingApps.All, words: "autofire rapid"),
            Info("turbo-keys", "Player 1's turbo keys", "The keys and pad buttons for turbo A and turbo B; change them in Controllers, buttons & hotkeys.",
                m => TurboKeys(m.S), "turbo", SettingApps.Desktop, words: "autofire rapid"), // Android's turbo is the touch buttons
            AndroidOnly("touch-dpad", "Touch d-pad", SettingRowKind.Choice, "8-way takes diagonals; 4-way only up, down, left and right.", "touch-dpad", ["8-way", "4-way"]),
            AndroidOnly("turbo-buttons", "Show turbo buttons", SettingRowKind.Switch, "Turbo A and B on the touch controls.", "turbo-buttons"),
            Switch("kbd-symbolic", "Type characters (symbolic keyboard)", KeyboardMenuModel.SymbolicTip, m => m.S.KeyboardSymbolic,
                (m, on) => KeyboardMenuModel.SetSymbolic(m.H, m.S, on), [.. SystemScope.Commodore, .. SystemScope.Msx, .. SystemScope.Atari8, ConsoleSystem.FmTowns, ConsoleSystem.Nes],
                "kbd-symbolic", words: "keyboard typing"),
            AndroidOnly("kbd-opacity", "On-screen keyboard opacity", SettingRowKind.Slider, "How see-through the computers' on-screen keyboard is.", "kbd-opacity"),

            // ---- NES
            FromMenu("nes-cpu", "CPU revision", SettingRowKind.Choice, m => m.ConsoleRevision(), SystemScope.Nes, true, "nes-cpu", words: "2a03 2a07 revision"),
            FromMenu("nes-ppu", "PPU revision", SettingRowKind.Choice, m => m.ConsoleRevision(), SystemScope.Nes, true, partOf: "nes-cpu", words: "2c02 revision"),
            FromMenu("nes-region", "Region", SettingRowKind.Choice, m => m.ConsoleRevision(), SystemScope.Nes, true, partOf: "nes-cpu", words: "ntsc pal dendy"),
            FromMenu("nes-suggested", "Use the game's suggested revisions", SettingRowKind.Switch, m => m.ConsoleRevision(), SystemScope.Nes, true, partOf: "nes-cpu"),
            FromMenu("fds-bios", "FDS BIOS", SettingRowKind.Choice, m => m.FdsBios(), SystemScope.Nes, entry: "fds-bios", words: "famicom disk system disksys firmware",
                tip: "Which BIOS runs Famicom Disk System games, from the next disk game loaded."),
            FromMenu("fds-bios-set", "Set disksys.rom", SettingRowKind.Button, m => m.FdsBios(), SystemScope.Nes, partOf: "fds-bios", words: "famicom disk system bios firmware",
                tip: "Your FDS BIOS file; a copy is kept in the settings folder."),
            Switch("oam", "Emulate OAM corruption", "The NES's sprite memory decay that a few games and tests show (hardware-accurate).",
                m => m.S.EmulateOamCorruption, (m, on) => m.H.EmulateOamCorruption = m.S.EmulateOamCorruption = on, SystemScope.Nes, "oam", apps: SettingApps.All),
            Switch("hd-pack", "Use HD packs", "Replacement graphics for the NES game when a pack is found or chosen.", m => m.S.UseHdPacks,
                (m, on) => HdPackModel.SetUse(m.H, m.S, on), SystemScope.Nes, "hd-pack", apps: SettingApps.All, words: "hires texture"),

            // ---- Game Boy
            FromMenu("gb-model", "Model", SettingRowKind.Choice, m => m.GameBoy(), gb, true, "gb-model", words: "dmg cgb color"),
            FromMenu("gb-boot", "Start-up", SettingRowKind.Choice, m => m.GameBoy(), gb, true, "gb-boot", words: "boot rom intro logo"),
            FromMenu("gb-boot-dmg", "Original Game Boy boot ROM", SettingRowKind.Button, m => m.GameBoy(), gb, true, partOf: "gb-boot", words: "dmg bios firmware"),
            FromMenu("gb-boot-cgb", "Game Boy Color boot ROM", SettingRowKind.Button, m => m.GameBoy(), gb, true, partOf: "gb-boot", words: "cgb bios firmware"),
            PickOf("gb-camera", "Camera sees", "What the Game Boy Camera sees: your camera, a picture file or a test pattern.", ["camera", "image", "pattern"],
                k => k switch { "camera" => "Your camera", "image" => "A picture file", _ => "Test pattern" }, m => m.S.GameBoySensors.CameraSource,
                (m, k) => m.S.GameBoySensors.CameraSource = k, [ConsoleSystem.GameBoy], "gb-camera", apps: SettingApps.All, appApplies: true, words: "webcam"),
            Opens("gb-tilt", "Tilt controls", "The keys, stick or mouse that tilt Kirby Tilt 'n' Tumble and Koro Dice, and the level.", [ConsoleSystem.GameBoyColor, ConsoleSystem.GameBoy],
                "gb-tilt", apps: SettingApps.All, words: "accelerometer motion"),

            // ---- Super NES
            FromMenu("snes-region", "Video standard", SettingRowKind.Choice, m => m.SuperNes(), SystemScope.SuperNes, true, "snes-region", words: "ntsc pal"),
            FromMenu("snes-superfx", "Super FX timing", SettingRowKind.Choice, m => m.SuperNes(), SystemScope.SuperNes, true, partOf: "snes-region", words: "gsu star fox"),
            FromMenu("snes-addon-bios", "Sufami Turbo / Satellaview BIOS", SettingRowKind.Choice, m => m.SuperNes(), SystemScope.SuperNes, true, partOf: "snes-region", words: "bsx firmware"),
            FromMenu("snes-addon-set-st", "Set the Sufami Turbo BIOS", SettingRowKind.Button, m => m.SuperNes(), SystemScope.SuperNes, true, partOf: "snes-region", words: "firmware"),
            FromMenu("snes-addon-set-bsx", "Set the Satellaview BIOS", SettingRowKind.Button, m => m.SuperNes(), SystemScope.SuperNes, true, partOf: "snes-region", words: "bsx firmware"),
            FromMenu("snes-slotb", "Sufami Turbo slot B", SettingRowKind.Button, m => m.SuperNes(), SystemScope.SuperNes, true, partOf: "snes-region"),
            FromMenu("snes-slotb-empty", "Empty slot B", SettingRowKind.Button, m => m.SuperNes(), SystemScope.SuperNes, true, partOf: "snes-region"),
            FromMenu("snes-interp", "Sound interpolation (Super NES)", SettingRowKind.Choice, m => m.SuperNes(), SystemScope.SuperNes, partOf: "snes-region",
                words: "gaussian cubic sinc linear brr dsp spc muffled"),
            PortRow(ConsoleSystem.SuperNes, 0, m => m.SuperNes(), SystemScope.SuperNes, "snes-region"),
            PortRow(ConsoleSystem.SuperNes, 1, m => m.SuperNes(), SystemScope.SuperNes, "snes-region"),

            // ---- Game Boy Advance
            FromMenu("gba-bios", "BIOS", SettingRowKind.Choice, m => m.GameBoyAdvance(), SystemScope.GameBoyAdvance, true, "gba-bios", words: "gba_bios firmware"),
            FromMenu("gba-bios-set", "Set the BIOS file", SettingRowKind.Button, m => m.GameBoyAdvance(), SystemScope.GameBoyAdvance, true, partOf: "gba-bios", words: "firmware"),

            // ---- Master System / Game Gear
            FromMenu("sms-video", "Video standard", SettingRowKind.Choice, m => m.Sega8(), SystemScope.Sega8, true, "sms", words: "ntsc pal"),
            FromMenu("sms-region", "Console region", SettingRowKind.Choice, m => m.Sega8(), SystemScope.Sega8, true, partOf: "sms", words: "japan export"),
            FromMenu("sms-fm", "FM sound unit", SettingRowKind.Switch, m => m.Sega8(), SystemScope.Sega8, true, partOf: "sms", words: "ym2413"),
            FromMenu("sms-phaser", "Light Phaser", SettingRowKind.Switch, m => m.Sega8(), SystemScope.Sega8, true, partOf: "sms", apps: SettingApps.Desktop, words: "gun"), // no light gun on Android
            PortRow(ConsoleSystem.MasterSystem, 0, m => m.Sega8(), [ConsoleSystem.Sg1000, ConsoleSystem.MasterSystem], "sms"),
            PortRow(ConsoleSystem.MasterSystem, 1, m => m.Sega8(), [ConsoleSystem.Sg1000, ConsoleSystem.MasterSystem], "sms"),

            // ---- Virtual Boy, Pokémon Mini, Game & Watch
            FromMenu("vb-display", "Display", SettingRowKind.Choice, m => m.VirtualBoy(), SystemScope.VirtualBoy, entry: "vb-display", words: "3d anaglyph stereo"),
            FromMenu("pm-bios", "BIOS", SettingRowKind.Choice, m => m.PokemonMini(), SystemScope.PokemonMini, true, "pm", words: "bios.min firmware"),
            FromMenu("pm-bios-set", "Set the BIOS file", SettingRowKind.Button, m => m.PokemonMini(), SystemScope.PokemonMini, true, partOf: "pm", words: "firmware"),
            FromMenu("pm-rumble", "Rumble on the controller", SettingRowKind.Switch, m => m.PokemonMini(), SystemScope.PokemonMini, partOf: "pm", words: "vibration shake"),
            new SettingRow
            {
                Key = "pm-shake", Label = "Shake the phone to shake the game", Kind = SettingRowKind.Switch, Tip = "A firm flick of the phone shakes the game's shock sensor.",
                Systems = SystemScope.PokemonMini, PartOf = "pm", Apps = SettingApps.Android, Saved = false, Words = "accelerometer motion",
            }, // Android's own preference, as AndroidOnly's rows
            FileRow("gw-artwork", "Artwork folder", "Searched first for a game's .mgw artwork, from the next start of a game. Empty: the game's folder and the library.",
                m => m.S.GwArtworkFolder, (m, path) => m.H.GwArtworkFolderSetting = m.S.GwArtworkFolder = path, m => m.A.PickFolder("Game & Watch artwork folder"),
                SystemScope.GameAndWatch, "gw-artwork", words: "mgw"),

            // ---- Mega Drive, PC Engine, 32X, Sega CD
            FromMenu("md-region", "Console", SettingRowKind.Choice, m => m.MegaDrive(), SystemScope.MegaDrive, true, "md", words: "genesis region japan"),
            FromMenu("md-six", "Six-button pads", SettingRowKind.Switch, m => m.MegaDrive(), SystemScope.MegaDrive, true, partOf: "md"),
            FromMenu("md-lowpass", "Low-pass filter (Model 1 sound)", SettingRowKind.Switch, m => m.MegaDrive(), SystemScope.MegaDrive, entry: "md-lowpass"),
            FromMenu("md-ladder", "Ladder effect (Model 1 FM)", SettingRowKind.Switch, m => m.MegaDrive(), SystemScope.MegaDrive, entry: "md-ladder", words: "ym2612"),
            FromMenu("pce-region", "Console", SettingRowKind.Choice, m => m.PcEngine(), SystemScope.PcEngine, true, "pce", words: "turbografx region"),
            FromMenu("pce-multitap", "Multitap (5 players)", SettingRowKind.Switch, m => m.PcEngine(), SystemScope.PcEngine, true, partOf: "pce"),
            FromMenu("pce-six", "Six-button pads", SettingRowKind.Switch, m => m.PcEngine(), SystemScope.PcEngine, true, partOf: "pce"),
            PortRow(ConsoleSystem.MegaDrive, 0, m => m.MegaDrive(), SystemScope.MegaDrive, "md"),
            PortRow(ConsoleSystem.MegaDrive, 1, m => m.MegaDrive(), SystemScope.MegaDrive, "md"),
            PortRow(ConsoleSystem.PcEngine, 0, m => m.PcEngine(), SystemScope.PcEngine, "pce"),
            FromMenu("32x-bios", "BIOS", SettingRowKind.Choice, m => m.Sega32X(), SystemScope.Sega32X, true, "32x-bios", words: "firmware mars"),
            FromMenu("32x-bios-set", "Set the 32X BIOS files", SettingRowKind.Button, m => m.Sega32X(), SystemScope.Sega32X, true, partOf: "32x-bios", words: "firmware"),
            FromMenu("scd-bios", "BIOS", SettingRowKind.Choice, m => m.SegaCd(), SystemScope.SegaCd, true, "scd-bios", words: "mega-cd firmware"),
            FromMenu("scd-bios-set-0", "Set the BIOS (first region)", SettingRowKind.Button, m => m.SegaCd(), SystemScope.SegaCd, true, partOf: "scd-bios", words: "firmware"),
            FromMenu("scd-bios-set-1", "Set the BIOS (second region)", SettingRowKind.Button, m => m.SegaCd(), SystemScope.SegaCd, true, partOf: "scd-bios", words: "firmware"),
            FromMenu("scd-bios-set-2", "Set the BIOS (third region)", SettingRowKind.Button, m => m.SegaCd(), SystemScope.SegaCd, true, partOf: "scd-bios", words: "firmware"),
            FromMenu("scd-ram", "RAM cartridge", SettingRowKind.Choice, m => m.SegaCd(), SystemScope.SegaCd, true, "scd-ram", words: "backup save"),

            // ---- Commodore, MSX, FM Towns, Atari
            FromMenu("cbm-video", "Video standard", SettingRowKind.Choice, m => m.Commodore(), SystemScope.Commodore, true, "c64", words: "ntsc pal vic-20 c64"),
            FromMenu("cbm-firmware", "Firmware", SettingRowKind.Choice, m => m.Commodore(), SystemScope.Commodore, true, partOf: "c64", words: "kernal basic roms"),
            FromMenu("cbm-roms-vic20", "Set VIC-20 ROMs", SettingRowKind.Button, m => m.Commodore(), SystemScope.Commodore, true, partOf: "c64", words: "firmware kernal"),
            FromMenu("cbm-roms-c64", "Set C64 ROMs", SettingRowKind.Button, m => m.Commodore(), SystemScope.Commodore, true, partOf: "c64", words: "firmware kernal"),
            FromMenu("cbm-rom-1541", "Set 1541 drive ROM", SettingRowKind.Button, m => m.Commodore(), SystemScope.Commodore, true, partOf: "c64", words: "firmware disk"),
            FromMenu("cbm-forget", "Forget the original ROMs", SettingRowKind.Button, m => m.Commodore(), SystemScope.Commodore, true, partOf: "c64", words: "firmware"),
            FromMenu("cbm-sid", "C64 SID", SettingRowKind.Choice, m => m.Commodore(), SystemScope.Commodore, true, partOf: "c64", words: "6581 8580 sound"),
            FromMenu("cbm-memory", "VIC-20 memory", SettingRowKind.Choice, m => m.Commodore(), SystemScope.Commodore, true, partOf: "c64", words: "ram expansion"),
            FromMenu("cbm-border", "Border", SettingRowKind.Choice, m => m.Commodore(), SystemScope.Commodore, true, partOf: "c64"),
            FromMenu("cbm-joystick", "Joystick in port 1 (C64)", SettingRowKind.Switch, m => m.Commodore(), SystemScope.Commodore, partOf: "c64", words: "swap"),
            PortRow(ConsoleSystem.Commodore64, 0, m => m.Commodore(), [ConsoleSystem.Commodore64], "c64"),
            PortRow(ConsoleSystem.Commodore64, 1, m => m.Commodore(), [ConsoleSystem.Commodore64], "c64"),
            FromMenu("msx-machine", "Machine", SettingRowKind.Choice, m => m.Msx(), SystemScope.Msx, true, "msx", words: "msx2"),
            FromMenu("msx-region", "Region", SettingRowKind.Choice, m => m.Msx(), SystemScope.Msx, true, partOf: "msx", words: "japan europe usa"),
            FromMenu("msx-video", "Video", SettingRowKind.Choice, m => m.Msx(), SystemScope.Msx, true, partOf: "msx", words: "50 60 hz"),
            FromMenu("msx-bios", "BIOS", SettingRowKind.Choice, m => m.Msx(), SystemScope.Msx, true, partOf: "msx", words: "firmware"),
            FromMenu("msx-rom-main", "Set the main ROM", SettingRowKind.Button, m => m.Msx(), SystemScope.Msx, true, partOf: "msx", words: "bios firmware"),
            FromMenu("msx-rom-sub", "Set the sub ROM (MSX2)", SettingRowKind.Button, m => m.Msx(), SystemScope.Msx, true, partOf: "msx", words: "bios firmware"),
            FromMenu("msx-rom-disk", "Set the disk ROM", SettingRowKind.Button, m => m.Msx(), SystemScope.Msx, true, partOf: "msx", words: "bios firmware"),
            FromMenu("msx-forget", "Forget the original ROMs", SettingRowKind.Button, m => m.Msx(), SystemScope.Msx, true, partOf: "msx", words: "bios firmware"),
            FromMenu("msx-fm", "FM unit (MSX-MUSIC)", SettingRowKind.Switch, m => m.Msx(), SystemScope.Msx, true, partOf: "msx", words: "ym2413"),
            FromMenu("msx-mouse", "Mouse in port 1 (MSX2)", SettingRowKind.Switch, m => m.Msx(), SystemScope.Msx, true, partOf: "msx"),
            FromMenu("towns-firmware", "Firmware", SettingRowKind.Choice, m => m.FmTowns(), [ConsoleSystem.FmTowns], true, "towns", words: "bios roms"),
            FromMenu("towns-roms", "Set the ROMs", SettingRowKind.Button, m => m.FmTowns(), [ConsoleSystem.FmTowns], true, partOf: "towns", words: "bios firmware"),
            FromMenu("towns-forget", "Forget the ROMs", SettingRowKind.Button, m => m.FmTowns(), [ConsoleSystem.FmTowns], true, partOf: "towns", words: "bios firmware"),
            FromMenu("towns-mouse", "Mouse in pad port 2", SettingRowKind.Switch, m => m.FmTowns(), [ConsoleSystem.FmTowns], partOf: "towns"),
            FromMenu("ps1-bios", "BIOS", SettingRowKind.Choice, m => m.PlayStation(), [ConsoleSystem.PlayStation], true, "ps1", words: "firmware scph built-in"),
            FromMenu("ps1-bios-set", "Set the BIOS file", SettingRowKind.Button, m => m.PlayStation(), [ConsoleSystem.PlayStation], true, partOf: "ps1", words: "firmware scph"),
            FromMenu("ps1-bios-forget", "Use the library's BIOS (forget the file)", SettingRowKind.Button, m => m.PlayStation(), [ConsoleSystem.PlayStation], true, partOf: "ps1", words: "firmware scph"),
            FromMenu("ps1-fastboot", "Fast boot (skip the BIOS intro)", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], true, partOf: "ps1", words: "intro logo"),
            FromMenu("ps1-precise", "Precise geometry (PGXP, less wobble)", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1",
                words: "pgxp wobble jitter enhancement gte"),
            FromMenu("ps1-perspective", "Perspective-correct textures", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1",
                words: "affine warping texture enhancement"),
            FromMenu("ps1-subpixel", "Subpixel rasterising", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1",
                words: "floating point precision enhancement"),
            FromMenu("ps1-scale", "Internal resolution", SettingRowKind.Choice, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1",
                words: "upscale resolution hd 4k enhancement"),
            FromMenu("ps1-truecolour", "True colour (no dithering)", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1",
                words: "color dither 24-bit enhancement"),
            FromMenu("ps1-widescreen", "Widescreen (16:9)", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1",
                words: "wide 16:9 aspect enhancement"),
            FromMenu("ps1-filter", "Texture filtering (bilinear)", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1",
                words: "bilinear smooth texture enhancement"),
            FromMenu("ps1-sharp2d", "Keep 2D sharp", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1",
                words: "sprites nearest filtering enhancement"),
            FromMenu("ps1-card2", "Memory card in slot 2", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1", words: "memory card save slot"),
            FromMenu("ps1-shared-cards", "Every game uses the shared memory cards", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1", words: "memory card save shared global"),
            FromMenu("ps1-analog", "Pads start in analog mode (DualShock)", SettingRowKind.Switch, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1", words: "dualshock sticks analog"),
            FromMenu("ps1-interp", "Sound interpolation (PlayStation)", SettingRowKind.Choice, m => m.PlayStation(), [ConsoleSystem.PlayStation], partOf: "ps1",
                words: "gaussian cubic sinc linear spu adpcm muffled"),
            PortRow(ConsoleSystem.PlayStation, 0, m => m.PlayStation(), [ConsoleSystem.PlayStation], "ps1"),
            PortRow(ConsoleSystem.PlayStation, 1, m => m.PlayStation(), [ConsoleSystem.PlayStation], "ps1"),
            FromMenu("n64-save", "Save type", SettingRowKind.Choice, m => m.Nintendo64(), [ConsoleSystem.Nintendo64], true, "n64", words: "eeprom sram flashram battery save chip"),
            FromMenu("n64-expansion", "Expansion Pak (8 MB)", SettingRowKind.Switch, m => m.Nintendo64(), [ConsoleSystem.Nintendo64], true, partOf: "n64", words: "memory ram 8mb"),
            FromMenu("n64-controllers", "Controllers plugged in", SettingRowKind.Choice, m => m.Nintendo64(), [ConsoleSystem.Nintendo64], true, partOf: "n64", words: "players pads"),
            FromMenu("n64-pak1", "Pak in controller 1", SettingRowKind.Choice, m => m.Nintendo64(), [ConsoleSystem.Nintendo64], true, partOf: "n64", words: "controller pak rumble pak memory"),
            FromMenu("n64-pak2", "Pak in controller 2", SettingRowKind.Choice, m => m.Nintendo64(), [ConsoleSystem.Nintendo64], true, partOf: "n64", words: "controller pak rumble pak memory"),
            FromMenu("n64-pak3", "Pak in controller 3", SettingRowKind.Choice, m => m.Nintendo64(), [ConsoleSystem.Nintendo64], true, partOf: "n64", words: "controller pak rumble pak memory"),
            FromMenu("n64-pak4", "Pak in controller 4", SettingRowKind.Choice, m => m.Nintendo64(), [ConsoleSystem.Nintendo64], true, partOf: "n64", words: "controller pak rumble pak memory"),
            FromMenu("saturn-bios-set", "Set the BIOS file", SettingRowKind.Button, m => m.Saturn(), [ConsoleSystem.Saturn], true, "saturn", words: "firmware sega_101 mpr-17933"),
            FromMenu("saturn-bios-forget", "Use the library's BIOS (forget the file)", SettingRowKind.Button, m => m.Saturn(), [ConsoleSystem.Saturn], true, partOf: "saturn", words: "firmware"),
            FromMenu("saturn-region", "Region", SettingRowKind.Choice, m => m.Saturn(), [ConsoleSystem.Saturn], true, partOf: "saturn", words: "japan europe usa area pal ntsc"),
            FromMenu("saturn-clock", "Set the clock at power on", SettingRowKind.Switch, m => m.Saturn(), [ConsoleSystem.Saturn], true, partOf: "saturn", words: "time date rtc language"),
            FromMenu("a8-model", "Model", SettingRowKind.Choice, m => m.Atari8(), SystemScope.Atari8, true, "atari8", words: "400 800 xl xe"),
            PortRow(ConsoleSystem.Atari8Bit, 0, m => m.Atari8(), SystemScope.Atari8, "atari8"),
            PortRow(ConsoleSystem.Atari8Bit, 1, m => m.Atari8(), SystemScope.Atari8, "atari8"),
            PortRow(ConsoleSystem.Atari8Bit, 2, m => m.Atari8(), SystemScope.Atari8, "atari8"),
            PortRow(ConsoleSystem.Atari8Bit, 3, m => m.Atari8(), SystemScope.Atari8, "atari8"),
            FromMenu("a8-video", "Video standard", SettingRowKind.Choice, m => m.Atari8(), SystemScope.Atari8, true, partOf: "atari8", words: "ntsc pal"),
            FromMenu("a8-os", "Operating system", SettingRowKind.Choice, m => m.Atari8(), SystemScope.Atari8, true, partOf: "atari8", words: "bios firmware basic"),
            FromMenu("a8-roms", "Set the original ROMs", SettingRowKind.Button, m => m.Atari8(), SystemScope.Atari8, true, partOf: "atari8", words: "os basic firmware"),
            FromMenu("a8-forget", "Forget the original ROMs", SettingRowKind.Button, m => m.Atari8(), SystemScope.Atari8, true, partOf: "atari8", words: "firmware"),

            // ---- Saves and states
            Switch("auto-on-close", "Save a state when the game closes", "An auto state when a game closes, to resume from.",
                m => m.S.AutoStateOnClose, (m, on) => m.H.AutoStateOnClose = m.S.AutoStateOnClose = on, entry: "auto-on-close", apps: SettingApps.All),
            PickOf("auto-resume", "Resume when a game opens", "With an auto state from when the game closed: ask, load it, or start afresh.", ["ask", "always", "never"],
                k => k switch { "ask" => "Ask", "always" => "Always", _ => "Never" }, m => m.S.AutoResume, (m, k) => m.S.AutoResume = k, entry: "auto-resume", apps: SettingApps.All),
            PickOf("autosave-every", "Autosave every", "An auto state while you play, every so many minutes.", AutoStates.IntervalChoices,
                n => n == 0 ? "Off" : n == 1 ? "1 minute" : n + " minutes", m => m.S.AutoSaveMinutes, (m, n) => m.H.AutoSave.IntervalMinutes = m.S.AutoSaveMinutes = n,
                entry: "autosave-every", apps: SettingApps.All),
            Switch("rewind-in-states", "Save states keep rewind history", "A state holds the rewind history too: larger files.",
                m => m.S.RewindInStates, (m, on) => m.H.RewindInStates = m.S.RewindInStates = on, entry: "rewind-in-states", apps: SettingApps.All),
            Opens("saves-zip", "Export / import all saves (.zip)", "Every battery save and state in one .zip, to keep or move.", entry: "saves-zip", apps: SettingApps.Android),
            FileRow("sync-folder", "Sync folder", "Battery saves are copied to and from this folder (a cloud drive's).", m => m.S.SyncFolder ?? "",
                (m, path) => m.S.SyncFolder = path.Length == 0 ? null : path, m => m.A.PickFolder("Sync folder"), entry: "sync-folder", apps: SettingApps.All,
                appApplies: true, words: "cloud dropbox onedrive"),
            Opens("sync-now", "Sync now", "Copies the newer battery saves both ways now.", entry: "sync-now", apps: SettingApps.All,
                off: m => string.IsNullOrEmpty(m.S.SyncFolder) ? "Choose a sync folder first." : null),
            Opens("sync-stop", "Stop syncing", "Battery saves stay on this PC only.", entry: "sync-stop", apps: SettingApps.All,
                off: m => string.IsNullOrEmpty(m.S.SyncFolder) ? "No sync folder is set." : null),

            // ---- Recording
            PickOf("video-picture", "Picture", "Raw pixels, or the picture as displayed (filter and TV frame).", Enum.GetValues<VideoPicture>(), p => VideoOptions.PictureNames[(int)p],
                m => m.S.Video.Picture, (m, p) => m.SetVideo(o => o.Picture = p), entry: "video-picture", apps: SettingApps.All, words: "video recording mp4"),
            PickOf("video-size", "Size", "Output pixels per console line.", Enumerable.Range(VideoOptions.MinScale, VideoOptions.MaxScale).ToArray(), n => n + "x",
                m => m.S.Video.Scale, (m, n) => m.SetVideo(o => o.Scale = n), entry: "video-size", apps: SettingApps.All, words: "video recording scale"),
            PickOf("video-quality", "Quality", "Larger files keep pixel art's hard edges sharper.", Enum.GetValues<VideoQuality>(), q => VideoOptions.QualityNames[(int)q],
                m => m.S.Video.Quality, (m, q) => m.SetVideo(o => o.Quality = q), entry: "video-quality", apps: SettingApps.All, words: "video recording bitrate"),
            Switch("video-sound", "Record sound", "The game's sound beside the picture.", m => m.S.Video.Audio, (m, on) => m.SetVideo(o => o.Audio = on),
                entry: "video-sound", apps: SettingApps.All, words: "video recording audio"),

            // ---- Library and folders
            FileRow("library-folder", "Library folder", "Where the library looks for games (and BIOS files for \"From library\").", m => m.S.Library.Folder ?? "",
                (m, path) => m.S.Library.Folder = path.Length == 0 ? null : path, m => m.A.PickFolder("Library folder"), entry: "library-settings", apps: SettingApps.All,
                appApplies: true, words: "games roms"),
            Switch("library-start", "Show the library at start", "The library opens when BeamRacer starts without a game.", m => m.S.Library.ShowOnStartup,
                (m, on) => m.S.Library.ShowOnStartup = on, partOf: "library-settings", apps: SettingApps.Desktop),
            Switch("library-boxart", "Box art", "Pictures of the boxes in the library.", m => m.S.Library.BoxArt, (m, on) => m.S.Library.BoxArt = on,
                partOf: "library-settings", apps: SettingApps.All, appApplies: true, words: "covers"),
            Switch("library-groups", "Group versions of a game", "One row per game; its regions, revisions and dumps open under it.", m => m.S.Library.Grouped,
                (m, on) => m.S.Library.Grouped = on, partOf: "library-settings", apps: SettingApps.All, words: "regions revisions dumps versions hacks"),
            PickOf("library-regions", "Preferred regions", "A game's row plays the version of the first of these regions it came out in.",
                NesCore.Library.GameGroups.RegionChoices, NesCore.Library.GameGroups.RegionChoiceName, m => m.S.Library.RegionOrder, (m, r) => m.S.Library.RegionOrder = r,
                partOf: "library-settings", apps: SettingApps.All, words: "region usa europe japan world version"),
            FileRow("np-dats", "Game names from No-Intro DATs", "A folder of No-Intro .dat files: netplay names the game the same on every side.",
                m => m.S.NetplayDatFolder, (m, path) => m.S.NetplayDatFolder = path, m => m.A.PickFolder("No-Intro DAT folder"), entry: "np-dats", appApplies: true, words: "netplay"),

            // ---- Achievements, Netplay, VR, Debugging, Plugins, Interface
            Opens("ra-login", "RetroAchievements account", "Log in, log out or switch user.", entry: "ra-login", apps: SettingApps.All, words: "retroachievements cheevos user"),
            Switch("ra-hardcore", "Hardcore mode", "Achievements with no save states, rewind, slow motion or cheats.", m => m.S.RaHardcore, (m, on) => m.S.RaHardcore = on,
                entry: "ra-hardcore", apps: SettingApps.All, appApplies: true, words: "retroachievements cheevos"),
            Switch("ra-sound", "Unlock sound", "A sound when an achievement unlocks.", m => m.S.RaSound, (m, on) => m.S.RaSound = on, entry: "ra-sound", appApplies: true,
                words: "retroachievements"),
            PickOf("ra-notify", "Achievement notifications", "Where an unlock shows: as a Windows notification, in the game, or both.",
                [Settings.RaNotifyWindows, Settings.RaNotifyInGame, Settings.RaNotifyBoth], n => n switch { Settings.RaNotifyWindows => "Windows notifications", Settings.RaNotifyInGame => "In the game", _ => "Both" },
                m => m.S.RaNotify, (m, n) => m.S.RaNotify = n, entry: "ra-notify", apps: SettingApps.Windows, appApplies: true, words: "retroachievements toast"),
            Switch("np-send", "Allow sending games to players (host)", "As the host, send the game to a player who does not have it.", m => m.S.NetplayRomSending,
                (m, on) => m.S.NetplayRomSending = on, entry: "np-send", words: "netplay"),
            Opens("vr-settings", "VR settings", "The virtual screen's size, distance and room, for a headset.", entry: "vr-settings", apps: SettingApps.All,
                words: "headset openxr cardboard", off: m => m.App == SettingApps.Avalonia && !OperatingSystem.IsWindows() ? WindowsOnly : null),
            AndroidOnly("anaglyph-split", "Red / blue 3-D pictures in Cardboard", SettingRowKind.Choice, "Red / cyan pictures as one per eye in a Cardboard viewer.", "anaglyph-split",
                ["Off", "Red left", "Red right"]),
            Switch("ide-server", "IDE debug server", IdeToolsModel.DapTip, m => m.S.DebugServer, (m, on) => m.S.DebugServer = on, entry: "ide-server",
                limits: SettingLimits.Hardcore | SettingLimits.Netplay, appApplies: true, words: "dap vs code"),
            Switch("gdb-server", "GDB server", IdeToolsModel.GdbTip, m => m.S.GdbServer, (m, on) => m.S.GdbServer = on, partOf: "ide-server",
                limits: SettingLimits.Hardcore | SettingLimits.Netplay, appApplies: true, words: "ghidra visual studio"),
            Switch("strict", "Strict hardware mode", "Warns when a game does something real hardware would not like. Off in hardcore mode and netplay.", m => m.S.StrictHardware,
                (m, on) => IdeToolsModel.SetStrict(m.H, m.S, on), entry: "strict", limits: SettingLimits.Hardcore | SettingLimits.Netplay, apps: SettingApps.All),
            Opens("plugins", "Plugins", "Which plugins load: switch each on or off.", entry: "plugins"),
            Opens("plugin-settings", "Plugin platform settings", "The running plugin platform's own settings.", entry: "plugin-settings", apps: SettingApps.Windows,
                off: m => m.H.PluginCore is { IsLoaded: true } ? null : "A plugin platform's game is not running."),
            AndroidOnly("pause-in-menu", "Pause while the menu is open", SettingRowKind.Switch, "The game waits while the menu is open (not in netplay).", "pause-in-menu"),
        };

        // the Vs. System board's switches: the running game's, not kept in settings.json
        for (int i = 1; i <= 8; i++)
            rows.Add(FromMenu("vs-dip-" + i.ToString(CultureInfo.InvariantCulture), "DIP switch " + i.ToString(CultureInfo.InvariantCulture), SettingRowKind.Switch,
                m => m.VsDipSwitches(), SystemScope.Nes, entry: i == 1 ? "vs-dip" : null, partOf: i == 1 ? null : "vs-dip", saved: false, words: "vs system arcade dip",
                tip: SystemMenusModel.VsDipTip));

        // every family's enhancements: one row each, on the Enhancements page and on the system's page
        bool firstOverclock = true, firstColour = true, firstHiRes = true;
        foreach (var f in EnhancementSet.All)
        {
            var family = f;
            string fk = EnhancementSet.Key(family), name = FamilyName(family);
            var systems = FamilySystems(family);
            var offered = EnhancementSet.OfferedBy(family);
            SettingsMenuItem Tree(SystemMenusModel s) => new("Enhancements", Items: s.EnhancementItems(family));
            if ((offered & EnhancementKinds.NoSpriteLimit) != 0)
                rows.Add(FromMenu("sprites." + fk, "Remove sprite limit (" + name + ")", SettingRowKind.Switch, Tree, systems, partOf: "sprite-limit",
                    limits: SettingLimits.Netplay | SettingLimits.Movie, words: "flicker"));
            if ((offered & EnhancementKinds.Overclock) != 0)
            {
                rows.Add(FromMenu("overclock." + fk, "Overclock CPU (" + name + ")", SettingRowKind.Choice, Tree, systems, entry: firstOverclock ? "overclock" : null,
                    partOf: firstOverclock ? null : "overclock", limits: SettingLimits.Hardcore | SettingLimits.Netplay | SettingLimits.Movie, words: "slowdown speed"));
                firstOverclock = false;
            }
            if ((offered & EnhancementKinds.ColourCorrection) != 0)
            {
                rows.Add(FromMenu("colour." + fk, "Colour correction (" + name + ")", SettingRowKind.Switch, Tree, systems, entry: firstColour ? "gb-colour-correction" : null,
                    partOf: firstColour ? null : "gb-colour-correction", words: "lcd color"));
                firstColour = false;
            }
            if ((offered & EnhancementKinds.HiResAffine) != 0)
            {
                rows.Add(FromMenu("hires." + fk, family == EnhancementFamily.SuperNes ? "High-resolution Mode 7" : "High-resolution rotation", SettingRowKind.Choice, Tree, systems,
                    entry: firstHiRes ? "hires-affine" : null, partOf: firstHiRes ? null : "hires-affine", words: "mode 7 rotation scaling affine upscale hd"));
                firstHiRes = false;
            }
            if ((offered & EnhancementKinds.SmoothPerspective) != 0)
                rows.Add(FromMenu("smooth." + fk, "Smooth Mode 7 perspective", SettingRowKind.Switch, Tree, systems, partOf: "hires-affine", words: "mode 7 perspective floor"));
        }
        return rows;
    }

    static SettingRow Osd(string key, string label, OsdItems item, string? entry, string? partOf) =>
        Switch(key, label, "Shown over the game, for movies and speedruns.", m => (HudText.FromSettings(m.S) & item) != 0, (m, on) => HudText.Store(m.S, item, on),
            entry: entry, partOf: partOf, apps: SettingApps.All, appApplies: true, words: "on-screen display osd tas");

    static SettingRow Ntsc(string key, string label, string? entry, string? partOf, int min, int max, string unit, Func<Settings, double> get, Action<Settings, double> set, int scale) =>
        Slider(key, label, "The generated NTSC palette's knob, as on a TV.", min, max, unit, m => (int)Math.Round(get(m.S) * scale), (m, v) =>
        {
            set(m.S, v / (double)scale);
            Palettes.NtscSettings = NtscOf(m.S);
            if (m.S.PaletteId == Palettes.Ntsc) Palettes.Select(Palettes.Ntsc);
        }, SystemScope.Nes, entry, partOf, SettingApps.All, words: "ntsc adjust palette", off: NtscOff);

    static string? NtscOff(SettingsModel m) => m.S.PaletteId == Palettes.Ntsc ? null : "For the NTSC composite palette only.";

    /// <summary>The NTSC palette's knobs as the settings hold them.</summary>
    static NtscParams NtscOf(Settings s) => new() { Hue = s.NtscHue, Saturation = s.NtscSaturation, Brightness = s.NtscBrightness, Contrast = s.NtscContrast, Gamma = s.NtscGamma };

    /// <summary>Player 1's turbo buttons as bound in the settings' input map ("Turbo A = S, Pad Y; turbo B = A, Pad RB").</summary>
    static string TurboKeys(Settings s)
    {
        var map = InputMap.FromSettings(s.InputMap);
        return "Turbo A = " + map.ButtonText(0, NesButton.TurboA) + "; turbo B = " + map.ButtonText(0, NesButton.TurboB);
    }

    static string SlowdownName(SlowdownReduction r) => r switch
    {
        SlowdownReduction.Off => "Off (the real console)",
        SlowdownReduction.Adaptive => "Adaptive (while the game lags)",
        SlowdownReduction.Fixed25 => "+25% CPU time",
        SlowdownReduction.Fixed50 => "+50% CPU time",
        _ => "+100% CPU time",
    };

    static string FamilyName(EnhancementFamily f) => f switch
    {
        EnhancementFamily.Sega8 => "Master System / Game Gear",
        EnhancementFamily.MegaDrive => "Mega Drive",
        EnhancementFamily.PcEngine => "PC Engine",
        EnhancementFamily.GameBoy => "Game Boy",
        EnhancementFamily.SuperNes => "Super NES",
        EnhancementFamily.GameBoyAdvance => "Game Boy Advance",
        EnhancementFamily.Msx => "MSX",
        EnhancementFamily.Atari8 => "Atari computers",
        _ => f.ToString(),
    };

    static ConsoleSystem[] FamilySystems(EnhancementFamily f) => [.. Enum.GetValues<ConsoleSystem>().Where(s => EnhancementSet.FamilyOf(s) == f)];

    /// <summary>The pages in the window's order: (id, title, systems, its own rows' keys, the keys of rows it also shows).</summary>
    static readonly (string Id, string Title, ConsoleSystem[]? Systems, string[] Own, string[] Also)[] PageList =
    [
        ("video", "Video", null, ["scale", "aspect", "integer", "signal", "merge", "hue", "saturation", "sharpness", "filter", "curvature", "scanlines", "bloom", "mask", "masktype",
            "rotation", "tube", "top", "bottom", "left", "right", "tvframe", "glass", "handheld", "shell", "backlight", "gbpalette", "nes-palette", "pal-file", "ntsc-hue",
            "ntsc-saturation", "ntsc-brightness", "ntsc-contrast", "ntsc-gamma", "ntsc-preview", "glasses", "cutout"], []),
        ("video-output", "Video output", null, ["renderer", "renderer-d3d", "sync", "hdr", "hdr-nits", "hdr-status"], []),
        ("osd", "On-screen display", null, ["show-fps", "slowdown-flash", "slowdown-counts", "osd-frame", "osd-lag", "osd-input", "osd-rerecords", "osd-movie", "idmode", "idcorner", "idsize",
            "idopacity", "tas-bar"], []),
        ("sound", "Sound", null, ["stereo", "volume", "mute", "pitch"], ["md-lowpass", "md-ladder", "snes-interp", "ps1-interp"]),
        ("speed", "Speed and rewind", null, ["speed", "ff-speed", "frameskip", "pal60", "run-ahead", "rewind-on", "rewind-speed", "rewind-length"], []),
        ("enhancements", "Enhancements", null, ["reduce-slowdown", "sprite-limit", "*sprites.", "*overclock.", "*colour.", "*hires.", "*smooth."], []),
        ("input", "Input", null, ["controllers", "hotkeys", "nes-port1", "nes-port2", "nes-expansion", "four-score", "auto-devices", "ports", "device-speed", "touch-tilt", "arcade-4way", "turbo", "turbo-keys", "touch-dpad", "turbo-buttons",
            "kbd-symbolic", "kbd-opacity"], []),
        ("nes", "NES", SystemScope.Nes, ["nes-cpu", "nes-ppu", "nes-region", "nes-suggested", "fds-bios", "fds-bios-set", "*vs-dip-", "oam", "hd-pack"],
            ["nes-palette", "reduce-slowdown", "sprite-limit", "glasses"]),
        ("gameboy", "Game Boy", SystemScope.GameBoy, ["gb-model", "gb-boot", "gb-boot-dmg", "gb-boot-cgb", "gb-camera", "gb-tilt"],
            ["gbpalette", "colour.gb", "sprites.gb", "overclock.gb"]),
        ("snes", "Super NES", SystemScope.SuperNes, ["snes-region", "snes-superfx", "snes-addon-bios", "snes-addon-set-st", "snes-addon-set-bsx", "snes-slotb", "snes-slotb-empty",
            "snes-interp", "snes-port1", "snes-port2"],
            ["sprites.snes", "overclock.snes", "hires.snes", "smooth.snes"]),
        ("gba", "Game Boy Advance", SystemScope.GameBoyAdvance, ["gba-bios", "gba-bios-set"], ["colour.gba", "sprites.gba", "overclock.gba", "hires.gba"]),
        ("sega8", "Master System / Game Gear", SystemScope.Sega8, ["sms-video", "sms-region", "sms-fm", "sms-phaser", "sms-port1", "sms-port2"], ["sprites.sega8", "overclock.sega8", "glasses"]),
        ("virtualboy", "Virtual Boy", SystemScope.VirtualBoy, ["vb-display"], []),
        ("pokemonmini", "Pokémon Mini", SystemScope.PokemonMini, ["pm-bios", "pm-bios-set", "pm-rumble", "pm-shake"], []),
        ("gameandwatch", "Game & Watch", SystemScope.GameAndWatch, ["gw-artwork"], []),
        ("megadrive", "Mega Drive / Genesis", SystemScope.MegaDrive, ["md-region", "md-six", "md-lowpass", "md-ladder", "md-port1", "md-port2"], ["sprites.md", "overclock.md"]),
        ("pcengine", "PC Engine / TurboGrafx-16", SystemScope.PcEngine, ["pce-region", "pce-multitap", "pce-six", "pce-port1"], ["sprites.pce", "overclock.pce"]),
        ("32x", "32X", SystemScope.Sega32X, ["32x-bios", "32x-bios-set"], []),
        ("segacd", "Sega CD", SystemScope.SegaCd, ["scd-bios", "scd-bios-set-0", "scd-bios-set-1", "scd-bios-set-2", "scd-ram"], []),
        ("commodore", "Commodore (VIC-20 / C64)", SystemScope.Commodore, ["cbm-video", "cbm-firmware", "cbm-roms-vic20", "cbm-roms-c64", "cbm-rom-1541", "cbm-forget", "cbm-sid",
            "cbm-memory", "cbm-border", "cbm-joystick", "c64-port1", "c64-port2"], []),
        ("msx", "MSX / MSX2", SystemScope.Msx, ["msx-machine", "msx-region", "msx-video", "msx-bios", "msx-rom-main", "msx-rom-sub", "msx-rom-disk", "msx-forget", "msx-fm",
            "msx-mouse"], ["sprites.msx", "overclock.msx"]),
        ("towns", "FM Towns", [ConsoleSystem.FmTowns], ["towns-firmware", "towns-roms", "towns-forget", "towns-mouse"], []),
        ("ps1", "PlayStation", [ConsoleSystem.PlayStation], ["ps1-bios", "ps1-bios-set", "ps1-bios-forget", "ps1-fastboot", "ps1-precise", "ps1-perspective", "ps1-subpixel",
            "ps1-scale", "ps1-truecolour", "ps1-widescreen", "ps1-filter", "ps1-sharp2d", "ps1-card2", "ps1-shared-cards", "ps1-analog", "ps1-interp", "ps1-port1",
            "ps1-port2"], []),
        ("n64", "Nintendo 64", [ConsoleSystem.Nintendo64], ["n64-save", "n64-expansion", "n64-controllers", "n64-pak1", "n64-pak2", "n64-pak3", "n64-pak4"], []),
        ("saturn", "Saturn", [ConsoleSystem.Saturn], ["saturn-bios-set", "saturn-bios-forget", "saturn-region", "saturn-clock"], []),
        ("atari8", "Atari computers", SystemScope.Atari8, ["a8-model", "a8-video", "a8-os", "a8-roms", "a8-forget", "atari8bit-port1", "atari8bit-port2",
            "atari8bit-port3", "atari8bit-port4"], ["overclock.atari8"]),
        ("firmware", "Firmware", null, [], ["fds-bios", "fds-bios-set", "gb-boot", "gb-boot-dmg", "gb-boot-cgb", "snes-addon-bios", "gba-bios", "gba-bios-set", "pm-bios",
            "pm-bios-set", "32x-bios", "32x-bios-set", "scd-bios", "cbm-firmware", "msx-bios", "towns-firmware", "ps1-bios", "saturn-bios-set", "a8-os"]),
        ("saves", "Saves and states", null, ["auto-on-close", "auto-resume", "autosave-every", "rewind-in-states", "saves-zip", "sync-folder", "sync-now", "sync-stop"], []),
        ("recording", "Recording", null, ["video-picture", "video-size", "video-quality", "video-sound"], []),
        ("library", "Library and folders", null, ["library-folder", "library-start", "library-boxart", "library-groups", "library-regions", "np-dats"], ["gw-artwork"]),
        ("achievements", "Achievements", null, ["ra-login", "ra-hardcore", "ra-sound", "ra-notify"], []),
        ("netplay", "Netplay", null, ["np-send"], ["np-dats"]),
        ("vr", "VR", null, ["vr-settings", "anaglyph-split"], ["glasses", "vb-display"]),
        ("debugging", "Debugging", null, ["ide-server", "gdb-server", "strict"], []),
        ("plugins", "Plugins", null, ["plugins", "plugin-settings"], []),
        ("interface", "Interface", null, ["pause-in-menu"], []),
    ];

    static List<SettingsPage> MakePages()
    {
        var rows = MakeRows();
        var byKey = rows.ToDictionary(r => r.Key);
        List<SettingRow> Take(string[] keys) =>
            [.. keys.SelectMany(k => k.StartsWith('*') ? rows.Where(r => r.Key.StartsWith(k[1..], StringComparison.Ordinal)) : [byKey[k]])];
        var pages = new List<SettingsPage>();
        foreach (var (id, title, systems, own, also) in PageList)
        {
            var mine = Take(own);
            foreach (var r in mine)
            {
                if (r.Page.Length > 0) throw new InvalidOperationException(r.Key + " is on two pages");
                r.Page = id;
            }
            pages.Add(new SettingsPage(id, title, mine, Take(also), systems));
        }
        var lost = rows.Where(r => r.Page.Length == 0).Select(r => r.Key).ToList();
        if (lost.Count > 0) throw new InvalidOperationException("rows on no page: " + string.Join(", ", lost));
        return pages;
    }

    // ------------------------------------------------------------------ setters shared by rows

    void SetPalette(int id)
    {
        if (id == Palettes.Custom)
        {
            try { Palettes.LoadPal(File.ReadAllBytes(_settings.PaletteFile)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
            {
                _app.Warn("NES palette", "The palette file could not be read: " + e.Message);
                return;
            }
        }
        _settings.PaletteId = id;
        Palettes.Select(id);
    }

    /// <summary>The NES's devices: a change of the manual choice, kept and given to the console.</summary>
    delegate void InputChange(ref InputConfig c);

    void SetInput(InputChange change)
    {
        var c = InputSetup.Manual(_settings);
        change(ref c);
        InputSetup.Store(_settings, c);
        _host.SetInputConfig(c);
        _app.RefreshPointer();
    }

    void SetVideo(Action<VideoOptions> change)
    {
        var o = _settings.Video.Clone();
        change(o);
        _settings.Video = o;
    }
}
