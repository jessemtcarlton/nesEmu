using System.Reflection;
using System.Text.Json;
using NesCore.Systems;

namespace NesEmu;

/// <summary>What a row of the Settings window is drawn as.</summary>
public enum SettingRowKind
{
    /// <summary>One of <see cref="SettingsModel.Choices"/>: a drop-down or a list of radio buttons. The value is the choice's index
    /// (-1 when none of them is set, as the Game Boy's start-up when a boot ROM file is chosen).</summary>
    Choice,
    /// <summary>On (1) or off (0): a check box or a switch.</summary>
    Switch,
    /// <summary>A whole number from <see cref="SettingRow.Min"/> to <see cref="SettingRow.Max"/> in steps of <see cref="SettingRow.Step"/>,
    /// shown with <see cref="SettingRow.Unit"/> (<see cref="SettingsModel.ValueText"/>).</summary>
    Slider,
    /// <summary>A whole number in a box, with the same limits as a slider (the overscan crop's edges).</summary>
    Number,
    /// <summary>A path: <see cref="SettingsModel.Text"/> shows it; <see cref="SettingsModel.Press"/> picks another; an empty text clears it.</summary>
    File,
    /// <summary>An action: <see cref="SettingsModel.Press"/> runs it (sets a BIOS file, opens a window such as the controllers').</summary>
    Button,
    /// <summary>Read only: a line of text beside the label, <see cref="SettingsModel.Text"/> as it is now (the HDR output's state,
    /// the slowdown counts). Never kept, never reset; the window reads it again with the other rows.</summary>
    Info,
    /// <summary>Read only: colour swatches, <see cref="SettingsModel.Preview"/> (<see cref="SettingsModel.PreviewColumns"/> to a
    /// line), redrawn as the rows above change them (the NTSC palette's 64 colours).</summary>
    Preview,
}

/// <summary>The conditions under which a row is greyed out, each with the house wording of <see cref="SettingsModel.OffReason"/>.</summary>
[Flags]
public enum SettingLimits
{
    None = 0,
    /// <summary>"Off in hardcore mode."</summary>
    Hardcore = 1,
    /// <summary>"Off in netplay."</summary>
    Netplay = 2,
    /// <summary>"Off while a movie plays or records."</summary>
    Movie = 4,
    /// <summary>"Set by the host." (a netplay guest takes the host's choice)</summary>
    HostSets = 8,
}

/// <summary>The apps a row is offered in (the Settings window of each draws only its own).</summary>
[Flags]
public enum SettingApps
{
    /// <summary>The Windows app (src/NesEmu).</summary>
    Windows = 1,
    /// <summary>The cross-platform app (src/BeamRacer.Avalonia).</summary>
    Avalonia = 2,
    /// <summary>The Android app (src/NesAndroid).</summary>
    Android = 4,
    /// <summary>Both desktop apps.</summary>
    Desktop = Windows | Avalonia,
    /// <summary>The three apps.</summary>
    All = Windows | Avalonia | Android,
}

/// <summary>
/// One row of the Settings window: its label, kind, description, the page it lives on, the systems it applies to, whether a
/// change restarts the running game, its limits and range, and how it reads and writes the settings (through
/// <see cref="SettingsModel"/>, never directly). <see cref="Entry"/> is the id of the entry of docs/site/data/ux/inventory.json it
/// stands for (exactly one row per entry the proposal puts in Settings); <see cref="PartOf"/> marks a further row of such an entry
/// (the C64's SID beside its video standard).
/// </summary>
public sealed class SettingRow
{
    /// <summary>Unique, stable: the search, the snapshot and the apps' code name rows by it.</summary>
    public required string Key { get; init; }
    /// <summary>The label, without access keys.</summary>
    public required string Label { get; init; }
    public required SettingRowKind Kind { get; init; }
    /// <summary>The description (a dialog tip: at most two sentences and 150 characters), ending with the row's limit sentence.</summary>
    public string Tip { get; init; } = "";
    /// <summary>The id of the page the row lives on (set when the pages are made).</summary>
    public string Page { get; internal set; } = "";
    /// <summary>The systems it applies to; null = every system.</summary>
    public ConsoleSystem[]? Systems { get; init; }
    /// <summary>A change needs a new console: the row says "Restarts the game." and the window applies such changes together on OK
    /// (<see cref="SettingsModel.Commit"/>), one restart for several changes.</summary>
    public bool Restarts { get; init; }
    public SettingLimits Limits { get; init; }
    public int Min { get; init; }
    public int Max { get; init; } = 100;
    public int Step { get; init; } = 1;
    /// <summary>A slider's or number's unit ("%", "°", " px", ""); see <see cref="SettingsModel.ValueText"/>.</summary>
    public string Unit { get; init; } = "";
    /// <summary>The inventory entry this row stands for (docs/site/data/ux/inventory.json), or null.</summary>
    public string? Entry { get; init; }
    /// <summary>The inventory entry this row is a further part of, or null.</summary>
    public string? PartOf { get; init; }
    /// <summary>The apps that offer it.</summary>
    public SettingApps Apps { get; init; } = SettingApps.Desktop;
    /// <summary>Kept in settings.json (false: the running game's own state, as a Vs. System board's DIP switches, or another app's store).</summary>
    public bool Saved { get; init; } = true;
    /// <summary>The app applies a change itself (<see cref="SettingsModel.IApp.Changed"/>): the picture options, the window scale,
    /// the renderer, the debug servers. The settings are already set and saved when it is called.</summary>
    public bool AppApplies { get; init; }
    /// <summary>More words the search finds it by (other names people use).</summary>
    public string Words { get; init; } = "";

    // the bindings, over the model (its settings, host, menus and app)
    internal Func<SettingsModel, int>? GetValue { get; init; }
    internal Action<SettingsModel, int>? SetValue { get; init; }
    internal Func<SettingsModel, string>? GetText { get; init; }
    internal Action<SettingsModel, string>? SetText { get; init; }
    internal Func<SettingsModel, IReadOnlyList<string>>? ChoicesOf { get; init; }
    internal Func<SettingsModel, int, bool>? ChoiceOn { get; init; }
    internal Func<SettingsModel, string?>? Off { get; init; }
    internal Action<SettingsModel>? Run { get; init; }
    internal Func<SettingsModel, uint[]>? GetPreview { get; init; }
    /// <summary>The fixed choices of a choice row (null when they come from the model's menus).</summary>
    internal string[]? FixedChoices { get; init; }
    /// <summary>The Emulation menu (or its part) whose items with Row = <see cref="Key"/> this row is (null for the other rows).</summary>
    internal Func<SystemMenusModel, SettingsMenuItem>? Tree { get; init; }

    public override string ToString() => Key;
}

/// <summary>A page of the Settings window: the list on the left shows <see cref="Title"/>; <see cref="Rows"/> are its own rows and
/// <see cref="AlsoShows"/> rows of other pages listed here too (the Mega Drive's filters on Sound, the BIOS choices on Firmware).
/// <see cref="Systems"/>: a system's page (null for the others).</summary>
public sealed record SettingsPage(string Id, string Title, IReadOnlyList<SettingRow> Rows, IReadOnlyList<SettingRow> AlsoShows, ConsoleSystem[]? Systems)
{
    /// <summary>Its rows then the rows it also shows, in order.</summary>
    public IEnumerable<SettingRow> AllRows => Rows.Concat(AlsoShows);
}

/// <summary>
/// The Settings window's model, shared by the three apps' windows (docs/site/ux-audit.md, "One Settings window"): pages of rows,
/// each row's value read and written over <see cref="Settings"/> (and the host, as the menus do), the reason a greyed row gives,
/// a snapshot for Cancel, one restart on OK for the rows that need a new console, and a search over the rows' words. The
/// per-system rows are <see cref="SystemMenusModel"/>'s radio lists, switches and buttons (their <see cref="SettingsMenuItem.Row"/>),
/// so the menus and the window run the same code; the picture rows are <see cref="DisplaySettingsModel.Rows"/>.
/// <para>A window: make one model per window, take <see cref="TakeSnapshot"/> when it opens, show <see cref="PagesFor"/> with
/// <see cref="PageTitle"/>, draw each row by its <see cref="SettingRow.Kind"/> from <see cref="Value"/> / <see cref="Text"/>,
/// <see cref="Choices"/>, <see cref="ChoiceEnabled"/> and <see cref="OffReason"/> (refresh them after every change: one row can
/// change another), write with <see cref="SetValue"/> / <see cref="SetText"/> / <see cref="Press"/>. OK: <see cref="Commit"/>;
/// Cancel or Esc: <see cref="Restore"/> with the snapshot; Reset this page: <see cref="ResetPage"/>. The search box:
/// <see cref="Search"/>.</para>
/// </summary>
public sealed partial class SettingsModel
{
    /// <summary>What the model needs from the app beyond the menus' dialogs.</summary>
    public interface IApp : SystemMenusModel.IUi
    {
        /// <summary>A row the app applies itself changed (<see cref="SettingRow.AppApplies"/>), or null after <see cref="Restore"/> and
        /// <see cref="ResetPage"/>: anything may have changed. The settings are set and saved already.</summary>
        void Changed(SettingRow? row);
        /// <summary>A button row that opens one of the app's windows or runs its action, by the row's key ("controllers", "vr-settings",
        /// "ra-login", "plugins", "sync-now", ...).</summary>
        void Open(string key);
        /// <summary>A folder to use, or null.</summary>
        Task<string?> PickFolder(string title);
        /// <summary>One line on the HDR output: whether the display takes HDR and what the picture is sent as now ("" in an app
        /// without HDR output).</summary>
        string HdrStatus { get; }
    }

    readonly Settings _settings;
    readonly EmulatorHost _host;
    readonly IApp _app;
    readonly SystemMenusModel _menus;

    /// <summary>The model over <paramref name="settings"/> and <paramref name="host"/> for the window of <paramref name="runsIn"/>
    /// (exactly one app), with the app's dialogs in <paramref name="app"/>.</summary>
    public SettingsModel(Settings settings, EmulatorHost host, IApp app, SettingApps runsIn)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(app);
        if (runsIn is not (SettingApps.Windows or SettingApps.Avalonia or SettingApps.Android)) throw new ArgumentException("one app", nameof(runsIn));
        _settings = settings;
        _host = host;
        _app = app;
        App = runsIn;
        _menus = new SystemMenusModel(settings, host, app) { DeferRestart = true };
    }

    /// <summary>The app this window runs in.</summary>
    public SettingApps App { get; }
    internal Settings S => _settings;
    internal EmulatorHost H => _host;
    internal SystemMenusModel M => _menus;
    internal IApp A => _app;

    /// <summary>Every page, in the window's order (the system pages in the Emulation menu's order).</summary>
    public static IReadOnlyList<SettingsPage> Pages => _pages ??= MakePages();
    static IReadOnlyList<SettingsPage>? _pages;

    /// <summary>Every row once (its home page's), in page order.</summary>
    public static IEnumerable<SettingRow> AllRows => Pages.SelectMany(p => p.Rows);

    /// <summary>The row with this key.</summary>
    public static SettingRow Row(string key) => AllRows.First(r => r.Key == key);

    /// <summary>Whether this window offers the row.</summary>
    public bool Offers(SettingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return (row.Apps & App) != 0;
    }

    /// <summary>Whether this window can read and write the row (an Android-only row has no binding here: the Android screen keeps it).</summary>
    public static bool Bound(SettingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.GetValue != null || row.GetText != null || row.Run != null || row.GetPreview != null;
    }

    /// <summary>The pages this window shows, with <paramref name="running"/>'s system page first (null: none runs), each with the
    /// rows it offers; a page with none is left out. Every system's page is there whatever runs.</summary>
    public IReadOnlyList<SettingsPage> PagesFor(ConsoleSystem? running)
    {
        var list = Pages
            .Select(p => p with { Rows = [.. p.Rows.Where(Offers)], AlsoShows = [.. p.AlsoShows.Where(Offers)] })
            .Where(p => p.Rows.Count + p.AlsoShows.Count > 0).ToList();
        int at = running is { } r ? list.FindIndex(p => p.Systems != null && p.Systems.Contains(r)) : -1;
        if (at > 0) { var p = list[at]; list.RemoveAt(at); list.Insert(0, p); }
        return list;
    }

    /// <summary>A page's title in the list: the running system's page says so.</summary>
    public static string PageTitle(SettingsPage page, ConsoleSystem? running)
    {
        ArgumentNullException.ThrowIfNull(page);
        return running is { } r && page.Systems != null && page.Systems.Contains(r) ? page.Title + " (running)" : page.Title;
    }

    // ------------------------------------------------------------------ values

    /// <summary>A choice's index, a switch's 1 or 0, a slider's or number's value (File and Button rows: 0).</summary>
    public int Value(SettingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.GetValue?.Invoke(this) ?? 0;
    }

    /// <summary>Sets a choice, switch, slider or number (clamped to its range); the settings are saved and the host follows, as the
    /// menus do, but a row that <see cref="SettingRow.Restarts"/> waits for <see cref="Commit"/> to re-insert the game.</summary>
    public void SetValue(SettingRow row, int value)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.SetValue == null) return;
        if (row.Kind is SettingRowKind.Slider or SettingRowKind.Number) value = Math.Clamp(value, row.Min, row.Max);
        if (row.Kind == SettingRowKind.Switch) value = value != 0 ? 1 : 0;
        if (row.Kind == SettingRowKind.Choice && (value < 0 || value >= Choices(row).Count)) return;
        if (Value(row) == value) return;
        row.SetValue(this, value);
        _settings.Save();
        if (row.AppApplies) _app.Changed(row);
    }

    /// <summary>A File row's path ("" when none), or an Info row's line as it is now.</summary>
    public string Text(SettingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.GetText?.Invoke(this) ?? "";
    }

    /// <summary>A Preview row's colours (0xAARRGGBB) as they are now, <see cref="PreviewColumns"/> to a line (empty for other rows).</summary>
    public IReadOnlyList<uint> Preview(SettingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.GetPreview?.Invoke(this) ?? [];
    }

    /// <summary>The swatches on a line of a Preview row (the NES's 64 colours: 16 hues a line, 4 brightnesses).</summary>
    public const int PreviewColumns = 16;

    /// <summary>Sets a File row's path ("" clears it).</summary>
    public void SetText(SettingRow row, string text)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(text);
        if (row.SetText == null || Text(row) == text) return;
        row.SetText(this, text);
        _settings.Save();
        if (row.AppApplies) _app.Changed(row);
    }

    /// <summary>A Button row's action, or a File row's "choose…" (it asks for the path).</summary>
    public void Press(SettingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.Run?.Invoke(this);
    }

    /// <summary>A choice row's choices as shown now (a BIOS's "From library" with its reason after it).</summary>
    public IReadOnlyList<string> Choices(SettingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.ChoicesOf?.Invoke(this) ?? row.FixedChoices ?? [];
    }

    /// <summary>Whether a choice can be chosen now (a BIOS's "From library" without a copy in the library: no).</summary>
    public bool ChoiceEnabled(SettingRow row, int index)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.ChoiceOn?.Invoke(this, index) ?? true;
    }

    /// <summary>A slider's or number's value as shown beside it ("40%", "+15°", "8 px").</summary>
    public static string ValueText(SettingRow row, int value)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Unit == "°" ? (value > 0 ? "+" : "") + value + "°" : value + row.Unit;
    }

    /// <summary>Why the row is greyed out now (house wording: "Off in hardcore mode.", "Off in netplay.", "Off while a movie plays
    /// or records.", "Set by the host.", or the row's own reason), or null when it can be changed.</summary>
    public string? OffReason(SettingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return LimitReason(row.Limits) ?? row.Off?.Invoke(this);
    }

    /// <summary>The house sentence of the first limit in force (a movie, netplay, the host's choice, hardcore mode), or null.</summary>
    internal string? LimitReason(SettingLimits limits)
    {
        if ((limits & SettingLimits.Movie) != 0 && _host.Movies.Active) return OffMovie;
        if ((limits & SettingLimits.Netplay) != 0 && _host.NetplayActive) return OffNetplay;
        if ((limits & SettingLimits.HostSets) != 0 && _host.Netplay is { Role: NesCore.NetplayRole.Client }) return SetByHost;
        if ((limits & SettingLimits.Hardcore) != 0 && _host.Hardcore) return OffHardcore;
        return null;
    }

    public const string OffHardcore = "Off in hardcore mode.";
    public const string OffNetplay = "Off in netplay.";
    public const string OffMovie = "Off while a movie plays or records.";
    public const string SetByHost = "Set by the host.";
    public const string RestartsText = "Restarts the game.";

    // ------------------------------------------------------------------ OK, Cancel, Reset

    /// <summary>Everything the window can change, as it is now: the settings (as settings.json would hold them) and the values of
    /// the rows kept elsewhere (a Vs. System board's DIP switches).</summary>
    public sealed class Snapshot
    {
        internal string Json { get; init; } = "";
        internal Dictionary<string, int> Unsaved { get; init; } = [];
    }

    /// <summary>The state to put back on Cancel (take it when the window opens).</summary>
    public Snapshot TakeSnapshot() => new()
    {
        Json = JsonSerializer.Serialize(_settings, Settings.JsonOptions),
        Unsaved = AllRows.Where(r => !r.Saved && r.GetValue != null && r.SetValue != null && Offers(r) && OffReason(r) == null).ToDictionary(r => r.Key, Value),
    };

    /// <summary>Cancel: every setting on every page back as in <paramref name="snapshot"/>, applied to the host as at start, the
    /// waiting restart forgotten, settings.json saved, and the app told (<see cref="IApp.Changed"/> with null).</summary>
    public void Restore(Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var old = Settings.FromJson(snapshot.Json);
        bool inputChanged = !InputSetup.Manual(old).Equals(InputSetup.Manual(_settings));
        CopyInto(old, _settings);
        ApplyToHost(_settings, _host);
        if (inputChanged) _host.SetInputConfig(InputSetup.Manual(_settings));
        foreach (var (key, v) in snapshot.Unsaved) { var r = Row(key); if (Value(r) != v) r.SetValue?.Invoke(this, v); }
        _menus.CancelPendingRestart();
        _settings.Save();
        _app.Changed(null);
    }

    /// <summary>OK: the changes stay; the running game is re-inserted once if a row that restarts changed. True when it was.</summary>
    public bool Commit()
    {
        _settings.Save();
        return _menus.ApplyPendingRestart();
    }

    /// <summary>Whether a change waits for <see cref="Commit"/> to restart the game (the window may say so beside OK).</summary>
    public bool RestartPending => _menus.RestartPending;

    /// <summary>Reset this page: its own rows (not the rows it also shows) to a new settings file's values, as live as any change
    /// (a row that restarts waits for <see cref="Commit"/>).</summary>
    public void ResetPage(SettingsPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        // greyed rows are left as they are; a row greyed when the reset starts is asked again at its turn, so one greyed by a row
        // above it (the HDR rows by the Direct3D 11 view switch) is reset too once that row is back to a new file's value
        var rows = page.Rows.Where(r => Offers(r) && r.Saved && Bound(r) && r.Kind != SettingRowKind.Button).ToList();
        var greyed = rows.Where(r => OffReason(r) != null).Select(r => r.Key).ToHashSet();
        var fresh = new Settings { NoSave = true };
        var values = new Dictionary<string, int>();
        var texts = new Dictionary<string, string>();
        // the menu rows read the host and the firmware choices: put a new file's on for a moment, read, put these back
        ApplyToHost(fresh, _host);
        try
        {
            var defaults = new SettingsModel(fresh, _host, _app, App);
            foreach (var r in rows)
                if (r.Kind == SettingRowKind.File) texts[r.Key] = defaults.Text(r);
                else values[r.Key] = defaults.Value(r);
        }
        finally { ApplyToHost(_settings, _host); }
        foreach (var r in rows)
            if (greyed.Contains(r.Key) && OffReason(r) != null) continue;
            else if (r.Kind == SettingRowKind.File) SetText(r, texts[r.Key]);
            else if (values[r.Key] >= 0) SetValue(r, values[r.Key]);
        _app.Changed(null);
    }

    /// <summary>Copies every setting of <paramref name="from"/> onto <paramref name="to"/> (the same object stays in use by the app).</summary>
    static void CopyInto(Settings from, Settings to)
    {
        foreach (var p in typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && p.Name != nameof(Settings.NoSave) && p.Name != nameof(Settings.IntegerScaling))
                p.SetValue(to, p.GetValue(from));
    }

    /// <summary>The settings on the host as an app does at start: the firmware choices, every system's choices
    /// (<see cref="SystemMenusModel.ApplySettings"/>) and the rows of the other pages the host keeps (speed, rewind, sound, the
    /// NES's options, the input display, typing, turbo). The window's own state (the picture options, the renderer, the scale)
    /// is the app's (<see cref="IApp.Changed"/>).</summary>
    public static void ApplyToHost(Settings s, EmulatorHost h)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(h);
        HostStartup.ApplyFirmwareChoices(s);
        SystemMenusModel.ApplySettings(s, h);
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
        h.GwArtworkFolderSetting = s.GwArtworkFolder;
        h.StereoAudio = s.StereoAudio;
        h.Volume = NesCore.Audio.MasterVolume.Clamp(s.Volume);
        h.Muted = s.Muted;
        h.ReduceSlowdown = (NesCore.SlowdownReduction)Math.Clamp(s.ReduceSlowdown, 0, (int)NesCore.SlowdownReduction.Fixed100);
        h.InputDisplay.Options = s.InputDisplay;
        h.SetGbPalette(s.Display.GameBoyPalette == NesCore.Display.GameBoyPalette.ClassicGreen);
        KeyboardMenuModel.Apply(h, s);
        InputSetup.SetTurbo(h, s, s.TurboRate);
        NesCore.Palettes.NtscSettings = new NesCore.NtscParams { Hue = s.NtscHue, Saturation = s.NtscSaturation, Brightness = s.NtscBrightness, Contrast = s.NtscContrast, Gamma = s.NtscGamma };
        if (s.PaletteId is >= 0 and < NesCore.Palettes.Custom) NesCore.Palettes.Select(s.PaletteId);
    }

    // ------------------------------------------------------------------ search

    /// <summary>The rows this window offers whose words hold every word of <paramref name="query"/> (case and accents ignored): the
    /// label, the description, the choices, the page's title and the row's other names. In page order, each row once.</summary>
    public IReadOnlyList<SettingRow> Search(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var titles = Pages.ToDictionary(p => p.Id, p => p.Title);
        return [.. AllRows.Where(Offers).Where(r =>
        {
            string hay = Fold(string.Join(' ', [r.Label, Description(r), r.Words, titles.GetValueOrDefault(r.Page, ""), .. Choices(r)]));
            return words.All(w => hay.Contains(w, StringComparison.Ordinal));
        })];
    }

    /// <summary>Lower case, accents off, punctuation as spaces (so "Pokemon" finds "Pokémon" and "bios" finds "(bios.min)").</summary>
    static string Fold(string text)
    {
        var d = text.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(d.Length);
        foreach (char c in d)
        {
            var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return sb.ToString();
    }
}
