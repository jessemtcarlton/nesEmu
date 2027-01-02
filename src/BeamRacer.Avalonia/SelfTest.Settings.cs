using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using NesCore.Help;
using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Settings window (docs/site/ux-audit.md, step 3) over the shared SettingsModel: the running system's page first, every page
// opened with every row drawn and its F1 topic; one row changed on each page through its control (live), then Cancel puts every
// value back; OK keeps a change; a row that restarts says so and waits for OK; a greyed row gives its reason; the search, Reset this
// page, the crop presets and Esc; the read-only rows (the slowdown counts, player 1's turbo keys, the NTSC palette's live preview); the menu paths the cleanup removed are gone and their pages found; File > Settings…, the system item and View > Picture
// settings…; the main window's one non-modal window (Ctrl+,); shots and tooltips. The separator rule: MenuChecks.
static partial class SelfTest
{
    /// <summary>The settings as settings.json would hold them.</summary>
    static string Json(Settings s) => System.Text.Json.JsonSerializer.Serialize(s, Settings.JsonOptions);

    /// <summary>Rows the selftest does not change on its page walk: they start servers (ports), ask a question, or need a display clock.</summary>
    static readonly HashSet<string> SettingsWalkSkips = ["ide-server", "gdb-server", "ra-hardcore", "sync", "renderer"];

    static void SettingsChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string rom)
    {
        var h = session.Host;
        var s = session.Settings;
        if (!commands.OpenGame(rom)) { Check(false, "settings: the NES test game opens"); return; }
        var model = new SettingsModel(s, h, new SettingsApp(commands), SettingApps.Avalonia);
        string startJson = Json(s);

        // ---- every page, one row changed on each, then Cancel
        var w = new SettingsWindow(model, ConsoleSystem.Nes, AppMenus.SystemPageId(ConsoleSystem.Nes), ui.Status);
        w.Show();
        Pump();
        var changed = new List<(SettingRow Row, int Was, int Now)>();
        try
        {
            Check(w.Page?.Id == "nes" && w.PageTitleShown == "NES (running)" && w.ShownPages[0].Id == "nes",
                $"settings: the running system's page is first and shown, marked (running) ({w.PageTitleShown})");
            using (Shot(w, "avalonia-settings-nes")) { } // the manual's picture (docs/site/img/manual/settings-window.png)
            var offered = SettingsModel.Pages.Where(p => p.AllRows.Any(r => model.Offers(r) && SettingsModel.Bound(r) && !SettingsWindow.NotHere.ContainsKey(r.Key))).Select(p => p.Id).ToHashSet();
            Check(w.ShownPages.Select(p => p.Id).ToHashSet().SetEquals(offered), $"settings: the list has every page with a row for this app ({w.ShownPages.Count} pages)");
            int pages = 0, undrawn = 0, wrongTopic = 0;
            var noRow = new List<string>();
            foreach (var page in w.ShownPages.ToList())
            {
                w.Select(page.Id);
                Pump();
                pages++;
                if (w.Page?.Id != page.Id) continue;
                undrawn += page.AllRows.Count(r => !w.RowKeys.Contains(r.Key));
                Console.WriteLine($"selftest: settings page {page.Title}: {string.Join(" | ", page.AllRows.Select(r => r.Label + (page.Rows.Contains(r) ? "" : " (also)")))}");
                if (ContextHelp.TopicFor(w) != HelpTopics.SettingsPage(page.Title)) wrongTopic++;
                var row = page.AllRows.Where(r => !SettingsWalkSkips.Contains(r.Key) && model.OffReason(r) == null && r.Kind is not (SettingRowKind.Button or SettingRowKind.File or SettingRowKind.Info or SettingRowKind.Preview))
                    .OrderBy(r => r.Kind switch { SettingRowKind.Switch => 0, SettingRowKind.Slider => 1, SettingRowKind.Number => 2, _ => 3 })
                    .FirstOrDefault(r => !changed.Any(c => c.Row.Key == r.Key));
                if (row == null) { noRow.Add(page.Id); continue; }
                int was = model.Value(row);
                switch (w.ControlOf(row.Key))
                {
                    case CheckBox check: check.IsChecked = check.IsChecked != true; break;
                    case Slider slider: slider.Value = was == row.Min ? row.Max : row.Min; break;
                    case NumericUpDown number: number.Value = was == row.Min ? row.Max : row.Min; break;
                    case ComboBox combo:
                        int other = Enumerable.Range(0, combo.ItemCount).FirstOrDefault(i => i != was && model.ChoiceEnabled(row, i), -1);
                        if (other >= 0) combo.SelectedIndex = other;
                        break;
                }
                Pump();
                changed.Add((row, was, model.Value(row)));
            }
            var still = changed.Where(c => c.Now == c.Was).Select(c => c.Row.Key).ToList();
            Check(pages == w.ShownPages.Count && undrawn == 0 && wrongTopic == 0,
                $"settings: every page opens with every row drawn and its own help topic ({pages} pages, {undrawn} rows not drawn, {wrongTopic} wrong topics)");
            Check(changed.Count >= pages - noRow.Count && still.Count == 0,
                $"settings: a row on each page changes at once through its control ({changed.Count} rows: {string.Join(", ", changed.Take(40).Select(c => c.Row.Key))}; unchanged: {string.Join(", ", still)}; pages with no row to change: {string.Join(", ", noRow)})");
            using (var shot = Shot(w, "avalonia-settings")) Check(shot != null && DarkCorner(shot), "settings: drawn in the dark theme");
            TipsAudit(w, "Settings");
            w.Cancel();
        }
        finally { if (w.IsVisible) w.Close(); }
        Pump();
        var notBack = changed.Where(c => model.Value(c.Row) != c.Was).Select(c => $"{c.Row.Key} {model.Value(c.Row)} not {c.Was}").ToList();
        Check(notBack.Count == 0 && Json(s) == startJson && h.StrictMode == s.StrictHardware,
            $"settings: Cancel puts every changed row back, the host too (strict mode {h.StrictMode}) ({changed.Count} rows; {string.Join(", ", notBack)})");

        // ---- a restart row, a greyed row, the search, Reset this page, the crop presets, Esc
        w = new SettingsWindow(model, ConsoleSystem.Nes, "nes", ui.Status);
        w.Show();
        Pump();
        try
        {
            var restart = w.Page!.AllRows.FirstOrDefault(r => r.Restarts && r.Kind == SettingRowKind.Choice && model.OffReason(r) == null);
            if (restart != null)
            {
                var combo = (ComboBox)w.ControlOf(restart.Key);
                int was = combo.SelectedIndex;
                combo.SelectedIndex = Enumerable.Range(0, combo.ItemCount).First(i => i != was && model.ChoiceEnabled(restart, i));
                Pump();
                Check(w.CalloutOf(restart.Key) == SettingsModel.RestartsText && model.RestartPending && w.RestartNoteShown,
                    $"settings: {restart.Label} says \"Restarts the game.\" and waits for OK ({w.CalloutOf(restart.Key)})");
            }
            else Check(false, "settings: the NES page has a choice that restarts the game");
            // a greyed row: its control off and its reason beside it (any page)
            string? greyed = null;
            foreach (var page in w.ShownPages)
            {
                var r = page.AllRows.FirstOrDefault(x => model.OffReason(x) != null);
                if (r == null) continue;
                w.Select(page.Id);
                Pump();
                Check(!w.ControlOf(r.Key).IsEnabled && w.CalloutOf(r.Key) == model.OffReason(r), $"settings: greyed {r.Key} gives its reason beside it ({w.CalloutOf(r.Key)})");
                greyed = r.Key;
                break;
            }
            if (greyed == null) Check(false, "settings: a greyed row is found to check (none greyed with the NES test game)");

            w.SearchText = "turbo";
            Pump();
            var hits = model.Search("turbo").Select(r => r.Key).ToHashSet();
            Check(w.ShownPages.Count > 0 && w.ShownPages.All(p => p.AllRows.Any(r => hits.Contains(r.Key))) && w.ShownPages.Any(p => p.Id == "input") && w.FoundText.EndsWith("found.", StringComparison.Ordinal),
                $"settings: the search \"turbo\" lists only the pages with a hit ({string.Join(", ", w.ShownPages.Select(p => p.Id))}; {w.FoundText})");
            w.SearchText = "no setting has these words xyzzy";
            Pump();
            Check(w.ShownPages.Count == 0 && w.FoundText == "No setting has these words.", $"settings: a search with no hit says so ({w.FoundText})");
            w.SearchText = "";
            Pump();
            int all = w.ShownPages.Count;

            w.Select("speed");
            Pump();
            var ff = SettingsModel.Row("ff-speed");
            var fresh = new SettingsModel(new Settings { NoSave = true }, h, new SettingsApp(commands), SettingApps.Avalonia);
            int def = fresh.Value(ff);
            ((ComboBox)w.ControlOf("ff-speed")).SelectedIndex = def == 0 ? 1 : 0;
            Pump();
            int moved = model.Value(ff);
            w.PressReset();
            Pump();
            Check(all > 20 && moved != def && model.Value(ff) == def && ((ComboBox)w.ControlOf("ff-speed")).SelectedIndex == def,
                $"settings: Reset this page puts Fast-forward speed back to the default ({moved} -> {model.Value(ff)}, default {def})");

            w.Select("video");
            Pump();
            w.PressCropPreset(1);
            ((Slider)w.ControlOf("hue")).Value = 15;
            Pump();
            var d = s.Display;
            Check(d.CropTop == 8 && d.CropBottom == 8 && d.CropLeft == 0 && d.SignalHue == 15 && ((NumericUpDown)w.ControlOf("top")).Value == 8,
                $"settings: a crop preset and the tint apply at once, the edges follow (crop {d.CropTop}/{d.CropBottom}, tint {d.SignalHue})");
            using (var shot = Shot(w, "avalonia-settings-video")) Check(shot != null && DarkCorner(shot), "settings: the Video page drawn in the dark theme");
            TipsAudit(w, "Settings > Video");

            // the read-only rows the old menus showed: the slowdown counts, player 1's turbo keys and the NTSC palette's preview,
            // which follows the hue knob as it moves; the HDR line is there on Windows (the Direct3D 11 view's HDR output)
            Check(w.ShownPages.Any(p => p.AllRows.Any(r => r.Key == "hdr-status")) == OperatingSystem.IsWindows(),
                $"settings: the HDR status row {(OperatingSystem.IsWindows() ? "is on Video output (Windows)" : "is not offered off Windows")}");
            w.Select("osd");
            Pump();
            long slowWas = h.SlowEvents;
            h.SlowEvents = 4242; // a count no run reaches, so the line is the host's and not made up
            w.RefreshRows();
            string counts = w.ControlOf("slowdown-counts") is TextBlock ct ? ct.Text ?? "" : "";
            h.SlowEvents = slowWas;
            Check(counts.StartsWith("So far: slowed 4242x, dropped ", StringComparison.Ordinal) && counts.Contains(" ms), audio gaps ", StringComparison.Ordinal),
                $"settings: On-screen display > Slowdown counts shows the host's counts ({counts})");
            w.Select("input");
            Pump();
            string turboWant = "Turbo A = " + session.Map.ButtonText(0, NesButton.TurboA) + "; turbo B = " + session.Map.ButtonText(0, NesButton.TurboB);
            string turbo = w.ControlOf("turbo-keys") is TextBlock tt ? tt.Text ?? "" : "";
            Check(turbo == turboWant, $"settings: Input > Player 1's turbo keys shows the bound keys ({turbo}; bound {turboWant})");
            w.Select("video");
            Pump();
            ((ComboBox)w.ControlOf("nes-palette")).SelectedIndex = NesCore.Palettes.Ntsc;
            Pump();
            if (w.ControlOf("ntsc-preview") is SettingsWindow.SwatchStrip strip && w.ControlOf("ntsc-hue") is Slider hueSlider)
            {
                var plain = strip.Colours.ToArray();
                Check(plain.Length == 64 && strip.IsEffectivelyEnabled && plain.SequenceEqual(NesCore.Palettes.ActiveTable.Take(64)),
                    $"settings: Video > NTSC palette preview shows the game's 64 colours ({plain.Length}, enabled {strip.IsEffectivelyEnabled})");
                hueSlider.Value = Math.Round(hueSlider.Value) == 90 ? -90 : 90;
                Pump();
                var turned = strip.Colours.ToArray();
                Check(!turned.SequenceEqual(plain) && turned.SequenceEqual(NesCore.Palettes.ActiveTable.Take(64))
                    && turned.SequenceEqual(NesCore.Palettes.Swatch(NesCore.Palettes.Ntsc, NesCore.Palettes.NtscSettings)),
                    "settings: Video > NTSC palette preview follows the hue knob as it moves");
                strip.BringIntoView(); // the page scrolls down to it
                Pump();
                using (Shot(w, "avalonia-settings-ntsc-preview")) { }
            }
            else Check(false, "settings: Video > NTSC palette preview is a swatch strip under the hue knob");
            w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Pump();
        }
        finally { if (w.IsVisible) w.Close(); }
        Pump();
        Check(!w.IsVisible && Json(s) == startJson && !model.RestartPending, "settings: Esc closes the window and puts everything back (the restart forgotten)");

        // ---- OK keeps a change
        w = new SettingsWindow(model, ConsoleSystem.Nes, "video", ui.Status);
        w.Show();
        Pump();
        var integer = (CheckBox)w.ControlOf("integer");
        bool was2 = s.Display.IntegerScaling;
        integer.IsChecked = !was2;
        Pump();
        w.Accept();
        Pump();
        Check(s.Display.IntegerScaling != was2 && !w.IsVisible, "settings: OK keeps the change and closes");
        model.SetValue(SettingsModel.Row("integer"), was2 ? 1 : 0);

        // ---- the ways in: File > Settings…, Emulation's system item, View > Picture settings…
        var nodes = menus.SelectMany(m => m.All()).ToList();
        void Press(MenuNode? n) { ui.SettingsPages.Clear(); n?.Click?.Invoke(); }
        Press(nodes.FirstOrDefault(n => n.Text == "Se_ttings…"));
        bool file = ui.SettingsPages.SequenceEqual([null]);
        Press(nodes.FirstOrDefault(n => n.Text == "_Picture settings…"));
        bool picture = ui.SettingsPages.SequenceEqual(["video"]);
        Console.WriteLine("selftest: settings: the File menu shows the shortcut as " + KeyGesture.Parse("Ctrl+OemComma").ToString("p", null));
        Check(file && picture && nodes.First(n => n.Text == "Se_ttings…").Shortcut?.Invoke() == "Ctrl+OemComma",
            "settings: File > Settings… (Ctrl+,) opens the window, View > Picture settings… at Video");
        // ---- the menu cleanup: no "(moved to Settings > …)" entry is left and no path MenuNames.Removed lists for this app (the lists
        // made on opening included), and each one's page opens in the window and its search finds it there
        IEnumerable<MenuNode> Kids(MenuNode n) => n.Items.Concat(n.Dynamic?.Invoke() ?? []);
        IEnumerable<MenuNode> Every(MenuNode n) => new[] { n }.Concat(Kids(n).SelectMany(Every));
        static string Bare(string t) => MenuNames.Plain(t, '_').Replace("…", "", StringComparison.Ordinal);
        MenuNode? AtPath(string path)
        {
            IEnumerable<MenuNode> level = menus;
            MenuNode? at = null;
            foreach (var part in path.Split(" > "))
            {
                at = level.FirstOrDefault(n => !n.IsSeparator && Bare(n.Text).StartsWith(part.Trim(), StringComparison.Ordinal));
                if (at == null) return null;
                level = Kids(at);
            }
            return at;
        }
        var movedLeft = menus.SelectMany(Every).Where(n => n.Text.Contains(MenuNames.MovedMark, StringComparison.Ordinal)).Select(n => n.Text).ToList();
        Check(movedLeft.Count == 0, "settings: no moved entry is left in the menus: " + string.Join(", ", movedLeft));
        var stillThere = MenuNames.Removed.Where(g => g.Avalonia && AtPath(g.Path) != null).Select(g => g.Path).ToList();
        Check(stillThere.Count == 0, "settings: the paths the cleanup removed are gone from the menus: " + string.Join(", ", stillThere));
        var lost = new List<string>();
        var cw = new SettingsWindow(model, ConsoleSystem.Nes, null, ui.Status);
        cw.Show();
        Pump();
        try
        {
            foreach (var g in MenuNames.Removed.Where(g => g.Avalonia))
            {
                cw.Select(g.Page);
                Pump();
                bool shown = cw.Page?.Id == g.Page;
                cw.SearchText = g.Find;
                Pump();
                bool found = cw.ShownPages.Any(p => p.Id == g.Page);
                cw.SearchText = "";
                Pump();
                if (!shown || !found) lost.Add($"{g.Path} ({g.Page}: shown {shown}, \"{g.Find}\" found {found})");
            }
        }
        finally { cw.Cancel(); Pump(); }
        int removed = MenuNames.Removed.Count(g => g.Avalonia);
        Check(lost.Count == 0, $"settings: each of the {removed} removed paths opens its page and the search finds it there: " + string.Join(" | ", lost));

        // ---- the main window's one window: not modal, brought to the page asked for, Ctrl+,
        var main = new MainWindow(session, null);
        main.Show();
        Pump();
        try
        {
            main.ShowSettings("sound");
            Pump();
            var first = main.OpenSettings;
            main.ShowSettings("video");
            Pump();
            Check(first != null && main.OpenSettings == first && first.Page?.Id == "video" && first.Owner == main && main.IsEnabled,
                $"settings: the main window opens one Settings window, not modal, and brings it to the page asked for ({first?.Page?.Id})");
            first?.Cancel();
            Pump();
            main.KeyPress(Key.OemComma, RawInputModifiers.Control, PhysicalKey.Comma, null);
            Pump();
            Check(main.OpenSettings is { Page.Id: "nes" }, $"settings: Ctrl+, opens it at the running system's page ({main.OpenSettings?.Page?.Id})");
            main.OpenSettings?.Cancel();
            Pump();
        }
        finally { main.Close(); }
        Pump();
    }
}
