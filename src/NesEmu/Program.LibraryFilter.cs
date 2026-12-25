using System.Diagnostics;
using System.Runtime.InteropServices;
using NesCore.Achievements;
using NesCore.Firmware;
using NesCore.Systems;

namespace NesEmu;

// Selftest of the library's system filter on a folder of its own (the selftest ROM, a Game Boy test ROM from testroms and a
// synthetic GBA BIOS): the remembered system survives a folder without it and a scan's partial batch, a firmware-only system has
// its tile, the keys (Enter on the System button, Ctrl+1 to Ctrl+9) do what the manual says, and rebuilding the tiles leaks no
// window. Runs in --ui-only too.
static partial class Program
{
    [DllImport("user32.dll")] static extern int GetGuiResources(nint process, int flags);

    static int LibraryFilterSelfTest(MainForm form, EmulatorHost host, string rom, string outDir)
    {
        string gb = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(rom))!, "..", "gb", "acid2", "dmg-acid2.gb"));
        if (!File.Exists(gb)) { Console.WriteLine("selftest: library filter skipped (no testroms/gb/acid2/dmg-acid2.gb)"); return 0; }
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: library filter: FAIL " + what); } }
        static void OpenSubmenus(ToolStripItem parent)
        {
            if (parent is not ToolStripDropDownItem d) return;
            if (d is ToolStripMenuItem { DropDownItems.Count: > 0 } m) m.ShowDropDown();
            foreach (ToolStripItem c in d.DropDownItems) OpenSubmenus(c);
        }
        static IEnumerable<ToolStripMenuItem> MenuItemsUnder(ToolStripItem parent) => parent is ToolStripDropDownItem d ? d.DropDownItems.OfType<ToolStripMenuItem>().SelectMany(i => new[] { i }.Concat(MenuItemsUnder(i))) : Enumerable.Empty<ToolStripMenuItem>();
        string dir = Path.Combine(Path.GetFullPath(outDir), "library-filter"), nesOnly = Path.Combine(Path.GetFullPath(outDir), "library-filter-nes");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(nesOnly);
        File.Copy(rom, Path.Combine(dir, Path.GetFileName(rom)), true);
        File.Copy(rom, Path.Combine(nesOnly, Path.GetFileName(rom)), true);
        File.Copy(gb, Path.Combine(dir, Path.GetFileName(gb)), true);
        // a synthetic GBA BIOS (random bytes, its hashes registered for this test only): the GBA has firmware but no games here
        var fwData = new byte[16384];
        new Random(11).NextBytes(fwData);
        Directory.CreateDirectory(Path.Combine(dir, "BIOS"));
        File.WriteAllBytes(Path.Combine(dir, "BIOS", "selftest-gba.bin"), fwData);
        var fwKnown = new FirmwareKnown("gba", "bios", "TEST", "selftest-gba.bin", fwData.Length, NesCore.RomPatcher.Crc32(fwData),
            Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(fwData)));
        FirmwareCatalog.Register(fwKnown);
        var keepFw = FirmwareIndex.Current;
        var lib = form.AppSettings.Library;
        string? folder = lib.Folder;
        int system = lib.System;
        string view = lib.View;
        string tree = Path.Combine(Path.GetFullPath(outDir), "library-filter-tree");
        foreach (var (sub, file) in new[] { ("Nintendo - NES", rom), ("NES hacks", rom), ("Nintendo - Game Boy", gb) })
        {
            Directory.CreateDirectory(Path.Combine(tree, sub));
            File.Copy(file, Path.Combine(tree, sub, Path.GetFileName(file)), true);
        }
        LibraryForm Open(string path)
        {
            lib.Folder = path;
            var l = form.ShowLibrary();
            var t = Stopwatch.StartNew();
            while (!(l.IndexLoaded && l.FirmwareScanned && l.SystemTiles.Count(x => x.Games > 0) == (path == nesOnly ? 1 : 2)) && t.Elapsed.TotalSeconds < 20) Pump(20);
            Pump(100);
            return l;
        }
        try
        {
            lib.System = (int)ConsoleSystem.GameBoy;
            // a folder without the remembered system: all shown, the setting kept
            var l = Open(nesOnly);
            Check(l.SystemsButtonText == "System: All" && l.SavedSystem == (int)ConsoleSystem.GameBoy,
                $"a folder without the remembered system shows all and keeps it: \"{l.SystemsButtonText}\", saved {l.SavedSystem}");
            l.Close(); Pump(100);
            // back to a folder with it: filtered again
            l = Open(dir);
            Check(l.SystemsButtonText == "System: Game Boy" && l.RowCount == 1, $"the remembered system filters again when its games are back: \"{l.SystemsButtonText}\", {l.RowCount} rows");
            // a scan's first batch without it: all shown, the setting kept; the whole folder: filtered again
            l.TestShowBatch(e => e.System == ConsoleSystem.Nes);
            Check(l.SystemsButtonText == "System: All" && l.SavedSystem == (int)ConsoleSystem.GameBoy, $"a partial batch keeps the remembered system: \"{l.SystemsButtonText}\", saved {l.SavedSystem}");
            l.TestShowFull();
            Check(l.SystemsButtonText == "System: Game Boy" && l.RowCount == 1, $"the whole folder filters again: \"{l.SystemsButtonText}\", {l.RowCount} rows");

            // a firmware-only system: a tile with 0 games and its BIOS line, and choosing it shows its BIOS / firmware section
            Check(l.SystemTiles.Any(x => x.System == ConsoleSystem.GameBoyAdvance && x.Games == 0), "a tile for the GBA (BIOS only): " + string.Join(", ", l.SystemTiles));
            l.ShowSystems(); Pump(50);
            string? tile = l.TileText(ConsoleSystem.GameBoyAdvance);
            Check(tile != null && tile.Contains("0 games", StringComparison.Ordinal) && tile.Contains("BIOS \u2713", StringComparison.Ordinal), "the GBA tile says 0 games and BIOS \u2713: " + tile?.Replace('\n', '/'));
            l.ChooseSystem(ConsoleSystem.GameBoyAdvance); Pump(50);
            Check(l.RowCount == 0 && l.FirmwareLines.Any(x => x.Contains("TEST", StringComparison.Ordinal)), "the GBA shows its BIOS / firmware section: " + string.Join(" / ", l.FirmwareLines));

            // rebuilding the tiles leaves none behind: the window count stays flat over 20 rounds
            l.ChooseSystem(null); Pump(50);
            l.ShowSystems(); l.ChooseSystem(null); Pump(50);
            int user0 = GetGuiResources(Process.GetCurrentProcess().Handle, 1); // GR_USEROBJECTS
            for (int i = 0; i < 20; i++) { l.ShowSystems(); Pump(5); l.ChooseSystem(null); Pump(5); }
            int user1 = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
            Check(user1 - user0 <= 4 && l.TileControls == l.SystemTiles.Count + 1, $"20 rebuilds of the tiles: USER objects {user0} -> {user1}, {l.TileControls} tile controls for {l.SystemTiles.Count + 1} tiles");

            // Ctrl+1 opens the tiles, Ctrl+2 to Ctrl+9 the views in order (Favourites, Recent, All, ...)
            Check(l.TestKey(Keys.Control | Keys.D1) && l.SystemsShown, "Ctrl+1 shows the Systems view");
            Check(l.TestKey(Keys.Control | Keys.D2) && !l.SystemsShown && l.ViewShown == "*fav", "Ctrl+2 shows Favourites: " + l.ViewShown);
            Check(l.TestKey(Keys.Control | Keys.D4) && l.ViewShown == "*all", "Ctrl+4 shows All: " + l.ViewShown);

            // Enter on the focused System button opens the tiles; it does not play the selected game
            string? romBefore = host.RomPath;
            l.TestFocus(l.SystemButton); Pump(20);
            bool handled = l.TestKey(Keys.Enter);
            Pump(200);
            Check(handled && !l.IsDisposed && l.SystemsShown && host.RomPath == romBefore,
                $"Enter on the System button opens the tiles, no game started (shown {(!l.IsDisposed && l.SystemsShown)}, rom {host.RomPath})");
            if (!l.IsDisposed) l.Close();
            Pump(100);

            // the column headers: each says what its column is, none shrinks to "…" (also after a double-click on its divider, which
            // sizes it to its cells), and a column hidden with its filter stays hidden
            l = Open(dir);
            for (int c = 0; c < 9; c++)
            {
                Check(LibraryForm.HeaderTip(c).Length > 10, "column " + c + " has a tooltip");
                if (l.ColumnHidden(c)) { Check(l.TestAutoSizeColumn(c) == 0, "hidden column " + c + " stays hidden after a divider double-click"); continue; }
                Check(l.ColumnWidth(c) >= l.MinColumnWidth(c), $"column {c} fits its header: {l.ColumnWidth(c)} px, needs {l.MinColumnWidth(c)}");
                int w = l.TestAutoSizeColumn(c); Pump(10);
                Check(l.ColumnWidth(c) >= l.MinColumnWidth(c), $"column {c} fits its header after a divider double-click: {l.ColumnWidth(c)} px (sized {w}), needs {l.MinColumnWidth(c)}");
            }
            // Explorer is only ever given a path that exists, quoted so a trailing backslash cannot escape the quote
            Check(ShellOpen.ExplorerTarget("", false) == null && ShellOpen.ExplorerTarget(null, true) == null, "an empty path opens nothing");
            Check(ShellOpen.ExplorerTarget(@"\\", false) == null && ShellOpen.ExplorerTarget(@"\\", true) == null, "a bare \\\\ opens nothing");
            string drive = Path.GetPathRoot(dir)!;
            Check(ShellOpen.ExplorerTarget(drive, false) == "\"" + drive + ".\"", "a drive root is quoted without escaping: " + ShellOpen.ExplorerTarget(drive, false));
            Check(ShellOpen.ExplorerTarget(dir + Path.DirectorySeparatorChar, false) == "\"" + Path.GetFullPath(dir).TrimEnd('\\') + "\"", "a folder loses its trailing backslash");
            Check(ShellOpen.ExplorerTarget(Path.Combine(dir, "missing folder"), false) == null, "a missing folder opens nothing");
            string zipPath = Path.Combine(dir, "set.zip");
            File.WriteAllBytes(zipPath, new byte[] { 0x50, 0x4B, 5, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            Check(ShellOpen.ExplorerTarget(Path.Combine(zipPath, "Game (USA).nes"), true) == "/select,\"" + Path.GetFullPath(zipPath) + "\"", "a game in a zip selects the zip");
            File.Delete(zipPath);

            // the menus' descriptions show in the status line, not as tooltips over the menu; one that fits the line hides the
            // other fields of the line and gives them back when the pointer leaves (beside the menu when it does not fit)
            var menu = form.MainMenuStrip!;
            Check(!menu.ShowItemToolTips, "the menu bar shows no tooltips over its items");
            // every description is one sentence of at most 90 characters, no line breaks; a path (Recent ROMs, patches) is data
            int described = 0;
            ToolStripMenuItem? tipped = null;
            MenuHints.TestDriving = true; // a real pointer over an open menu would show a description: the hints are driven below
            foreach (var top in menu.Items.OfType<ToolStripMenuItem>())
            {
                top.ShowDropDown(); Pump(20);
                Check(!top.DropDown.ShowItemToolTips, top.Text + " menu shows no tooltips over its items");
                foreach (var it in MenuItemsUnder(top))
                {
                    string tip = it.ToolTipText ?? "";
                    if (tip.Length == 0 || Path.IsPathRooted(tip)) continue;
                    described++;
                    Check(tip.Length <= 90 && !tip.Contains('\n'), $"\"{it.Text}\" has a description of at most 90 characters, no line breaks: {tip.Length} characters: {tip}");
                    if (tipped == null && it.Enabled && it.Visible && it.OwnerItem == top) tipped = it;
                }
                if (tipped == null) top.HideDropDown();
            }
            Check(described >= 40, $"the menus carry their descriptions: {described} found");
            Check(tipped != null, "a menu item with a description was found");
            if (tipped != null)
            {
                var top = (ToolStripMenuItem)tipped.OwnerItem!;
                top.ShowDropDown(); Pump(20);
                MenuHints.TestHover(tipped, leave: false); // a pointer already over the item, as a real one would be
                MenuHints.TestHover(tipped, leave: true); // so no hint of that hover is on the line when it is read
                var shownBefore = form.StatusFieldsVisible(); string textBefore = form.StatusText;
                MenuHints.TestHover(tipped, leave: false);
                bool inLine = MenuHints.ShownInLine(tipped) == true;
                if (inLine)
                {
                    Check(form.StatusText == MenuHints.HintOf(tipped), $"hovering \"{tipped.Text}\" shows its description in the status line: \"{form.StatusText}\"");
                    Check(form.StatusFieldsVisible().All(v => !v), "a description in the status line hides the other fields of the line");
                }
                else Check(form.StatusFieldsVisible().SequenceEqual(shownBefore), "a description beside the menu leaves the status line's fields alone");
                MenuHints.TestHover(tipped, leave: true);
                Check(form.StatusText == textBefore, $"leaving it puts the status line back (before \"{textBefore}\", after \"{form.StatusText}\")");
                // both branches, whatever the real room is: a line that fits takes the line, one that does not goes beside the menu
                MenuHints.RoomForTest = int.MaxValue;
                MenuHints.TestHover(tipped, leave: false);
                Check(MenuHints.ShownInLine(tipped) == true && form.StatusText == MenuHints.HintOf(tipped), $"a description with room takes the status line: \"{form.StatusText}\"");
                MenuHints.TestHover(tipped, leave: true);
                MenuHints.RoomForTest = 0;
                MenuHints.TestHover(tipped, leave: false);
                Check(MenuHints.ShownInLine(tipped) == false && form.StatusFieldsVisible().SequenceEqual(shownBefore), "a description with no room goes beside the menu and leaves the status line alone");
                MenuHints.TestHover(tipped, leave: true);
                MenuHints.RoomForTest = null;
                Check(form.StatusFieldsVisible().SequenceEqual(shownBefore) && form.StatusText == textBefore, "after both branches the status line is as it was");
                Check(form.StatusFieldsVisible().SequenceEqual(shownBefore), "leaving it shows the status line's fields again");
                top.HideDropDown();
            }
            MenuHints.TestDriving = false;
            // a greyed-out item says why in its label (the battery export, Host game, the Vs. System DIP switches, the sprite limit):
            // the label has a reason exactly when the item is disabled. Submenus are opened first: their rules run on opening.
            var reasoned = new[] { "DIP switches", "Export last movie", "Host game", "Export…", "Import…", "Remove Windows notification registration", "Remove sprite &limit" };
            int reasonedFound = 0;
            foreach (var top in menu.Items.OfType<ToolStripMenuItem>())
            {
                OpenSubmenus(top);
                foreach (var it in MenuItemsUnder(top))
                {
                    string label = it.Text ?? "";
                    if (!reasoned.Any(r => label.Contains(r, StringComparison.Ordinal))) continue;
                    reasonedFound++;
                    Check(it.Enabled != label.Contains(" - ", StringComparison.Ordinal), $"\"{label}\" says why it is greyed out, and only then: enabled {it.Enabled}");
                }
                top.HideDropDown();
            }
            Check(reasonedFound >= 4, $"the reasoned items are in the menus: {reasonedFound} found");
            // a sample of the dialogs' controls has a tooltip: the dialogs are built, never shown
            using (var dd = new DisplayDialog(new NesCore.Display.DisplayOptions(), _ => { })) Check(!string.IsNullOrEmpty(dd.AspectTip), "the Display settings aspect ratio has a tooltip");
            using (var cf = new CheatsForm(form.Host)) Check(!string.IsNullOrEmpty(cf.CodeTip), "the cheats code box has a tooltip");
            // hardcore mode turns off the items it lists: disabled, with the reason in their labels, while it is on; the enabled
            // state and labels they had come back when it is off (the menu's own rules are not changed by it)
            var before = form.HardcoreMarks().Select(m => (m.Item, m.Enabled, m.Text)).ToList();
            int marked = before.Count;
            form.ApplyHardcoreMarks(true);
            var on = form.HardcoreMarks().ToList();
            Check(marked >= 15 && on.All(m => !m.Enabled && m.Text.EndsWith(HardcoreRules.MenuSuffix, StringComparison.Ordinal)),
                $"hardcore mode disables its {marked} marked items with the reason in their labels: {on.Count(m => !m.Enabled)} disabled");
            Check(on.Any(m => m.Text.Contains("Lua Script Window", StringComparison.Ordinal)) && on.Any(m => m.Text.Contains("RAM Search", StringComparison.Ordinal))
                && on.Any(m => m.Text.Contains("Code/Data Logger", StringComparison.Ordinal)), "the Lua window, RAM search and the code/data logger are among them");
            form.ApplyHardcoreMarks(false);
            Check(before.All(b => b.Item.Enabled == (b.Enabled && form.SystemRuleShows(b.Item)) && b.Item.Text == b.Text) && form.HardcoreMarks().All(m => !m.Text.EndsWith(HardcoreRules.MenuSuffix, StringComparison.Ordinal))
                , "turning hardcore mode off gives the items back their labels, and enables only the shown ones: " + string.Join("; ", before.Where(b => b.Item.Enabled != b.Enabled || b.Item.Text != b.Text).Select(b => $"{b.Text} was {b.Enabled}, is {b.Item.Enabled}, visible {b.Item.Visible}")));
            l.Close(); Pump(100);

            // a folder per system: no folder buttons and no Category column (the system filter says it); a system with two folders
            // shows them, counted within it; a folder view of one system is kept, not forgotten, while another system is shown
            lib.System = -1;
            l = Open(tree);
            Check(l.FolderViewIds.Count == 0 && !l.CategoryShown, "a folder per system, all shown: no folder buttons: " + string.Join(", ", l.FolderViewIds));
            l.ChooseSystem(ConsoleSystem.Nes); Pump(50);
            Check(l.FolderViewIds.Count == 2 && l.CategoryShown && l.RowCount == 2, $"NES in two folders: their buttons and the Category column: {string.Join(", ", l.FolderViewIds)}, {l.RowCount} rows");
            l.SelectView("NES hacks"); Pump(50);
            Check(l.RowCount == 1 && l.ViewShown == "NES hacks", $"a folder button filters: {l.ViewShown}, {l.RowCount} rows");
            l.ChooseSystem(ConsoleSystem.GameBoy); Pump(50);
            Check(l.FolderViewIds.Count == 0 && l.ViewShown == "*all" && l.RowCount == 1 && lib.View == "NES hacks",
                $"Game Boy in one folder: no folder buttons, All shown, the NES folder view kept: {l.ViewShown}, {l.RowCount} rows, saved {lib.View}");
            l.ChooseSystem(ConsoleSystem.Nes); Pump(50);
            Check(l.ViewShown == "NES hacks" && l.RowCount == 1, $"back to NES: its folder view again: {l.ViewShown}, {l.RowCount} rows");
            l.Close(); Pump(100);
            // a library with a music folder (the selftest's NSF in a Music folder, the NES game in its own): the Music tile counts the NSF, and no
            // folder button repeats a system (each folder holds one system, which the system filter already says)
            // written here, not read from the NSF pass's output: a fresh --out folder checks it too. Two layouts: a Music folder of two consoles beside
            // the NES folder (the NSF and the SPC), and the NSF in its console's folder beside the game
            string musicTree = Path.Combine(Path.GetFullPath(outDir), "library-music"), beside = Path.Combine(Path.GetFullPath(outDir), "library-beside");
            foreach (string old in new[] { musicTree, beside }) if (Directory.Exists(old)) Directory.Delete(old, true);
            Directory.CreateDirectory(Path.Combine(musicTree, "Music"));
            Directory.CreateDirectory(Path.Combine(musicTree, "Nintendo - NES"));
            File.WriteAllBytes(Path.Combine(musicTree, "Music", "selftest.nsfe"), SelftestNsfe());
            File.WriteAllBytes(Path.Combine(musicTree, "Music", "selftest.spc"), SelftestSpc());
            File.Copy(rom, Path.Combine(musicTree, "Nintendo - NES", Path.GetFileName(rom)), true);
            Directory.CreateDirectory(Path.Combine(beside, "Nintendo - NES"));
            File.WriteAllBytes(Path.Combine(beside, "Nintendo - NES", "selftest.nsfe"), SelftestNsfe());
            File.Copy(rom, Path.Combine(beside, "Nintendo - NES", Path.GetFileName(rom)), true);
            lib.System = -1;
            l = Open(musicTree);
            Check(l.SystemTiles.Any(x => x.System == ConsoleSystem.Music && x.Games == 2), "a music folder gets a Music tile with both rips: " + string.Join(", ", l.SystemTiles.Select(x => x.System + " " + x.Games)));
            Check(l.FolderViewIds.Count == 0, "a music folder of two consoles and a NES folder repeat no system as a folder button: " + string.Join(", ", l.FolderViewIds));
            // All systems counts each game once: the NES game, the NSF and the SPC (3), not the tiles' sum (5)
            l.ShowSystems(); // the tiles are built when the Systems view opens
            Check(l.AllSystemsTileText.Contains("\n3 games", StringComparison.Ordinal), "All systems counts each game once: " + l.AllSystemsTileText.Replace("\n", " / "));
            l.Close(); Pump(100);
            // with Music chosen, the All view counts the games under Music (the two rips) as its rows do
            lib.System = (int)ConsoleSystem.Music;
            l = Open(musicTree);
            Check(l.ViewLabel("*all").EndsWith("  2", StringComparison.Ordinal) && l.RowCount == 2, $"All with Music chosen counts and shows its 2 rips: \"{l.ViewLabel("*all")}\", {l.RowCount} rows");
            l.Close(); Pump(100);
            // the NSF in its console's folder beside the game: no folder buttons, with All and with NES chosen (both rows and the All count)
            lib.System = -1;
            l = Open(beside);
            Check(l.FolderViewIds.Count == 0, "a NSF beside its console's game: no folder buttons: " + string.Join(", ", l.FolderViewIds));
            l.Close(); Pump(100);
            lib.System = (int)ConsoleSystem.Nes;
            l = Open(beside);
            Check(l.FolderViewIds.Count == 0 && l.ViewLabel("*all").EndsWith("  2", StringComparison.Ordinal) && l.RowCount == 2,
                $"NES chosen beside its NSF: no folder buttons, All counts and shows its 2 rows: \"{l.ViewLabel("*all")}\", {l.RowCount} rows, {string.Join(", ", l.FolderViewIds)}");
            l.Close(); Pump(100);
            // with NES chosen in the music tree: each folder button counts the NES games in it (the NSF in Music, the game in its folder)
            lib.System = (int)ConsoleSystem.Nes;
            l = Open(musicTree);
            Check(l.ViewLabel("Music").EndsWith("  1", StringComparison.Ordinal) && l.ViewLabel("Nintendo - NES").EndsWith("  1", StringComparison.Ordinal),
                $"folder buttons with NES chosen count their NES rows: \"{l.ViewLabel("Music")}\", \"{l.ViewLabel("Nintendo - NES")}\"");
            l.Close(); Pump(100);
            Console.WriteLine($"selftest: library filter: remembered system, firmware-only tile, keys, tile rebuilds, folder buttons, music tile, headers, menu hints: {fail} failures");
        }
        finally
        {
            lib.Folder = folder;
            lib.System = system;
            lib.View = view;
            FirmwareCatalog.Unregister(fwKnown);
            FirmwareIndex.Current = keepFw;
        }
        return fail == 0 ? 0 : 16;
    }
}

static partial class Program
{
    /// <summary>
    /// A synthetic window: a text box and an auto-sized button on one line, placed by hand (no layout panel). After the theme it
    /// must pass the audit: the button takes the text box's height and line (it stops sizing itself, or its own size wins back).
    /// </summary>
    static int ThemeRowSelfTest()
    {
        using var f = new Form { ClientSize = new Size(420, 80), StartPosition = FormStartPosition.Manual, Location = new Point(-2000, -2000), ShowInTaskbar = false };
        var box = new TextBox { Location = new Point(12, 20), Width = 200 };
        var btn = new Button { Text = "Add", AutoSize = true, Location = new Point(220, 18) };
        f.Controls.Add(box);
        f.Controls.Add(btn);
        Theme.Apply(f);
        f.Show();
        Pump(50);
        Theme.AlignRows(f);
        Pump(20);
        var issues = Theme.Audit(f);
        foreach (var i in issues) Console.Error.WriteLine("selftest: theme row: FAIL " + i);
        Console.WriteLine($"selftest: theme row (text box + auto-sized button): button {btn.Height} px, box {box.Height} px, {issues.Count} audit problems");
        f.Close();
        return issues.Count == 0 && btn.Height == Math.Max(box.Height, btn.Height) ? 0 : 17;
    }

    /// <summary>The selftest's NSFe: a tune with a VRC6 and a pulse channel, its init and play code, the title and the times. The NSF pass and the
    /// library's music folder both write it.</summary>
    internal static byte[] SelftestNsfe()
    {
    // init: pulse 1 + VRC6 pulse/saw with a song-dependent pitch; play: no-op
    byte[] init =
    {
        0x0A, 0x0A, 0x0A, 0x69, 0x40, 0x85, 0x00,       // ASL x3; ADC #$40; STA $00
        0xA9, 0xBF, 0x8D, 0x00, 0x40, 0xA5, 0x00, 0x8D, 0x02, 0x40, 0xA9, 0x08, 0x8D, 0x03, 0x40, // pulse 1
        0xA9, 0x2F, 0x8D, 0x00, 0x90, 0xA5, 0x00, 0x8D, 0x01, 0x90, 0xA9, 0x81, 0x8D, 0x02, 0x90, // VRC6 pulse 1
        0xA9, 0x18, 0x8D, 0x00, 0xB0, 0xA9, 0x80, 0x8D, 0x01, 0xB0, 0xA9, 0x82, 0x8D, 0x02, 0xB0, // VRC6 saw
        0x60,
    };
    var data = new byte[0x200];
    init.CopyTo(data, 0);
    data[0x100] = 0x60;
    var ms = new MemoryStream();
    ms.Write("NSFE"u8);
    ms.Write(NesCore.Nsf.NsfFile.Chunk("INFO", new byte[] { 0x00, 0x80, 0x00, 0x80, 0x00, 0x81, 0x00, (byte)NesCore.Nsf.NsfChips.Vrc6, 3, 0 }));
    ms.Write(NesCore.Nsf.NsfFile.Chunk("DATA", data));
    ms.Write(NesCore.Nsf.NsfFile.Chunk("auth", "Selftest Tune\0NesEmu\02026 public domain\0selftest\0"u8));
    ms.Write(NesCore.Nsf.NsfFile.Chunk("tlbl", "Low\0Middle\0High\0"u8));
    ms.Write(NesCore.Nsf.NsfFile.Chunk("time", BitConverter.GetBytes(3000).Concat(BitConverter.GetBytes(-1)).ToArray()));
    ms.Write(NesCore.Nsf.NsfFile.Chunk("NEND", ReadOnlySpan<byte>.Empty));
    return ms.ToArray();
    }

    /// <summary>A minimal SPC700 snapshot (the Super NES sound file, a second console): its header, an ID666-less tag byte, and the 64 KB of RAM,
    /// DSP registers and IPL bytes all zero (silent). The library's music folder holds it beside the NSFe, so the folder holds two consoles.</summary>
    internal static byte[] SelftestSpc()
    {
        var d = new byte[0x10200];
        "SNES-SPC700 Sound File Data v0.30"u8.CopyTo(d);
        d[0x21] = 26; d[0x22] = 26; d[0x23] = 27; // no ID666 tag
        return d;
    }

}
