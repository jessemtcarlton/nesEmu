using System.Text;
using System.Text.RegularExpressions;
using NesAndroid;
using NesEmu;

/// <summary>
/// "settingspages [--write]" (also part of androidinputtest): the Android Settings screen against the desktop's model. The Android
/// app does not reference BeamRacer.Host, so src/NesAndroid/SettingsPages.cs is written from <see cref="SettingsModel"/> (the pages
/// and the rows the model offers on Android: keys, labels, words, descriptions, which restart the game); this check fails when the
/// file is out of date (--write writes it), when a row of it has no <c>Bind("key", ...)</c> in the app's sources or more than one,
/// when a binding names a key that is not an Android row, or when the screen's search misses a row by its label.
/// </summary>
static class SettingsPagesTest
{
    const string Generated = "SettingsPages.cs";

    public static int Run(string[] args)
    {
        bool write = args.Contains("--write");
        int fail = 0;
        void Check(string what, bool ok) { if (ok) return; fail++; Console.WriteLine("FAIL  settings pages: " + what); }

        string? dir = AndroidDir();
        Check("src/NesAndroid found", dir != null);
        if (dir == null) return Done(fail);
        string path = Path.Combine(dir, Generated), text = Make();
        if (write)
        {
            File.WriteAllText(path, text, new UTF8Encoding(true));
            Console.WriteLine("settingspages: wrote " + path);
        }
        string have = File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\n") : "";
        Check($"{Generated} is out of date with the model (NesTest settingspages --write)", have == text.ReplaceLineEndings("\n"));

        // what the app was built with (compiled in) is the model's Android rows, page by page
        var model = AndroidPages();
        Check("the pages are the model's pages that have Android rows", SettingsPages.All.Select(p => p.Id).SequenceEqual(model.Select(p => p.Id)));
        foreach (var (page, m) in SettingsPages.All.Zip(model))
        {
            Check($"page {page.Id}: title {page.Title}", page.Title == m.Title);
            Check($"page {page.Id}: its rows are the model's Android rows", page.Rows.Select(r => r.Key).SequenceEqual(m.Rows.Select(r => r.Key)));
            Check($"page {page.Id}: the rows it also shows", page.Also.SequenceEqual(m.AlsoShows.Select(r => r.Key)));
            foreach (var r in page.Rows)
            {
                var mr = SettingsModel.Row(r.Key);
                Check($"{r.Key}: label, words and restart as the model's", r.Label == mr.Label && r.Words == mr.Words && r.Restarts == mr.Restarts && r.Tip == mr.Tip
                    && (int)r.Limits == (int)mr.Limits);
            }
        }
        var android = SettingsPages.All.SelectMany(p => p.Rows).Select(r => r.Key).ToList();
        Check("every model row offered on Android is on the screen",
            SettingsModel.AllRows.Where(r => (r.Apps & SettingApps.Android) != 0).Select(r => r.Key).OrderBy(k => k, StringComparer.Ordinal)
                .SequenceEqual(android.OrderBy(k => k, StringComparer.Ordinal)));

        // every row has exactly one binding in the app, and every binding is a row
        var bound = new Dictionary<string, List<string>>();
        foreach (var file in Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly))
        {
            if (Path.GetFileName(file).StartsWith("SettingsPages", StringComparison.Ordinal)) continue;
            foreach (Match mt in Regex.Matches(File.ReadAllText(file), @"\bBind\(\s*""([^""]+)"""))
            {
                if (!bound.TryGetValue(mt.Groups[1].Value, out var where)) bound[mt.Groups[1].Value] = where = [];
                where.Add(Path.GetFileName(file));
            }
        }
        foreach (var key in android)
        {
            int n = bound.TryGetValue(key, out var where) ? where.Count : 0;
            Check($"{key} has one binding (Bind(\"{key}\", ...)): {n} found" + (n > 1 ? " in " + string.Join(", ", where!) : ""), n == 1);
        }
        foreach (var key in bound.Keys.Where(k => !android.Contains(k)))
            Check($"Bind(\"{key}\") in {string.Join(", ", bound[key])} names no Android row of the model", false);

        // the read-only rows the old menus showed: the slowdown counts and the NTSC palette's preview are Android's too, drawn from
        // the host's counts and the NTSC knobs; the HDR line and player 1's turbo keys are the desktop's (no HDR output, touch turbo)
        string rowsText = string.Concat(Directory.GetFiles(dir, "MainActivity*.cs").Select(File.ReadAllText));
        string BindingOf(string key)
        {
            int at = rowsText.IndexOf("Bind(\"" + key + "\"", StringComparison.Ordinal);
            if (at < 0) return "";
            int next = rowsText.IndexOf("Bind(\"", at + 6, StringComparison.Ordinal);
            return rowsText[at..(next < 0 ? rowsText.Length : next)];
        }
        string MethodOf(string name) => Regex.Match(rowsText, @"\bvoid " + name + @"\(\)\s*\{[\s\S]*?\n    \}").Value;
        Check("slowdown-counts and ntsc-preview are Android rows, hdr-status and turbo-keys are not",
            android.Contains("slowdown-counts") && android.Contains("ntsc-preview") && !android.Contains("hdr-status") && !android.Contains("turbo-keys"));
        Check("slowdown-counts shows the host's counts (\"So far: \" and Slowdown.Summary)",
            Regex.IsMatch(BindingOf("slowdown-counts"), @"Caption\(\(\) => ""So far: "" \+ _host\.Slowdown\.Summary\)"));
        Check("slowdown-flash no longer draws the counts itself", !BindingOf("slowdown-flash").Contains("Slowdown.Summary", StringComparison.Ordinal));
        string preview = MethodOf("NtscPreview");
        Check("ntsc-preview draws the NTSC knobs' 64 colours on every refresh (NtscPreview: OnRefresh, Palettes.Swatch of the NTSC palette)",
            Regex.IsMatch(BindingOf("ntsc-preview"), @"Bind\(""ntsc-preview"", NtscPreview\)") && preview.Contains("OnRefresh(", StringComparison.Ordinal)
            && preview.Contains("Palettes.Swatch(Palettes.Ntsc, Palettes.NtscSettings)", StringComparison.Ordinal));
        Check($"ntsc-preview has the model's {SettingsModel.PreviewColumns} swatches to a line",
            Regex.Match(rowsText, @"const int NtscPreviewColumns = (\d+);").Groups[1].Value == SettingsModel.PreviewColumns.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // the panel: Settings… is its first row, before any section; the screen shows every system's rows (Shows is true while it
        // builds), and it waits for Done before a restart (every restart of the console goes through RestartConsole)
        string menu = File.ReadAllText(Path.Combine(dir, "MainActivity.Menu.cs"));
        int build = menu.IndexOf("void BuildPanel()", StringComparison.Ordinal);
        int settingsRow = menu.IndexOf("Row(PanelButton(\"Settings…\", () => OpenSettings()", StringComparison.Ordinal);
        int firstSection = menu.IndexOf("Section(MenuScope.", build, StringComparison.Ordinal);
        Check("the menu panel's first row is Settings…", build > 0 && settingsRow > build && settingsRow < firstSection
            && !Regex.IsMatch(menu[build..settingsRow], @"\b(Toggle|Choice|Dropdown|Stepper|Row|Label|Caption)\("));
        Check("the Settings screen shows every system's rows", Regex.IsMatch(menu, @"bool Shows\(MenuScope\.Item item\) => _buildingSettings \|\|"));
        // the menu cleanup (docs/site/ux-audit.md, "Cleanup done"): the settings that left the panel are on the screen only; the
        // panel's code (BuildPanel and every Build...Rows it calls) never reaches them again
        string panel = string.Concat(Directory.GetFiles(dir, "MainActivity*.cs").SelectMany(f => PanelBodies(File.ReadAllText(f))));
        foreach (var (call, key) in SettingsOnly)
            Check($"the panel has no {key} row any more ({call} is the Settings screen's only)", panel.Length > 0 && !Regex.IsMatch(panel, @"\b" + call + @"\b"));
        foreach (var file in Directory.GetFiles(dir, "MainActivity*.cs"))
        {
            int direct = Regex.Count(File.ReadAllText(file), @"_host\.ApplyConsoleSettings\(\)");
            bool screen = Path.GetFileName(file) == "MainActivity.Settings.cs";
            Check($"{Path.GetFileName(file)}: restarts go through RestartConsole (they wait for Done in Settings)", direct == (screen ? 2 : 0));
        }

        // the screen's search finds every row by its label, and the other words find something
        foreach (var r in SettingsPages.All.SelectMany(p => p.Rows))
            Check($"search finds {r.Key} by its label", SettingsPages.Search(r.Label).Any(x => x.Row.Key == r.Key));
        Check("search ignores case and accents", SettingsPages.Search("POKEMON").Count > 0 && SettingsPages.Search("").Count == 0);
        Check("the limits' values are the model's", Enum.GetValues<SettingLimits>().All(f => Enum.GetName((SettingsPages.Limit)(int)f) == f.ToString()));
        Check("the running system's page comes first", SettingsPages.All.Length > 0 && SettingsPages.For(NesCore.Systems.ConsoleSystem.GameBoyColor)[0].Id == "gameboy"
            && SettingsPages.TitleOf(SettingsPages.For(NesCore.Systems.ConsoleSystem.GameBoyColor)[0], NesCore.Systems.ConsoleSystem.GameBoyColor) == "Game Boy (running)"
            && SettingsPages.For(null)[0].Id == "video");
        return Done(fail, android.Count, SettingsPages.All.Length, bound.Count);
    }

    /// <summary>What only the Settings screen calls since the menu cleanup, with the row it is: the panel's copies went.</summary>
    static readonly (string Call, string Key)[] SettingsOnly =
    [
        ("SetFourScore", "four-score"), ("SetSlowdownMark", "slowdown-flash"), ("ShowCardboardSettings", "vr-settings"), ("ReqExportAll", "saves-zip"),
        ("ReqImportAll", "saves-zip"),
    ];

    /// <summary>The bodies of the panel's builders in a file: BuildPanel() and every Build...Rows().</summary>
    static IEnumerable<string> PanelBodies(string text)
    {
        foreach (Match m in Regex.Matches(text, @"\bvoid (BuildPanel|Build\w*Rows)\(\)\s*\{"))
        {
            int depth = 0, i = m.Index + m.Length - 1;
            for (int j = i; j < text.Length; j++)
            {
                if (text[j] == '{') depth++;
                else if (text[j] == '}' && --depth == 0) { yield return text[i..(j + 1)]; break; }
            }
        }
    }

    static int Done(int fail, int rows = 0, int pages = 0, int bound = 0)
    {
        Console.WriteLine(fail == 0 ? $"settingspages: {rows} Android rows on {pages} pages, {bound} bindings, as the model: all passed" : $"settingspages: {fail} FAILED");
        return fail;
    }

    /// <summary>The model's pages with the rows it offers on Android (pages with none left out), as the desktop windows filter theirs.</summary>
    static List<SettingsPage> AndroidPages() =>
        [.. SettingsModel.Pages
            .Select(p => p with { Rows = [.. p.Rows.Where(r => (r.Apps & SettingApps.Android) != 0)], AlsoShows = [.. p.AlsoShows.Where(r => (r.Apps & SettingApps.Android) != 0)] })
            .Where(p => p.Rows.Count + p.AlsoShows.Count > 0)];

    /// <summary>The text of SettingsPages.cs.</summary>
    static string Make()
    {
        var sb = new StringBuilder();
        sb.Append("// Written by \"NesTest settingspages --write\" from src/BeamRacer.Host/SettingsModel.Rows.cs: do not edit; androidinputtest fails when\n");
        sb.Append("// it is out of date. The rows the model offers on Android, page by page (SettingsPages.Types.cs).\n");
        sb.Append("using NesCore.Systems;\n\nnamespace NesAndroid;\n\npublic static partial class SettingsPages\n{\n");
        sb.Append("    /// <summary>Every page, in the screen's order.</summary>\n");
        sb.Append("    public static readonly Page[] All =\n    [\n");
        foreach (var p in AndroidPages())
        {
            string systems = p.Systems == null ? "null" : "[" + string.Join(", ", p.Systems.Select(s => "ConsoleSystem." + s)) + "]";
            sb.Append($"        new({Lit(p.Id)}, {Lit(p.Title)}, {systems},\n        [\n");
            foreach (var r in p.Rows)
                sb.Append($"            new({Lit(r.Key)}, {Lit(r.Label)}, {Lit(r.Words)}, {Lit(r.Tip)}, {(r.Restarts ? "true" : "false")}{LimitLit(r.Limits)}),\n");
            sb.Append("        ],\n        [");
            sb.Append(string.Join(", ", p.AlsoShows.Select(r => Lit(r.Key))));
            sb.Append("]),\n");
        }
        sb.Append("    ];\n}\n");
        return sb.ToString();
    }

    static string LimitLit(SettingLimits l) => l == SettingLimits.None ? ""
        : ", " + string.Join(" | ", Enum.GetValues<SettingLimits>().Where(f => f != SettingLimits.None && (l & f) != 0).Select(f => "Limit." + f));

    static string Lit(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in s)
            sb.Append(c switch { '"' => "\\\"", '\\' => "\\\\", '\n' => "\\n", _ => c.ToString() });
        return sb.Append('"').ToString();
    }

    static string? AndroidDir()
    {
        foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, "src", "NesAndroid");
                if (Directory.Exists(p) && File.Exists(Path.Combine(p, "MenuScope.cs"))) return p;
            }
        return null;
    }
}
