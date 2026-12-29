using System.Globalization;
using NesCore;
using NesCore.Display;
using Region = NesCore.Region;

namespace NesEmu;

// The NES's settings menus (Emulation > Console revision, Vs. System DIP switches) and the 3-D glasses' view (the Famicom 3D System
// and the Master System 3-D glasses).
public sealed partial class SystemMenusModel
{
    public const string ConsoleText = "&Console revision";
    public const string ConsoleTip = "Auto: the usual chips for the region. Changing it restarts the game.";

    /// <summary>Emulation &gt; Console revision: the running console, CPU and PPU revision (what each one changes as the
    /// description), the region used with Auto revisions, and the game's suggested revisions. A change re-inserts the game.</summary>
    public SettingsMenuItem ConsoleRevision()
    {
        void ChangedNes()
        {
            _settings.Save();
            if (_host.NesActive) Reinsert(false); // only an NES game needs the new console; the window follows by itself (no new picture size)
        }
        var cpu = new List<SettingsMenuItem>();
        foreach (var r in ConsoleRevisions.AllCpu)
        {
            var rev = r;
            cpu.Add(new SettingsMenuItem(ConsoleRevisions.Name(rev), _host.CpuRevisionSetting == rev, true, () =>
            {
                _host.CpuRevisionSetting = rev; _settings.CpuRevision = ConsoleRevisions.Key(rev); ChangedNes();
            }, Tip: FitTip(ConsoleRevisions.Describe(rev)), Row: "nes-cpu"));
            if (rev is CpuRevision.Auto or CpuRevision.Rp2A03H) cpu.Add(SettingsMenuItem.Separator);
        }
        var ppu = new List<SettingsMenuItem>();
        foreach (var r in ConsoleRevisions.AllPpu)
        {
            var rev = r;
            ppu.Add(new SettingsMenuItem(ConsoleRevisions.Name(rev), _host.PpuRevisionSetting == rev, true, () =>
            {
                _host.PpuRevisionSetting = rev; _settings.PpuRevision = ConsoleRevisions.Key(rev); ChangedNes();
            }, Tip: FitTip(ConsoleRevisions.Describe(rev)), Row: "nes-ppu"));
            if (rev is PpuRevision.Auto or PpuRevision.Rp2C02H or PpuRevision.Rc2C05_99) ppu.Add(SettingsMenuItem.Separator);
        }
        var region = new List<SettingsMenuItem>();
        foreach (var (rg, name) in new (Region?, string)[] { (null, "&Auto (header / database / file name)"), (Region.Ntsc, "&NTSC"), (Region.Pal, "&PAL"), (Region.Dendy, "&Dendy") })
        {
            var rr = rg;
            region.Add(new SettingsMenuItem(name, _host.RegionSetting == rr, true, () =>
            {
                _host.RegionSetting = rr; _settings.ConsoleRegion = ConsoleRevisions.RegionKey(rr); ChangedNes();
            }, Row: "nes-region"));
        }
        return Menu(ConsoleText,
        [
            new SettingsMenuItem(_host.ConsoleSummary().Replace("&", "&&", StringComparison.Ordinal), Enabled: false),
            SettingsMenuItem.Separator,
            Menu("&CPU", cpu),
            Menu("&PPU", ppu),
            Menu("&Region (with Auto revisions)", region),
            new SettingsMenuItem("Use the game's &suggested revisions", _host.UseSuggestedRevisions, true, () =>
            {
                _host.UseSuggestedRevisions = _settings.UseSuggestedRevisions = !_host.UseSuggestedRevisions; ChangedNes();
            }, Tip: "With CPU and PPU on Auto: Vs. System and Dendy-only games get the chips they need.", Row: "nes-suggested"),
        ], ConsoleTip);
    }

    public const string VsDipText = "Vs. System &DIP switches";
    public const string VsDipTip = "The arcade board's eight switches: what each does depends on the game.";

    /// <summary>Emulation &gt; Vs. System DIP switches: the eight switches of the running Vs. System game, ticked = on (the Windows
    /// app shows them in a dialog). Greyed out, with the reason, for other games.</summary>
    public SettingsMenuItem VsDipSwitches()
    {
        var vs = _host.Nes.Vs;
        if (vs == null) return new SettingsMenuItem(VsDipText + " - Vs. System games only", Enabled: false, Items: [], Tip: VsDipTip);
        byte dip;
        lock (_host.EmuLock) dip = vs.Dip;
        var items = new List<SettingsMenuItem>();
        for (int i = 0; i < 8; i++)
        {
            int bit = 1 << i;
            items.Add(new SettingsMenuItem("DIP switch &" + (i + 1).ToString(CultureInfo.InvariantCulture), (dip & bit) != 0, true, () =>
            {
                lock (_host.EmuLock) vs.Dip ^= (byte)bit;
            }, Row: "vs-dip-" + (i + 1).ToString(CultureInfo.InvariantCulture)));
        }
        return Menu(VsDipText, items, VsDipTip);
    }

    // ------------------------------------------------------------------ 3-D glasses and the Virtual Boy's display

    /// <summary>The two-eye views: settings key, menu text.</summary>
    static readonly (StereoView Mode, string Key, string Name)[] StereoModes =
    [
        (StereoView.Anaglyph, "anaglyph", "&Anaglyph (red / cyan glasses)"),
        (StereoView.LeftEye, "left", "&Left eye only (red on black)"),
        (StereoView.SideBySide, "sidebyside", "&Side by side (parallel viewing)"),
        (StereoView.CrossEye, "crosseye", "&Cross-eye (crossed viewing)"),
    ];

    /// <summary>The Virtual Boy display mode of a settings key ("anaglyph" for anything else).</summary>
    public static StereoView ParseVbDisplay(string? key)
    {
        foreach (var (mode, k, _) in StereoModes) if (k == key) return mode;
        return StereoView.Anaglyph;
    }

    /// <summary>The view of a settings key for glasses games (null: "off").</summary>
    public static StereoView? ParseGlassesView(string? key) => key is null or "off" ? null : ParseVbDisplay(key);

    public const string GlassesText = "3-D &glasses";
    public const string GlassesTip = "Famicom 3D System and Master System 3-D games: how both eyes' pictures are shown.";

    /// <summary>Emulation &gt; 3-D glasses: how a game that drives the Famicom 3D System or the Master System 3-D glasses shows.
    /// Off (the default) shows the console's frames as they come (each eye's picture on alternate frames, which flickers).</summary>
    public SettingsMenuItem Glasses()
    {
        var items = new List<SettingsMenuItem>();
        string now = _settings.GlassesView ?? "off";
        void Add(string key, string name) => items.Add(new SettingsMenuItem(name, now == key, true, () =>
        {
            _settings.GlassesView = key;
            _settings.Save();
            _host.SetGlassesView(ParseGlassesView(key));
            _ui.SystemChanged(); // the picture's width changes with the two-picture views
        }, Row: "glasses"));
        Add("off", "&Off (frames as the console sends them)");
        foreach (var (_, key, name) in StereoModes) Add(key, name.Replace(" (red on black)", "", StringComparison.Ordinal));
        return Menu(GlassesText, items, GlassesTip);
    }

    public const string VbText = "&Virtual Boy";

    /// <summary>Emulation &gt; Virtual Boy &gt; Display: how the two eyes' pictures are shown. Takes effect at once (no restart);
    /// the window follows the two-picture modes' double width.</summary>
    public SettingsMenuItem VirtualBoy()
    {
        var display = new List<SettingsMenuItem>();
        foreach (var (mode, key, name) in StereoModes)
        {
            var (m, k) = (mode, key);
            display.Add(new SettingsMenuItem(name, _host.VbDisplayModeSetting == m, true, () =>
            {
                _settings.VbDisplay = k;
                _settings.Save();
                _host.SetVbDisplayMode(m);
                if (_host.VbActive) _ui.SystemChanged(); // the picture's width changes with the two-picture modes
            }, Row: "vb-display"));
        }
        return Menu(VbText, [Menu("&Display", display, "Anaglyph: red / cyan glasses. Side-by-side: twice-wide pictures for parallel viewing.")]);
    }
}
