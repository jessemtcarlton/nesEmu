using System.Text;

namespace NesCore.Nsf;

/// <summary>Expansion sound chips an NSF may use (header byte $7B / NSFe INFO byte 7).</summary>
[Flags]
public enum NsfChips : byte
{
    None = 0, Vrc6 = 1, Vrc7 = 2, Fds = 4, Mmc5 = 8, N163 = 16, Sunsoft5B = 32, Vt02 = 64,
}

/// <summary>
/// A parsed NSF (v1 / NSF2) or NSFe music file (NESdev wiki "NSF", "NSF2", "NSFe"). Holds the program data, the
/// header fields and the NSFe metadata (track labels/authors, times, fades, playlist, rate, region, VRC7 patches).
/// NSF2 files may carry NSFe metadata after the program data (header $7D-$7F); it is parsed the same way.
/// </summary>
public sealed class NsfFile
{
    public bool IsNsfe;
    /// <summary>1 for NSF, 2 for NSF2 (NSFe: 1, or 2 when an "NSF2" chunk is present).</summary>
    public int Version = 1;
    public ushort LoadAddress, InitAddress, PlayAddress;
    /// <summary>Total number of songs in the file.</summary>
    public int SongCount;
    /// <summary>First song to play, 0-based.</summary>
    public int StartSong;
    public string Title = "", Artist = "", Copyright = "", Ripper = "", Text = "";
    /// <summary>Play period in microseconds (NTSC / PAL / Dendy). 0 = not given (use the video rate).</summary>
    public int NtscSpeed = 16639, PalSpeed = 19997, DendySpeed;
    /// <summary>Initial values for the eight 4 KB banks ($8000-$FFFF), valid when <see cref="Bankswitched"/>.</summary>
    public readonly byte[] Banks = new byte[8];
    public bool Bankswitched;
    /// <summary>Header region bits: PAL tune, dual (plays on both).</summary>
    public bool Pal, Dual;
    /// <summary>NSFe "regn" chunk: supported regions (bit 0 NTSC, 1 PAL, 2 Dendy) and the preferred one (0/1/2, -1 = none).</summary>
    public int RegionMask, PreferredRegion = -1;
    public NsfChips Chips;
    /// <summary>NSF2 feature flags (header $7C / NSFe "NSF2" chunk): bit 4 IRQ, bit 5 non-returning init, bit 6 no play.</summary>
    public byte Nsf2Flags;
    public bool UsesIrq => (Nsf2Flags & 0x10) != 0;
    public bool NonReturningInit => (Nsf2Flags & 0x20) != 0;
    public bool SuppressPlay => (Nsf2Flags & 0x40) != 0;
    /// <summary>Program data (loaded at <see cref="LoadAddress"/>, or laid out in 4 KB banks with load&amp;$FFF padding).</summary>
    public byte[] Data = Array.Empty<byte>();

    // ---- per-track metadata (indexed by song number, 0-based)
    public string?[] TrackLabels = Array.Empty<string?>();
    public string?[] TrackAuthors = Array.Empty<string?>();
    /// <summary>Track length in ms (-1 = unknown) / fade length in ms (-1 = default).</summary>
    public int[] TrackTimes = Array.Empty<int>(), TrackFades = Array.Empty<int>();
    /// <summary>NSFe "plst": song numbers in play order (null = all songs in order).</summary>
    public int[]? Playlist;
    /// <summary>NSFe "psfx": songs that are sound effects.</summary>
    public int[]? SoundEffects;
    /// <summary>NSFe "VRC7" chunk: 0 = VRC7, 1 = YM2413; and an optional 128/152-byte patch set.</summary>
    public int Vrc7Device;
    public byte[]? Vrc7Patches;
    /// <summary>NSFe chunk ids seen (for tests/diagnostics), in file order.</summary>
    public readonly List<string> Chunks = new();

    /// <summary>The play period for the given region in microseconds (falls back to the video rate).</summary>
    public int SpeedFor(Region region) => region == Region.Pal
        ? (PalSpeed > 0 ? PalSpeed : 19997)
        : (NtscSpeed > 0 ? NtscSpeed : 16639);

    /// <summary>True when the region to emulate is PAL (PAL-only tunes, or a "regn" preference for PAL/Dendy).</summary>
    public bool PrefersPal
    {
        get
        {
            if (PreferredRegion >= 0) return PreferredRegion != 0;
            if (RegionMask != 0) return (RegionMask & 1) == 0;
            return Pal && !Dual;
        }
    }

    public string TrackLabel(int song)
    {
        string? l = song >= 0 && song < TrackLabels.Length ? TrackLabels[song] : null;
        return string.IsNullOrWhiteSpace(l) ? $"Track {song + 1}" : l!;
    }

    public int TrackTime(int song) => song >= 0 && song < TrackTimes.Length ? TrackTimes[song] : -1;
    public int TrackFade(int song) => song >= 0 && song < TrackFades.Length ? TrackFades[song] : -1;

    /// <summary>Songs in play order: the NSFe playlist when present (invalid entries dropped), else 0..SongCount-1.</summary>
    public int[] PlayOrder()
    {
        if (Playlist != null)
        {
            var l = Playlist.Where(s => s >= 0 && s < SongCount).ToArray();
            if (l.Length > 0) return l;
        }
        return Enumerable.Range(0, Math.Max(1, SongCount)).ToArray();
    }

    // =====================================================================================

    public static bool IsNsf(ReadOnlySpan<byte> d) =>
        d.Length >= 5 && d[0] == 'N' && d[1] == 'E' && d[2] == 'S' && d[3] == 'M' && d[4] == 0x1A
        || d.Length >= 4 && d[0] == 'N' && d[1] == 'S' && d[2] == 'F' && d[3] == 'E';

    public static bool IsNsfName(string path)
    {
        string e = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return e == ".nsf" || e == ".nsfe";
    }

    /// <summary>The file image this was parsed from (for offline rendering / WAV export).</summary>
    public byte[] Raw = Array.Empty<byte>();

    public static NsfFile Parse(byte[] d)
    {
        var f = ParseCore(d);
        f.Raw = d;
        return f;
    }

    static NsfFile ParseCore(byte[] d)
    {
        if (d.Length >= 4 && d[0] == 'N' && d[1] == 'S' && d[2] == 'F' && d[3] == 'E') return ParseNsfe(d);
        if (d.Length < 0x80 || !IsNsf(d)) throw new InvalidDataException("Not an NSF file");
        var f = new NsfFile
        {
            Version = d[5] == 0 ? 1 : d[5],
            SongCount = Math.Max(1, (int)d[6]),
            StartSong = Math.Max(0, d[7] - 1),
            LoadAddress = U16(d, 8), InitAddress = U16(d, 0xA), PlayAddress = U16(d, 0xC),
            Title = Str(d, 0x0E, 32), Artist = Str(d, 0x2E, 32), Copyright = Str(d, 0x4E, 32),
            NtscSpeed = U16(d, 0x6E), PalSpeed = U16(d, 0x78),
            Pal = (d[0x7A] & 1) != 0, Dual = (d[0x7A] & 2) != 0,
            Chips = (NsfChips)(d[0x7B] & 0x7F),
        };
        if (f.StartSong >= f.SongCount) f.StartSong = 0;
        for (int i = 0; i < 8; i++) { f.Banks[i] = d[0x70 + i]; if (d[0x70 + i] != 0) f.Bankswitched = true; }
        int len = d.Length - 0x80;
        if (f.Version >= 2)
        {
            f.Nsf2Flags = d[0x7C];
            int plen = d[0x7D] | (d[0x7E] << 8) | (d[0x7F] << 16);
            if (plen > 0 && plen <= len)
            {
                len = plen;
                if (0x80 + plen < d.Length)
                {
                    try { f.ParseChunks(d, 0x80 + plen, false); }
                    catch (InvalidDataException) when ((f.Nsf2Flags & 0x80) == 0) { } // optional metadata: ignore damage
                }
            }
        }
        f.Data = d.AsSpan(0x80, len).ToArray();
        f.FixUp();
        return f;
    }

    static NsfFile ParseNsfe(byte[] d)
    {
        var f = new NsfFile { IsNsfe = true, NtscSpeed = 0, PalSpeed = 0 };
        f.ParseChunks(d, 4, true);
        if (!f.Chunks.Contains("INFO")) throw new InvalidDataException("NSFe: missing INFO chunk");
        if (!f.Chunks.Contains("DATA")) throw new InvalidDataException("NSFe: missing DATA chunk");
        if (f.Nsf2Flags != 0) f.Version = 2;
        f.FixUp();
        return f;
    }

    void FixUp()
    {
        if (SongCount < 1) SongCount = 1;
        if (StartSong >= SongCount) StartSong = 0;
        if (NtscSpeed == 0 && !IsNsfe) NtscSpeed = 16639;
        if (PalSpeed == 0 && !IsNsfe) PalSpeed = 19997;
        if (Title == "<?>") Title = "";
        if (Artist == "<?>") Artist = "";
        if (Copyright == "<?>") Copyright = "";
    }

    /// <summary>Reads NSFe chunks from <paramref name="pos"/> until NEND or the end of the data.</summary>
    void ParseChunks(byte[] d, int pos, bool full)
    {
        while (pos + 8 <= d.Length)
        {
            int len = (int)Math.Min(int.MaxValue, (uint)(d[pos] | (d[pos + 1] << 8) | (d[pos + 2] << 16) | (d[pos + 3] << 24)));
            string id = Encoding.ASCII.GetString(d, pos + 4, 4);
            pos += 8;
            if (len < 0 || pos + (long)len > d.Length) throw new InvalidDataException($"NSFe: chunk '{id}' runs past the end of the file");
            var c = new ReadOnlySpan<byte>(d, pos, len);
            pos += len;
            Chunks.Add(id);
            if (id == "NEND") break;
            switch (id)
            {
                case "INFO" when full:
                    if (len < 9) throw new InvalidDataException("NSFe: INFO chunk too short");
                    LoadAddress = U16(c, 0); InitAddress = U16(c, 2); PlayAddress = U16(c, 4);
                    Pal = (c[6] & 1) != 0; Dual = (c[6] & 2) != 0;
                    Chips = (NsfChips)(c[7] & 0x7F);
                    SongCount = Math.Max(1, (int)c[8]);
                    StartSong = len > 9 ? c[9] : 0;
                    break;
                case "DATA" when full: Data = c.ToArray(); break;
                case "BANK" when full:
                    Bankswitched = true;
                    for (int i = 0; i < 8; i++) Banks[i] = i < len ? c[i] : (byte)0;
                    break;
                case "NSF2" when full: if (len > 0) Nsf2Flags = c[0]; break;
                case "RATE":
                    if (len >= 2) NtscSpeed = U16(c, 0);
                    if (len >= 4) PalSpeed = U16(c, 2);
                    if (len >= 6) DendySpeed = U16(c, 4);
                    break;
                case "regn":
                    if (len >= 1) RegionMask = c[0] & 7;
                    if (len >= 2 && c[1] <= 2) PreferredRegion = c[1];
                    break;
                case "VRC7":
                    if (len >= 1) Vrc7Device = c[0];
                    if (len >= 1 + 128) Vrc7Patches = c.Slice(1, len - 1 >= 152 ? 152 : 128).ToArray();
                    break;
                case "plst": Playlist = c.ToArray().Select(b => (int)b).ToArray(); break;
                case "psfx": SoundEffects = c.ToArray().Select(b => (int)b).ToArray(); break;
                case "time": TrackTimes = Ints(c); break;
                case "fade": TrackFades = Ints(c); break;
                case "tlbl": TrackLabels = Strings(c); break;
                case "taut": TrackAuthors = Strings(c); break;
                case "auth":
                {
                    var s = Strings(c);
                    if (s.Length > 0 && !string.IsNullOrEmpty(s[0])) Title = s[0]!;
                    if (s.Length > 1 && !string.IsNullOrEmpty(s[1])) Artist = s[1]!;
                    if (s.Length > 2 && !string.IsNullOrEmpty(s[2])) Copyright = s[2]!;
                    if (s.Length > 3 && !string.IsNullOrEmpty(s[3])) Ripper = s[3]!;
                    break;
                }
                case "text": Text = Strings(c).FirstOrDefault() ?? ""; break;
                default:
                    // Unknown mandatory chunk (uppercase first letter) => we cannot play this file correctly.
                    if (id[0] >= 'A' && id[0] <= 'Z' && (full || id is not ("INFO" or "DATA" or "BANK" or "NSF2")))
                        throw new InvalidDataException($"NSFe: unsupported mandatory chunk '{id}'");
                    break;
            }
        }
    }

    static int[] Ints(ReadOnlySpan<byte> c)
    {
        var r = new int[c.Length / 4];
        for (int i = 0; i < r.Length; i++) r[i] = c[i * 4] | (c[i * 4 + 1] << 8) | (c[i * 4 + 2] << 16) | (c[i * 4 + 3] << 24);
        return r;
    }

    static string?[] Strings(ReadOnlySpan<byte> c)
    {
        var l = new List<string?>();
        int start = 0;
        for (int i = 0; i <= c.Length; i++)
        {
            if (i == c.Length || c[i] == 0)
            {
                if (i == c.Length && i == start) break; // no unterminated tail
                l.Add(Encoding.UTF8.GetString(c.Slice(start, i - start)));
                start = i + 1;
            }
        }
        return l.ToArray();
    }

    static ushort U16(ReadOnlySpan<byte> d, int o) => (ushort)(d[o] | (d[o + 1] << 8));

    static string Str(byte[] d, int o, int n)
    {
        int e = o;
        while (e < o + n && d[e] != 0) e++;
        // header strings are meant to be ASCII; many rips use Latin-1 / Shift-JIS bytes, Latin-1 keeps every byte visible
        return Encoding.Latin1.GetString(d, o, e - o).Trim();
    }

    /// <summary>
    /// Builds the 4 KB-bank ROM image: with bankswitching, (load &amp; $FFF) bytes of padding then the data; without, the
    /// data placed at its load address inside a 32 KB image ($8000-$FFFF) whose banks are 0-7. Returns the image and the
    /// initial bank numbers for $8000-$FFFF.
    /// </summary>
    public (byte[] Image, byte[] InitialBanks) BuildImage()
    {
        if (Bankswitched)
        {
            int pad = LoadAddress & 0xFFF;
            int size = (pad + Data.Length + 0xFFF) & ~0xFFF;
            var img = new byte[Math.Max(size, 0x1000)];
            Array.Copy(Data, 0, img, pad, Data.Length);
            return (img, (byte[])Banks.Clone());
        }
        else
        {
            var img = new byte[0x8000];
            int off = LoadAddress - 0x8000;
            if (off < 0) off = 0;
            int n = Math.Min(Data.Length, 0x8000 - off);
            if (n > 0) Array.Copy(Data, 0, img, off, n);
            return (img, new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 });
        }
    }

    // =====================================================================================
    //  Writing (tests / tools)
    // =====================================================================================

    /// <summary>Builds an NSF v1/v2 file image (used by tests to assemble fixtures).</summary>
    public static byte[] BuildNsf(byte[] data, ushort load, ushort init, ushort play, int songs = 1, int start = 1,
        string title = "", string artist = "", string copyright = "", NsfChips chips = NsfChips.None, byte[]? banks = null,
        int ntscSpeed = 16639, int palSpeed = 19997, byte region = 0, byte nsf2Flags = 0, byte[]? metadata = null)
    {
        var h = new byte[0x80];
        "NESM"u8.CopyTo(h); h[4] = 0x1A;
        h[5] = (byte)(nsf2Flags != 0 || metadata != null ? 2 : 1);
        h[6] = (byte)songs; h[7] = (byte)start;
        W16(h, 8, load); W16(h, 0xA, init); W16(h, 0xC, play);
        Encoding.ASCII.GetBytes(title.Length > 31 ? title[..31] : title).CopyTo(h, 0x0E);
        Encoding.ASCII.GetBytes(artist.Length > 31 ? artist[..31] : artist).CopyTo(h, 0x2E);
        Encoding.ASCII.GetBytes(copyright.Length > 31 ? copyright[..31] : copyright).CopyTo(h, 0x4E);
        W16(h, 0x6E, (ushort)ntscSpeed); W16(h, 0x78, (ushort)palSpeed);
        if (banks != null) Array.Copy(banks, 0, h, 0x70, 8);
        h[0x7A] = region; h[0x7B] = (byte)chips; h[0x7C] = nsf2Flags;
        if (metadata != null) { h[0x7D] = (byte)data.Length; h[0x7E] = (byte)(data.Length >> 8); h[0x7F] = (byte)(data.Length >> 16); }
        var ms = new MemoryStream();
        ms.Write(h); ms.Write(data);
        if (metadata != null) ms.Write(metadata);
        return ms.ToArray();
    }

    /// <summary>One NSFe chunk (length, fourcc, data).</summary>
    public static byte[] Chunk(string id, ReadOnlySpan<byte> data)
    {
        var r = new byte[8 + data.Length];
        r[0] = (byte)data.Length; r[1] = (byte)(data.Length >> 8); r[2] = (byte)(data.Length >> 16); r[3] = (byte)(data.Length >> 24);
        Encoding.ASCII.GetBytes(id).CopyTo(r, 4);
        data.CopyTo(r.AsSpan(8));
        return r;
    }

    static void W16(byte[] d, int o, ushort v) { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); }
}
