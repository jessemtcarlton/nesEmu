using System.Diagnostics;
using Avalonia.Input;

namespace BeamRacer.CrossPlatform;

// The library's games with their versions, headless, as the Windows app's selftest (Program.LibraryGroups.cs): five copies of
// the selftest game (one unused byte changed in each, so each has its own key) named as four versions of one game and one other
// game; the grouped rows and counts, Right / Left, the versions' order, a default, a version played from its row, grouping off.
static partial class SelfTest
{
    static void LibraryGroupsChecks(AppSession session, AppCommands commands, string rom, string outDir, Action pump, Action<Avalonia.Controls.Window, string> shot)
    {
        var data = File.ReadAllBytes(rom);
        if (data.Length < 32 || data[0] != 'N') { Console.WriteLine("selftest: library groups skipped (not an iNES file)"); return; }
        string dir = Path.Combine(Path.GetFullPath(outDir), "avalonia-library-groups");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        string[] names = ["Selftest Game (USA).nes", "Selftest Game (Europe) (Rev 1).nes", "Selftest Game (Japan) [!].nes", "Selftest Game (USA) [h1].nes", "Other Game (World).nes"];
        for (int i = 0; i < names.Length; i++)
        {
            var copy = (byte[])data.Clone();
            copy[^7] ^= (byte)(i + 1); // $FFF9: below the vectors, not run
            File.WriteAllBytes(Path.Combine(dir, names[i]), copy);
        }
        var lib = session.Settings.Library;
        var keep = (lib.Folder, lib.System, lib.View, lib.Grouped, lib.RegionOrder, Defaults: new Dictionary<string, string>(lib.GroupDefaults));
        (lib.Folder, lib.System, lib.View, lib.Grouped, lib.RegionOrder) = (dir, -1, "*all", true, "USA, World, Europe, Japan");
        lib.GroupDefaults.Clear();
        var patched = session.Settings.PatchedGames.ToList(); // the patched games the library checks left: not rows of this folder
        session.Settings.PatchedGames.Clear();
        LibraryWindow Open()
        {
            var w = new LibraryWindow(session, commands);
            w.Show();
            var t = Stopwatch.StartNew();
            while (!(w.IndexLoaded && w.FileCount == names.Length) && t.Elapsed.TotalSeconds < 20) { pump(); Thread.Sleep(20); }
            pump();
            return w;
        }
        int RowWith(LibraryWindow w, string text)
        {
            for (int i = 0; i < w.Rows.Count; i++) if (w.CellText(i, 1).Contains(text, StringComparison.Ordinal)) return i;
            return -1;
        }
        try
        {
            var w = Open();
            Check(w.GameCount == 2 && w.Rows.Count == 2 && w.StatusText.StartsWith("2 games, 5 files shown", StringComparison.Ordinal), $"library groups: two games of five files ({w.GameCount} games, {w.Rows.Count} rows; \"{w.StatusText}\")");
            int g = RowWith(w, "Selftest Game");
            Check(g >= 0 && w.CellText(g, 1).StartsWith("▸ Selftest Game", StringComparison.Ordinal) && w.CellText(g, 1).EndsWith("4 versions", StringComparison.Ordinal),
                $"library groups: the game's row has its arrow and number of versions (\"{(g >= 0 ? w.CellText(g, 1) : "none")}\")");
            Check(g >= 0 && w.CellText(g, 5) == "US EU JP" && w.CellText(g, 2) == "(USA)", $"library groups: the row plays the USA version and lists the regions (\"{(g >= 0 ? w.CellText(g, 2) + "\" / \"" + w.CellText(g, 5) : "")}\")");
            w.SelectRow(g);
            Check(w.GroupKey(Key.Right) && w.Rows.Count == 6 && Enumerable.Range(g + 1, 4).All(w.IsVersionRow) && w.SelectedRow == g, $"library groups: Right opens the game ({w.Rows.Count} rows)");
            string order = string.Join(" | ", Enumerable.Range(g + 1, 4).Select(i => w.CellText(i, 1).Trim()));
            Check(order == "Selftest Game (USA).nes | Selftest Game (Europe) (Rev 1).nes | Selftest Game (Japan) [!].nes | Selftest Game (USA) [h1].nes", "library groups: the versions in order, the hack last: " + order);
            Check(w.CellText(g + 4, 2).Contains("hack", StringComparison.Ordinal), $"library groups: a version says what it is (\"{w.CellText(g + 4, 2)}\")");
            pump();
            shot(w, "avalonia-library-groups");
            w.SelectRow(g + 2);
            Check(w.ContextItems.Contains("Set as this game's _default"), "library groups: a version's menu offers Set as this game's default: " + string.Join(", ", w.ContextItems));
            w.SetDefault(true);
            g = RowWith(w, "Selftest Game");
            Check(lib.GroupDefaults.Count == 1 && g >= 0 && w.CellText(g, 2) == "(Europe) (Rev 1)" && w.CellText(g + 1, 1).Contains("(default)", StringComparison.Ordinal),
                $"library groups: the default is what the game's row plays, first and marked (\"{(g >= 0 ? w.CellText(g, 2) : "")}\")");
            w.SelectRow(g);
            Check(w.GroupKey(Key.Left) && w.Rows.Count == 2, $"library groups: Left closes the game ({w.Rows.Count} rows)");
            Check(w.ViewItems.Contains("_Group versions of a game"), "library groups: the View button offers Group versions of a game: " + string.Join(", ", w.ViewItems));
            w.GroupKey(Key.Right);
            w.SelectRow(RowWith(w, "(Japan) [!]"));
            w.OpenSelected();
            var t0 = Stopwatch.StartNew();
            while (w.IsVisible && t0.Elapsed.TotalSeconds < 10) { pump(); Thread.Sleep(20); }
            Check(!w.IsVisible && session.Host.RomName.Contains("(Japan) [!]", StringComparison.Ordinal), $"library groups: Play on a version plays it (rom {session.Host.RomName})");
            commands.CloseGame();
            w = Open();
            w.SetGrouped(false);
            Check(w.Rows.Count == 5 && w.GameCount == 0 && w.StatusText.StartsWith("5 shown", StringComparison.Ordinal), $"library groups: grouping off lists every file ({w.Rows.Count} rows; \"{w.StatusText}\")");
            w.SetGrouped(true);
            Check(w.GameCount == 2, "library groups: grouping on again");
            w.Close();
            pump();
        }
        finally
        {
            (lib.Folder, lib.System, lib.View, lib.Grouped, lib.RegionOrder) = (keep.Folder, keep.System, keep.View, keep.Grouped, keep.RegionOrder);
            lib.GroupDefaults.Clear();
            foreach (var kv in keep.Defaults) lib.GroupDefaults[kv.Key] = kv.Value;
            session.Settings.PatchedGames.AddRange(patched);
        }
    }
}
