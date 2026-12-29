using System.Text;
using NesCore.Systems;

namespace NesCore;

/// <summary>What one column of a BizHawk input log carries.</summary>
public enum Bk2KeyKind : byte
{
    /// <summary>A column BeamRacer has nothing for (written as released, ignored when read).</summary>
    Unused,
    /// <summary>The console's soft reset (the layout's reset flag).</summary>
    Reset,
    /// <summary>The console's power cycle (the layout's power flag).</summary>
    Power,
    /// <summary>A button of one of the layout's ports.</summary>
    Button,
    /// <summary>An analog value ("    0," in the log); BeamRacer writes 0 and ignores it when read.</summary>
    Analog,
}

/// <summary>One column of a BizHawk input log: its LogKey name, the character written when it is pressed, and what it is in
/// BeamRacer's input frame (for <see cref="Bk2KeyKind.Button"/>: <paramref name="Port"/> and the layout's
/// <paramref name="Button"/> name).</summary>
public sealed record Bk2Key(string Name, char Mnemonic, Bk2KeyKind Kind, int Port = 0, string Button = "");

/// <summary>
/// One system as BizHawk's .bk2 movies write it: the header's Platform and Core, the header lines that tell the system apart
/// (Is32X, IsCGBMode...), and the LogKey's groups (the console's own column group, then one group per controller, "P1 Up" and
/// so on). Taken from BizHawk's published movie files (TASVideos publications: the Header.txt and the LogKey line BizHawk writes
/// first in every Input Log.txt) and from the format's public description (tasvideos.org/Bizhawk/BK2Format: one character per
/// button, '.' released, any other character pressed; analog values as 5-digit numbers followed by a comma). No BizHawk source
/// was read. Whether BizHawk replays an exported file is unverified (BizHawk is not run here).
/// </summary>
public sealed class Bk2Platform
{
    /// <summary>The BeamRacer system (<see cref="Platforms.IdOf"/>) this is for.</summary>
    public string SystemId { get; }
    /// <summary>Header "Platform" value.</summary>
    public string Platform { get; }
    /// <summary>Header "Core" value written on export (any core of the platform is accepted on import).</summary>
    public string Core { get; }
    /// <summary>Header lines that mark this system among others of the same Platform ("Is32X 1"); also what import checks.</summary>
    public IReadOnlyList<string> Marks { get; }
    /// <summary>Most controllers the system has (the LogKey's P1..Pn groups).</summary>
    public int MaxPorts { get; }
    /// <summary>The buttons of one controller in BizHawk's order: (BizHawk's name without "Pn ", BeamRacer's button name, mnemonic).
    /// A BeamRacer name of "" is a column BeamRacer does not have.</summary>
    public IReadOnlyList<(string Biz, string Ours, char Mnemonic)> PadButtons { get; }
    /// <summary>The console's own group (reset, power, console switches), written before the controllers.</summary>
    public IReadOnlyList<Bk2Key> ConsoleKeys { get; }
    /// <summary>Handhelds whose log has one group without "P1 " (Game Boy, GBA, Lynx): the console keys come after the buttons
    /// in the same group, and analog columns (<see cref="LeadingAnalog"/>) before them.</summary>
    public bool OneGroup { get; }
    /// <summary>Analog columns written first in a one-group log (the GBA's tilt and light sensor).</summary>
    public IReadOnlyList<string> LeadingAnalog { get; }
    /// <summary>Extra groups written after the controllers (the Virtual Boy's battery voltage switches).</summary>
    public IReadOnlyList<IReadOnlyList<string>> TrailingGroups { get; }
    /// <summary>Extra text for the docs: what is left out, what is unverified.</summary>
    public string Note { get; }

    Bk2Platform(string id, string platform, string core, string[] marks, int maxPorts, (string, string, char)[] pad, Bk2Key[] console,
        bool oneGroup = false, string[]? leadingAnalog = null, string[][]? trailing = null, string note = "")
    {
        SystemId = id; Platform = platform; Core = core; Marks = marks; MaxPorts = maxPorts; PadButtons = pad; ConsoleKeys = console;
        OneGroup = oneGroup; LeadingAnalog = leadingAnalog ?? []; TrailingGroups = trailing ?? []; Note = note;
    }

    static Bk2Key Reset(char m = 'r') => new("Reset", m, Bk2KeyKind.Reset);
    static Bk2Key Power(char m = 'P') => new("Power", m, Bk2KeyKind.Power);
    static Bk2Key Unused(string name, char m = '.') => new(name, m, Bk2KeyKind.Unused);
    static Bk2Key Pad1(string biz, string ours, char m) => new(biz, m, Bk2KeyKind.Button, 0, ours);

    static readonly (string, string, char)[] SnesPad =
        [("Up", "Up", 'U'), ("Down", "Down", 'D'), ("Left", "Left", 'L'), ("Right", "Right", 'R'), ("Select", "Select", 's'), ("Start", "Start", 'S'),
         ("Y", "Y", 'Y'), ("B", "B", 'B'), ("X", "X", 'X'), ("A", "A", 'A'), ("L", "L", 'l'), ("R", "R", 'r')];
    static readonly (string, string, char)[] GenPad =
        [("Up", "Up", 'U'), ("Down", "Down", 'D'), ("Left", "Left", 'L'), ("Right", "Right", 'R'), ("A", "A", 'A'), ("B", "B", 'B'), ("C", "C", 'C'),
         ("Start", "Start", 'S'), ("X", "X", 'X'), ("Y", "Y", 'Y'), ("Z", "Z", 'Z'), ("Mode", "Mode", 'M')];
    static readonly (string, string, char)[] GbPad =
        [("Up", "Up", 'U'), ("Down", "Down", 'D'), ("Left", "Left", 'L'), ("Right", "Right", 'R'), ("Start", "Start", 'S'), ("Select", "Select", 's'),
         ("B", "B", 'B'), ("A", "A", 'A')];
    static readonly (string, string, char)[] GbaPad = [.. GbPad, ("L", "L", 'l'), ("R", "R", 'r')];
    static readonly (string, string, char)[] SmsPad =
        [("Up", "Up", 'U'), ("Down", "Down", 'D'), ("Left", "Left", 'L'), ("Right", "Right", 'R'), ("B1", "1", '1'), ("B2", "2", '2')];
    static readonly (string, string, char)[] GgPad = [.. SmsPad, ("Start", "Start", 'S')];
    static readonly (string, string, char)[] PcePad =
        [("Up", "Up", 'U'), ("Down", "Down", 'D'), ("Left", "Left", 'L'), ("Right", "Right", 'R'), ("Select", "Select", 's'), ("Run", "Run", 'R'),
         ("Mode: Set 2-button", "", 'm'), ("Mode: Set 6-button", "", 'M'), ("IV", "IV", '4'), ("V", "V", '5'), ("VI", "VI", '6'), ("III", "III", '3'),
         ("II", "II", '2'), ("I", "I", '1')];
    static readonly (string, string, char)[] VbPad =
        [("L_Up", "Left Up", 'U'), ("L_Down", "Left Down", 'D'), ("L_Left", "Left Left", 'L'), ("L_Right", "Left Right", 'R'), ("Select", "Select", 's'),
         ("Start", "Start", 'S'), ("B", "B", 'B'), ("A", "A", 'A'), ("R_Up", "Right Up", 'u'), ("R_Down", "Right Down", 'd'), ("R_Left", "Right Left", 'l'),
         ("R_Right", "Right Right", 'r'), ("L", "L", 'L'), ("R", "R", 'R')];
    static readonly (string, string, char)[] A26Pad =
        [("Up", "Up", 'U'), ("Down", "Down", 'D'), ("Left", "Left", 'L'), ("Right", "Right", 'R'), ("Button", "Fire", 'B')];
    static readonly (string, string, char)[] A78Pad =
        [("Up", "Up", 'U'), ("Down", "Down", 'D'), ("Left", "Left", 'L'), ("Right", "Right", 'R'), ("Trigger", "Left button", '1'), ("Trigger 2", "Right button", '2')];
    static readonly (string, string, char)[] LynxPad =
        [("Up", "Up", 'U'), ("Down", "Down", 'D'), ("Left", "Left", 'L'), ("Right", "Right", 'R'), ("A", "A", 'A'), ("B", "B", 'B'),
         ("Option 1", "Option 1", '1'), ("Option 2", "Option 2", '2'), ("Pause", "Pause", 'P')];
    static readonly (string, string, char)[] JaguarPad =
        [("Up", "Up", 'U'), ("Down", "Down", 'D'), ("Left", "Left", 'L'), ("Right", "Right", 'R'), ("A", "A", 'A'), ("B", "B", 'B'), ("C", "C", 'C'),
         ("Option", "Option", 'O'), ("Pause", "Pause", 'P'), ("0", "0", '0'), ("1", "1", '1'), ("2", "2", '2'), ("3", "3", '3'), ("4", "4", '4'),
         ("5", "5", '5'), ("6", "6", '6'), ("7", "7", '7'), ("8", "8", '8'), ("9", "9", '9'), ("Asterisk", "*", '*'), ("Pound", "#", '#')];

    /// <summary>Every system with a known BizHawk layout (the NES has its own code in Movie.Bk2.cs).</summary>
    public static readonly IReadOnlyList<Bk2Platform> All =
    [
        new("snes", "SNES", "BSNESv115+", [], 2, SnesPad, [Reset(), Power()]),
        new("md", "GEN", "Genplus-gx", [], 2, GenPad, [Power(), Reset()], note: "6-button pads"),
        new("32x", "GEN", "PicoDrive", ["Is32X 1"], 2, GenPad, [Power(), Reset()]),
        new("segacd", "GEN", "Genplus-gx", ["IsSegaCDMode 1"], 2, GenPad, [Power(), Reset(), Unused("Previous Disk"), Unused("Next Disk")],
            note: "disc changes are not carried"),
        new("gb", "GB", "Gambatte", [], 1, GbPad, [Power()], oneGroup: true, note: "no reset column"),
        new("gbc", "GB", "Gambatte", ["IsCGBMode 1"], 1, GbPad, [Power()], oneGroup: true, note: "no reset column"),
        new("gba", "GBA", "mGBA", [], 1, GbaPad, [Power()], oneGroup: true, leadingAnalog: ["Tilt X", "Tilt Y", "Tilt Z", "Light Sensor"],
            note: "no reset column; tilt and light sensor written as 0"),
        new("sms", "SMS", "SMSHawk", [], 2, SmsPad, [Reset(), Pad1("Pause", "Pause", 'p')], note: "no power column; the Light Phaser is not carried"),
        new("gg", "GG", "SMSHawk", ["IsGGMode 1"], 1, GgPad, [Reset()], note: "no power column"),
        new("sg1000", "SG", "SMSHawk", ["IsSGMode 1"], 2, SmsPad, [Reset(), Pad1("Pause", "Pause", 'p')], note: "no power column"),
        new("pce", "PCE", "TurboNyma", [], 5, PcePad, [Power(), Reset()], note: "pads 2-5 only with the multitap; Turbo I / II are not carried"),
        new("sgx", "SGX", "TurboNyma", [], 5, PcePad, [Power(), Reset()], note: "Platform and core names unverified (no published SuperGrafx movie of this core)"),
        new("pcecd", "PCECD", "TurboNyma", [], 5, PcePad,
            [new("Disk Index", '.', Bk2KeyKind.Analog), Power(), Reset(), Unused("Open Tray"), Unused("Close Tray")], note: "disc changes are not carried"),
        new("vb", "VB", "Virtual Boyee", [], 1, VbPad, [Power(), Reset()],
            trailing: [["P2 Battery Voltage: Set Normal", "P2 Battery Voltage: Set Low"]]),
        new("atari.2600", "A26", "Atari2600Hawk", [], 2, A26Pad,
            [Pad1("Reset", "Reset", 'r'), Pad1("Select", "Select", 's'), Power(), Unused("Toggle Left Difficulty"), Unused("Toggle Right Difficulty")],
            note: "the difficulty switches are not carried (menu commands here); joysticks only"),
        new("atari.7800", "A78", "A7800Hawk", [], 2, A78Pad,
            [Power(), Pad1("Reset", "Reset", 'r'), Pad1("Select", "Select", 's'), Unused("BW"), Unused("Toggle Left Difficulty"),
             Unused("Toggle Right Difficulty"), Pad1("Pause", "Pause", 'p')], note: "Pro-Line joysticks; the switches other than Reset, Select and Pause are not carried"),
        new("atari.lynx", "Lynx", "Handy", [], 1, LynxPad, [Power()], oneGroup: true, note: "no reset column"),
        new("atari.jaguar", "Jaguar", "Virtual Jaguar", [], 2, JaguarPad, [Power()], note: "no reset column"),
    ];

    /// <summary>The layout of <paramref name="system"/>, or null when BizHawk's names for it are not known here.</summary>
    public static Bk2Platform? For(ConsoleSystem system)
    {
        string id = Platforms.IdOf(system);
        foreach (var p in All) if (p.SystemId == id) return p;
        return null;
    }

    /// <summary>The system a BizHawk header describes: its Platform and marks ("Is32X 1"); null when none here matches.</summary>
    public static Bk2Platform? FromHeader(string platform, IReadOnlyDictionary<string, string> header)
    {
        ArgumentNullException.ThrowIfNull(header);
        Bk2Platform? best = null;
        foreach (var p in All)
        {
            if (!p.Platform.Equals(platform, StringComparison.OrdinalIgnoreCase)) continue;
            bool marks = p.Marks.All(m => header.TryGetValue(m[..m.IndexOf(' ')].ToLowerInvariant(), out var v) && IsTrue(v));
            if (!marks) continue;
            if (best == null || p.Marks.Count > best.Marks.Count) best = p;
        }
        // older SG-1000 movies say Platform SMS with IsSGMode 1
        if (platform.Equals("SMS", StringComparison.OrdinalIgnoreCase) && header.TryGetValue("issgmode", out var sg) && IsTrue(sg)) best = All.First(p => p.SystemId == "sg1000");
        if (platform.Equals("SMS", StringComparison.OrdinalIgnoreCase) && header.TryGetValue("isggmode", out var gg) && IsTrue(gg)) best = All.First(p => p.SystemId == "gg");
        return best;
    }

    static bool IsTrue(string v) => v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The LogKey groups written for <paramref name="ports"/> controllers (1..<see cref="MaxPorts"/>).</summary>
    public List<List<Bk2Key>> Groups(int ports)
    {
        ports = Math.Clamp(ports, 1, MaxPorts);
        var groups = new List<List<Bk2Key>>();
        if (OneGroup)
        {
            var g = new List<Bk2Key>();
            foreach (var a in LeadingAnalog) g.Add(new Bk2Key(a, '.', Bk2KeyKind.Analog));
            foreach (var (biz, ours, m) in PadButtons) g.Add(ours.Length == 0 ? Unused(biz, m) : new Bk2Key(biz, m, Bk2KeyKind.Button, 0, ours));
            g.AddRange(ConsoleKeys);
            groups.Add(g);
            return groups;
        }
        if (ConsoleKeys.Count > 0) groups.Add([.. ConsoleKeys]);
        for (int p = 0; p < ports; p++)
        {
            var g = new List<Bk2Key>();
            foreach (var (biz, ours, m) in PadButtons)
            {
                string name = "P" + (p + 1) + " " + biz;
                g.Add(ours.Length == 0 ? Unused(name, m) : new Bk2Key(name, m, Bk2KeyKind.Button, p, ours));
            }
            groups.Add(g);
        }
        foreach (var t in TrailingGroups) groups.Add([.. t.Select(n => Unused(n))]);
        return groups;
    }

    /// <summary>Every key this system's logs may have, by LogKey name (any number of controllers).</summary>
    public Dictionary<string, Bk2Key> KeysByName()
    {
        var d = new Dictionary<string, Bk2Key>(StringComparer.Ordinal);
        foreach (var g in Groups(MaxPorts)) foreach (var k in g) d.TryAdd(k.Name, k);
        return d;
    }

    // ------------------------------------------------------------------ rows

    /// <summary>The bit of <paramref name="k"/>'s button in its port's mask, or 0 when the layout has no such button.</summary>
    public static uint BitOf(InputLayout layout, Bk2Key k)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(k);
        if (k.Kind != Bk2KeyKind.Button || (uint)k.Port >= (uint)layout.Ports.Count) return 0;
        var names = layout.Ports[k.Port].Buttons;
        for (int i = 0; i < names.Count; i++) if (names[i] == k.Button) return 1u << i;
        return 0;
    }

    /// <summary>Whether <paramref name="k"/> is pressed / set in a frame.</summary>
    public static bool IsSet(InputLayout layout, in InputFrame f, Bk2Key k)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(k);
        return k.Kind switch
        {
            Bk2KeyKind.Reset => (f[layout.FlagsOffset] & layout.ResetFlag) != 0,
            Bk2KeyKind.Power => (f[layout.FlagsOffset] & layout.PowerFlag) != 0,
            Bk2KeyKind.Button => (layout.GetButtons(f, k.Port) & BitOf(layout, k)) != 0,
            _ => false,
        };
    }

    /// <summary>Sets or clears <paramref name="k"/> in a frame (nothing for unused and analog columns).</summary>
    public static void Set(InputLayout layout, ref InputFrame f, Bk2Key k, bool on)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(k);
        switch (k.Kind)
        {
            case Bk2KeyKind.Reset: f[layout.FlagsOffset] = (byte)(on ? f[layout.FlagsOffset] | layout.ResetFlag : f[layout.FlagsOffset] & ~layout.ResetFlag); break;
            case Bk2KeyKind.Power: f[layout.FlagsOffset] = (byte)(on ? f[layout.FlagsOffset] | layout.PowerFlag : f[layout.FlagsOffset] & ~layout.PowerFlag); break;
            case Bk2KeyKind.Button:
            {
                uint bit = BitOf(layout, k);
                if (bit == 0) return;
                uint b = layout.GetButtons(f, k.Port);
                layout.SetButtons(ref f, k.Port, on ? b | bit : b & ~bit);
                break;
            }
        }
    }

    /// <summary>One Input Log row: "|" + each group's characters + "|" ('.' released; analog columns "    0,").</summary>
    public static string Row(InputLayout layout, in InputFrame f, List<List<Bk2Key>> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var sb = new StringBuilder(64);
        sb.Append('|');
        foreach (var g in groups)
        {
            foreach (var k in g)
            {
                if (k.Kind == Bk2KeyKind.Analog) sb.Append("    0,");
                else sb.Append(IsSet(layout, f, k) ? k.Mnemonic : '.');
            }
            sb.Append('|');
        }
        return sb.ToString();
    }

    /// <summary>Reads one Input Log row by <paramref name="groups"/> (the LogKey's, or the default ones); keys without a meaning
    /// here are listed in <paramref name="ignored"/> when pressed. False for a line that is not a row.</summary>
    public static bool TryParseRow(InputLayout layout, string line, List<List<Bk2Key>> groups, out InputFrame f, ISet<string>? ignored = null)
    {
        ArgumentNullException.ThrowIfNull(groups);
        f = default;
        line = (line ?? "").Trim();
        if (line.Length < 2 || line[0] != '|') return false;
        var cols = line.Split('|');
        for (int gi = 0; gi < groups.Count && gi + 1 < cols.Length; gi++)
        {
            var g = groups[gi]; var c = cols[gi + 1];
            int pos = 0;
            foreach (var k in g)
            {
                if (pos >= c.Length) break;
                // an analog value: digits / spaces / a sign up to a comma (the key's kind, or one not known here that looks like it)
                int comma = c.IndexOf(',', pos);
                bool analog = k.Kind == Bk2KeyKind.Analog || (k.Kind == Bk2KeyKind.Unused && comma > pos && comma - pos <= 8
                    && c.AsSpan(pos, comma - pos).IndexOfAnyExcept(" -0123456789") < 0);
                if (analog)
                {
                    pos = comma >= 0 ? comma + 1 : c.Length;
                    continue;
                }
                char ch = c[pos++];
                if (ch == '.' || ch == ' ') continue;
                if (k.Kind is Bk2KeyKind.Unused || (k.Kind == Bk2KeyKind.Button && BitOf(layout, k) == 0)) { ignored?.Add("input \"" + k.Name + "\""); continue; }
                Set(layout, ref f, k, true);
            }
        }
        return true;
    }

    /// <summary>The LogKey line for <paramref name="groups"/> ("LogKey:#Reset|Power|#P1 Up|...").</summary>
    public static string LogKey(List<List<Bk2Key>> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var sb = new StringBuilder("LogKey:");
        foreach (var g in groups) { sb.Append('#'); foreach (var k in g) sb.Append(k.Name).Append('|'); }
        return sb.ToString();
    }

    /// <summary>The groups a LogKey line names, each key resolved through <see cref="KeysByName"/> (names not known here are
    /// unused columns).</summary>
    public List<List<Bk2Key>> ParseLogKey(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var known = KeysByName();
        var groups = new List<List<Bk2Key>>();
        foreach (var g in line[(line.IndexOf(':') + 1)..].Split('#'))
        {
            var names = g.Split('|').Where(x => x.Length > 0).ToList();
            if (names.Count == 0) continue;
            groups.Add([.. names.Select(n => known.TryGetValue(n, out var k) ? k : Unused(n))]);
        }
        return groups;
    }
}
