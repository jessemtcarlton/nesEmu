using NesCore.Firmware;

namespace NesEmu;

/// <summary>One item of a system's settings menu: text with an &amp; before its access key (a name's own &amp; doubled), whether it
/// is ticked or can be chosen, what choosing it does, its submenu and its description (one sentence of at most 90 characters).
/// <see cref="Row"/> names the Settings window's row the item stands for (<see cref="SettingsModel"/>): every choice of a radio
/// list carries the list's row key, a switch or a button its own.</summary>
public sealed record SettingsMenuItem(string Text, bool Checked = false, bool Enabled = true, Action? Click = null, IReadOnlyList<SettingsMenuItem>? Items = null, string? Tip = null, string? Row = null)
{
    /// <summary>A separator line.</summary>
    public bool IsSeparator => Text.Length == 0;
    public static readonly SettingsMenuItem Separator = new("");

    /// <summary>Where an app puts menu items of its own (the Windows app's Game Boy camera and tilt items): never shown itself;
    /// a menu has it only when its builder was asked for it. Compared by reference.</summary>
    public static readonly SettingsMenuItem AppItems = new("\u0001app items", Enabled: false);
}

/// <summary>
/// The per-system settings menus of Emulation (Run-ahead, the NES console revision and Vs. System DIP switches, Game Boy, Super
/// NES, Game Boy Advance, Master System / Game Gear, Virtual Boy, 3-D glasses, Pokémon Mini, Mega Drive, PC Engine, 32X, Sega CD,
/// Commodore, MSX, FM Towns, the plugin platforms' commands, each family's enhancements) and the FDS BIOS (a row of Settings >
/// NES since the menu cleanup), the same in the Windows app and the cross-platform app. Each builder returns the menu as it is now: the app builds it again when the
/// menu opens. A change saves settings.json, sets the host's setting and re-inserts the running game where a change needs a new
/// console, as the Windows app's menus do.
/// </summary>
public sealed partial class SystemMenusModel
{
    readonly Settings _settings;
    readonly EmulatorHost _host;
    readonly IUi _ui;

    /// <summary>The menus over <paramref name="settings"/> (saved on each change) and <paramref name="host"/>, with the window's
    /// dialogs and status line in <paramref name="ui"/>.</summary>
    public SystemMenusModel(Settings settings, EmulatorHost host, IUi ui)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        _settings = settings;
        _host = host;
        _ui = ui;
    }

    /// <summary>What the menus need from the window.</summary>
    public interface IUi
    {
        /// <summary>A short message in the status line.</summary>
        void Status(string text);
        /// <summary>A message the user must see, with an OK button.</summary>
        void Warn(string title, string text);
        /// <summary>A yes / no question; true for yes.</summary>
        Task<bool> Ask(string title, string text);
        /// <summary>A file to open, or null; <paramref name="types"/> are (name, patterns such as "*.bin").</summary>
        Task<string?> PickFile(string title, IReadOnlyList<(string Name, string[] Patterns)> types);
        /// <summary>Several files to open (the 32X's three BIOS files), or null.</summary>
        Task<IReadOnlyList<string>?> PickFiles(string title, IReadOnlyList<(string Name, string[] Patterns)> types);
        /// <summary>The running game was re-inserted or its picture changed shape: the window fits itself and its menus to it.</summary>
        void SystemChanged();
        /// <summary>The light gun or mouse the pointer drives may have changed (the Light Phaser).</summary>
        void RefreshPointer();
        /// <summary>The keys bound to a hotkey ("" when none).</summary>
        string HotkeyText(Hotkey hotkey);
    }

    public const string LibraryTip = "The copy from the library folders (File > Library).";
    const string AppTitle = "BeamRacer";

    static readonly (string Name, string[] Patterns) AllFiles = ("All files", ["*"]);

    /// <summary>A submenu.</summary>
    static SettingsMenuItem Menu(string text, List<SettingsMenuItem> items, string? tip = null) => new(text, Items: items, Tip: tip);

    /// <summary>A file type list: the named type, then all files.</summary>
    static (string Name, string[] Patterns)[] Types(string name, params string[] patterns) => [(name, patterns), AllFiles];

    /// <summary>Restarts wait for <see cref="ApplyPendingRestart"/> instead of happening at each change (the Settings window:
    /// several changes, one restart on OK). Off for the menus.</summary>
    public bool DeferRestart { get; set; }

    /// <summary>A deferred change wants the running game re-inserted (<see cref="DeferRestart"/>).</summary>
    public bool RestartPending { get; private set; }

    /// <summary>Re-inserts the running game once for the deferred changes, if any wanted it; true when it was re-inserted.</summary>
    public bool ApplyPendingRestart()
    {
        if (!RestartPending) return false;
        RestartPending = false;
        if (!_host.ApplyConsoleSettings()) return false;
        _ui.SystemChanged();
        return true;
    }

    /// <summary>Forgets a deferred restart (the Settings window's Cancel put the settings back).</summary>
    public void CancelPendingRestart() => RestartPending = false;

    /// <summary>Re-inserts the running game, or notes it for later while <see cref="DeferRestart"/> is on; <paramref name="tell"/>:
    /// the window follows the new console.</summary>
    void Reinsert(bool tell = true)
    {
        if (DeferRestart) { RestartPending = true; return; }
        if (_host.ApplyConsoleSettings() && tell) _ui.SystemChanged();
    }

    /// <summary>Saves the settings; re-inserts the running game when <paramref name="reinsert"/> (it runs on a console the change
    /// affects), and the window follows the new console.</summary>
    void Changed(bool reinsert)
    {
        _settings.Save();
        if (reinsert) Reinsert();
    }

    /// <summary>Runs a menu action that asks or picks a file (the menu item's click cannot wait for it).</summary>
    static async void Run(Func<Task> work) => await work().ConfigureAwait(true);

    /// <summary>A BIOS menu's "From library" choice: greyed out while the library folders hold no usable copy of the platform's
    /// firmware (for a set, such as the 32X's: not all of it), with the reason after the label; a chosen source stays selectable
    /// so the menu shows what is set.</summary>
    static SettingsMenuItem LibraryChoice(string text, bool chosen, string platform, Action click, string? row = null)
    {
        var idx = FirmwareIndex.Current;
        bool usable = FirmwareReport.HasUsable(platform, idx);
        string? reason = usable ? null
            : FirmwareCatalog.Platform(platform) is { } p && idx.Missing(p) is { Count: > 0 } missing && idx.For(platform).Count > 0
                ? "incomplete set, missing " + string.Join(", ", missing.Select(m => m.Name))
                : "no copy in the library folders (File > Library scans them)";
        return new SettingsMenuItem(reason == null ? text : text + " - " + reason, chosen, usable || chosen, click, Tip: LibraryTip, Row: row);
    }

    /// <summary>Whether a platform's "From library" choice can be chosen now (selftest).</summary>
    public static bool LibraryChoiceEnabled(string platform) => LibraryChoice("", false, platform, () => { }).Enabled;

    /// <summary>A text cut to fit a menu description (one sentence, at most 90 characters; the full text is in the manual).</summary>
    public static string FitTip(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = text.Trim();
        if (text.Length <= 90 && text.EndsWith('.')) return text;
        if (text.Length <= 89) return text + ".";
        int cut = text.LastIndexOf(", ", 88, StringComparison.Ordinal);
        if (cut <= 0) cut = text.LastIndexOf(' ', 88);
        if (cut <= 0) cut = 88;
        return text[..cut].TrimEnd(',', ';', ':', ' ') + ".";
    }

    /// <summary>Asks for a BIOS file and installs it with <paramref name="install"/> (which checks it and throws for a wrong
    /// file); <paramref name="question"/>, when given, is asked first (the BIOS is needed and was not found). True when one was
    /// installed; the status line says where it went.</summary>
    async Task<bool> LocateFile(string? question, string questionTitle, string pickTitle, (string Name, string[] Patterns)[] types, Func<string, string> install)
    {
        if (question != null && !await _ui.Ask(questionTitle, question).ConfigureAwait(true)) return false;
        string? file = await _ui.PickFile(pickTitle, types).ConfigureAwait(true);
        if (file == null) return false;
        try
        {
            _ui.Status(install(file));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _ui.Warn(AppTitle, ex.Message);
            return false;
        }
    }

    // ------------------------------------------------------------------ Run-ahead

    public const string RunAheadText = "Run-&ahead";
    public const string RunAheadTip = "Cut input lag by N frames. Off in netplay, above 100% speed and in the debugger.";

    /// <summary>Emulation &gt; Run-ahead: Off, 1-4 frames.</summary>
    public SettingsMenuItem RunAhead()
    {
        var items = new List<SettingsMenuItem>();
        foreach (int frames in new[] { 0, 1, 2, 3, 4 })
        {
            int f = frames;
            items.Add(new SettingsMenuItem(f == 0 ? "&Off" : f == 1 ? "&1 frame" : $"&{f} frames", _host.RunAhead == f, true, () =>
            {
                _host.RunAhead = _settings.RunAhead = f;
                _settings.Save();
            }, Row: "run-ahead"));
        }
        return Menu(RunAheadText, items, RunAheadTip);
    }

    // ------------------------------------------------------------------ FDS BIOS (Settings > NES and Firmware)

    public const string FdsBiosText = "FDS &BIOS";

    /// <summary>Settings &gt; NES &gt; FDS BIOS: which BIOS runs Famicom Disk System games (from the next disk game loaded), and the user's
    /// disksys.rom.</summary>
    public SettingsMenuItem FdsBios()
    {
        var items = new List<SettingsMenuItem>();
        void Set(NesCore.FdsBiosChoice choice)
        {
            NesCore.FdsBios.Choice = choice;
            _settings.FdsBios = (int)choice;
            _settings.Save();
        }
        foreach (var (text, choice) in new[] {
            ("&Automatic (disksys.rom if found, else built-in)", NesCore.FdsBiosChoice.Auto),
            ("B&uilt-in (BeamRacer's own)", NesCore.FdsBiosChoice.BuiltIn),
            ("&Original disksys.rom only", NesCore.FdsBiosChoice.Original) })
        {
            var c = choice;
            items.Add(new SettingsMenuItem(text, NesCore.FdsBios.Choice == c, true, () => Set(c), Row: "fds-bios"));
        }
        items.Add(LibraryChoice("From &library (the copy found in the library folders)", NesCore.FdsBios.Choice == NesCore.FdsBiosChoice.Library, "fds",
            () => Set(NesCore.FdsBiosChoice.Library), "fds-bios"));
        items.Add(SettingsMenuItem.Separator);
        items.Add(new SettingsMenuItem("&Set disksys.rom…", Click: () => Run(() => LocateFdsBios(false)), Row: "fds-bios-set"));
        return Menu(FdsBiosText, items);
    }

    /// <summary>Asks for the FDS BIOS (disksys.rom, or a .nes holding it) and keeps a copy in the settings folder.
    /// <paramref name="required"/>: asked because "Original disksys.rom only" found none (says so first). True when installed.</summary>
    public Task<bool> LocateFdsBios(bool required) => LocateFile(
        required ? "FDS BIOS is set to \"Original disksys.rom only\", and disksys.rom (8 KB) was not found.\n\n" +
                   "Place disksys.rom next to BeamRacer, next to the game, or select it now. It will be copied to:\n" + EmulatorHost.BiosPath +
                   "\n\nTo use BeamRacer's built-in BIOS instead, choose File > Settings… > NES > FDS BIOS > Built-in.\n\nSelect the BIOS file now?" : null,
        "BeamRacer - FDS BIOS required", "Locate FDS BIOS (disksys.rom)", Types("FDS BIOS", "*.rom", "*.bin", "*.nes"),
        file => { EmulatorHost.InstallBios(file); return "FDS BIOS set: " + EmulatorHost.BiosPath; });

    // ------------------------------------------------------------------ enhancements

    /// <summary>The Super NES's high-resolution Mode 7 choice (one name in every app).</summary>
    public const string HiResMode7Text = "&High-resolution Mode 7";
    /// <summary>The GBA's high-resolution rotation choice.</summary>
    public const string HiResRotationText = "&High-resolution rotation";

    /// <summary>A family's enhancement items, after a separator, at the end of its system menu: "Remove sprite limit", "Overclock
    /// CPU" and, for the handhelds with a colour LCD, "Colour correction" (Settings.Enhancements; the host applies them).</summary>
    public List<SettingsMenuItem> EnhancementItems(NesCore.Systems.EnhancementFamily family)
    {
        var offered = NesCore.Systems.EnhancementSet.OfferedBy(family);
        var e = _host.EnhancementSettings[family];
        void Set(NesCore.Systems.Enhancements value)
        {
            _host.EnhancementSettings = _host.EnhancementSettings.With(family, value);
            string text = value.ToText();
            if (text.Length == 0) _settings.Enhancements.Remove(NesCore.Systems.EnhancementSet.Key(family));
            else _settings.Enhancements[NesCore.Systems.EnhancementSet.Key(family)] = text;
            _settings.Save();
        }
        bool netplay = _host.NetplayActive, hardcore = _host.Hardcore, movie = _host.Movies.Active; // a movie sets the overclock and the sprite limit
        string fk = NesCore.Systems.EnhancementSet.Key(family);
        var list = new List<SettingsMenuItem> { SettingsMenuItem.Separator };
        if ((offered & NesCore.Systems.EnhancementKinds.NoSpriteLimit) != 0)
        {
            bool on = !netplay && !movie;
            list.Add(new SettingsMenuItem("Remove sprite &limit (less flicker)" + (on ? "" : " - off in netplay and movies"), e.NoSpriteLimit, on,
                () => Set(e with { NoSpriteLimit = !e.NoSpriteLimit }), Tip: "Draws every sprite past the console's limit: less flicker. Only the picture changes.", Row: "sprites." + fk));
        }
        // the running game's core may not take it (the 32X and the Sega CD: their work is not the 68000's)
        bool runs = !(_host.IsLoaded && _host.Core is NesCore.Systems.IEnhancedCore ec && NesCore.Systems.EnhancementSet.FamilyOf(_host.Core.System) == family
            && (ec.Offered & NesCore.Systems.EnhancementKinds.Overclock) == 0);
        var steps = new List<SettingsMenuItem>();
        foreach (int p in NesCore.Systems.Enhancements.OverclockSteps)
        {
            int percent = p;
            steps.Add(new SettingsMenuItem(percent == 0 ? "&Off (the real console)" : $"+{percent}% CPU time", e.Overclock == percent, true, () => Set(e with { Overclock = percent }), Row: "overclock." + fk));
        }
        string oc = NesCore.Systems.Enhancements.OverclockMenuText + (movie ? " - not while a movie plays or records" : netplay ? " - not in netplay" : hardcore ? " - off in hardcore mode"
            : !runs ? " - not for this game's system" : e.Overclock > 0 ? $": +{e.Overclock}%" : "");
        list.Add(new SettingsMenuItem(oc, false, !netplay && !hardcore && !movie && runs, Items: steps,
            Tip: "Extra CPU time each frame: games slow down less. A few misbehave. Off in hardcore mode."));
        if ((offered & NesCore.Systems.EnhancementKinds.ColourCorrection) != 0)
            list.Add(new SettingsMenuItem("&Colour correction (LCD colours)", e.ColourCorrection, true, () => Set(e with { ColourCorrection = !e.ColourCorrection }),
                Tip: family == NesCore.Systems.EnhancementFamily.GameBoy
                    ? "Game Boy Color games in the colours of its screen: softer, less saturated."
                    : "Game Boy Advance games in its unlit screen's colours: darker mid tones, softer.", Row: "colour." + fk));
        if ((offered & NesCore.Systems.EnhancementKinds.HiResAffine) != 0)
        {
            bool snes = family == NesCore.Systems.EnhancementFamily.SuperNes;
            var scales = new List<SettingsMenuItem>();
            foreach (int step in NesCore.Systems.Enhancements.HiResSteps)
            {
                int scale = step;
                scales.Add(new SettingsMenuItem(scale == 0 ? "&Off (the console's resolution)" : $"&{scale}x", e.HiResAffine == scale, true, () => Set(e with { HiResAffine = scale }),
                    Row: "hires." + fk));
            }
            list.Add(new SettingsMenuItem((snes ? HiResMode7Text : HiResRotationText) + (e.HiResAffine > 0 ? $": {e.HiResAffine}x" : ""), false, true, Items: scales,
                Tip: snes ? "Draws Mode 7 at 2-4 times the console's resolution. Only the picture changes."
                    : "Draws rotated and scaled layers at 2-4 times the resolution. Only the picture changes."));
        }
        if ((offered & NesCore.Systems.EnhancementKinds.SmoothPerspective) != 0)
            list.Add(new SettingsMenuItem("S&mooth Mode 7 perspective", e.SmoothPerspective, true, () => Set(e with { SmoothPerspective = !e.SmoothPerspective }),
                Tip: "Blends Mode 7's matrix from line to line: a smooth floor. With high-resolution Mode 7.", Row: "smooth." + fk));
        return list;
    }

    // ------------------------------------------------------------------ plugin platforms

    public const string PlatformsText = "&Platforms";

    /// <summary>Emulation &gt; Platforms: the running plugin platform's commands (a command that changes the emulation is greyed
    /// out in hardcore mode; the host refuses it too). Empty while no plugin platform's game runs.</summary>
    public SettingsMenuItem PlatformCommands()
    {
        var items = new List<SettingsMenuItem>();
        if (_host.PluginCore is { IsLoaded: true } running)
            foreach (var c in running.Platform.Commands)
            {
                var command = c;
                bool refused = command.ChangesEmulation && _host.Hardcore;
                string text = running.Platform.Text(command.Label, System.Globalization.CultureInfo.CurrentUICulture.Name).Replace("&", "&&", StringComparison.Ordinal);
                string? tip = command.Help.Length is > 0 and <= 90 && command.Help.EndsWith('.') ? command.Help : null; // a plugin's text: only when it fits the rule
                items.Add(new SettingsMenuItem(refused ? text + NesCore.Achievements.HardcoreRules.MenuSuffix : text, false, !refused, () =>
                {
                    string? no;
                    try { no = _host.RunPluginCommand(command); }
                    catch (NesCore.Systems.PluginFaultException e) { no = e.Message; }
                    _ui.Status(no ?? command.Label);
                }, Tip: tip));
            }
        // a plugin platform's ports (SDK 1.1: the Atari 2600's paddles, driving controllers, keypads and Trak-Balls)
        if (_host.PluginCore is { IsLoaded: true } withPorts && withPorts.Input.Plugs.Count > 0)
            items.Add(PortsMenu(withPorts.System, withPorts.Input.Plugs));
        return Menu(PlatformsText, items);
    }
}
