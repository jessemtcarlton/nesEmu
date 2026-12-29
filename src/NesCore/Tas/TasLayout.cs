using System.Text;
using NesCore.Systems;

namespace NesCore.Tas;

/// <summary>One button column of the piano roll: the port, its bit in the port's mask, the short label drawn in the cells and
/// the button's full name.</summary>
public sealed record TasColumn(int Port, uint Mask, string Label, string Name);

/// <summary>The columns of one controller (a "P1" header over its buttons).</summary>
public sealed record TasGroup(string Name, int Port, IReadOnlyList<TasColumn> Columns);

/// <summary>
/// The piano roll's columns for a system, made from the core's <see cref="InputLayout"/>: one group per connected controller
/// with a column per button, in BizHawk's order where <see cref="Bk2Platform"/> knows it (so copied rows are .bk2 rows), else in
/// the layout's order. The NES keeps its UDLRSsBA columns and fm2 rows. Inputs that are not a port's buttons (light guns,
/// paddles, tilt, a keyboard, media changes) are not columns: they are recorded from the live input and shown read-only as
/// text in the last column (<see cref="Extras"/>).
/// </summary>
public sealed class TasLayout
{
    /// <summary>The core's layout the frames use.</summary>
    public InputLayout Input { get; }
    /// <summary>The NES (fm2 rows, Four Score pads).</summary>
    public bool IsNes { get; }
    /// <summary>The controllers shown.</summary>
    public IReadOnlyList<TasGroup> Groups { get; }
    /// <summary>Every column, groups one after the other.</summary>
    public IReadOnlyList<TasColumn> Columns { get; }
    /// <summary>The system has inputs that are not columns (see <see cref="Extras"/>): the grid shows a read-only text column.</summary>
    public bool HasExtras { get; }
    /// <summary>A line for the window about what is not a column, or "".</summary>
    public string Note { get; }

    readonly List<List<Bk2Key>>? _rowGroups;
    readonly string[] _devices;

    TasLayout(InputLayout input, bool nes, List<TasGroup> groups, List<List<Bk2Key>>? rowGroups, string[] devices, bool keyboard)
    {
        Input = input; IsNes = nes; Groups = groups; _rowGroups = rowGroups; _devices = devices;
        Columns = [.. groups.SelectMany(g => g.Columns)];
        HasExtras = devices.Length > 0 || keyboard;
        var parts = new List<string>(devices);
        if (keyboard) parts.Add("the keyboard");
        Note = parts.Count == 0 ? "" : string.Join(", ", parts) + ": recorded from live input, shown read-only in the last column";
    }

    const string NesLetters = "UDLRSsBA";
    static readonly byte[] NesBits = [Controller.Up, Controller.Down, Controller.Left, Controller.Right, Controller.Start, Controller.Select, Controller.B, Controller.A];
    static readonly string[] NesNames = ["Up", "Down", "Left", "Right", "Start", "Select", "B", "A"];

    /// <summary>The NES with <paramref name="pads"/> pads (2, or 4 with a Four Score / Famicom adapter).</summary>
    public static TasLayout ForNes(int pads, IConsoleCore? core = null)
    {
        var groups = new List<TasGroup>();
        for (int p = 0; p < pads; p++)
            groups.Add(new TasGroup("P" + (p + 1), p, [.. Enumerable.Range(0, 8).Select(b => new TasColumn(p, NesBits[b], NesLetters[b].ToString(), NesNames[b]))]));
        var input = NesInputLayout.Instance;
        string[] devices = core == null ? [] : [.. input.Devices.Where(d => d != NesInputLayout.Microphone && input.DeviceConnected(core, d))];
        return new TasLayout(input, true, groups, null, devices, false);
    }

    /// <summary>The columns of <paramref name="core"/> (any system) as it is set up now.</summary>
    public static TasLayout For(IConsoleCore core, Movie movie)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(movie);
        if (core is Nes) return ForNes(PadsOf(movie), core);
        var input = core.Input;
        var shown = Enumerable.Range(0, input.Ports.Count).Where(p => input.PortConnected(core, p)).ToList();
        if (shown.Count == 0 && input.Ports.Count > 0) shown.Add(0);
        string[] devices = [.. input.Devices.Where(d => input.DeviceConnected(core, d))];
        return ForLayout(input, core.System, shown, devices);
    }

    /// <summary>The columns of a layout without a running core (tests, an editor not started yet): every port shown.</summary>
    public static TasLayout ForLayout(InputLayout input, ConsoleSystem system, IReadOnlyList<int>? shownPorts = null, string[]? devices = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (system == ConsoleSystem.Nes && input is NesInputLayout) return ForNes(4);
        var shown = shownPorts ?? [.. Enumerable.Range(0, input.Ports.Count)];
        var spec = Bk2Platform.For(system);
        var groups = new List<TasGroup>();
        foreach (int p in shown)
        {
            var port = input.Ports[p];
            var cols = new List<TasColumn>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            uint covered = 0;
            void Add(int bit, char mnemonic)
            {
                uint mask = 1u << bit;
                if ((covered & mask) != 0) return;
                covered |= mask;
                string name = port.Buttons[bit];
                cols.Add(new TasColumn(p, mask, LabelOf(name, mnemonic, used), name));
            }
            if (spec != null)
            {
                // BizHawk's order: the console group's buttons that belong to this port first (the Master System's Pause, the
                // Atari's Reset and Select), then the pad's
                var keys = spec.Groups(Math.Min(spec.MaxPorts, p + 1)).SelectMany(g => g).Where(k => k.Kind == Bk2KeyKind.Button && k.Port == p);
                foreach (var k in keys)
                {
                    int bit = IndexOf(port.Buttons, k.Button);
                    if (bit >= 0) Add(bit, k.Mnemonic);
                }
            }
            for (int b = 0; b < port.Buttons.Count; b++) Add(b, '\0');
            groups.Add(new TasGroup("P" + (p + 1), p, cols));
        }
        List<List<Bk2Key>>? rowGroups = null;
        if (spec != null)
        {
            rowGroups = [.. spec.Groups(Math.Max(1, shown.Count == 0 ? 1 : shown.Max() + 1))];
        }
        return new TasLayout(input, false, groups, rowGroups, devices ?? [], input.Keyboard != null);
    }

    static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++) if (names[i] == name) return i;
        return -1;
    }

    static readonly Dictionary<string, string> KnownLabels = new(StringComparer.Ordinal)
    {
        ["Up"] = "U", ["Down"] = "D", ["Left"] = "L", ["Right"] = "R", ["Start"] = "S", ["Select"] = "s", ["Mode"] = "M", ["Run"] = "Ru",
        ["Fire"] = "F", ["Fire 2"] = "F2", ["Trigger"] = "T", ["Power"] = "P", ["Shake"] = "Sh", ["Space"] = "Sp", ["Return"] = "Rt",
        ["Trigger A"] = "TA", ["Trigger B"] = "TB", ["Game A"] = "GA", ["Game B"] = "GB", ["Time"] = "Ti", ["Alarm"] = "Al", ["Action"] = "Ac",
        ["Turbo I"] = "T1", ["Turbo II"] = "T2", ["Reset"] = "Rs", ["Pause"] = "p", ["Option"] = "O", ["Left button"] = "1", ["Right button"] = "2",
    };

    /// <summary>A short label unique within its group: BizHawk's mnemonic, a known short name, the initials, then more letters.</summary>
    static string LabelOf(string name, char mnemonic, HashSet<string> used)
    {
        var tries = new List<string>();
        if (mnemonic != '\0' && mnemonic != '.') tries.Add(mnemonic.ToString());
        if (KnownLabels.TryGetValue(name, out var k)) tries.Add(k);
        if (name is "L" or "R") tries.Add(name + "T"); // shoulders after a D-pad's L / R (Virtual Boy)
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 1) tries.Add(string.Concat(words.Select(w => w[..1])));
        tries.Add(name.Length <= 2 ? name : name[..2]);
        tries.Add(name.Length <= 3 ? name : name[..3]);
        foreach (var t in tries) if (used.Add(t)) return t;
        for (int i = 2; ; i++) if (used.Add(name[..Math.Min(2, name.Length)] + i)) return name[..Math.Min(2, name.Length)] + i;
    }

    /// <summary>NES pads of a movie: 4 with a Four Score or the Famicom 4-player adapter.</summary>
    public static int PadsOf(Movie movie)
    {
        ArgumentNullException.ThrowIfNull(movie);
        return movie.InputConfig.FourScore || movie.InputConfig.Expansion == ExpansionDevice.Famicom4Player ? 4 : 2;
    }

    // ------------------------------------------------------------------ cells

    /// <summary>The column's button is pressed in a frame.</summary>
    public bool Get(in PortInput f, TasColumn c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (IsNes) return (f[c.Port] & c.Mask) != 0;
        return (Input.GetButtons(f.ToFrame(), c.Port) & c.Mask) != 0;
    }

    /// <summary>Presses or releases buttons <paramref name="mask"/> of <paramref name="port"/> in a frame.</summary>
    public PortInput With(in PortInput f, int port, uint mask, bool on)
    {
        if (IsNes)
        {
            var p = f;
            if ((uint)port < 4) p[port] = (byte)(on ? p[port] | mask : p[port] & ~mask);
            return p;
        }
        if ((uint)port >= (uint)Input.Ports.Count) return f;
        var fr = f.ToFrame();
        uint b = Input.GetButtons(fr, port);
        Input.SetButtons(ref fr, port, on ? b | mask : b & ~mask);
        return PortInput.FromFrame(fr);
    }

    /// <summary>The buttons of <paramref name="port"/> in a frame.</summary>
    public uint Buttons(in PortInput f, int port) =>
        IsNes ? ((uint)port < 4 ? f[port] : 0u) : (uint)port < (uint)Input.Ports.Count ? Input.GetButtons(f.ToFrame(), port) : 0u;

    /// <summary>The frame with <paramref name="port"/>'s buttons replaced by <paramref name="from"/>'s.</summary>
    public PortInput CopyPort(in PortInput f, in PortInput from, int port)
    {
        if (IsNes) { var p = f; if ((uint)port < 4) p[port] = from[port]; return p; }
        if ((uint)port >= (uint)Input.Ports.Count) return f;
        var fr = f.ToFrame();
        Input.SetButtons(ref fr, port, Input.GetButtons(from.ToFrame(), port));
        return PortInput.FromFrame(fr);
    }

    /// <summary>The reset / power command of a frame: "P", "r" or "".</summary>
    public string Command(in PortInput f)
    {
        if (IsNes) return f.Has(PortInput.FlagPower) ? "P" : f.Has(PortInput.FlagReset) ? "r" : "";
        var fr = f.ToFrame();
        byte flags = fr[Input.FlagsOffset];
        return (flags & Input.PowerFlag) != 0 ? "P" : (flags & Input.ResetFlag) != 0 ? "r" : "";
    }

    /// <summary>The frame has a soft reset requested.</summary>
    public bool HasReset(in PortInput f) => IsNes ? f.Has(PortInput.FlagReset) : (f.ToFrame()[Input.FlagsOffset] & Input.ResetFlag) != 0;

    /// <summary>Sets or clears the reset (or with <paramref name="power"/> the power) request of a frame.</summary>
    public PortInput WithCommand(in PortInput f, bool power, bool on)
    {
        if (IsNes) { var p = f; p.Set(power ? PortInput.FlagPower : PortInput.FlagReset, on); return p; }
        var fr = f.ToFrame();
        byte bit = power ? Input.PowerFlag : Input.ResetFlag;
        fr[Input.FlagsOffset] = (byte)(on ? fr[Input.FlagsOffset] | bit : fr[Input.FlagsOffset] & ~bit);
        return PortInput.FromFrame(fr);
    }

    /// <summary>The flag bits that are commands (reset, power) rather than devices.</summary>
    public byte CommandFlags => IsNes ? (byte)(PortInput.FlagReset | PortInput.FlagPower) : (byte)(Input.ResetFlag | Input.PowerFlag);

    /// <summary>Read-only text for the inputs that are not columns: the devices' values, the held keys, a media change.</summary>
    public string Extras(in PortInput p)
    {
        if (!HasExtras) return "";
        var f = p.ToFrame();
        var sb = new StringBuilder();
        foreach (var d in _devices)
        {
            var parts = new List<string>();
            foreach (var c in Input.Controls)
            {
                if (c.Device != d) continue;
                if (c.Kind == InputControlKind.Axis) parts.Add(c.Name + c.Read(f).ToString(System.Globalization.CultureInfo.InvariantCulture));
                else if (c.Read(f) != 0) parts.Add(c.Name);
            }
            if (parts.Count > 0) { if (sb.Length > 0) sb.Append("  "); sb.Append(d).Append(' ').Append(string.Join(' ', parts)); }
        }
        if (Input.Keyboard is { } kb && kb.AnyDown(f))
        {
            if (sb.Length > 0) sb.Append("  ");
            sb.Append("Keys");
            foreach (var k in kb.Keys) if (kb.IsDown(f, k.Bit)) sb.Append(' ').Append(k.Label.Length > 0 ? k.Label : k.Name);
        }
        if (f[InputFrame.MediaOffset] != 0 || f[InputFrame.MediaOffset + 1] != 0) { if (sb.Length > 0) sb.Append("  "); sb.Append("media change"); }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ clipboard rows

    /// <summary>One frame as a clipboard row: fm2 for the NES ("|0|RLDUTSBA|...|"), a .bk2 Input Log row for systems BizHawk's names
    /// are known for, else "|r.|" + each group's labels.</summary>
    public string Row(in PortInput f)
    {
        if (IsNes) return Movie.Fm2Row(f, Groups.Count) + "|";
        if (_rowGroups != null) return Bk2Platform.Row(Input, f.ToFrame(), _rowGroups);
        var sb = new StringBuilder("|");
        var fr = f.ToFrame();
        sb.Append((fr[Input.FlagsOffset] & Input.ResetFlag) != 0 ? 'r' : '.').Append((fr[Input.FlagsOffset] & Input.PowerFlag) != 0 ? 'P' : '.').Append('|');
        foreach (var g in Groups)
        {
            uint b = Input.GetButtons(fr, g.Port);
            foreach (var c in g.Columns) sb.Append((b & c.Mask) != 0 ? c.Label[0] : '.');
            sb.Append('|');
        }
        return sb.ToString();
    }

    /// <summary>The rows of clipboard text (other lines are skipped): <see cref="Row"/>'s formats; on the NES also bk2 rows.</summary>
    public List<PortInput> ParseRows(string text)
    {
        if (IsNes) return TasEditor.ParseNesRows(text);
        var list = new List<PortInput>();
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length < 3 || line[0] != '|') continue;
            if (_rowGroups != null)
            {
                if (Bk2Platform.TryParseRow(Input, line, _rowGroups, out var f)) list.Add(PortInput.FromFrame(f));
                continue;
            }
            var cols = line.Split('|');
            var fr = new InputFrame();
            if (cols.Length > 1)
            {
                if (cols[1].Length > 0 && cols[1][0] != '.') fr[Input.FlagsOffset] |= Input.ResetFlag;
                if (cols[1].Length > 1 && cols[1][1] != '.') fr[Input.FlagsOffset] |= Input.PowerFlag;
            }
            for (int gi = 0; gi < Groups.Count && gi + 2 < cols.Length; gi++)
            {
                var g = Groups[gi]; var c = cols[gi + 2];
                uint b = 0;
                for (int k = 0; k < g.Columns.Count && k < c.Length; k++) if (c[k] != '.' && c[k] != ' ') b |= g.Columns[k].Mask;
                Input.SetButtons(ref fr, g.Port, b);
            }
            list.Add(PortInput.FromFrame(fr));
        }
        return list;
    }

    /// <summary>The clipboard format, for the "no rows" message.</summary>
    public string RowExample => IsNes ? "fm2 \"|0|RLDUTSBA|…\" or bk2 \"|..|UDLRSsBA|…\"" : _rowGroups != null ? "bk2 \"" + Row(default)[..Math.Min(24, Row(default).Length)] + "…\"" : "\"|..|" + string.Concat(Groups.Count > 0 ? Groups[0].Columns.Select(_ => '.') : []) + "|…\"";
}
