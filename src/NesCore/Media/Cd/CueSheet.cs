namespace NesCore.Media;

/// <summary>
/// A parsed cue sheet: the files it names and, per track, its file, type and INDEX / PREGAP / POSTGAP times, before they are laid
/// out on the disc (<see cref="CdImage"/>). Understands FILE (BINARY, MOTOROLA), TRACK (AUDIO, MODE1/2048, MODE1/2352,
/// MODE2/2336, MODE2/2352), INDEX, PREGAP, POSTGAP and FLAGS; REM, CATALOG, TITLE and the other text commands are skipped. Written
/// from the cue sheet format as CDRWIN documented it and as disc dumping tools write it (docs/MEDIA.md).
/// </summary>
public sealed class CueSheet
{
    /// <summary>The largest cue sheet read (a real one is a few kilobytes).</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>A FILE line: the name as written and whether its 16-bit samples are big-endian (MOTOROLA).</summary>
    public sealed record FileEntry(string Name, bool BigEndian);

    /// <summary>A TRACK and what follows it: times in frames from the start of its file.</summary>
    public sealed class TrackEntry
    {
        public int File { get; init; }
        public int Number { get; init; }
        public CdTrackType Type { get; init; }
        public int SectorSize { get; init; }
        public int? Index0 { get; set; }
        public int? Index1 { get; set; }
        public int Pregap { get; set; }
        public int Postgap { get; set; }
        public bool PreEmphasis { get; set; }
        public bool CopyPermitted { get; set; }
        public bool FourChannel { get; set; }
    }

    public IReadOnlyList<FileEntry> Files => _files;
    public IReadOnlyList<TrackEntry> Tracks => _tracks;
    readonly List<FileEntry> _files = [];
    readonly List<TrackEntry> _tracks = [];

    /// <summary>Parses a cue sheet's text. Throws <see cref="InvalidDataException"/> with a message for the user when it is not
    /// one this reader can lay out (no tracks, a track type it does not know, a WAVE file, tracks out of order).</summary>
    public static CueSheet Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var cue = new CueSheet();
        int lineNo = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            string line = raw.Trim().TrimEnd('\r');
            if (line.Length == 0) continue;
            var words = Words(line);
            if (words.Count == 0) continue;
            try { cue.Line(words); }
            catch (FormatException e) { throw new InvalidDataException($"Cue sheet line {lineNo}: {e.Message}", e); }
        }
        if (cue._tracks.Count == 0)
            throw new InvalidDataException(string.IsNullOrWhiteSpace(text) ? "The cue sheet is empty." : "The cue sheet names no tracks.");
        foreach (var t in cue._tracks)
            if (t.Index1 == null) throw new InvalidDataException($"Track {t.Number} of the cue sheet has no INDEX 01.");
        for (int i = 1; i < cue._tracks.Count; i++)
            if (cue._tracks[i].Number <= cue._tracks[i - 1].Number) throw new InvalidDataException("The cue sheet's tracks are out of order.");
        return cue;
    }

    void Line(List<string> w)
    {
        string cmd = w[0].ToUpperInvariant();
        switch (cmd)
        {
            case "FILE":
                {
                    if (w.Count < 2) throw new FormatException("FILE without a name");
                    string type = w.Count >= 3 ? w[^1].ToUpperInvariant() : "BINARY";
                    if (type is "WAVE" or "MP3" or "AIFF" or "FLAC" or "OGG")
                        throw new FormatException($"{w[1]}: {type} files are not supported, only raw BINARY / MOTOROLA track files");
                    if (_files.Count >= 100) throw new FormatException("too many files");
                    _files.Add(new FileEntry(w[1], type == "MOTOROLA"));
                    break;
                }
            case "TRACK":
                {
                    if (_files.Count == 0) throw new FormatException("TRACK before any FILE");
                    if (w.Count < 3 || !int.TryParse(w[1], out int n) || n is < 1 or > 99) throw new FormatException("bad TRACK number");
                    var (type, size) = w[2].ToUpperInvariant() switch
                    {
                        "AUDIO" => (CdTrackType.Audio, 2352),
                        "MODE1/2048" => (CdTrackType.Mode1, 2048),
                        "MODE1/2352" => (CdTrackType.Mode1, 2352),
                        "MODE2/2336" => (CdTrackType.Mode2, 2336),
                        "MODE2/2352" => (CdTrackType.Mode2, 2352),
                        _ => throw new FormatException($"track type {w[2]} is not supported"),
                    };
                    _tracks.Add(new TrackEntry { File = _files.Count - 1, Number = n, Type = type, SectorSize = size });
                    break;
                }
            case "INDEX":
                {
                    if (_tracks.Count == 0) throw new FormatException("INDEX before any TRACK");
                    if (w.Count < 3 || !int.TryParse(w[1], out int i)) throw new FormatException("bad INDEX");
                    int at = Msf.ParseFrames(w[2]);
                    var t = _tracks[^1];
                    if (i == 0) t.Index0 = at;
                    else if (i == 1) t.Index1 = at; // higher indexes subdivide a track; the drive only reports them
                    break;
                }
            case "PREGAP":
                if (_tracks.Count == 0 || w.Count < 2) throw new FormatException("PREGAP before any TRACK");
                _tracks[^1].Pregap = Msf.ParseFrames(w[1]);
                break;
            case "POSTGAP":
                if (_tracks.Count == 0 || w.Count < 2) throw new FormatException("POSTGAP before any TRACK");
                _tracks[^1].Postgap = Msf.ParseFrames(w[1]);
                break;
            case "FLAGS":
                if (_tracks.Count == 0) throw new FormatException("FLAGS before any TRACK");
                foreach (var f in w.Skip(1))
                    switch (f.ToUpperInvariant())
                    {
                        case "PRE": _tracks[^1].PreEmphasis = true; break;
                        case "DCP": _tracks[^1].CopyPermitted = true; break;
                        case "4CH": _tracks[^1].FourChannel = true; break;
                    }
                break;
            default:
                break; // REM, CATALOG, CDTEXTFILE, TITLE, PERFORMER, SONGWRITER, ISRC: text only
        }
    }

    /// <summary>The words of a line; a quoted word may hold spaces.</summary>
    static List<string> Words(string line)
    {
        var list = new List<string>();
        int i = 0;
        while (i < line.Length)
        {
            while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
            if (i >= line.Length) break;
            if (line[i] == '"')
            {
                int end = line.IndexOf('"', i + 1);
                if (end < 0) end = line.Length;
                list.Add(line[(i + 1)..end]);
                i = end + 1;
            }
            else
            {
                int start = i;
                while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
                list.Add(line[start..i]);
            }
        }
        return list;
    }
}
