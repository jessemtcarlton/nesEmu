
namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's pass over the Settings window (SettingsForm.cs, docs/site/ux-audit.md "Step 4 done"), with the NES game
    /// running: File &gt; Settings… (Ctrl+,) opens it, not modal, the NES page first and "(running)", and the game keeps running
    /// under it. Every page opens, each is shot as settings-(page).png and audited as the other windows, and F1 on it gives the
    /// page's own heading. A switch, a drop-down and a slider changed and then Cancel (and Esc) put back; OK keeps a change; Reset
    /// this page gives a new file's value; a row that restarts says so and waits for OK; a greyed row says why. The search keeps
    /// the pages with a match. The read-only rows (the HDR line, the slowdown counts, player 1's turbo keys, the NTSC palette's
    /// preview) show the view's, host's and bindings' values, the preview live. Emulation's "NES settings…" and View &gt; Picture settings… open their pages; the menu cleanup's
    /// removed paths (MenuNames.Removed) and the "(moved to Settings &gt; …)" entries are gone from the menus, with a game and
    /// without, and each one's page opens and its search finds it; the separators follow the rule.
    /// </summary>
    /// <summary>The menu item at <paramref name="path"/> ("View &gt; Renderer"): each part matches the start of a label (access keys
    /// and "…" dropped), as MenuNames.Removed writes them; null when the menus have none.</summary>
    static ToolStripMenuItem? FindMenuPath(ToolStripItemCollection items, string path)
    {
        ToolStripMenuItem? at = null;
        foreach (var part in path.Split(" > "))
        {
            string want = part.Trim();
            at = (at?.DropDownItems ?? items).OfType<ToolStripMenuItem>()
                .FirstOrDefault(i => (i.Text ?? "").Replace("&", "", StringComparison.Ordinal).StartsWith(want, StringComparison.Ordinal));
            if (at == null) return null;
        }
        return at;
    }

    static int SettingsSelfTest(MainForm form, EmulatorHost host, string nesRom, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: settings: FAIL " + what); } }
        if (!host.NesActive && !form.OpenRom(nesRom)) { Console.Error.WriteLine("selftest: settings: could not open " + nesRom); return 47; }
        Pump(100);
        var roots = form.MenuRootsForTest;
        var settings = form.AppSettings;
        bool savedNoSave = settings.NoSave;
        settings.NoSave = true; // the pass changes settings: none reaches settings.json
        try
        {
            // File > Settings… (Ctrl+,)
            var item = FindMenuItem(roots, "Settings…");
            Check(item != null && item.ShortcutKeys == (Keys.Control | Keys.Oemcomma) && item.ShortcutKeyDisplayString == "Ctrl+,", "File > Settings… with Ctrl+,");
            // Ctrl+, itself: no default hotkey takes it, so the menu's shortcut opens the window (a hotkey the user binds there wins)
            Check(new InputResolver(InputMap.Defaults()).MatchKey(0xBC, Bind.ModCtrl, false) < 0, "no default hotkey uses Ctrl+,");
            if (host.Input.Resolver.MatchKey(0xBC, Bind.ModCtrl, false) < 0)
            {
                form.PressCmdKeyForTest(Keys.Control | Keys.Oemcomma);
                Pump(150);
                Check(form.SettingsWindow != null, "Ctrl+, opens the Settings window");
                form.SettingsWindow?.Close();
                Pump(60);
            }
            else Console.WriteLine("selftest: settings: a hotkey of this settings file uses Ctrl+, (the key press was not tried)");
            item?.PerformClick();
            Pump(150);
            var f = form.SettingsWindow;
            if (f == null) { Check(false, "File > Settings… opens the window"); return 47; }
            Check(!f.Modal && f.Visible, "the window is not modal");
            Check(f.ListedPageIds.Count > 0 && f.ListedPageIds[0] == "nes" && f.ListedTitles[0] == "NES (running)" && f.CurrentPageId == "nes",
                $"the running system's page is first, marked and shown ({(f.ListedTitles.Count > 0 ? f.ListedTitles[0] : "none")}, {f.CurrentPageId})");
            Check(f.ListedTitles.Count(t => t.EndsWith(" (running)", StringComparison.Ordinal)) == 1, "one page says (running)");
            bool wasPaused = host.Paused;
            host.Paused = false;
            long before = host.FrameCounter;
            Pump(250);
            Check(host.FrameCounter > before, $"the game runs while the window is open ({before} -> {host.FrameCounter})");
            host.Paused = wasPaused;

            // every page: opens, its shot passes the theme audit, F1 gives its heading
            int pages = 0;
            foreach (var id in f.ListedPageIds)
            {
                f.ShowPage(id);
                Pump(30);
                Check(f.CurrentPageId == id, "page " + id + " opens");
                Check(ContextHelp.TopicFor(f) == SettingsForm.HelpTopicFor(id), $"F1 on page {id} opens its own heading ({ContextHelp.TopicFor(f)})");
                var away = f.LabelsAwayFromTheirRows();
                Check(away.Count == 0, $"page {id}: every label stands beside its control ({string.Join("; ", away.Take(4))})");
                var (pw, room, widest) = f.WidthForTest();
                Check(pw <= room, $"page {id} fits the window's width ({pw} of {room} px; widest: {widest})");
                shot(f, "settings-" + id.Replace(':', '-'));
                pages++;
            }
            // the rows each page draws, for the manual (settings-rows.txt)
            File.WriteAllLines(Path.Combine(outDir, "settings-rows.txt"), f.Model.PagesFor(null).SelectMany(p =>
                new[] { "## " + p.Title }.Concat(f.RowKeysOf(p.Id).Distinct().Select(k => "- " + k + ": " + SettingsModel.Row(k).Label + " (" + SettingsModel.Row(k).Kind + ")"))));
            Check(pages == f.Model.PagesFor(null).Count + NesCore.Systems.Platforms.Plugins.Count, $"every page is listed ({pages})");

            // a switch, a drop-down and a slider: live, then Cancel puts every one back
            bool fps = settings.ShowFps;
            var filter = settings.Display.Filter;
            int volume = settings.Volume;
            f.ShowPage("osd");
            if (f.ControlOf("osd", "show-fps") is CheckBox fpsBox) fpsBox.Checked = !fpsBox.Checked;
            else Check(false, "Show FPS is a tick box");
            Check(settings.ShowFps != fps && form.GameView.ShowFps == settings.ShowFps, "Show FPS applies at once");
            f.ShowPage("video");
            if (f.ControlOf("video", "filter") is ComboBox filterBox)
            {
                filterBox.SelectedIndex = (filterBox.SelectedIndex + 1) % filterBox.Items.Count;
                Pump(30);
                Check(settings.Display.Filter != filter && form.GameView.Options.Filter == settings.Display.Filter, "the filter applies at once");
            }
            else Check(false, "the filter is a drop-down");
            f.ShowPage("sound");
            if (f.ControlOf("sound", "volume") is TrackBar bar) bar.Value = bar.Value == bar.Minimum ? bar.Maximum : bar.Minimum;
            else Check(false, "the volume is a slider");
            Check(settings.Volume != volume && host.Volume == settings.Volume, "the volume applies at once");
            ((Button)f.CancelButton!).PerformClick();
            Pump(100);
            Check(form.SettingsWindow == null, "Cancel closes the window");
            Check(settings.ShowFps == fps && form.GameView.ShowFps == fps, "Cancel puts Show FPS back");
            Check(settings.Display.Filter == filter && form.GameView.Options.Filter == filter, "Cancel puts the filter back");
            Check(settings.Volume == volume && host.Volume == volume, "Cancel puts the volume back");

            // Esc is Cancel too; OK keeps the change
            f = form.ShowSettings("osd");
            Pump(60);
            Check(f.CurrentPageId == "osd", "ShowSettings opens at a page");
            ((CheckBox)f.ControlOf("osd", "show-fps")!).Checked = !fps;
            Check(f.CancelButton != null, "Esc is the Cancel button");
            f.Close(); // the close box and Esc go the same way as Cancel
            Pump(60);
            Check(settings.ShowFps == fps, "closing the window puts the change back");
            f = form.ShowSettings("osd");
            ((CheckBox)f.ControlOf("osd", "show-fps")!).Checked = !fps;
            f.PressOk();
            Pump(60);
            Check(form.SettingsWindow == null && settings.ShowFps == !fps, "OK keeps the change");

            // Reset this page: a new file's value
            f = form.ShowSettings("osd");
            f.ResetButtonForTest.PerformClick();
            Pump(60);
            Check(settings.ShowFps == new Settings { NoSave = true }.ShowFps && ((CheckBox)f.ControlOf("osd", "show-fps")!).Checked == settings.ShowFps, "Reset this page sets the default");
            f.PressOk();
            Pump(60);
            settings.ShowFps = fps;
            form.SettingsTouched();

            // strict hardware mode (kept by the host's debug tools, outside the settings): Cancel turns it off again
            bool strictWas = host.StrictMode;
            f = form.ShowSettings("debugging");
            if (f.ControlOf("debugging", "strict") is CheckBox strictBox && strictBox.Enabled)
            {
                strictBox.Checked = !strictWas;
                Pump(30);
                Check(host.StrictMode == !strictWas, "Strict hardware mode applies at once");
                f.Close();
                Pump(60);
                Check(host.StrictMode == strictWas && settings.StrictHardware == strictWas, $"Cancel puts strict hardware mode back on the host ({host.StrictMode})");
            }
            else { Check(false, "Strict hardware mode is a tick box that can be changed"); f.Close(); }

            // a row that restarts says so and waits for OK; Cancel forgets it
            f = form.ShowSettings("nes");
            var restartRow = f.Model.PagesFor(null).First(p => p.Id == "nes").Rows.FirstOrDefault(r => r.Restarts && r.Kind == SettingRowKind.Choice && f.Model.OffReason(r) == null);
            if (restartRow != null && f.ControlOf("nes", restartRow.Key) is ComboBox rc && rc.Items.Count > 1)
            {
                int was = f.Model.Value(restartRow);
                long frame = host.FrameCounter;
                rc.SelectedIndex = (rc.SelectedIndex + 1) % rc.Items.Count;
                Pump(30);
                Check(f.CalloutOf("nes", restartRow.Key) == SettingsModel.RestartsText, $"{restartRow.Label} says \"{SettingsModel.RestartsText}\"");
                Check(f.RestartWaits && host.FrameCounter >= frame, $"{restartRow.Label} waits for OK to restart");
                f.Close();
                Pump(60);
                Check(f.Model.Value(restartRow) == was && !f.Model.RestartPending, $"Cancel puts {restartRow.Label} back without a restart");
            }
            else Check(false, "the NES page has a choice that restarts the game");

            // a greyed row says why
            f = form.ShowSettings();
            int greyed = 0;
            foreach (var page in f.Model.PagesFor(null))
                foreach (var r in page.AllRows.Where(SettingsModel.Bound))
                {
                    if (f.Model.OffReason(r) is not { } why || f.ControlOf(page.Id, r.Key) is not { } c) continue;
                    f.ShowPage(page.Id);
                    greyed++;
                    var holder = c.Parent is FlowLayoutPanel fl && fl.Parent is TableLayoutPanel ? fl : c;
                    Check(!holder.Enabled && f.CalloutOf(page.Id, r.Key) == why, $"{page.Id} > {r.Label} is greyed and says why ({why})");
                }
            Check(greyed > 0, "a greyed row was found to check (the Vs. System switches with a non-Vs game)");

            // the read-only rows the old menus showed: the HDR line (Video output), the slowdown counts (On-screen display), player
            // 1's turbo keys (Input) and the NTSC palette's preview (Video), which follows the hue knob as it moves
            f.ShowPage("video-output");
            Pump(20);
            string hdrLine = f.ControlOf("video-output", "hdr-status") is Label hl ? hl.Text : "";
            Check(hdrLine.Length > 0 && hdrLine == form.GameView.HdrStatus, $"Video output > HDR status shows the view's HDR line (\"{hdrLine}\", view \"{form.GameView.HdrStatus}\")");
            f.ShowPage("osd");
            long slowWas = host.SlowEvents;
            host.SlowEvents = 4242; // a count no run reaches, so the line is the host's and not made up
            f.RefreshForTest();
            string countLine = f.ControlOf("osd", "slowdown-counts") is Label cl ? cl.Text : "";
            host.SlowEvents = slowWas;
            Check(countLine.StartsWith("So far: slowed 4242x, dropped ", StringComparison.Ordinal) && countLine.Contains(" ms), audio gaps ", StringComparison.Ordinal),
                $"On-screen display > Slowdown counts shows the host's counts (\"{countLine}\")");
            f.ShowPage("input");
            var bindings = form.InputBindings;
            string turboWant = "Turbo A = " + bindings.ButtonText(0, NesButton.TurboA) + "; turbo B = " + bindings.ButtonText(0, NesButton.TurboB);
            string turboLine = f.ControlOf("input", "turbo-keys") is Label tl ? tl.Text : "";
            Check(turboLine == turboWant, $"Input > Player 1's turbo keys shows the bound keys (\"{turboLine}\", bound \"{turboWant}\")");
            f.ShowPage("video");
            int palWas = settings.PaletteId;
            double hueWas = settings.NtscHue;
            if (f.ControlOf("video", "nes-palette") is ComboBox palBox) palBox.SelectedIndex = NesCore.Palettes.Ntsc;
            Pump(20);
            if (f.ControlOf("video", "ntsc-preview") is SettingsForm.SwatchStrip strip && f.ControlOf("video", "ntsc-hue") is TrackBar hueBar)
            {
                var plain = strip.Colours.ToArray();
                Check(plain.Length == 64 && strip.Enabled && plain.SequenceEqual(NesCore.Palettes.ActiveTable.Take(64)),
                    $"Video > NTSC palette preview shows the game's 64 colours ({plain.Length}, enabled {strip.Enabled})");
                hueBar.Value = hueBar.Value == 90 ? -90 : 90;
                Pump(20);
                var turned = strip.Colours.ToArray();
                Check(!turned.SequenceEqual(plain) && turned.SequenceEqual(NesCore.Palettes.ActiveTable.Take(64))
                    && turned.SequenceEqual(NesCore.Palettes.Swatch(NesCore.Palettes.Ntsc, NesCore.Palettes.NtscSettings)),
                    "Video > NTSC palette preview follows the hue knob as it moves");
                if (strip.Parent?.Parent is ScrollableControl page) page.ScrollControlIntoView(strip); // the page scrolls down to it
                Pump(20);
                shot(f, "settings-video-ntsc-preview");
            }
            else Check(false, "Video > NTSC palette preview is a swatch strip under the hue knob");
            f.Close();
            Pump(60);
            Check(settings.PaletteId == palWas && settings.NtscHue == hueWas, "Cancel puts the palette and the hue knob back");
            f = form.ShowSettings();
            Pump(30);

            // the search
            f.SetSearch("scanline");
            Pump(30);
            Check(f.ListedPageIds.Contains("video") && f.ListedPageIds.Count < pages, $"the search keeps the pages with a match ({string.Join(", ", f.ListedPageIds)})");
            shot(f, "settings-search");
            f.SetSearch("zzzz no such setting");
            Check(f.ListedPageIds.Count == 0, "a search with no match lists no page");
            f.SetSearch("");
            Check(f.ListedPageIds.Count == pages, "clearing the search lists every page");
            f.Close();
            Pump(60);

            // the menus' ways in
            void Opens(ToolStripMenuItem? it, string page, string what)
            {
                if (it == null) { Check(false, what + " is in the menus"); return; }
                it.PerformClick();
                Pump(60);
                var w = form.SettingsWindow;
                Check(w != null && w.CurrentPageId == page, $"{what} opens Settings at {page} ({w?.CurrentPageId ?? "none"})");
                w?.Close();
                Pump(30);
            }
            Opens(FindMenuItem(roots, "NES settings…"), "nes", "Emulation > NES settings…");
            Opens(FindMenuItem(roots, "Picture settings…"), "video", "View > Picture settings…");
            // the menu cleanup: no "(moved to Settings > …)" entry is left, no path MenuNames.Removed lists for this app is in the
            // menus (with the NES running and with no game; the Auto states and Platforms lists are made when they open), and each
            // one's page opens in the window and its search finds it there
            int gone = 0;
            foreach (var running in new[] { true, false })
            {
                if (!running) { form.CloseGame(false); Pump(100); }
                foreach (var name in new[] { "Auto states", "Platforms" }) { FindMenuItem(roots, name)?.ShowDropDown(); Pump(30); }
                foreach (ToolStripItem r in roots) if (r is ToolStripMenuItem m) m.HideDropDown();
                var moved = new List<string>();
                void Walk(ToolStripItemCollection items)
                {
                    foreach (ToolStripItem it in items)
                    {
                        if (it is not ToolStripMenuItem mi) continue;
                        if ((mi.Text ?? "").Contains(MenuNames.MovedMark, StringComparison.Ordinal)) moved.Add((mi.Text ?? "").Replace("&", "", StringComparison.Ordinal));
                        Walk(mi.DropDownItems);
                    }
                }
                Walk(roots);
                Check(moved.Count == 0, $"no moved entry is left ({(running ? "NES" : "no game")}): " + string.Join(", ", moved));
                foreach (var g in MenuNames.Removed.Where(g => g.Windows))
                    Check(FindMenuPath(roots, g.Path) is null, $"\"{g.Path}\" left the menus ({(running ? "NES" : "no game")})");
            }
            if (!host.IsLoaded) { form.OpenRom(nesRom); Pump(150); }
            f = form.ShowSettings();
            foreach (var g in MenuNames.Removed.Where(g => g.Windows))
            {
                f.ShowPage(g.Page);
                Pump(20);
                bool shown = f.CurrentPageId == g.Page;
                f.SetSearch(g.Find);
                Pump(20);
                bool found = f.ListedPageIds.Contains(g.Page);
                f.SetSearch("");
                Check(shown && found, $"\"{g.Path}\": Settings opens at {g.Page} ({f.CurrentPageId}) and its search \"{g.Find}\" lists the page ({found})");
                if (shown && found) gone++;
            }
            f.Close();
            Pump(60);

            // the separators with the new items, for the NES and with no game
            foreach (var sys in new NesCore.Systems.ConsoleSystem?[] { null, NesCore.Systems.ConsoleSystem.Nes })
            {
                var problems = form.SeparatorProblems(sys);
                Check(problems.Count == 0, $"the separators follow the rule with {(sys?.ToString() ?? "no game")}: " + string.Join("; ", problems.Take(8)));
            }
            if (fail == 0) Console.WriteLine($"selftest: settings: {pages} pages opened and shot, Cancel / OK / Reset / restart / greyed rows ({greyed}), search, {gone} removed menu paths gone and found in Settings, 0 failures");
        }
        finally
        {
            form.SettingsWindow?.Close();
            settings.NoSave = savedNoSave;
        }
        return fail > 0 ? 47 : 0;
    }
}
