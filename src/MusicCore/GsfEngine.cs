using System.Globalization;
using System.IO.Compression;
using System.Text;
using GbaCore;
using NesCore.Music;
using NesCore.Systems;

namespace MusicCore;

/// <summary>
/// GSF / miniGSF rips of Game Boy Advance music, in the PSF container (Neill Corlett's PSF format description; GSF is version
/// 22h): "PSF", the version, the reserved area's size, the compressed program's size and CRC-32, the reserved area, the program
/// (zlib), then optionally "[TAG]" and text tags, one "name=value" a line (title, artist, game, year, copyright, comment, gsfby,
/// length and fade as [[h:]m:]s[.fff], utf8=1, and _lib / _lib2..._lib9: libraries the file builds on). A GSF program is the
/// entry point, a load offset and a ROM size, then the bytes placed at the offset; a miniGSF patches a few bytes (the song) over
/// its _lib's ROM. _lib is loaded first (recursively, at most <see cref="MusicLimits.MaxLibDepth"/> deep), then the file, then
/// _lib2... (after the file, as the PSF description orders them). Library names follow the playlists' path rules
/// (<see cref="MusicPlaylist.ResolveFile"/>: in the file's folder, no rooted, network or ".." names) and must end in .gsflib,
/// .gsf or .minigsf.
///
/// The ROM runs on the Game Boy Advance core with its built-in BIOS; an entry point in EWRAM (02000000h) starts it as a multiboot
/// program. One track per file: the song is in the bytes.
/// </summary>
public sealed class GsfEngine : MusicEngine
{
    static readonly string[] LibExtensions = [".gsflib", ".gsf", ".minigsf"];
    readonly byte[] _rom;
    readonly bool _multiboot;
    readonly int _lengthMs = -1, _fadeMs = -1;
    Gba? _gba;
    readonly float[] _buf = new float[8192];
    // the libraries one open loads: a count, the bytes read and inflated, and the names loaded (each once); only the constructor uses them
    int _libLoads;
    long _libBytes;
    readonly HashSet<string> _libSeen = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="path">The file the bytes came from: its folder is where the libraries are read from. Null: no folder (Android's
    /// documents), and a file that names a library is refused (a GSF set needs the desktop app).</param>
    public GsfEngine(byte[] d, string? path)
    {
        ArgumentNullException.ThrowIfNull(d);
        var rom = new MemoryStream();
        uint entry = 0;
        bool entrySet = false;
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Load(d, path, 0, rom, ref entry, ref entrySet, tags);
        if (rom.Length == 0) throw new InvalidDataException("The GSF file has no program.");
        _multiboot = (entry & 0xFF000000) == 0x02000000;
        _rom = rom.ToArray();
        if (!_multiboot && _rom.Length < 0xC0) Array.Resize(ref _rom, 0xC0);
        Tags.Format = "GSF";
        Tags.System = ConsoleSystem.GameBoyAdvance;
        Tags.Chips = "GBA sound";
        Tags.Title = tags.GetValueOrDefault("title", "");
        Tags.Artist = tags.GetValueOrDefault("artist", "");
        Tags.Game = tags.GetValueOrDefault("game", "");
        Tags.Copyright = tags.GetValueOrDefault("copyright", tags.GetValueOrDefault("year", ""));
        Tags.Ripper = tags.GetValueOrDefault("gsfby", "");
        Tags.Comment = tags.GetValueOrDefault("comment", "");
        if (tags.TryGetValue("length", out var l)) _lengthMs = MusicPlaylist.ParseTime(l);
        if (tags.TryGetValue("fade", out var f)) _fadeMs = MusicPlaylist.ParseTime(f);
    }

    /// <summary>Reads one PSF file (and, depth first, its libraries) into <paramref name="rom"/>.</summary>
    void Load(byte[] d, string? path, int depth, MemoryStream rom, ref uint entry, ref bool entrySet, Dictionary<string, string>? tags)
    {
        if (d.Length < 16 || !d.AsSpan(0, 3).SequenceEqual("PSF"u8)) throw new InvalidDataException($"{NameOf(path)} is not a PSF file.");
        if (d[3] != 0x22) throw new InvalidDataException($"{NameOf(path)} is a PSF file of another console (version {d[3]:X2}h), not a GSF.");
        long reserved = BitConverter.ToUInt32(d, 4), size = BitConverter.ToUInt32(d, 8);
        uint crc = BitConverter.ToUInt32(d, 12);
        long progAt = 16 + reserved;
        if (progAt + size > d.Length) throw new InvalidDataException($"{NameOf(path)} is cut short.");
        var fileTags = ReadTags(d, (int)(progAt + size), tags);
        string? dir = path == null ? null : Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        if (fileTags.TryGetValue("_lib", out var lib)) LoadLib(dir, lib, depth, rom, ref entry, ref entrySet);
        if (size > 0)
        {
            var prog = d.AsSpan((int)progAt, (int)size);
            if (Crc32(prog) != crc) throw new InvalidDataException($"{NameOf(path)}'s program fails its CRC check.");
            var data = Inflate(prog.ToArray());
            if (depth > 0) Charge(data.Length);
            if (data.Length >= 12)
            {
                uint e = BitConverter.ToUInt32(data, 0), offset = BitConverter.ToUInt32(data, 4);
                if (!entrySet) { entry = e; entrySet = true; }
                long at = offset & 0x01FFFFFF;
                int count = data.Length - 12;
                if (at + count > MusicLimits.MaxInflatedBytes) throw new InvalidDataException("The GSF program reaches past 32 MB.");
                if (rom.Length < at + count) rom.SetLength(at + count);
                rom.Position = at;
                rom.Write(data, 12, count);
            }
        }
        for (int n = 2; n <= 9; n++)
            if (fileTags.TryGetValue("_lib" + n.ToString(CultureInfo.InvariantCulture), out var more)) LoadLib(dir, more, depth, rom, ref entry, ref entrySet);
    }

    /// <summary>Loads one library. Its name is resolved and typed like a playlist's file; a name already loaded in this open is
    /// refused (a library is loaded once), and the loads and the bytes read or inflated stay within <see cref="MusicLimits"/>:
    /// the fan-out of _lib names at every level is bounded, not only its depth.</summary>
    void LoadLib(string? dir, string name, int depth, MemoryStream rom, ref uint entry, ref bool entrySet)
    {
        if (dir == null) throw new InvalidDataException($"The GSF names the library {name}: a GSF set needs the desktop app (its libraries are read from a folder).");
        if (depth + 1 > MusicLimits.MaxLibDepth) throw new InvalidDataException("The GSF's libraries are nested too deep.");
        string full = MusicPlaylist.ResolveFile(dir, name.Trim(), LibExtensions);
        if (!_libSeen.Add(full)) throw new InvalidDataException($"The GSF names {name} more than once; a library is loaded once.");
        if (_libLoads + 1 > MusicLimits.MaxLibLoads) throw new InvalidDataException($"The GSF loads more than {MusicLimits.MaxLibLoads} libraries (it stopped at {name}).");
        _libLoads++;
        Charge(new FileInfo(full).Length);
        Load(MusicPlaylist.ReadMusicFile(full), full, depth + 1, rom, ref entry, ref entrySet, null);
    }

    static string NameOf(string? path) => path == null ? "The GSF" : Path.GetFileName(path);

    /// <summary>Counts bytes read or inflated for the libraries; refused past <see cref="MusicLimits.MaxLibBytes"/>.</summary>
    void Charge(long bytes)
    {
        _libBytes += bytes;
        if (_libBytes > MusicLimits.MaxLibBytes) throw new InvalidDataException($"The GSF's libraries are larger than {MusicLimits.MaxLibBytes >> 20} MB together.");
    }

    static Dictionary<string, string> ReadTags(byte[] d, int at, Dictionary<string, string>? into)
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (at + 5 > d.Length || !d.AsSpan(at, 5).SequenceEqual("[TAG]"u8)) return tags;
        int len = Math.Min(d.Length - at - 5, 50000);
        var raw = d.AsSpan(at + 5, len);
        bool utf8 = raw.IndexOf("utf8=1"u8) >= 0;
        string text = utf8 ? Encoding.UTF8.GetString(raw) : Encoding.Latin1.GetString(raw);
        int lines = 0;
        foreach (var line in text.Split('\n'))
        {
            if (++lines > 1000) break;
            int eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) continue;
            string k = line[..eq].Trim(), v = line[(eq + 1)..].Trim();
            if (k.Length == 0 || k.Length > 64 || tags.Count >= 256) continue;
            if (v.Length > MusicLimits.MaxTextChars) v = v[..MusicLimits.MaxTextChars];
            // a name given on several lines is one value of several lines
            tags[k] = tags.TryGetValue(k, out var old) && old.Length + v.Length < MusicLimits.MaxTextChars ? old + "\n" + v : v;
        }
        if (into != null) foreach (var (k, v) in tags) into[k] = v;
        return tags;
    }

    static byte[] Inflate(byte[] z)
    {
        try
        {
            using var s = new ZLibStream(new MemoryStream(z), CompressionMode.Decompress);
            using var o = new MemoryStream();
            var buf = new byte[65536];
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0)
            {
                if (o.Length + n > MusicLimits.MaxInflatedBytes + 12) throw new InvalidDataException("The GSF program inflates past 32 MB.");
                o.Write(buf, 0, n);
            }
            return o.ToArray();
        }
        catch (InvalidDataException) { throw; }
        catch (IOException e) { throw new InvalidDataException("The GSF program is damaged: " + e.Message, e); }
    }

    // table-driven: a library budget of 64 MB is checked bit by bit otherwise (about 8 times slower)
    static readonly uint[] CrcTable = MakeCrcTable();

    static uint[] MakeCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    public override int TrackCount => 1;

    public override MusicTrackInfo Track(int track) => new(Tags.Title, _lengthMs, _fadeMs);

    protected override void StartTrack(int track)
    {
        _gba = new Gba { RtcStartTime = 0 };
        _gba.Apu.SampleRate = OutputRate;
        if (_multiboot)
        {
            var stub = new byte[0xC0];
            stub[3] = 0xEA; // a branch at the entry: a cartridge the core takes; the program runs from EWRAM
            _gba.Load(stub);
            _gba.StartInEwram(_rom);
        }
        else _gba.Load(_rom);
    }

    protected override void Generate()
    {
        _gba!.RunFrame();
        int n = _gba.ReadSamples(_buf);
        for (int i = 0; i + 1 < n; i += 2) EmitOutput(_buf[i], _buf[i + 1]);
    }
}
