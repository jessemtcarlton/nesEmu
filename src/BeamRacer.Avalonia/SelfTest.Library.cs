using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using NesCore.Firmware;
using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The library window, headless, on a folder of its own (the selftest's game, a Game Boy test ROM and a synthetic GBA BIOS), as the
// Windows app's library selftest: the scan, the Systems view's tiles (a firmware-only system has one), the system filter, the
// BIOS / firmware section, favourites and the Favourites view, search, sort, the keys (Ctrl+1, Esc), the right-click menu, the
// preview from a screenshot, a patched game (opened with an IPS patch: its own entry, its recent-games entry), every tooltip.
static partial class SelfTest
{
    static void LibraryChecks(AppSession session, AppCommands commands, TestUi ui, string rom, string outDir, Action pump, Action<Window, string> shot)
    {
        string gb = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(rom))!, "..", "gb", "acid2", "dmg-acid2.gb"));
        if (!File.Exists(gb)) { Console.WriteLine("selftest: library skipped (no testroms/gb/acid2/dmg-acid2.gb next to the game)"); return; }
        string dir = Path.Combine(Path.GetFullPath(outDir), "avalonia-library-folder");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(Path.Combine(dir, "BIOS"));
        string nes = Path.Combine(dir, Path.GetFileName(rom));
        File.Copy(rom, nes, true);
        File.Copy(gb, Path.Combine(dir, Path.GetFileName(gb)), true);
        // a synthetic GBA BIOS (random bytes, its hashes registered for this test only): the GBA has firmware but no games here
        var fwData = new byte[16384];
        new Random(11).NextBytes(fwData);
        File.WriteAllBytes(Path.Combine(dir, "BIOS", "selftest-gba.bin"), fwData);
        FirmwareCatalog.Register(new FirmwareKnown("gba", "bios", "TEST", "selftest-gba.bin", fwData.Length, NesCore.RomPatcher.Crc32(fwData),
            Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(fwData))));
        LibraryWindow.FirmwareFileOverride = Path.Combine(Path.GetFullPath(outDir), "avalonia-firmware.json");
        // a screenshot of the game in the screenshot folder: the preview shows it
        Directory.CreateDirectory(Settings.ScreenshotDir);
        NesCore.Display.PngWriter.Save(Path.Combine(Settings.ScreenshotDir, LibraryText.SafeName(Path.GetFileNameWithoutExtension(rom)) + "_20260101_000000_000.png"),
            Enumerable.Repeat(0xFF00C0FFu, 64 * 60).ToArray(), 64, 60);
        var lib = session.Settings.Library;
        string? keepFolder = lib.Folder;
        lib.Folder = dir;
        lib.System = -1;
        lib.View = "*all";
        LibraryWindow Open()
        {
            var w = new LibraryWindow(session, commands);
            w.Show();
            var t = Stopwatch.StartNew();
            while (!(w.IndexLoaded && w.FirmwareScanned && w.SystemTiles.Count(x => x.Games > 0) == 2) && t.Elapsed.TotalSeconds < 20) { pump(); Thread.Sleep(20); }
            pump();
            return w;
        }
        try
        {
            var w = Open();
            Check(w.IndexLoaded && w.Rows.Count == 2, $"library: the folder scan lists the two games ({w.Rows.Count} rows; {w.StatusText})");
            Check(w.SystemTiles.Any(t => t.System == ConsoleSystem.GameBoyAdvance && t.Games == 0), "library: a system with only its BIOS in the folder has a tile (Game Boy Advance, 0 games)");
            Check(w.SystemsButtonText == "System: All" && w.MapperShown == false, $"library: \"{w.SystemsButtonText}\", the mapper filter hidden with two systems");
            w.HandleKey(Key.D1, KeyModifiers.Control);
            pump();
            Check(w.SystemsShown && (w.TileText(ConsoleSystem.GameBoyAdvance) ?? "").Contains("BIOS", StringComparison.OrdinalIgnoreCase),
                $"library: Ctrl+1 shows the tiles; the GBA tile names its firmware ({(w.TileText(ConsoleSystem.GameBoyAdvance) ?? "no tile").Replace('\n', '|')})");
            shot(w, "avalonia-library-systems");
            int tiles = w.TileControls;
            w.ShowSystems();
            pump();
            Check(w.TileControls == tiles, $"library: showing the tiles again leaves none behind ({tiles} -> {w.TileControls})");
            w.HandleKey(Key.Escape, KeyModifiers.None);
            pump();
            Check(!w.SystemsShown && w.IsVisible, "library: Esc on the tiles goes back to the list (the window stays)");
            w.ChooseSystem(ConsoleSystem.GameBoy);
            pump();
            Check(w.SystemsButtonText == "System: Game Boy" && w.Rows.Count == 1 && w.Rows[0].System == ConsoleSystem.GameBoy, $"library: the Game Boy tile filters the list ({w.Rows.Count} rows)");
            w.ChooseSystem(ConsoleSystem.GameBoyAdvance);
            pump();
            Check(w.Rows.Count == 0 && w.FirmwareLines.Count > 1, $"library: the GBA filter shows its BIOS / firmware section ({string.Join(" | ", w.FirmwareLines)})");
            w.ChooseSystem(ConsoleSystem.Nes);
            pump();
            Check(w.MapperShown && w.Rows.Count == 1, "library: the NES filter shows the mapper filter");
            w.ChooseSystem(null);
            pump();
            // search
            SetSearch(w, "acid");
            pump();
            Check(w.Rows.Count == 1 && w.Rows[0].System == ConsoleSystem.GameBoy, $"library: the search \"acid\" finds the Game Boy game ({w.Rows.Count} rows)");
            w.HandleKey(Key.Escape, KeyModifiers.None);
            pump();
            Check(w.Rows.Count == 2 && w.IsVisible, "library: Esc clears the search first");
            // sort: a second click on Title turns the order round
            string first = w.Rows[0].Title;
            w.SortBy(1);
            pump();
            Check(w.Rows[0].Title != first && session.Settings.Library.Descending, $"library: a second click on Title sorts the other way ({first} -> {w.Rows[0].Title})");
            w.SortBy(1);
            pump();
            // favourites: Ctrl+D on the NES game, the Favourites view shows it alone
            SelectTitle(w, Path.GetFileNameWithoutExtension(rom));
            pump();
            Check(w.PreviewShown, "library: the preview shows the game's screenshot");
            Check(w.DetailsText.Contains("Never played", StringComparison.Ordinal) || w.DetailsText.Contains("Last played", StringComparison.Ordinal), "library: the details name when the game was played");
            var items = w.ContextItems;
            Check(items.Contains("_Play") && items.Contains("_Apply a patch…") && items.Contains("Add to _favourites"), $"library: the right-click menu ({string.Join(", ", items)})");
            w.HandleKey(Key.D, KeyModifiers.Control);
            pump();
            Check(session.Settings.Library.State.Favourites.Count == 1, "library: Ctrl+D adds the game to the favourites");
            w.HandleKey(Key.D2, KeyModifiers.Control); // Ctrl+2: the first view, Favourites
            pump();
            Check(w.ViewShown == "*fav" && w.Rows.Count == 1, $"library: Ctrl+2 shows the Favourites view ({w.Rows.Count} rows)");
            Check(w.ViewLabel("*all").EndsWith('2'), $"library: the All button counts the games (\"{w.ViewLabel("*all")}\")");
            w.SelectView("*all");
            pump();
            shot(w, "avalonia-library");
            TipsAudit(w, "library");
            w.Close();
            pump();

            // a patched game: an IPS patch that changes one byte of the game's tiles; it is a game of its own in the library and the recent games
            string patch = Path.Combine(dir, "selftest-patch.ips");
            File.WriteAllBytes(patch, [.. "PATCH"u8, 0x00, 0x40, 0x10, 0x00, 0x01, 0x5A, .. "EOF"u8]);
            bool opened = commands.OpenGame(nes, null, patch);
            Check(opened && session.Host.PatchPath == patch && session.Settings.PatchedGames.Count == 1, $"patch: the game opens with an IPS patch ({ui.Last})");
            var recent = commands.RecentGames();
            Check(recent.Count > 0 && recent[0].Patch == patch && recent[0].Exists, $"recent games: the patched game is first ({(recent.Count > 0 ? recent[0].Label : "none")})");
            var menus = AppMenus.Build(commands);
            var recentNode = menus.SelectMany(m => m.All()).First(n => n.Text == "_Recent games");
            var patchNode = menus.SelectMany(m => m.All()).First(n => n.Text == "_Patch");
            var recentItems = recentNode.Dynamic!().ToList();
            var patchItems = patchNode.Dynamic!().ToList();
            Check(recentItems.Count >= 3 && recentItems[^1].Text == "_Clear the list", $"recent games: the menu lists them with Clear the list ({recentItems.Count} items)");
            Check(patchItems[0].Text == "_Apply a patch…" && patchItems.Any(i => i.Checked?.Invoke() == true), "patch: the menu offers Apply and ticks the remembered patch that is applied");
            _ = commands.RemovePatch(false);
            Check(session.Host.PatchPath == null && session.Host.IsLoaded, "patch: Remove the patch restarts the game without it");
            commands.CloseGame();
            var w2 = Open();
            Check(w2.Rows.Count == 3 && w2.Rows.Any(r => r.IsPatched), $"library: the patched game has its own entry ({w2.Rows.Count} rows)");
            Check(w2.ViewLabel("*recent").Length > 0, "library: the Recent view is offered");
            w2.Close();
            pump();
            // a game that is not there: a warning, the recent entry removed
            string gone = Path.Combine(dir, "missing.nes");
            session.Settings.AddRecent(gone);
            Check(!commands.OpenGame(gone) && ui.Warning != null && !session.Settings.RecentFiles.Contains(gone), "open: a missing game warns and leaves the recent games");
            commands.ClearRecent();
            Check(commands.RecentGames().Count == 0, "recent games: Clear the list empties it");
        }
        finally
        {
            lib.Folder = keepFolder;
            LibraryWindow.FirmwareFileOverride = null;
        }
    }

    /// <summary>Types into the library's search box.</summary>
    static void SetSearch(LibraryWindow w, string text)
    {
        foreach (var box in Descendants(w).OfType<TextBox>()) { box.Text = text; return; }
    }

    /// <summary>Selects the row with this title.</summary>
    static void SelectTitle(LibraryWindow w, string title)
    {
        var list = Descendants(w).OfType<ListBox>().First();
        int i = w.Rows.ToList().FindIndex(r => r.Title.Contains(title, StringComparison.OrdinalIgnoreCase) || (r.FullPath ?? "").Contains(title, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) list.SelectedIndex = i;
    }

    /// <summary>Every control under a window (the logical tree).</summary>
    static IEnumerable<Control> Descendants(Control root)
    {
        foreach (var c in Avalonia.LogicalTree.LogicalExtensions.GetLogicalChildren(root).OfType<Control>())
        {
            yield return c;
            foreach (var d in Descendants(c)) yield return d;
        }
    }

    /// <summary>The house rules for tooltips (docs/STYLE.md): at most two sentences and 150 characters, each a sentence with a
    /// capital and a full stop; a key goes in brackets before it.</summary>
    static void TipsAudit(Window w, string name)
    {
        int tips = 0;
        var bad = new List<string>();
        foreach (var c in Descendants(w).Prepend(w))
        {
            if (ToolTip.GetTip(c) is not string t) continue;
            tips++;
            bool multi = t.Contains('\n', StringComparison.Ordinal); // a patched game's paths: a list, not a sentence
            if (!multi && (t.Length > 150 || !char.IsUpper(t[0]) || !t.EndsWith('.') || t.Count(ch => ch == '.') > 4)) bad.Add(t);
        }
        Check(tips > 0 && bad.Count == 0, $"{name}: {tips} tooltips follow the house rules{(bad.Count > 0 ? ": " + string.Join(" | ", bad) : "")}");
    }

    /// <summary>Every menu description: one sentence of at most 90 characters, no line break, a capital and a full stop.</summary>
    static void DescriptionAudit(List<MenuNode> menus)
    {
        var all = menus.SelectMany(m => m.All()).Where(n => n.Description != null).ToList();
        var bad = all.Where(n => n.Description!.Length > 90 || n.Description.Contains('\n', StringComparison.Ordinal) || !n.Description.EndsWith('.') && !n.Description.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToList();
        Check(all.Count > 0 && bad.Count == 0, $"menus: {all.Count} descriptions of at most 90 characters, one sentence each{(bad.Count > 0 ? ": " + string.Join(" | ", bad.Select(b => b.Description)) : "")}");
    }
}
