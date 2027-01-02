using System.Text.Json;
using NesCore.Systems;
using NesEmu;

/// <summary>
/// "settingsmodel [--root &lt;repo&gt;] [--rom &lt;nes&gt;] [--gb &lt;gb&gt;]": the Settings window's shared model (NesEmu.SettingsModel,
/// docs/site/ux-audit.md step 2) and the menus' separator rule (NesEmu.MenuTidy). Checks: the rule on made-up menus; every entry
/// of docs/site/data/ux/inventory.json the proposal puts in Settings has exactly one row; every row's value goes through
/// settings.json and back to a new host; Cancel (the snapshot) puts every row back, and Reset this page gives a new file's values;
/// a row that restarts the game says so and is the only kind that asks for a restart (with an NES and a Game Boy game running);
/// a greyed row gives a reason, in the house wording under hardcore mode; the search finds every row by its label and other words;
/// every menu path the cleanup removed (NesEmu.MenuNames.Removed) is on its page and found there by the app's search.
/// </summary>
static class SettingsModelTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        if (ok) return;
        _fail++;
        Console.WriteLine("FAIL: " + what);
    }

    sealed class FakeApp : SettingsModel.IApp
    {
        public int Changes, SystemChanges;
        public readonly List<string> Opened = [];
        public void Status(string text) { }
        public void Warn(string title, string text) { }
        public Task<bool> Ask(string title, string text) => Task.FromResult(false);
        public Task<string?> PickFile(string title, IReadOnlyList<(string Name, string[] Patterns)> types) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>?> PickFiles(string title, IReadOnlyList<(string Name, string[] Patterns)> types) => Task.FromResult<IReadOnlyList<string>?>(null);
        public void SystemChanged() => SystemChanges++;
        public void RefreshPointer() { }
        public string HotkeyText(Hotkey hotkey) => "";
        public void Changed(SettingRow? row) => Changes++;
        public void Open(string key) => Opened.Add(key);
        public Task<string?> PickFolder(string title) => Task.FromResult<string?>(null);
        public string HdrStatus { get; set; } = "";
    }

    public static int Run(string[] args)
    {
        string root = Arg(args, "--root") ?? Root();
        string nesRom = Arg(args, "--rom") ?? Path.Combine(root, "testroms", "other", "nestest.nes");
        string? gbRom = Arg(args, "--gb");
        string tmp = Path.Combine(Environment.GetEnvironmentVariable("BEAMRACER_TMP") ?? Path.GetTempPath(), "settingsmodel_" + Environment.ProcessId);
        string? oldDir = Settings.TestDir;
        Directory.CreateDirectory(tmp);
        Settings.TestDir = tmp;
        try
        {
            TidyRule();
            Inventory(root);
            foreach (var app in new[] { SettingApps.Windows, SettingApps.Avalonia }) RoundTripAndCancel(app, tmp);
            Restarts(nesRom, gbRom);
            Reasons(nesRom);
            Search();
            ReadOnlyRows();
        }
        finally
        {
            Settings.TestDir = oldDir;
            HostStartup.ApplyFirmwareChoices(new Settings { NoSave = true });
            try { Directory.Delete(tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        int rows = SettingsModel.AllRows.Count(), pages = SettingsModel.Pages.Count;
        Console.WriteLine(_fail == 0
            ? $"settingsmodel: {rows} rows on {pages} pages; inventory, settings.json round trip, Cancel, Reset this page, restarts, reasons, search, the read-only rows and the separator rule: 0 failures"
            : $"settingsmodel: {_fail} failures");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ the separator rule

    static void TidyRule()
    {
        const MenuEntryKind I = MenuEntryKind.Item, S = MenuEntryKind.Separator, B = MenuEntryKind.Blank;
        string Show(MenuEntryKind[] kinds, bool[]? visible = null)
        {
            var shown = MenuTidy.Shown(kinds, visible ?? [.. kinds.Select(_ => true)]);
            return new string([.. kinds.Select((k, i) => !shown[i] ? '.' : k == I ? 'i' : k == S ? '-' : 'b')]);
        }
        Check(Show([S, I, S, I, S]) == ".i-i.", "tidy: no separator at the start or the end: " + Show([S, I, S, I, S]));
        Check(Show([I, S, S, I]) == "i-.i", "tidy: two separators in a row become one: " + Show([I, S, S, I]));
        Check(Show([I, S, B, I]) == "i-.i" && Show([I, B, S, I]) == "ib.i", "tidy: no separator next to a blank");
        Check(Show([B, I, B]) == ".i.", "tidy: no blank at the start or the end");
        Check(Show([I, S, I, S, I], [true, true, false, true, true]) == "i-..i", "tidy: hidden items count as gone (the separators around them meet)");
        Check(Show([S, S]) == "..", "tidy: a menu of separators shows none");
        Check(Show([I, I, S, I]) == "ii-i", "tidy: a separator between items stays");
        var kinds = new[] { S, I, S, S, B, I, I, S, B };
        var shownKinds = kinds.Where((_, i) => MenuTidy.Shown(kinds, [.. kinds.Select(_ => true)])[i]).ToList();
        Check(MenuTidy.Problems(shownKinds).Count == 0, "tidy: what it shows has no problem: " + string.Join("; ", MenuTidy.Problems(shownKinds)));
        Check(MenuTidy.Problems([S, I, S, S, I, B]).Count == 3, "tidy: the check finds a start, a pair and an end: " + string.Join("; ", MenuTidy.Problems([S, I, S, S, I, B])));
        var items = MenuTidy.Tidy([SettingsMenuItem.Separator, new SettingsMenuItem("a"), SettingsMenuItem.Separator, SettingsMenuItem.Separator, new SettingsMenuItem("b"), SettingsMenuItem.Separator]);
        Check(string.Join(",", items.Select(i => i.IsSeparator ? "-" : i.Text)) == "a,-,b", "tidy: the model's items lose the stray separators");
    }

    // ------------------------------------------------------------------ the inventory

    static void Inventory(string root)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "docs", "site", "data", "ux", "inventory.json")));
        var inSettings = doc.RootElement.GetProperty("items").EnumerateArray()
            .Where(i => i.TryGetProperty("proposed", out var p) && p.ValueKind == JsonValueKind.String && p.GetString()!.Contains("Settings", StringComparison.Ordinal)).ToList();
        // an entry that a whole page replaced (the cleanup's "page": the old Display settings window is Settings > Video) has no row
        var asPage = inSettings.Where(i => i.TryGetProperty("page", out _)).ToList();
        foreach (var i in asPage)
            Check(SettingsModel.Pages.Any(p => p.Id == i.GetProperty("page").GetString()), $"inventory: {i.GetProperty("id").GetString()} is the page {i.GetProperty("page").GetString()}, which exists");
        var wanted = inSettings.Where(i => !i.TryGetProperty("page", out _)).Select(i => i.GetProperty("id").GetString()!).ToList();
        var rows = SettingsModel.AllRows.ToList();
        foreach (var id in wanted)
        {
            int n = rows.Count(r => r.Entry == id);
            Check(n == 1, $"inventory: {id} has {n} rows (exactly one wanted)");
        }
        foreach (var r in rows)
        {
            Check(r.Entry == null || wanted.Contains(r.Entry), $"inventory: {r.Key} stands for {r.Entry}, which the proposal does not put in Settings");
            Check(r.PartOf == null || rows.Any(o => o.Entry == r.PartOf), $"inventory: {r.Key} is part of {r.PartOf}, which has no row");
            Check((r.Entry == null) != (r.PartOf == null), $"inventory: {r.Key} stands for an entry or is part of one (not both, not neither)");
            Check(r.Label.Length > 0 && !r.Label.Contains('&', StringComparison.Ordinal) || r.Label.Contains(" & ", StringComparison.Ordinal), $"rows: {r.Key}'s label has no access key");
            Check(r.Kind != SettingRowKind.Choice || SettingsModel.Bound(r) || r.Apps == SettingApps.Android, $"rows: {r.Key} is bound");
        }
        Check(rows.Select(r => r.Key).Distinct().Count() == rows.Count, "rows: every key once");
        var pageless = rows.Where(r => SettingsModel.Pages.Count(p => p.Rows.Contains(r)) != 1).Select(r => r.Key).ToList();
        Check(pageless.Count == 0, "pages: every row on one page: " + string.Join(", ", pageless));
        foreach (var p in SettingsModel.Pages.Where(p => p.Systems != null))
            Check(p.AllRows.Where(r => r.Systems != null).All(r => r.Systems!.Intersect(p.Systems!).Any()), $"pages: {p.Title}'s rows apply to its systems");
        Console.WriteLine($"settingsmodel: {wanted.Count} inventory entries in Settings, each with one row");
    }

    // ------------------------------------------------------------------ settings.json, Cancel, Reset this page

    /// <summary>The rows this check can change and read back (no buttons, no Android-only rows, kept in settings.json).</summary>
    static List<SettingRow> Changeable(SettingsModel m) =>
        [.. SettingsModel.AllRows.Where(r => m.Offers(r) && SettingsModel.Bound(r) && r.Saved && r.Kind != SettingRowKind.Button && m.OffReason(r) == null)];

    /// <summary>A value other than the row's current one that the row offers (null when it has none).</summary>
    static object? Other(SettingsModel m, SettingRow r, string tmp)
    {
        if (r.Kind == SettingRowKind.File) return Path.Combine(tmp, "picked-" + r.Key);
        int v = m.Value(r);
        switch (r.Kind)
        {
            case SettingRowKind.Switch: return 1 - v;
            case SettingRowKind.Choice:
                for (int i = 0; i < m.Choices(r).Count; i++) if (i != v && m.ChoiceEnabled(r, i)) return i;
                return null;
            default:
                int mid = r.Min + (r.Max - r.Min) / 2 / r.Step * r.Step;
                return mid != v ? mid : r.Min != v ? r.Min : r.Max;
        }
    }

    static void Set(SettingsModel m, SettingRow r, object value)
    {
        if (value is string s) m.SetText(r, s); else m.SetValue(r, (int)value);
    }

    static object Get(SettingsModel m, SettingRow r) => r.Kind == SettingRowKind.File ? m.Text(r) : m.Value(r);

    static void RoundTripAndCancel(SettingApps app, string tmp)
    {
        var settings = new Settings();
        settings.Save();
        using var host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        SettingsModel.ApplyToHost(settings, host);
        var ui = new FakeApp();
        var m = new SettingsModel(settings, host, ui, app);
        var rows = Changeable(m);
        int tried = 0;
        foreach (var r in rows)
        {
            var before = Get(m, r);
            var snap = m.TakeSnapshot();
            if (Other(m, r, tmp) is not { } want) { Check(false, $"{app}: {r.Key} offers no other value"); continue; }
            Set(m, r, want);
            var now = Get(m, r);
            Check(Equals(now, want), $"{app}: {r.Key} set to {want} reads {now}");
            // settings.json: a new file read by a new host, as at the next start
            var loaded = Settings.Load();
            using (var host2 = new EmulatorHost(new MediaHostileTest.HeadlessPlatform()))
            {
                SettingsModel.ApplyToHost(new Settings { NoSave = true }, host2); // the firmware choices back to a new file's first
                SettingsModel.ApplyToHost(loaded, host2);
                var m2 = new SettingsModel(loaded, host2, new FakeApp(), app);
                var back = Get(m2, r);
                Check(Equals(back, now), $"{app}: {r.Key} = {now} comes back from settings.json as {back}");
            }
            SettingsModel.ApplyToHost(settings, host); // the firmware choices are the process's: this model's again
            m.Restore(snap);
            var restored = Get(m, r);
            Check(Equals(restored, before), $"{app}: Cancel puts {r.Key} back to {before} (reads {restored})");
            tried++;
        }

        // Cancel after changing everything: every row, and settings.json, as when the window opened
        var opened = rows.ToDictionary(r => r.Key, r => Get(m, r));
        string json = JsonSerializer.Serialize(settings, Settings.JsonOptions);
        var all = m.TakeSnapshot();
        foreach (var r in rows) if (Other(m, r, tmp) is { } v) Set(m, r, v);
        int changed = rows.Count(r => !Equals(Get(m, r), opened[r.Key]));
        m.Restore(all);
        var wrong = rows.Where(r => !Equals(Get(m, r), opened[r.Key])).Select(r => r.Key).ToList();
        Check(changed > rows.Count / 2 && wrong.Count == 0, $"{app}: Cancel after {changed} changes puts every row back: " + string.Join(", ", wrong));
        Check(JsonSerializer.Serialize(Settings.Load(), Settings.JsonOptions) == json, $"{app}: Cancel saves settings.json as it was");

        // Reset this page on every page: a new file's values
        foreach (var r in rows) if (Other(m, r, tmp) is { } v) Set(m, r, v);
        foreach (var p in SettingsModel.Pages) m.ResetPage(p);
        var fresh = new SettingsModel(new Settings { NoSave = true }, host, new FakeApp(), app);
        SettingsModel.ApplyToHost(new Settings { NoSave = true }, host);
        var defaults = rows.ToDictionary(r => r.Key, r => Get(fresh, r));
        SettingsModel.ApplyToHost(settings, host);
        var notReset = rows.Where(r => !Equals(Get(m, r), defaults[r.Key]) && Get(fresh, r) is not -1).Select(r => $"{r.Key} {Get(m, r)}/{defaults[r.Key]}").ToList();
        Check(notReset.Count == 0, $"{app}: Reset this page gives every row a new file's value: " + string.Join(", ", notReset));
        Console.WriteLine($"settingsmodel: {app}: {tried} rows through settings.json and back, Cancel for each and for all, Reset this page");
    }

    // ------------------------------------------------------------------ restarts

    static void Restarts(string nesRom, string? gbRom)
    {
        var descModel = new SettingsModel(new Settings { NoSave = true }, new EmulatorHost(new MediaHostileTest.HeadlessPlatform()), new FakeApp(), SettingApps.Windows);
        foreach (var row in SettingsModel.AllRows)
        {
            string d = descModel.Description(row);
            Check(!row.Restarts || d.Contains(SettingsModel.RestartsText, StringComparison.Ordinal), $"restarts: {row.Key} restarts the game and says so: \"{d}\"");
            Check(row.Restarts || !d.Contains("restart", StringComparison.OrdinalIgnoreCase), $"restarts: {row.Key} says it restarts but is not marked: \"{d}\"");
            Check(d.Length > 0, $"rows: {row.Key} has a description");
        }
        int checkedRows = 0;
        foreach (var (rom, system) in new[] { (nesRom, ConsoleSystem.Nes), (gbRom, ConsoleSystem.GameBoy) })
        {
            if (rom == null) continue;
            if (!File.Exists(rom)) { Check(false, "restarts: no test game " + rom); continue; }
            var settings = new Settings { NoSave = true };
            using var host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            SettingsModel.ApplyToHost(settings, host);
            host.LoadRom(rom);
            var running = host.RunningSystem;
            Check(host.IsLoaded, "restarts: the test game opens: " + rom);
            if (!host.IsLoaded) continue;
            var ui = new FakeApp();
            var m = new SettingsModel(settings, host, ui, SettingApps.Windows);
            foreach (var r in Changeable(m))
            {
                if (r.Kind is not (SettingRowKind.Choice or SettingRowKind.Switch)) continue;
                var snap = m.TakeSnapshot();
                if (Other(m, r, "") is not int v) continue;
                m.SetValue(r, v);
                bool applies = r.Systems == null || r.Systems.Contains(running);
                Check(m.RestartPending == (r.Restarts && applies), $"restarts: {r.Key} with {running} running: a restart is {(m.RestartPending ? "" : "not ")}asked for, the row says it {(r.Restarts ? "restarts" : "does not")}");
                m.Restore(snap);
                Check(!m.RestartPending, $"restarts: Cancel forgets {r.Key}'s restart");
                checkedRows++;
            }
            // OK: one restart for several changes
            var first = Changeable(m).Where(r => r.Restarts && r.Kind == SettingRowKind.Choice && r.Systems!.Contains(running)).Take(2).ToList();
            foreach (var r in first) if (Other(m, r, "") is int v) m.SetValue(r, v);
            bool restarted = m.Commit();
            Check(first.Count == 2 && restarted && !m.RestartPending && host.IsLoaded, $"restarts: OK re-inserts {running}'s game once for {first.Count} changes");
            Check(!m.Commit(), "restarts: a second OK has nothing to restart");
        }
        Console.WriteLine($"settingsmodel: {checkedRows} changes with a game running ask for a restart exactly when the row says so");
    }

    // ------------------------------------------------------------------ reasons

    static void Reasons(string nesRom)
    {
        var settings = new Settings { NoSave = true };
        using var host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        SettingsModel.ApplyToHost(settings, host);
        int greyed = 0;
        void Pass(string state)
        {
            var m = new SettingsModel(settings, host, new FakeApp(), SettingApps.Windows);
            foreach (var r in SettingsModel.AllRows.Where(m.Offers))
            {
                string? why = m.OffReason(r);
                if (why != null)
                {
                    greyed++;
                    Check(why.Length is > 0 and <= 150 && why.EndsWith('.') && char.IsUpper(why[0]), $"reasons ({state}): {r.Key}'s reason is a sentence: \"{why}\"");
                }
                if (r.Tree != null && SettingsModel.MenuGreyed(m, r)) Check(why != null, $"reasons ({state}): {r.Key} is greyed in the menu, so the row gives a reason");
                if ((r.Limits & SettingLimits.Hardcore) != 0 && host.Hardcore) Check(why == SettingsModel.OffHardcore, $"reasons ({state}): {r.Key} says \"{SettingsModel.OffHardcore}\" (says \"{why}\")");
                if (host.Hardcore && why == null && r.Tree != null)
                    Check(!m.Description(r).Contains("Off in hardcore mode", StringComparison.Ordinal) || r.Kind == SettingRowKind.Button,
                        $"reasons ({state}): {r.Key} says it is off in hardcore mode but is not");
            }
        }
        // a menu greyed above the row's items (the overclock of a system whose core takes none) gives the menu's reason
        var probe = new SettingsModel(settings, host, new FakeApp(), SettingApps.Windows);
        SettingsMenuItem Greyed(SystemMenusModel _) => new("Menu", Items: [new SettingsMenuItem("&Sub - not for this game's system", Enabled: false,
            Items: [new SettingsMenuItem("A", Row: "probe"), new SettingsMenuItem("B", Row: "probe")])]);
        Check(probe.MenuOff(Greyed, "probe") == "Not for this game's system.", $"reasons: a greyed menu's reason reaches its rows (\"{probe.MenuOff(Greyed, "probe")}\")");
        Check(probe.MenuOff(_ => new SettingsMenuItem("Vs. System &DIP switches - Vs. System games only", Enabled: false, Items: []), "probe") == "Vs. System games only.",
            "reasons: a greyed menu with no items gives its reason");
        Check(probe.MenuOff(_ => new SettingsMenuItem("Menu", Items: [new SettingsMenuItem("A", Row: "probe")]), "probe") == null, "reasons: an enabled item gives none");
        Pass("no game");
        if (File.Exists(nesRom))
        {
            host.LoadRom(nesRom);
            Pass("NES game");
            host.HardcoreForTest = true;
            Pass("hardcore mode");
            host.HardcoreForTest = null;
        }
        Check(greyed > 0, "reasons: some rows are greyed");
        Console.WriteLine($"settingsmodel: {greyed} greyed rows (no game, a NES game, hardcore mode) give a reason");
    }

    // ------------------------------------------------------------------ search

    static void Search()
    {
        using var host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        foreach (var app in new[] { SettingApps.Windows, SettingApps.Avalonia, SettingApps.Android })
        {
            var m = new SettingsModel(new Settings { NoSave = true }, host, new FakeApp(), app);
            foreach (var r in SettingsModel.AllRows.Where(m.Offers))
            {
                Check(m.Search(r.Label).Contains(r), $"search ({app}): \"{r.Label}\" finds {r.Key}");
                foreach (var w in r.Words.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    Check(m.Search(w).Contains(r), $"search ({app}): \"{w}\" finds {r.Key}");
            }
            Check(m.Search("").Count == 0 && m.Search("xyzzy plugh").Count == 0, $"search ({app}): nothing for an empty or unknown query");
        }
        var w2 = new SettingsModel(new Settings { NoSave = true }, host, new FakeApp(), SettingApps.Windows);
        Check(w2.Search("pokemon bios").Contains(SettingsModel.Row("pm-bios")) && w2.Search("POKÉMON BIOS").SequenceEqual(w2.Search("pokemon bios")), "search: accents and case do not matter");
        Check(w2.Search("bios").Count >= 10, $"search: \"bios\" finds the BIOS rows ({w2.Search("bios").Count})");
        Check(w2.Search("firmware").Any(r => r.Key == "a8-os") && w2.Search("mega drive").Any(r => r.Key == "md-region"), "search: page titles and other names count");
        Check(w2.Search("restarts game").All(r => r.Restarts) && w2.Search("restarts game").Count > 10, "search: \"restarts game\" finds the rows that restart");
        Check(w2.Search("cutout").Count == 0 && new SettingsModel(new Settings { NoSave = true }, host, new FakeApp(), SettingApps.Android).Search("cutout").Count == 1,
            "search: a row the window does not offer is not found");
        Console.WriteLine("settingsmodel: the search finds every row by its label and other names, in every app");

        // the menu cleanup: every path that left a desktop app's menus has its page, and that app's Settings search finds it there
        int found = 0;
        foreach (var g in MenuNames.Removed)
            foreach (var app in new[] { SettingApps.Windows, SettingApps.Avalonia }.Where(a => a == SettingApps.Windows ? g.Windows : g.Avalonia))
            {
                var m = new SettingsModel(new Settings { NoSave = true }, host, new FakeApp(), app);
                var page = m.PagesFor(null).FirstOrDefault(p => p.Id == g.Page);
                var hits = m.Search(g.Find);
                bool ok = page != null && hits.Any(r => page.AllRows.Contains(r));
                Check(ok, $"cleanup ({app}): \"{g.Path}\" is on Settings > {page?.Title ?? g.Page + " (no such page)"} and the search \"{g.Find}\" finds it there");
                if (ok) found++;
            }
        Console.WriteLine($"settingsmodel: the {MenuNames.Removed.Length} paths that left the menus are found on their pages ({found} app and path pairs)");
    }

    // ------------------------------------------------------------------ the read-only rows

    /// <summary>The lines and the preview the old menus showed (merge 5d55d2ad took them out with the menus): each on its page,
    /// in the apps that have it, never kept or reset, and showing what the app, the host and the settings hold now.</summary>
    static void ReadOnlyRows()
    {
        var expect = new (string Key, SettingRowKind Kind, string Page, SettingApps Apps)[]
        {
            ("hdr-status", SettingRowKind.Info, "video-output", SettingApps.Desktop),
            ("slowdown-counts", SettingRowKind.Info, "osd", SettingApps.All),
            ("turbo-keys", SettingRowKind.Info, "input", SettingApps.Desktop),
            ("ntsc-preview", SettingRowKind.Preview, "video", SettingApps.All),
        };
        foreach (var (key, kind, page, apps) in expect)
        {
            var r = SettingsModel.AllRows.FirstOrDefault(x => x.Key == key);
            Check(r != null, $"read-only rows: {key} exists");
            if (r == null) continue;
            Check(r.Kind == kind && r.Page == page && r.Apps == apps && !r.Saved && SettingsModel.Bound(r),
                $"read-only rows: {key} is a {kind} row on {page} for {apps}, not kept, bound ({r.Kind}, {r.Page}, {r.Apps}, saved {r.Saved})");
        }
        var settings = new Settings { NoSave = true };
        using var host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        SettingsModel.ApplyToHost(settings, host);
        var ui = new FakeApp { HdrStatus = "Display: HDR - scRGB output, white 203 nits" };
        var m = new SettingsModel(settings, host, ui, SettingApps.Windows);
        var ava = new SettingsModel(settings, host, ui, SettingApps.Avalonia);
        Check(m.PagesFor(null).First(p => p.Id == "video-output").Rows.Any(r => r.Key == "hdr-status")
            && ava.PagesFor(null).First(p => p.Id == "video-output").Rows.Any(r => r.Key == "hdr-status")
            && !new SettingsModel(settings, host, ui, SettingApps.Android).PagesFor(null).Any(p => p.Rows.Any(r => r.Key == "hdr-status")),
            "read-only rows: the HDR line is in both desktop apps (the Direct3D 11 view), not on Android");
        // the cross-platform app's Direct3D 11 view: its switch, the Skia renderer row greyed while it is on, the HDR rows' reason
        var d3d = SettingsModel.Row("renderer-d3d");
        bool win = OperatingSystem.IsWindows();
        Check(d3d.Apps == SettingApps.Avalonia && d3d.PartOf == "renderer" && settings.Direct3DView
            && (win ? ava.OffReason(d3d) == null && ava.OffReason(SettingsModel.Row("renderer")) != null && ava.OffReason(SettingsModel.Row("hdr")) == null
                    : ava.OffReason(d3d) == "Windows only." && ava.OffReason(SettingsModel.Row("hdr")) == "Windows only.")
            && m.OffReason(SettingsModel.Row("renderer")) == null && m.OffReason(SettingsModel.Row("hdr")) == null,
            $"renderer-d3d: the cross-platform app's Direct3D 11 view switch, on by default; Renderer greyed while it is on ({ava.OffReason(SettingsModel.Row("renderer"))}); the Windows app's rows untouched");
        settings.Direct3DView = false;
        Check(!win || (ava.OffReason(SettingsModel.Row("renderer")) == null && ava.OffReason(SettingsModel.Row("hdr")) == "Needs the Direct3D 11 game view."),
            $"renderer-d3d off: Renderer chooses Skia's path again and HDR says it needs the view ({ava.OffReason(SettingsModel.Row("hdr"))})");
        settings.Direct3DView = true;

        // the HDR line: the app's own line, as it changes
        var hdr = SettingsModel.Row("hdr-status");
        Check(m.Text(hdr) == "Display: HDR - scRGB output, white 203 nits", $"hdr-status shows the app's line ({m.Text(hdr)})");
        ui.HdrStatus = "Display: SDR - standard 8-bit output";
        Check(m.Text(hdr) == "Display: SDR - standard 8-bit output", $"hdr-status follows the app's line ({m.Text(hdr)})");

        // the slowdown counts: the host's
        var counts = SettingsModel.Row("slowdown-counts");
        host.SlowEvents = 7;
        host.DropEvents = 2;
        host.DroppedMs = 1500;
        Check(m.Text(counts) == "So far: slowed 7x, dropped 2x (1500 ms), audio gaps 0", $"slowdown-counts shows the host's counts ({m.Text(counts)})");
        host.SlowEvents = host.DropEvents = host.DroppedMs = 0;

        // player 1's turbo keys: the settings' input map
        var turbo = SettingsModel.Row("turbo-keys");
        var map = InputMap.Defaults();
        map.Player[0].Keyboard = 1;
        map.Player[0].Controller = "";
        map.Keyboard[0][(int)NesButton.TurboA, 0] = Bind.Parse("Q");
        map.Keyboard[0][(int)NesButton.TurboA, 1] = default;
        map.Keyboard[0][(int)NesButton.TurboB, 0] = Bind.Parse("W");
        map.Keyboard[0][(int)NesButton.TurboB, 1] = default;
        settings.InputMap = map.ToSettings();
        Check(m.Text(turbo) == "Turbo A = Q; turbo B = W", $"turbo-keys shows player 1's turbo keys ({m.Text(turbo)})");
        map.Keyboard[0][(int)NesButton.TurboB, 0] = default;
        settings.InputMap = map.ToSettings();
        Check(m.Text(turbo) == "Turbo A = Q; turbo B = unbound", $"turbo-keys says an unbound turbo key ({m.Text(turbo)})");
        settings.InputMap = null;

        // the NTSC palette's preview: the 64 colours of the knobs as set, live, and the game's own colours once NTSC is chosen
        var preview = SettingsModel.Row("ntsc-preview");
        var hue = SettingsModel.Row("ntsc-hue");
        m.SetValue(SettingsModel.Row("nes-palette"), NesCore.Palettes.Ntsc);
        var plain = m.Preview(preview).ToArray();
        Check(plain.Length == 64 && plain.Length % SettingsModel.PreviewColumns == 0 && plain.SequenceEqual(NesCore.Palettes.BuildNtsc(NesCore.NtscParams.Default).Take(64)),
            $"ntsc-preview shows the 64 colours of the default knobs ({plain.Length})");
        Check(m.OffReason(preview) == null, "ntsc-preview is not greyed with the NTSC palette chosen");
        m.SetValue(hue, 90);
        var turned = m.Preview(preview).ToArray();
        var want = NesCore.Palettes.BuildNtsc(NesCore.NtscParams.Default with { Hue = 90 })[..64];
        Check(!turned.SequenceEqual(plain) && turned.SequenceEqual(want), "ntsc-preview follows the hue knob at once");
        Check(turned.SequenceEqual(NesCore.Palettes.ActiveTable.Take(64)), "ntsc-preview shows the colours the game is drawn with");
        m.SetValue(SettingsModel.Row("nes-palette"), NesCore.Palettes.Default);
        Check(m.OffReason(preview) == m.OffReason(hue) && m.OffReason(preview) != null, $"ntsc-preview is greyed with the knobs, for the same reason ({m.OffReason(preview)})");
        Check(m.Preview(preview).SequenceEqual(want), "ntsc-preview still shows the NTSC knobs' colours with another palette chosen");

        // never kept, never reset: Reset this page leaves them, Cancel has nothing of theirs
        var snap = m.TakeSnapshot();
        foreach (var r in SettingsModel.AllRows.Where(r => r.Kind is SettingRowKind.Info or SettingRowKind.Preview))
            Check(!snap.Unsaved.ContainsKey(r.Key) && Changeable(m).All(c => c.Key != r.Key), $"{r.Key} is not in Cancel's snapshot nor changed by the round trip");
        m.SetValue(SettingsModel.Row("nes-palette"), NesCore.Palettes.Ntsc); // greyed knobs keep their values on Reset this page
        m.ResetPage(SettingsModel.Pages.First(p => p.Id == "video"));
        Check(m.Preview(preview).SequenceEqual(NesCore.Palettes.BuildNtsc(NesCore.NtscParams.Default).Take(64)), "Reset this page sets the knobs, and the preview follows");
        NesCore.Palettes.NtscSettings = NesCore.NtscParams.Default;
        NesCore.Palettes.Select(NesCore.Palettes.Default);
        Console.WriteLine("settingsmodel: the HDR line, the slowdown counts, player 1's turbo keys and the NTSC palette's preview show the app's, host's and settings' values");
    }

    static string? Arg(string[] args, string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();

    static string Root()
    {
        for (var d = new DirectoryInfo(Environment.CurrentDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "NesEmu.slnx"))) return d.FullName;
        throw new DirectoryNotFoundException("run from inside the repository");
    }
}
