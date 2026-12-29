using System.Text.RegularExpressions;
using NesAndroid;
using NesCore.Systems;

/// <summary>
/// The Android in-game menu's scoping (src/NesAndroid/MenuScope.cs, compiled in; part of androidinputtest): while a game runs,
/// no section or scoped row names another system than the running one, every system sees the shared sections, and MainActivity
/// declares no section outside MenuScope (its sources are read for that). "menuaudit &lt;logcat dump&gt;" checks what the app
/// really showed: the lines the app logs (tag BeamRacerMenu) when started with the extra menu_dump (docs/site/manual/android.md,
/// "Checking the menu"), one per row: system, section, text.
/// </summary>
static partial class MenuScopeTest
{
    /// <summary>Words that name a system (or family), with the systems a text containing them belongs to. Longer names first:
    /// a match is blanked before the shorter ones are looked for ("Super NES" is not "NES", "Game Boy Advance" not "Game Boy").</summary>
    static readonly (string Word, ConsoleSystem[] Systems)[] Words =
    [
        ("Game Boy Advance", SystemScope.GameBoyAdvance), ("gba_bios", SystemScope.GameBoyAdvance), ("GBA", SystemScope.GameBoyAdvance),
        ("Game Boy Color", SystemScope.GameBoy), ("Game Boy Camera", SystemScope.GameBoy), ("Game Boy", SystemScope.GameBoy),
        ("Super NES", SystemScope.SuperNes), ("Sufami Turbo", SystemScope.SuperNes), ("Satellaview", SystemScope.SuperNes), ("BS-X", SystemScope.SuperNes),
        ("Famicom 3D System", SystemScope.Nes), ("Famicom", SystemScope.Nes), ("NES", SystemScope.Nes), ("FDS", SystemScope.Nes),
        ("disksys", SystemScope.Nes), ("Dendy", SystemScope.Nes), ("Vs. System", SystemScope.Nes), ("Four Score", SystemScope.Nes),
        ("Family BASIC", SystemScope.Nes), ("HD pack", [.. SystemScope.Nes, .. SystemScope.SuperNes, .. SystemScope.GameBoy, .. SystemScope.GameBoyAdvance, ConsoleSystem.MasterSystem, ConsoleSystem.GameGear,
            .. SystemScope.MegaDrive, .. SystemScope.PcEngine]), (".fm2", SystemScope.Nes),
        ("Master System", SystemScope.Sega8), ("Game Gear", SystemScope.Sega8), ("SG-1000", SystemScope.Sega8),
        ("Mega Drive", SystemScope.MegaDrive), ("Genesis", SystemScope.MegaDrive), ("32X", SystemScope.Sega32X),
        ("Sega CD", SystemScope.SegaCd), ("Mega-CD", SystemScope.SegaCd),
        ("PC Engine", SystemScope.PcEngine), ("TurboGrafx", SystemScope.PcEngine), ("SuperGrafx", SystemScope.PcEngine),
        ("Virtual Boy", SystemScope.VirtualBoy), ("Pokémon Mini", SystemScope.PokemonMini), ("bios.min", SystemScope.PokemonMini),
        ("Game & Watch", SystemScope.GameAndWatch),
        ("VIC-20", SystemScope.Commodore), ("C64", SystemScope.Commodore), ("Commodore", SystemScope.Commodore), ("1541", SystemScope.Commodore),
        ("MSX", SystemScope.Msx), ("FM Towns", [ConsoleSystem.FmTowns]),
        ("Atari 400", SystemScope.Atari8), ("800XL", SystemScope.Atari8), ("130XE", SystemScope.Atari8), ("Atari OS", SystemScope.Atari8),
    ];

    /// <summary>The system words in a text, longest first, each match blanked before shorter words are looked for.</summary>
    public static List<(string Word, ConsoleSystem[] Systems)> Named(string text)
    {
        var found = new List<(string, ConsoleSystem[])>();
        foreach (var (word, systems) in Words)
        {
            var re = new Regex(@"(?<![\w.])" + Regex.Escape(word) + @"(?!\w)");
            if (!re.IsMatch(text)) continue;
            found.Add((word, systems));
            text = re.Replace(text, m => new string('_', m.Length));
        }
        return found;
    }

    /// <summary>A text shown while <paramref name="running"/> runs is fine if it names no system, or names the running one
    /// among others (a shared caption may compare).</summary>
    public static bool FitsRunning(string text, ConsoleSystem running, out string why)
    {
        var named = Named(text);
        why = "";
        if (named.Count == 0 || named.Any(n => n.Systems.Contains(running))) return true;
        why = "names " + string.Join(", ", named.Select(n => n.Word));
        return false;
    }

    /// <summary>The systems a game can run as: every console value, the plugin platforms' included.</summary>
    static IEnumerable<ConsoleSystem> AllSystems() =>
        Enum.GetValues<ConsoleSystem>().Concat(Platforms.Plugins.Select(p => p.System)).Distinct();

    public static int Run()
    {
        int fail = 0;
        void Check(string what, bool ok, string detail = "")
        {
            if (ok) return;
            fail++;
            Console.WriteLine($"FAIL  menu scope: {what}{(detail.Length > 0 ? ": " + detail : "")}");
        }

        // every system: the sections and rows it sees name no other system, and it sees the shared sections
        string[] shared = ["Game", "RetroAchievements", "Save / load state", "Input", "Display", "Cardboard & 3-D", "Speed & audio",
            "Movie & netplay", "Video recording", "TAS tools", "Sync & box art", "Help & about"];
        foreach (var sys in AllSystems())
        {
            var seen = MenuScope.Sections.Concat(MenuScope.Rows).Where(i => i.Shows(sys) && (!i.Dynamic || i == MenuScope.PlatformCommands)).ToList();
            foreach (var item in seen)
                Check($"{sys} shows \"{item.Name}\"", FitsRunning(item.Name, sys, out var why), why);
            foreach (var name in shared)
                Check($"{sys} sees the shared section {name}", seen.Any(i => i.IsSection && i.Name == name));
            // and each system's own section shows for it
            foreach (var item in MenuScope.Sections.Where(i => i.Systems != null))
                if (item.Systems!.Contains(sys)) Check($"{sys} sees its section {item.Name}", item.Shows(sys));
        }
        Check("no game loaded: every system's section shows", MenuScope.Sections.Where(i => !i.Dynamic).All(i => i.Shows(null)));
        Check("plugin commands only for a plugin platform", !MenuScope.PlatformCommands.Shows(ConsoleSystem.Nes) && !MenuScope.PlatformCommands.Shows(null));
        Check("the 3-D glasses row: the NES and the Master System only",
            AllSystems().Where(s => MenuScope.Glasses.Shows(s)).OrderBy(s => s).SequenceEqual([ConsoleSystem.Nes, ConsoleSystem.MasterSystem]));
        Check("the red / blue row: not the Virtual Boy", !MenuScope.Anaglyph.Shows(ConsoleSystem.VirtualBoy) && MenuScope.Anaglyph.Shows(ConsoleSystem.Nes));
        Check("the word list: \"Super NES\" is not the NES", Named("Super NES").Single().Word == "Super NES");
        var dump = new List<(string, string)> { ("Game", "(section)"), ("Game", "Reset"), ("Display", "(section)"), ("Input", "(section)"), ("Input", "Turbo rate") };
        Check("menuaudit finds a blank section", EmptySections(dump).SequenceEqual(["Display"]) && EmptySections(dump.Take(2)).Count == 0);
        Check("the word list: \"Game Boy Advance\" is not the Game Boy", Named("Game Boy Advance BIOS").Single().Word == "Game Boy Advance");

        // the sources: every section goes through MenuScope (no titles typed in place), each declared section is built once
        string? dir = FindAndroidSources();
        Check("src/NesAndroid found", dir != null);
        if (dir != null)
        {
            var used = new Dictionary<string, int>();
            foreach (var file in Directory.GetFiles(dir, "MainActivity*.cs"))
            {
                string src = File.ReadAllText(file);
                foreach (Match m in Regex.Matches(src, @"\bSectionFor\s*\(|\bSection\s*\(\s*""")) Check($"{Path.GetFileName(file)}: a section outside MenuScope", false, m.Value);
                foreach (Match m in Regex.Matches(src, @"(?<!void )\bSection\s*\(\s*MenuScope\.(\w+)")) used[m.Groups[1].Value] = used.GetValueOrDefault(m.Groups[1].Value) + 1;
            }
            var declared = typeof(MenuScope).GetFields().Where(f => f.FieldType == typeof(MenuScope.Item)).ToDictionary(f => f.Name, f => (MenuScope.Item)f.GetValue(null)!);
            foreach (var (field, item) in declared.Where(d => d.Value.IsSection))
                Check($"section {field} is built once", used.GetValueOrDefault(field) == 1, $"{used.GetValueOrDefault(field)} times");
            foreach (var name in used.Keys) Check($"Section(MenuScope.{name}) is a declared section", declared.TryGetValue(name, out var it) && it.IsSection);
            Check("MenuScope.Sections lists every section", declared.Values.Where(i => i.IsSection).All(MenuScope.Sections.Contains));
            Check("MenuScope.Rows lists every row", declared.Values.Where(i => !i.IsSection).All(MenuScope.Rows.Contains));
            // the menu builders' literals that name a system sit under that system's block (MenuScopeTest.Literals.cs)
            // no blank band: a section whose rows are all hidden hides with its tab after every refresh (the menus' separator
            // rule, NesEmu.MenuTidy on the desktop), and the menu dump leaves hidden sections out, so menuaudit sees blanks
            string menu = File.ReadAllText(Path.Combine(dir, "MainActivity.Menu.cs"));
            Check("the panel hides a section with no row showing (TidySections after the refreshes)",
                Regex.IsMatch(menu, @"foreach \(var r in _panelRefresh\) r\(\);\s*TidySections\(\);") && menu.Contains("void TidySections()", StringComparison.Ordinal));
            Check("the menu dump leaves hidden sections out",
                File.ReadAllText(Path.Combine(dir, "MainActivity.Cardboard.cs")).Contains("_sections[at].header.Visibility != ViewStates.Visible", StringComparison.Ordinal));
            CheckLiterals(dir, (what, ok) => Check(what, ok));
            CheckNoBareAmpersand(dir, (what, ok) => Check(what, ok));
        }
        Console.WriteLine(fail == 0 ? "menu scope: all passed" : $"menu scope: {fail} FAILED");
        return fail;
    }

    /// <summary>The sections of a menu dump that show no row (a blank band: the separator rule says none).</summary>
    public static List<string> EmptySections(IEnumerable<(string Section, string Text)> dump)
    {
        var list = dump.ToList();
        return [.. list.Where(r => r.Text == "(section)").Select(r => r.Section).Distinct()
            .Where(s => !list.Any(r => r.Section == s && r.Text != "(section)"))];
    }

    static string? FindAndroidSources()
    {
        // the current folder first (NesTest runs from the repository root), then up from the program's own folder
        foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, "src", "NesAndroid");
                if (Directory.Exists(p) && File.Exists(Path.Combine(p, "MenuScope.cs"))) return p;
            }
        return null;
    }

    /// <summary>menuaudit &lt;file&gt;: the app's menu dump (logcat lines "...BeamRacerMenu: system \t section \t text"). Fails
    /// when a running system's menu shows a section or a row that names another system only. -v prints the table.</summary>
    public static int Audit(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("usage: menuaudit <logcat dump> [-v]"); return 2; }
        bool verbose = a.Contains("-v");
        int fail = 0, rows = 0;
        var bySystem = new SortedDictionary<string, List<(string Section, string Text)>>();
        foreach (var line in File.ReadLines(a[1]))
        {
            int at = line.IndexOf("BeamRacerMenu", StringComparison.Ordinal);
            if (at < 0) continue;
            int colon = line.IndexOf(": ", at, StringComparison.Ordinal);
            if (colon < 0) continue;
            var parts = line[(colon + 2)..].Split('\t');
            if (parts.Length < 3) continue;
            if (!bySystem.TryGetValue(parts[0], out var list)) bySystem[parts[0]] = list = [];
            list.Add((parts[1], parts[2]));
        }
        foreach (var (sysName, list) in bySystem)
        {
            if (!Enum.TryParse<ConsoleSystem>(sysName, out var sys)) // a plugin platform logs its number
            {
                Console.WriteLine($"menuaudit: unknown system {sysName}, skipped");
                continue;
            }
            if (verbose) Console.WriteLine($"== {sysName}: {string.Join(" | ", list.Select(l => l.Section).Distinct())}");
            foreach (var (section, text) in list)
            {
                rows++;
                foreach (var t in new[] { section, text })
                    if (!FitsRunning(t, sys, out var why)) { fail++; Console.WriteLine($"LEAK  {sysName} / {section}: \"{t}\" {why}"); }
            }
        }
        foreach (var (sysName, list) in bySystem)
            foreach (var blank in EmptySections(list)) { fail++; Console.WriteLine($"BLANK {sysName} / {blank}: a section with no row showing"); }
        Console.WriteLine($"menuaudit: {bySystem.Count} systems, {rows} rows, {fail} leaks or blank sections");
        return fail == 0 && bySystem.Count > 0 ? 0 : 1;
    }
}
