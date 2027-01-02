using System.Diagnostics;

namespace NesEmu;

// Selftest of the library's games with their versions on a folder of its own (five copies of the selftest ROM, each with one
// unused byte changed so each has its own CRC and favourite key, named as four versions of one game and one other game): the
// grouped rows and counts, Right / Left, the versions' order, a version made the default, a version played from its row, and
// grouping turned off.
static partial class Program
{
    static int LibraryGroupsSelfTest(MainForm form, EmulatorHost host, string rom, string outDir, Action<Form, string> shot)
    {
        var data = File.ReadAllBytes(rom);
        if (data.Length < 32 || data[0] != 'N' || data[1] != 'E' || data[2] != 'S') { Console.WriteLine("selftest: library groups skipped (not an iNES file)"); return 0; }
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: library groups: FAIL " + what); } }
        string dir = Path.Combine(Path.GetFullPath(outDir), "library-groups");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        string[] names = ["Selftest Game (USA).nes", "Selftest Game (Europe) (Rev 1).nes", "Selftest Game (Japan) [!].nes", "Selftest Game (USA) [h1].nes", "Other Game (World).nes"];
        for (int i = 0; i < names.Length; i++)
        {
            var copy = (byte[])data.Clone();
            copy[^7] ^= (byte)(i + 1); // $FFF9: below the vectors, not run
            File.WriteAllBytes(Path.Combine(dir, names[i]), copy);
        }
        var lib = form.AppSettings.Library;
        var keep = (lib.Folder, lib.System, lib.View, lib.Grouped, lib.RegionOrder, Defaults: new Dictionary<string, string>(lib.GroupDefaults));
        LibraryForm Open()
        {
            var l = form.ShowLibrary();
            var t = Stopwatch.StartNew();
            while (!(l.IndexLoaded && l.FileCount == names.Length) && t.Elapsed.TotalSeconds < 20) Pump(20);
            Pump(100);
            return l;
        }
        int RowWith(LibraryForm l, string text)
        {
            for (int i = 0; i < l.RowCount; i++) if (l.CellText(i, 1).Contains(text, StringComparison.Ordinal)) return i;
            return -1;
        }
        lib.Folder = dir;
        lib.System = -1;
        lib.View = "*all";
        lib.Grouped = true;
        lib.RegionOrder = "USA, World, Europe, Japan";
        lib.GroupDefaults.Clear();
        _selftestErrors = new();
        try
        {
            var l = Open();
            Check(l.GameCount == 2 && l.RowCount == 2 && l.StatusText.StartsWith("2 games, 5 files shown", StringComparison.Ordinal), $"two games of five files ({l.GameCount} games, {l.RowCount} rows; \"{l.StatusText}\")");
            int g = RowWith(l, "Selftest Game");
            Check(g >= 0 && l.CellText(g, 1).StartsWith("▸ Selftest Game", StringComparison.Ordinal) && l.CellText(g, 1).EndsWith("4 versions", StringComparison.Ordinal),
                $"the game's row has its arrow and number of versions (\"{(g >= 0 ? l.CellText(g, 1) : "none")}\")");
            Check(g >= 0 && l.CellText(g, 5) == "US EU JP" && l.CellText(g, 2) == "(USA)", $"the row plays the USA version and lists the regions, not the hack's (\"{(g >= 0 ? l.CellText(g, 2) + "\" / \"" + l.CellText(g, 5) : "")}\")");
            Check(RowWith(l, "Other Game") is int o and >= 0 && !l.CellText(o, 1).StartsWith('▸'), "a game of one file has no arrow");
            l.TestSelect(g);
            Check(l.TestListKey(Keys.Right) && l.RowCount == 6 && Enumerable.Range(g + 1, 4).All(l.IsVersionRow) && l.SelectedRow == g, $"Right opens the game: its four versions under it ({l.RowCount} rows)");
            string order = string.Join(" | ", Enumerable.Range(g + 1, 4).Select(i => l.CellText(i, 1).Trim()));
            Check(order == "Selftest Game (USA).nes | Selftest Game (Europe) (Rev 1).nes | Selftest Game (Japan) [!].nes | Selftest Game (USA) [h1].nes", "the versions in order, the hack last: " + order);
            Check(l.CellText(g + 4, 2).Contains("hack", StringComparison.Ordinal) && l.CellText(g + 2, 2).Contains("Rev 1", StringComparison.Ordinal), $"each version says what it is (\"{l.CellText(g + 2, 2)}\", \"{l.CellText(g + 4, 2)}\")");
            Pump(100);
            shot(l, "library-groups");
            Check(l.TestListKey(Keys.Right) && l.SelectedRow == g + 1, "Right again moves into the versions");
            l.TestSelect(g + 2);
            var items = l.TestMenuItems();
            Check(items.Contains("Set as this game's default"), "a version's right-click menu offers Set as this game's default: " + string.Join(", ", items));
            l.TestSetDefault(true);
            g = RowWith(l, "Selftest Game");
            Check(lib.GroupDefaults.Count == 1 && g >= 0 && l.CellText(g, 2) == "(Europe) (Rev 1)", $"the default version is what the game's row plays (\"{(g >= 0 ? l.CellText(g, 2) : "")}\")");
            Check(l.CellText(g + 1, 1).Contains("(default)", StringComparison.Ordinal), $"the default is first and marked (\"{l.CellText(g + 1, 1)}\")");
            l.TestSelect(g);
            Check(l.TestListKey(Keys.Left) && l.RowCount == 2, $"Left closes the game ({l.RowCount} rows)");
            Check(l.TestListKey(Keys.Right) && l.RowCount == 6, "Right opens it again");
            // a version played from its row
            int jp = RowWith(l, "(Japan) [!]");
            l.TestActivate(jp);
            var t0 = Stopwatch.StartNew();
            while (!l.IsDisposed && t0.Elapsed.TotalSeconds < 10) Pump(20);
            Pump(200);
            Check(l.IsDisposed && host.RomName.Contains("(Japan) [!]", StringComparison.Ordinal), $"Enter on a version plays it (rom {host.RomName})");
            // grouping off: a row per file
            l = Open();
            l.TestSetGrouped(false);
            Check(l.RowCount == 5 && l.GameCount == 0 && l.StatusText.StartsWith("5 shown", StringComparison.Ordinal), $"grouping off lists every file ({l.RowCount} rows; \"{l.StatusText}\")");
            Check(RowWith(l, "▸") < 0, "no arrows while grouping is off");
            l.TestSetGrouped(true);
            Check(l.RowCount is 2 or 6 && l.GameCount == 2, $"grouping on again ({l.RowCount} rows)");
            l.Close();
            Pump(100);
            Check(_selftestErrors.Count == 0, "no errors: " + string.Join(" | ", _selftestErrors));
        }
        finally
        {
            _selftestErrors = null;
            (lib.Folder, lib.System, lib.View, lib.Grouped, lib.RegionOrder) = (keep.Folder, keep.System, keep.View, keep.Grouped, keep.RegionOrder);
            lib.GroupDefaults.Clear();
            foreach (var kv in keep.Defaults) lib.GroupDefaults[kv.Key] = kv.Value;
        }
        Console.WriteLine("selftest: library groups " + (fail == 0 ? "ok" : fail + " failures"));
        return fail == 0 ? 0 : 97;
    }
}
