using System.Globalization;
using System.Text;
using NesCore.Media;

namespace NesCore.Music;

/// <summary>
/// Music playlists: <c>.m3u</c> files in the extended form chiptune rips use (NEZplug's, described in its in_nez.txt and read by
/// many players), plus plain lines naming music files.
/// <code>
/// # comment
/// Mega Man 2.nsf::NSF,3,Dr. Wily Stage 1,2:10,,5
/// Sonic.vgm
/// </code>
/// An extended line is <c>file::FORMAT,track,title,time,loop,fade,loopcount</c>: the track is 1-based for NSF and 0-based for every
/// other format when written in decimal, and 0-based for all with a "$" (hexadecimal, "$0C"); times are seconds, "m:s" or "h:m:s"
/// (the 0-based decimal rule for VGM, SPC, SID, SAP and GSF, and fractions of a second, are BeamRacer's own choices: unverified)
/// (fractions of a second allowed); the loop is a length, "start-" for where it starts, or "-" for the whole play time; a comma
/// in the title is written "\,". Fields may be left empty. A plain line plays every track of the file.
///
/// The list is text from whoever wrote it, so a file it names is taken only inside the list's own folder, by the rules of
/// <see cref="PathRules.PlaylistFile"/> (the same rules as the disk-set lists' <c>MediaSet.PlaylistFile</c>: no drive, no rooted
/// or network path, no "..", no empty parts; a music file's extension; a regular file, not a link and not reached through one,
/// and not over <see cref="MusicLimits.MaxFileBytes"/>). A line that breaks them is kept with an <see cref="MusicEntry.Error"/>
/// and skipped when played.
/// </summary>
public static class MusicPlaylist
{
    /// <summary>True when a playlist file names music (an extended line, or a plain line with a music extension) rather than disk
    /// images: the apps open such a list in the music player.</summary>
    public static bool IsMusicPlaylist(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length > MusicLimits.MaxPlaylistBytes) return false;
            return IsMusicText(Decode(File.ReadAllBytes(path)));
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>True when the text's first entry line is a music line.</summary>
    public static bool IsMusicText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            int sep = line.IndexOf("::", StringComparison.Ordinal);
            string name = sep >= 0 ? line[..sep] : line;
            return sep >= 0 || MusicFormats.IsMusicName(name);
        }
        return false;
    }

    /// <summary>Reads a playlist file: its entries with their files resolved inside its folder.</summary>
    public static List<MusicEntry> Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new InvalidDataException($"{fi.Name} was not found.");
        if (fi.Length > MusicLimits.MaxPlaylistBytes) throw new InvalidDataException($"{fi.Name} is too large for a playlist ({fi.Length >> 10} KB; at most {MusicLimits.MaxPlaylistBytes >> 10} KB).");
        string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        return Parse(Decode(File.ReadAllBytes(path)), dir);
    }

    /// <summary>The text of a playlist: UTF-8 (with or without a byte order mark), else Windows-1252 as older rips were written
    /// (Latin-1 here: the C1 range differs, and only a few punctuation marks use it).</summary>
    public static string Decode(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var span = data.AsSpan();
        if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF) span = span[3..];
        try { return new UTF8Encoding(false, true).GetString(span); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(span); }
    }

    /// <summary>Parses playlist text; <paramref name="dir"/> is the folder its file names are inside (null: names are not
    /// resolved or checked on disk, for tests and for text that is not a file yet).</summary>
    public static List<MusicEntry> Parse(string text, string? dir)
    {
        ArgumentNullException.ThrowIfNull(text);
        var list = new List<MusicEntry>();
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (list.Count == MusicLimits.MaxPlaylistEntries) throw new InvalidDataException($"The playlist has more than {MusicLimits.MaxPlaylistEntries:N0} entries.");
            if (line.Length > MusicLimits.MaxLineChars) { list.Add(new MusicEntry { Name = line[..64] + "...", Error = "The line is too long." }); continue; }
            var e = ParseLine(line);
            if (dir != null && e.Error == null)
            {
                try { e.Path = ResolveFile(dir, e.Name); }
                catch (InvalidDataException ex) { e.Error = ex.Message; }
            }
            list.Add(e);
        }
        return list;
    }

    /// <summary>One entry line (not resolved on disk).</summary>
    public static MusicEntry ParseLine(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var e = new MusicEntry();
        int sep = line.IndexOf("::", StringComparison.Ordinal);
        if (sep < 0) { e.Name = line; return e; }
        e.Name = line[..sep].Trim();
        var fields = SplitFields(line[(sep + 2)..]);
        e.Format = fields[0].Trim().ToUpperInvariant();
        if (e.Format.Length is 0 or > 8 || !e.Format.All(char.IsAsciiLetterOrDigit)) { e.Error = $"Unknown format \"{fields[0]}\"."; return e; }
        if (fields.Count > 1 && fields[1].Trim().Length > 0)
        {
            if (ParseTrack(fields[1].Trim(), e.Format) is int t) e.Track = t;
            else { e.Error = $"Bad track number \"{fields[1]}\"."; return e; }
        }
        else e.Track = 0;
        if (fields.Count > 2) e.Title = Clip(fields[2].Trim());
        if (fields.Count > 3) e.LengthMs = ParseTime(fields[3]);
        if (fields.Count > 4)
        {
            string loop = fields[4].Trim();
            if (loop == "-") e.LoopWhole = true;
            else if (loop.EndsWith('-')) { e.LoopMs = ParseTime(loop[..^1]); e.LoopIsStart = e.LoopMs >= 0; }
            else e.LoopMs = ParseTime(loop);
        }
        if (fields.Count > 5) e.FadeMs = ParseTime(fields[5]);
        if (fields.Count > 6 && int.TryParse(fields[6].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int lc) && lc is > 0 and <= 255) e.LoopCount = lc;
        return e;
    }

    static string Clip(string s) => s.Length > MusicLimits.MaxTextChars ? s[..MusicLimits.MaxTextChars] : s;

    /// <summary>Splits on commas that are not escaped ("\,"); at most 8 fields (the rest stays in the last).</summary>
    static List<string> SplitFields(string s)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length && s[i + 1] == ',') { sb.Append(','); i++; continue; }
            if (c == ',' && fields.Count < 7) { fields.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }

    /// <summary>A track field: "$hex" (0-based) or decimal (1-based for NSF, else 0-based). Null when it is not a number or is
    /// past <see cref="MusicLimits.MaxTracks"/>.</summary>
    public static int? ParseTrack(string s, string format)
    {
        ArgumentNullException.ThrowIfNull(s);
        int n;
        if (s.StartsWith('$'))
        {
            if (!int.TryParse(s.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out n)) return null;
        }
        else
        {
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return null;
            if (MusicFormats.OneBasedInPlaylists(format)) { if (n == 0) return null; n--; }
        }
        return n is >= 0 and < MusicLimits.MaxTracks ? n : null;
    }

    /// <summary>A time field in ms: "s", "m:s" or "h:m:s", seconds with an optional fraction; -1 for an empty or bad field.</summary>
    public static int ParseTime(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        s = s.Trim();
        if (s.Length == 0 || s.Length > 16) return -1;
        var parts = s.Split(':');
        if (parts.Length > 3) return -1;
        double total = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            bool last = i == parts.Length - 1;
            if (last)
            {
                if (!double.TryParse(parts[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double sec)) return -1;
                total = total * 60 + sec;
            }
            else
            {
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out int v)) return -1;
                total = total * 60 + v;
            }
        }
        double ms = Math.Round(total * 1000);
        return ms > MusicLimits.MaxTrackMs ? MusicLimits.MaxTrackMs : (int)ms;
    }

    /// <summary>A time for a playlist line: "m:ss", "h:mm:ss", with ".mmm" when it is not whole seconds; "" for -1.</summary>
    public static string FormatTime(int ms)
    {
        if (ms < 0) return "";
        int s = ms / 1000, frac = ms % 1000;
        string t = s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
        return frac == 0 ? t : t + "." + frac.ToString("000", CultureInfo.InvariantCulture);
    }

    /// <summary>One extended line for an entry (plain when it has no format: a whole file).</summary>
    public static string FormatLine(MusicEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        string name = e.Name.Length > 0 ? e.Name : Path.GetFileName(e.Path);
        if (e.Track < 0) return name;
        string code = e.Format.Length > 0 ? e.Format : MusicFormats.CodeOfName(name);
        int track = MusicFormats.OneBasedInPlaylists(code) ? e.Track + 1 : e.Track;
        string loop = e.LoopWhole ? "-" : e.LoopMs < 0 ? "" : FormatTime(e.LoopMs) + (e.LoopIsStart ? "-" : "");
        var sb = new StringBuilder();
        sb.Append(name).Append("::").Append(code).Append(',').Append(track.ToString(CultureInfo.InvariantCulture)).Append(',')
          .Append(e.Title.Replace(",", "\\,", StringComparison.Ordinal)).Append(',').Append(FormatTime(e.LengthMs)).Append(',')
          .Append(loop).Append(',').Append(FormatTime(e.FadeMs));
        if (e.LoopCount > 0) sb.Append(',').Append(e.LoopCount.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    /// <summary>The text of a playlist (UTF-8, one entry a line).</summary>
    public static string Format(IEnumerable<MusicEntry> entries, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var sb = new StringBuilder();
        sb.Append("# BeamRacer playlist").Append('\n');
        if (!string.IsNullOrWhiteSpace(title)) sb.Append("# @TITLE ").Append(title.Replace('\n', ' ')).Append('\n');
        foreach (var e in entries) sb.Append(FormatLine(e)).Append('\n');
        return sb.ToString();
    }

    /// <summary>The title a saved playlist gives (its "# @TITLE" line), or null when it has none. A list rewritten by an app keeps it.</summary>
    public static string? TitleOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        const string tag = "# @TITLE ";
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r').Trim();
            if (line.StartsWith(tag, StringComparison.Ordinal)) return line[tag.Length..].Trim();
        }
        return null;
    }

    /// <summary>The name a list saved in <paramref name="dir"/> writes for a music file: its path relative to the folder, which
    /// must hold it (a list names only files inside its folder). Throws <see cref="InvalidDataException"/> otherwise.</summary>
    public static string RelativeName(string dir, string file)
    {
        ArgumentNullException.ThrowIfNull(dir);
        ArgumentNullException.ThrowIfNull(file);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(file);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{Path.GetFileName(file)} is not in the playlist's folder or below it; save the playlist next to the music.");
        return full[root.Length..].Replace('\\', '/');
    }

    /// <summary>Saves a playlist atomically; every entry's file must be inside the list's folder (names are rewritten relative
    /// to it).</summary>
    public static void Save(string path, IEnumerable<MusicEntry> entries, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        Sync.SaveSync.WriteAtomic(path, new UTF8Encoding(false).GetBytes(Text(path, entries, title)));
    }

    /// <summary>The text a playlist saved at <paramref name="listPath"/> holds: each entry with a file (its <see cref="MusicEntry.Path"/>) is
    /// written by its name relative to the list's folder, and an entry without one (a missing file, kept as it was read) by the name the
    /// list gave it. Throws <see cref="InvalidDataException"/> for a file outside the folder.</summary>
    public static string Text(string listPath, IEnumerable<MusicEntry> entries, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(listPath);
        ArgumentNullException.ThrowIfNull(entries);
        string dir = Path.GetDirectoryName(Path.GetFullPath(listPath)) ?? ".";
        var copies = new List<MusicEntry>();
        foreach (var e in entries)
        {
            var c = e.Clone();
            if (c.Path.Length > 0) c.Name = RelativeName(dir, c.Path);
            copies.Add(c);
        }
        return Format(copies, title);
    }

    /// <summary>Checks the names of the entries a playlist read without a folder (<see cref="Parse"/> with a null folder) and finds each
    /// file with <paramref name="find"/>: a name that is not a relative path inside the folder, not a music file, or not found is kept
    /// with its <see cref="MusicEntry.Error"/> (shown as missing, skipped when played); a found one gets the path <paramref name="find"/>
    /// returned. Entries that already have an error are left as they are.</summary>
    public static void Bind(IEnumerable<MusicEntry> entries, Func<string, string?> find)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(find);
        foreach (var e in entries)
        {
            if (e.Error != null) continue;
            if (!PathRules.IsRelativeName(e.Name)) e.Error = $"The playlist names {e.Name}, which is not a file in its folder.";
            else if (!MusicFormats.IsMusicName(e.Name)) e.Error = $"The playlist names {e.Name}, which is not a music file.";
            else if (find(e.Name.Replace('\\', '/')) is { Length: > 0 } path) e.Path = path; // a name written with "\" is the same file
            else e.Error = $"The playlist names {e.Name}, which was not found next to it.";
        }
    }

    /// <summary>Adds an entry at the end of the playlist <paramref name="listPath"/> (created when missing) and saves it. The music
    /// file must be in the list's folder or below it (<see cref="AppendText"/>).</summary>
    public static void Append(string listPath, MusicEntry entry)
    {
        ArgumentNullException.ThrowIfNull(listPath);
        ArgumentNullException.ThrowIfNull(entry);
        string existing = "";
        var fi = new FileInfo(listPath);
        if (fi.Exists)
        {
            if (fi.Length > MusicLimits.MaxPlaylistBytes) throw new InvalidDataException($"{fi.Name} is too large for a playlist ({fi.Length >> 10} KB; at most {MusicLimits.MaxPlaylistBytes >> 10} KB).");
            existing = Decode(File.ReadAllBytes(listPath));
        }
        Sync.SaveSync.WriteAtomic(listPath, new UTF8Encoding(false).GetBytes(AppendText(existing, listPath, entry)));
    }

    /// <summary>The text of the playlist <paramref name="listPath"/> with <paramref name="entry"/> added at its end, to be saved. The existing
    /// text is kept exactly as it is (its comments, its title, and any line that does not parse: nothing a user wrote is rewritten); the
    /// track is one line added after it (its name relative to the list's folder). A list that does not exist yet ("" as its text) gets the
    /// header line and the track. The one rule for adding a track to a playlist, shared by the desktop and the Android app. Throws
    /// <see cref="InvalidDataException"/> when the path is not an .m3u, when the text is neither empty nor a music playlist (disk images or
    /// other bytes: a track is never added to a file that is not one), when the list is full (its entries, or its bytes past
    /// <see cref="MusicLimits.MaxPlaylistBytes"/>), or when the entry's file is not in the list's folder or below it.</summary>
    public static string AppendText(string existingText, string listPath, MusicEntry entry)
    {
        ArgumentNullException.ThrowIfNull(existingText);
        ArgumentNullException.ThrowIfNull(listPath);
        ArgumentNullException.ThrowIfNull(entry);
        string name = Path.GetFileName(listPath);
        if (!listPath.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"{name} is not a playlist: a playlist is an .m3u file.");
        if (existingText.Length > 0 && !IsMusicText(existingText)) throw new InvalidDataException($"{name} is not a music playlist, so the track is not added to it.");
        if (entry.Path.Length == 0) throw new InvalidDataException("The track has no file to add.");
        string dir = Path.GetDirectoryName(Path.GetFullPath(listPath)) ?? ".";
        string relative = RelativeName(dir, entry.Path); // refuses a file outside the folder before anything is written
        int count = existingText.Length == 0 ? 0 : Parse(existingText, null).Count;
        if (count >= MusicLimits.MaxPlaylistEntries) throw new InvalidDataException("The playlist is full.");
        var named = entry.Clone();
        named.Name = relative;
        string header = existingText.Length == 0 ? "# BeamRacer playlist\n" : "";
        string gap = existingText.Length > 0 && !existingText.EndsWith('\n') ? "\n" : "";
        string result = existingText + header + gap + FormatLine(named) + "\n";
        if (Encoding.UTF8.GetByteCount(result) > MusicLimits.MaxPlaylistBytes) throw new InvalidDataException("The playlist is full.");
        return result;
    }

    /// <summary>
    /// The file a playlist line names, inside the list's folder, by the rules of <see cref="PathRules.PlaylistFile"/>: a bare name
    /// or a relative path (no drive, no rooted or network path, no "..", no empty parts; "\" is a separator too), a music file's
    /// extension (<paramref name="extensions"/>, or any music extension when null), a regular file that is not reached through a
    /// link (every folder on the way is checked, a junction included), and at most <see cref="MusicLimits.MaxFileBytes"/>. Throws
    /// <see cref="InvalidDataException"/> with a message for the user otherwise. The disk lists' rules are the same
    /// (<c>MediaSet.PlaylistFile</c> calls the same helper; see docs/MEDIA.md).
    /// </summary>
    public static string ResolveFile(string dir, string name, IReadOnlyCollection<string>? extensions = null)
        => PathRules.PlaylistFile(dir, name, extensions ?? MusicFormats.Extensions, MusicLimits.MaxFileBytes, "music file");

    /// <summary>Reads a music file the player opens, bounded by <see cref="MusicLimits.MaxFileBytes"/>.</summary>
    public static byte[] ReadMusicFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new InvalidDataException($"{fi.Name} was not found.");
        if (fi.Length > MusicLimits.MaxFileBytes) throw new InvalidDataException($"{fi.Name} is too large ({fi.Length >> 20} MB).");
        return File.ReadAllBytes(path);
    }
}
