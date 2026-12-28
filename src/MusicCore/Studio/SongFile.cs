using System.Globalization;
using System.Text;

namespace MusicCore.Studio;

/// <summary>
/// The studio's song file (".brsong", BeamRacer's own; UTF-8 text, one item a line, so a song can be read and changed by hand):
/// <code>
/// BeamRacer song 1
/// title My song
/// author Me
/// tick 60
/// speed 6
/// rows 64
/// loop 0
/// chip 2a03 variant=1 clock=0 volume=1 pan=0 mute=0 trackmute=0,0,0,0 trackvolume=1,1,1,1
/// instrument 2a03 name=Lead duty=2 env=15,12,10 arp=0,4,7 wave=0,8,...
/// order 0 1 0
/// pattern 64
/// C-4 00 F ... | --- .. . ... | ...
/// </code>
/// Instruments and patterns are numbered in file order; each pattern line holds one row, its cells (as <see cref="Cell.ToString"/>)
/// split by "|". Lines starting with "#" are comments.
/// </summary>
public static class SongFile
{
    const string Magic = "BeamRacer song 1";
    /// <summary>The largest song file read (8 MB).</summary>
    public const int MaxBytes = 8 << 20;

    /// <summary>The song as file text.</summary>
    public static string Write(Song song)
    {
        ArgumentNullException.ThrowIfNull(song);
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.AppendLine(Magic);
        sb.AppendLine("title " + OneLine(song.Title));
        sb.AppendLine("author " + OneLine(song.Author));
        sb.AppendLine("tick " + song.TickHz.ToString("R", ci));
        sb.AppendLine("speed " + song.Speed.ToString(ci));
        sb.AppendLine("rows " + song.RowsPerPattern.ToString(ci));
        sb.AppendLine("loop " + song.LoopOrder.ToString(ci));
        foreach (var c in song.Chips)
            sb.AppendLine(string.Create(ci, $"chip {SoundChips.Code(c.Kind)} variant={c.Variant} clock={c.ClockHz:R} volume={c.Volume:R} pan={c.Pan:R} mute={(c.Muted ? 1 : 0)} trackmute={string.Join(",", c.TrackMuted.Select(m => m ? "1" : "0"))} trackvolume={string.Join(",", c.TrackVolume.Select(v => v.ToString("R", ci)))}"));
        foreach (var i in song.Instruments)
        {
            sb.Append("instrument ").Append(SoundChips.Code(i.Kind)).Append(" name=").Append(Escape(i.Name));
            foreach (var (k, v) in i.Params) sb.Append(' ').Append(k).Append('=').Append(v.ToString(ci));
            if (i.Envelope.Count > 0) sb.Append(" env=").Append(string.Join(",", i.Envelope));
            if (i.Arpeggio.Count > 0) sb.Append(" arp=").Append(string.Join(",", i.Arpeggio));
            sb.Append(" wave=").Append(string.Join(",", i.Wave));
            sb.AppendLine();
        }
        sb.AppendLine("order " + string.Join(" ", song.Order));
        foreach (var p in song.Patterns)
        {
            sb.AppendLine("pattern " + p.Rows.ToString(ci));
            for (int r = 0; r < p.Rows; r++)
            {
                for (int t = 0; t < p.Tracks; t++)
                {
                    if (t > 0) sb.Append(" | ");
                    sb.Append(p[t, r].ToString());
                }
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    static string OneLine(string s) => s.Replace('\r', ' ').Replace('\n', ' ');
    static string Escape(string s) => OneLine(s).Replace("%", "%25", StringComparison.Ordinal).Replace(" ", "%20", StringComparison.Ordinal);
    static string Unescape(string s) => s.Replace("%20", " ", StringComparison.Ordinal).Replace("%25", "%", StringComparison.Ordinal);

    /// <summary>Reads a song file. Refuses a damaged one with <see cref="InvalidDataException"/> naming the line.</summary>
    public static Song Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxBytes) throw new InvalidDataException($"The song file is larger than {MaxBytes >> 20} MB.");
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length == 0 || lines[0].Trim() != Magic) throw new InvalidDataException("Not a BeamRacer song file.");
        var song = new Song();
        var ci = CultureInfo.InvariantCulture;
        Pattern? pattern = null;
        int row = 0;
        for (int n = 1; n < lines.Length; n++)
        {
            string line = lines[n].TrimEnd();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            try
            {
                if (pattern != null && row < pattern.Rows)
                {
                    var cells = line.Split('|');
                    if (cells.Length != pattern.Tracks) throw new FormatException($"the row has {cells.Length} cells; the song has {pattern.Tracks} tracks");
                    for (int t = 0; t < cells.Length; t++) pattern[t, row] = Cell.Parse(cells[t].Trim());
                    row++;
                    continue;
                }
                int sp = line.IndexOf(' ', StringComparison.Ordinal);
                string key = sp < 0 ? line : line[..sp], rest = sp < 0 ? "" : line[(sp + 1)..];
                switch (key)
                {
                    case "title": song.Title = rest; break;
                    case "author": song.Author = rest; break;
                    case "tick":
                        double hz = double.Parse(rest, ci);
                        if (!(hz is >= 1 and <= 1000)) throw new FormatException("the tick rate is not 1-1000 Hz");
                        song.TickHz = hz; break;
                    case "speed": song.Speed = Range(rest, 1, 255, "speed"); break;
                    case "rows": song.RowsPerPattern = Range(rest, 1, Song.MaxRows, "rows"); break;
                    case "loop": song.LoopOrder = Range(rest, 0, Song.MaxOrder - 1, "loop"); break;
                    case "chip": ReadChip(song, rest); break;
                    case "instrument": ReadInstrument(song, rest); break;
                    case "order":
                        foreach (var o in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        {
                            if (song.Order.Count >= Song.MaxOrder) throw new FormatException($"the order has more than {Song.MaxOrder} entries");
                            song.Order.Add(Range(o, 0, Song.MaxPatterns - 1, "order entry"));
                        }
                        break;
                    case "pattern":
                        if (song.Patterns.Count >= Song.MaxPatterns) throw new FormatException($"the song has more than {Song.MaxPatterns} patterns");
                        pattern = song.Patterns[song.AddPattern(Range(rest, 1, Song.MaxRows, "pattern rows"))];
                        row = 0;
                        break;
                    default: throw new FormatException($"'{key}' is not a song file item");
                }
            }
            catch (Exception e) when (e is FormatException or OverflowException or InvalidOperationException)
            {
                throw new InvalidDataException($"Song file line {n + 1}: {e.Message}.", e);
            }
        }
        if (pattern != null && row < pattern.Rows) throw new InvalidDataException($"The song file ends inside pattern {song.Patterns.Count - 1}.");
        if (song.Chips.Count == 0) throw new InvalidDataException("The song file names no chip.");
        if (song.Order.Any(o => o >= song.Patterns.Count)) throw new InvalidDataException("The song's order names a pattern the file does not have.");
        return song;
    }

    static int Range(string s, int min, int max, string what)
    {
        int v = int.Parse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture);
        if (v < min || v > max) throw new FormatException($"{what} {v} is not {min}-{max}");
        return v;
    }

    static Dictionary<string, string> Fields(string rest, out string first)
    {
        var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        first = parts.Length > 0 ? parts[0] : "";
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in parts.Skip(1))
        {
            int eq = p.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) throw new FormatException($"'{p}' is not name=value");
            d[p[..eq]] = p[(eq + 1)..];
        }
        return d;
    }

    static void ReadChip(Song song, string rest)
    {
        var f = Fields(rest, out string code);
        var kind = SoundChips.OfCode(code) ?? throw new FormatException($"'{code}' is not a chip");
        if (song.Patterns.Count > 0) throw new FormatException("chips come before the patterns");
        var ci = CultureInfo.InvariantCulture;
        var c = song.AddChip(kind, f.TryGetValue("variant", out var v) ? Range(v, 0, 255, "variant") : 0);
        if (f.TryGetValue("clock", out var clk)) { double hz = double.Parse(clk, ci); if (!(hz is 0 or (>= 1e5 and <= 1e8))) throw new FormatException("the clock is not 0 or 0.1-100 MHz"); c.ClockHz = hz; }
        if (f.TryGetValue("volume", out var vol)) c.Volume = Math.Clamp(float.Parse(vol, ci), 0, 2);
        if (f.TryGetValue("pan", out var pan)) c.Pan = Math.Clamp(float.Parse(pan, ci), -1, 1);
        if (f.TryGetValue("mute", out var mute)) c.Muted = mute == "1";
        if (f.TryGetValue("trackmute", out var tm))
        {
            var m = tm.Split(',');
            for (int i = 0; i < Math.Min(m.Length, c.Tracks); i++) c.TrackMuted[i] = m[i] == "1";
        }
        if (f.TryGetValue("trackvolume", out var tv))
        {
            var m = tv.Split(',');
            for (int i = 0; i < Math.Min(m.Length, c.Tracks); i++) c.TrackVolume[i] = Math.Clamp(float.Parse(m[i], ci), 0, 1);
        }
    }

    static void ReadInstrument(Song song, string rest)
    {
        if (song.Instruments.Count >= Song.MaxInstruments) throw new FormatException($"the song has more than {Song.MaxInstruments} instruments");
        var f = Fields(rest, out string code);
        var kind = SoundChips.OfCode(code) ?? throw new FormatException($"'{code}' is not a chip");
        var inst = new Instrument { Kind = kind };
        foreach (var (k, v) in f)
        {
            switch (k.ToLowerInvariant())
            {
                case "name": inst.Name = Unescape(v); break;
                case "env": inst.Envelope.AddRange(List(v, 0, 15)); break;
                case "arp": inst.Arpeggio.AddRange(List(v, -48, 48)); break;
                case "wave":
                    var w = List(v, 0, 63);
                    if (w.Count != Instrument.WaveLength) throw new FormatException($"a wave has {Instrument.WaveLength} steps");
                    w.CopyTo(inst.Wave);
                    break;
                default:
                    inst.Params[k] = int.Parse(v, NumberStyles.Integer, CultureInfo.InvariantCulture);
                    break;
            }
        }
        song.Instruments.Add(inst);
    }

    static List<int> List(string v, int min, int max)
    {
        var r = v.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => Range(x, min, max, "value")).ToList();
        if (r.Count > Instrument.MaxSequence) throw new FormatException($"a list has more than {Instrument.MaxSequence} values");
        return r;
    }
}
