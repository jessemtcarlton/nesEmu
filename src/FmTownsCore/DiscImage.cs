using System.Globalization;
using NesCore;

namespace FmTownsCore;

/// <summary>
/// A minimal CD image reader for the FM Towns drive, kept behind <see cref="ITownsDisc"/> until the shared CD layer replaces it:
/// cue sheets (FILE / TRACK MODE1/2048, MODE1/2352, MODE2/2352, AUDIO / INDEX 01, PREGAP, several files), CloneCD control files
/// (.ccd with its .img: the [TRACK n] MODE and [ENTRY] point records), and a bare .iso (one Mode 1 data track). Sectors are read
/// from the files on demand; the reader holds the streams open.
/// </summary>
public sealed class DiscImage : ITownsDisc, IDisposable
{
    sealed class Track
    {
        public int Number;
        public bool Audio;
        public int SectorSize = 2352;
        /// <summary>Data offset of a sector's 2048 user bytes within the raw sector.</summary>
        public int UserOffset = 16;
        public int Lba;
        public int Length;
        public Stream? File;
        public long FileOffset;
        /// <summary>Sectors of PREGAP before this track and every earlier one (on the disc, not in the files).</summary>
        public int Gap;
    }

    readonly List<Track> _tracks = [];
    readonly List<Stream> _streams = [];
    int _leadOut;

    /// <summary>The file the image was opened from.</summary>
    public string FilePath { get; private set; } = "";
    public int TrackCount => _tracks.Count;
    public int LeadOut => _leadOut;
    public uint Id { get; private set; }

    public int TrackStart(int track) => track >= 1 && track <= _tracks.Count ? _tracks[track - 1].Lba : _leadOut;
    public bool TrackIsAudio(int track) => track >= 1 && track <= _tracks.Count && _tracks[track - 1].Audio;

    Track? Find(int lba)
    {
        foreach (var t in _tracks) if (lba >= t.Lba && lba < t.Lba + t.Length) return t;
        return null;
    }

    public bool ReadData(int lba, Span<byte> into)
    {
        var t = Find(lba);
        if (t == null || t.Audio || t.File == null) return false;
        long at = t.FileOffset + (long)(lba - t.Lba) * t.SectorSize + t.UserOffset;
        return ReadAt(t.File, at, into[..2048]);
    }

    public bool ReadAudio(int lba, Span<byte> into)
    {
        var t = Find(lba);
        if (t == null || !t.Audio || t.File == null) return false;
        return ReadAt(t.File, t.FileOffset + (long)(lba - t.Lba) * t.SectorSize, into[..2352]);
    }

    static bool ReadAt(Stream s, long at, Span<byte> into)
    {
        if (at < 0 || at + into.Length > s.Length) { into.Clear(); return false; }
        s.Position = at;
        int got = 0;
        while (got < into.Length)
        {
            int n = s.Read(into[got..]);
            if (n <= 0) break;
            got += n;
        }
        if (got < into.Length) into[got..].Clear();
        return true;
    }

    public void Dispose()
    {
        foreach (var s in _streams) s.Dispose();
        _streams.Clear();
    }

    /// <summary>Opens a .cue, .ccd or .iso file (the files it names are looked up beside it, case-insensitively).</summary>
    public static DiscImage Open(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string ext = Path.GetExtension(path).ToLowerInvariant();
        var d = new DiscImage { FilePath = path };
        try
        {
            switch (ext)
            {
                case ".cue": d.ParseCue(path); break;
                case ".ccd": d.ParseCcd(path); break;
                case ".iso":
                {
                    var s = d.OpenFile(path);
                    d._tracks.Add(new Track { Number = 1, SectorSize = 2048, UserOffset = 0, Lba = 0, Length = (int)(s.Length / 2048), File = s });
                    break;
                }
                default: throw new InvalidDataException($"Not a CD image this core opens: {Path.GetFileName(path)}");
            }
            if (d._tracks.Count == 0) throw new InvalidDataException("The CD image has no tracks");
            var last = d._tracks[^1];
            d._leadOut = last.Lba + last.Length;
            d.ComputeId();
            return d;
        }
        catch
        {
            d.Dispose();
            throw;
        }
    }

    Stream OpenFile(string path)
    {
        var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        _streams.Add(s);
        return s;
    }

    static string Beside(string sheet, string name)
    {
        string dir = Path.GetDirectoryName(sheet) ?? ".";
        string p = Path.Combine(dir, name);
        if (File.Exists(p)) return p;
        foreach (var f in Directory.EnumerateFiles(dir))
            if (string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase)) return f;
        throw new FileNotFoundException($"The CD image's file {name} is missing");
    }

    static int Msf(string s)
    {
        var p = s.Split(':');
        if (p.Length != 3) return 0;
        return (int.Parse(p[0], CultureInfo.InvariantCulture) * 60 + int.Parse(p[1], CultureInfo.InvariantCulture)) * 75
            + int.Parse(p[2], CultureInfo.InvariantCulture);
    }

    void ParseCue(string path)
    {
        Stream? file = null;
        long fileBase = 0;       // the LBA the current file starts at
        Track? cur = null;
        var inFile = new List<(Track T, int Index1)>();
        int gap = 0;
        void CloseFile()
        {
            if (file == null) return;
            // lengths of the file's tracks from the next track's index 1 or the file's end
            for (int i = 0; i < inFile.Count; i++)
            {
                var (t, idx) = inFile[i];
                t.FileOffset = (long)idx * t.SectorSize;
                int end = i + 1 < inFile.Count ? inFile[i + 1].Index1 : (int)(file.Length / t.SectorSize);
                t.Length = Math.Max(end - idx, 0);
                t.Lba = (int)fileBase + idx + t.Gap;
            }
            if (inFile.Count > 0)
            {
                var lt = inFile[^1].T;
                fileBase += file.Length / lt.SectorSize;
            }
            inFile.Clear();
        }
        foreach (var raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.StartsWith("FILE", StringComparison.OrdinalIgnoreCase))
            {
                CloseFile();
                int q1 = line.IndexOf('"'), q2 = line.LastIndexOf('"');
                string name = q1 >= 0 && q2 > q1 ? line[(q1 + 1)..q2] : line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];
                file = OpenFile(Beside(path, name));
            }
            else if (line.StartsWith("TRACK", StringComparison.OrdinalIgnoreCase))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                cur = new Track { Number = int.Parse(p[1], CultureInfo.InvariantCulture), File = file, Gap = gap };
                string mode = p.Length > 2 ? p[2].ToUpperInvariant() : "MODE1/2352";
                cur.Audio = mode == "AUDIO";
                (cur.SectorSize, cur.UserOffset) = mode switch
                {
                    "MODE1/2048" => (2048, 0),
                    "MODE2/2336" => (2336, 8),
                    "MODE2/2352" => (2352, 24),
                    _ => (2352, 16),
                };
                _tracks.Add(cur);
            }
            else if (line.StartsWith("PREGAP", StringComparison.OrdinalIgnoreCase) && cur != null)
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 2) { gap += Msf(p[1]); cur.Gap = gap; }
            }
            else if (line.StartsWith("INDEX", StringComparison.OrdinalIgnoreCase) && cur != null)
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 3 && p[1] == "01") inFile.Add((cur, Msf(p[2])));
            }
        }
        CloseFile();
    }

    void ParseCcd(string path)
    {
        string img = Path.ChangeExtension(path, ".img");
        if (!File.Exists(img)) img = Beside(path, Path.GetFileNameWithoutExtension(path) + ".img");
        var s = OpenFile(img);
        var modes = new Dictionary<int, int>();
        var starts = new Dictionary<int, int>();
        int section = 0, entryPoint = -1, entryLba = 0, track = 0;
        void FlushEntry()
        {
            if (entryPoint is >= 1 and <= 99) starts[entryPoint] = entryLba;
            entryPoint = -1;
        }
        foreach (var raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                FlushEntry();
                section = line.StartsWith("[Entry", StringComparison.OrdinalIgnoreCase) ? 1 : line.StartsWith("[TRACK", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
                if (section == 2) track = int.Parse(line[6..^1].Trim(), CultureInfo.InvariantCulture);
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq < 0) continue;
            string key = line[..eq].Trim(), val = line[(eq + 1)..].Trim();
            if (section == 1)
            {
                if (key.Equals("Point", StringComparison.OrdinalIgnoreCase)) entryPoint = Convert.ToInt32(val, val.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? 16 : 10);
                else if (key.Equals("PLBA", StringComparison.OrdinalIgnoreCase)) entryLba = int.Parse(val, CultureInfo.InvariantCulture);
            }
            else if (section == 2)
            {
                if (key.Equals("MODE", StringComparison.OrdinalIgnoreCase)) modes[track] = int.Parse(val, CultureInfo.InvariantCulture);
                else if (key.Equals("INDEX 1", StringComparison.OrdinalIgnoreCase) && !starts.ContainsKey(track)) starts[track] = int.Parse(val, CultureInfo.InvariantCulture);
            }
        }
        FlushEntry();
        int total = (int)(s.Length / 2352);
        var numbers = starts.Keys.Order().ToList();
        for (int i = 0; i < numbers.Count; i++)
        {
            int n = numbers[i];
            int lba = starts[n];
            int end = i + 1 < numbers.Count ? starts[numbers[i + 1]] : total;
            int mode = modes.TryGetValue(n, out int m) ? m : 1;
            _tracks.Add(new Track
            {
                Number = n, Audio = mode == 0, SectorSize = 2352, UserOffset = mode == 2 ? 24 : 16, Lba = lba, Length = Math.Max(end - lba, 0),
                File = s, FileOffset = (long)lba * 2352,
            });
        }
    }

    void ComputeId()
    {
        var buf = new byte[2048];
        var all = new List<byte>();
        foreach (var t in _tracks) { all.AddRange(BitConverter.GetBytes(t.Lba)); all.Add(t.Audio ? (byte)1 : (byte)0); }
        for (int i = 16; i < 18; i++) if (ReadData(i, buf)) all.AddRange(buf);
        Id = Cartridge.Crc32Of([.. all]);
    }
}
