using System.Globalization;
using System.Text.RegularExpressions;

namespace DocDiagrams;

enum NodeType { Box, Group, Bus }

/// <summary>A box, a titled group of rows, or a bus bar.</summary>
sealed class Node
{
    public required string Id;
    public NodeType Type;
    public string Title = "";
    public readonly List<string> Details = [];
    public string Kind = "plain";
    public bool Shared;
    public float FixedWidth;
    public readonly List<Row> Rows = [];
    public int Line;
    /// <summary>The group (or the diagram's root) the node sits in.</summary>
    public Node? Parent;
    // layout (pixels)
    public float X, Y, W, H;
    public List<string> TitleLines = [];
    public List<(string Text, bool Mono)> DetailLines = [];
    public float Right => X + W;
    public float Bottom => Y + H;
}

sealed class Row
{
    public readonly List<Node> Items = [];
    public bool Fill;
    public float Y, H;
}

sealed class Edge
{
    public required string From, To;
    public string? Label;
    public bool HeadTo = true, HeadFrom, Dashed;
    public string Kind = "plain";
    public int Line;
    public List<(float X, float Y)> Points = [];
    public (float X, float Y, float W, float H)? LabelBox;
}

/// <summary>A matrix: rows of named items, a column per feature, a mark in each cell.</summary>
sealed class Table
{
    public readonly List<string> Columns = [];
    public string Corner = "";
    /// <summary>A row, or a section band when Cells is null.</summary>
    public readonly List<(string Name, string[]? Cells)> Rows = [];
}

/// <summary>
/// One diagram, read from a text file in docs/site/diagrams. The format (one statement per line, '#' starts a comment):
/// <code>
/// title: How a frame is made
/// subtitle: one line under the title
/// source: src/NesCore/RunAhead.cs, ...         (repeatable; printed under the diagram)
/// legend cpu: Processors                          (the legend's word for a kind; kinds used get a legend entry)
/// legend dashed: what a dashed arrow means
/// gap: 28 44                                      (pixels between boxes in a row, between rows)
/// row [fill]                                      (a new row of the current container; fill stretches it to the width)
/// id: Title | detail | `mono` detail {kind shared w=160}   (a detail's leading `code` spans are set in the code font, the words after them on lines of their own)
/// group id: Title {kind}   ... end                (a framed group with its own rows)
/// bus id: Title {kind}                            (a bar across the container)
/// a -> b: label {kind dashed}                     (also &lt;-&gt;, &lt;-, --, ..&gt;, &lt;..&gt;, ..)
/// table ... end                                   (a matrix instead of boxes: columns: A | B, corner: text,
///                                                  section: Title, r: Name | y | p | - | text)
/// </code>
/// Kinds: cpu, video, sound, memory, cart, media, io, bios, front, host, service, iface, core, plugin, plain.
/// </summary>
sealed partial class Diagram
{
    public required string Name;
    public string Title = "", Subtitle = "";
    public readonly List<string> Sources = [];
    public readonly Dictionary<string, string> Legend = new(StringComparer.Ordinal);
    public readonly Node Root = new() { Id = "", Type = NodeType.Group };
    public readonly List<Edge> Edges = [];
    public Table? Table;
    public float GapX = 28, GapY = 46;
    public readonly Dictionary<string, Node> Nodes = new(StringComparer.Ordinal);

    public static readonly string[] Kinds =
        ["cpu", "video", "sound", "memory", "cart", "media", "io", "bios", "front", "host", "service", "iface", "core", "plugin", "plain"];

    [GeneratedRegex(@"^([A-Za-z0-9_.]+)\s*(<\.\.>|<->|->|<-|--|\.\.>|\.\.)\s*([A-Za-z0-9_.]+)\s*(?::\s*(.*?))?\s*(\{[^}]*\})?\s*$")]
    private static partial Regex EdgeRx();
    [GeneratedRegex(@"^(group|bus)\s+([A-Za-z0-9_.]+)\s*:\s*(.*?)\s*(\{[^}]*\})?\s*$")]
    private static partial Regex ContainerRx();
    [GeneratedRegex(@"^([A-Za-z0-9_.]+)\s*:\s*(.*?)\s*(\{[^}]*\})?\s*$")]
    private static partial Regex BoxRx();

    public static Diagram Parse(string name, string text)
    {
        var d = new Diagram { Name = name };
        var stack = new Stack<Node>();
        stack.Push(d.Root);
        Row? row = null;
        var rowOf = new Stack<Row?>();
        int ln = 0;
        bool inTable = false;
        foreach (var raw in text.Split('\n'))
        {
            ln++;
            string line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (inTable)
            {
                if (line == "end") { inTable = false; continue; }
                var t = d.Table!;
                if (line.StartsWith("columns:", StringComparison.Ordinal)) t.Columns.AddRange(Cells(line[8..]));
                else if (line.StartsWith("corner:", StringComparison.Ordinal)) t.Corner = line[7..].Trim();
                else if (line.StartsWith("section:", StringComparison.Ordinal)) t.Rows.Add((line[8..].Trim(), null));
                else if (line.StartsWith("r:", StringComparison.Ordinal))
                {
                    var cells = Cells(line[2..]);
                    if (cells.Length != t.Columns.Count + 1)
                        throw Bad(name, ln, $"the row has {cells.Length - 1} cells for {t.Columns.Count} columns");
                    t.Rows.Add((cells[0], cells[1..]));
                }
                else throw Bad(name, ln, "a table line is columns:, corner:, section: or r:");
                continue;
            }
            if (line == "table") { d.Table = new Table(); inTable = true; continue; }
            if (TryKey(line, "title", out var v)) { d.Title = v; continue; }
            if (TryKey(line, "subtitle", out v)) { d.Subtitle = v; continue; }
            if (TryKey(line, "source", out v)) { d.Sources.Add(v); continue; }
            if (line.StartsWith("legend ", StringComparison.Ordinal))
            {
                int c = line.IndexOf(':', StringComparison.Ordinal);
                if (c < 0) throw Bad(name, ln, "legend <kind>: text");
                d.Legend[line[7..c].Trim()] = line[(c + 1)..].Trim();
                continue;
            }
            if (TryKey(line, "gap", out v))
            {
                var p = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                d.GapX = float.Parse(p[0], CultureInfo.InvariantCulture);
                if (p.Length > 1) d.GapY = float.Parse(p[1], CultureInfo.InvariantCulture);
                continue;
            }
            if (line == "row" || line.StartsWith("row ", StringComparison.Ordinal))
            {
                row = new Row { Fill = line.Contains("fill", StringComparison.Ordinal) };
                stack.Peek().Rows.Add(row);
                continue;
            }
            if (line == "end")
            {
                if (stack.Count == 1) throw Bad(name, ln, "end without a group");
                stack.Pop();
                row = rowOf.Pop();
                continue;
            }
            var m = EdgeRx().Match(line);
            if (m.Success)
            {
                string op = m.Groups[2].Value;
                var e = new Edge
                {
                    From = m.Groups[1].Value, To = m.Groups[3].Value, Line = ln,
                    Label = m.Groups[4].Success && m.Groups[4].Value.Length > 0 ? m.Groups[4].Value : null,
                    HeadTo = op is "->" or "<->" or "..>" or "<..>", HeadFrom = op is "<-" or "<->" or "<..>",
                    Dashed = op.StartsWith("<..", StringComparison.Ordinal) || op.StartsWith("..", StringComparison.Ordinal),
                };
                foreach (var o in Options(m.Groups[5].Value))
                {
                    if (o == "dashed") e.Dashed = true;
                    else if (Kinds.Contains(o)) e.Kind = o;
                    else throw Bad(name, ln, "unknown arrow option " + o);
                }
                d.Edges.Add(e);
                continue;
            }
            m = ContainerRx().Match(line);
            Node n;
            string opts;
            if (m.Success)
            {
                n = new Node { Id = m.Groups[2].Value, Type = m.Groups[1].Value == "group" ? NodeType.Group : NodeType.Bus, Line = ln, Title = m.Groups[3].Value };
                opts = m.Groups[4].Value;
            }
            else
            {
                m = BoxRx().Match(line);
                if (!m.Success) throw Bad(name, ln, "not a statement: " + line);
                var parts = m.Groups[2].Value.Split('|').Select(s => s.Trim()).ToArray();
                n = new Node { Id = m.Groups[1].Value, Type = NodeType.Box, Line = ln, Title = parts[0] };
                n.Details.AddRange(parts.Skip(1).Where(s => s.Length > 0));
                opts = m.Groups[3].Value;
            }
            foreach (var o in Options(opts))
            {
                if (o == "shared") n.Shared = true;
                else if (o.StartsWith("w=", StringComparison.Ordinal)) n.FixedWidth = float.Parse(o[2..], CultureInfo.InvariantCulture);
                else if (Kinds.Contains(o)) n.Kind = o;
                else throw Bad(name, ln, "unknown box option " + o);
            }
            if (!d.Nodes.TryAdd(n.Id, n)) throw Bad(name, ln, "a second box called " + n.Id);
            n.Parent = stack.Peek();
            if (row == null) { row = new Row(); stack.Peek().Rows.Add(row); }
            row.Items.Add(n);
            if (n.Type == NodeType.Group) { stack.Push(n); rowOf.Push(row); row = null; }
        }
        if (inTable) throw Bad(name, ln, "table without end");
        if (stack.Count != 1) throw Bad(name, ln, "group without end: " + stack.Peek().Id);
        foreach (var e in d.Edges)
            foreach (var id in new[] { e.From, e.To })
                if (!d.Nodes.ContainsKey(id)) throw Bad(name, e.Line, "no box called " + id);
        if (d.Title.Length == 0) throw Bad(name, 1, "no title:");
        if (d.Sources.Count == 0) throw Bad(name, 1, "no source: (every diagram names the code it was drawn from)");
        return d;
    }

    static bool TryKey(string line, string key, out string value)
    {
        value = "";
        if (!line.StartsWith(key + ":", StringComparison.Ordinal)) return false;
        value = line[(key.Length + 1)..].Trim();
        return true;
    }

    static string[] Cells(string s) => s.Split('|').Select(c => c.Trim()).ToArray();

    static IEnumerable<string> Options(string braces) =>
        braces.Length < 2 ? [] : braces[1..^1].Split(' ', StringSplitOptions.RemoveEmptyEntries);

    static InvalidDataException Bad(string name, int line, string why) => new($"{name}.txt line {line}: {why}");

    /// <summary>True when the node is the group or inside it, at any depth.</summary>
    public static bool Within(Node n, Node group)
    {
        for (Node? p = n; p != null; p = p.Parent) if (p == group) return true;
        return false;
    }

    /// <summary>Every box, group and bus, depth first.</summary>
    public IEnumerable<Node> AllNodes()
    {
        var st = new Stack<Node>();
        st.Push(Root);
        while (st.Count > 0)
        {
            var n = st.Pop();
            if (n != Root) yield return n;
            foreach (var r in n.Rows) foreach (var i in r.Items) st.Push(i);
        }
    }
}
