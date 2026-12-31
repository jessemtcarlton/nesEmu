using System.IO.Compression;
using System.Text;
using NesCore.Systems;

namespace NesCore;

/// <summary>
/// An input recording (".nesmov"). Layout (little endian): "NMOV", u16 version, u32 ROM CRC32, u8 region, u8 start type
/// (0 = power on, 1 = embedded save state), 16-byte id, InputConfig (Port1, Port2, Expansion, FourScore: 4 bytes), u32 frame count,
/// u32 rerecords, author + description (length-prefixed UTF-8), [u32 length + save state blob], u8 compression (0 raw, 1 Brotli),
/// u32 raw size, payload. The payload is the PortInput stream stored column-wise (all byte 0 of every frame, then byte 1, ...) so
/// it compresses very well. Deterministic: feed the frames to <see cref="Nes.ApplyInput"/> before each RunFrame.
/// Version 2 (written only when there is something to put there, so plain recordings stay version 1 files): the payload is
/// "u8 compression, u32 raw size, u32 stored size, payload" followed by u16 n extension blocks "string tag, u32 length, data"
/// (unknown tags are skipped): "lag" (u32 frames + bit per frame), "markers" (u32 n, then i32 frame + string note),
/// "branches" (u32 n, then string name, i32 frame, i64 time, u32 length + nested movie, u32 length + save state),
/// "system" (u8 <see cref="ConsoleSystem"/>; only for systems other than the NES; <see cref="Platforms.WireExternal"/> for a plugin platform,
/// whose id is in a "platform" block, UTF-8), "bios" (u32 <see cref="IBiosCore.BiosId"/>; only for
/// games that run on a BIOS: FDS disks, the GBA), "tail" (the frames' bytes after the first 12, <see cref="PortInput.Tail"/>: a
/// computer's keyboard, multitap pads, light guns and mice; u8 format 2, u32 raw size, then the 52 bytes of every frame
/// column-wise, Brotli; format 1, of builds with 32-byte frames, has 20 bytes, the last two the media command; written only
/// when a frame uses them, so a movie of a console is the same file as before keyboards existed), "enhance" (the core's
/// <see cref="Enhancements"/> the movie was recorded with, <see cref="Enhancements.Write"/>; only when one was on), "options"
/// (the core's <see cref="IMovieOptionsCore.MovieOptions"/>, at most 64 bytes; only for such a core).
/// Version 1 files load unchanged. A movie of another system stores that system's <see cref="InputFrame"/> bytes in the same
/// 12-byte records (<see cref="Frames"/> holds them as <see cref="PortInput"/> values, converted losslessly with
/// <see cref="PortInput.FromFrame"/>); the NES-only header fields (region, input devices, revisions) are left at their defaults.
/// </summary>
public sealed partial class Movie
{
    public const string Extension = ".nesmov";
    const int Version = 1, Version2 = 2;

    /// <summary>Stable identity; save states made during the movie refer to it (see <see cref="MovieSession"/>).</summary>
    public Guid Id = Guid.NewGuid();
    /// <summary>CRC32 of the ROM the movie was made with (0 = unknown, e.g. imported from fm2: not checked).</summary>
    public uint RomCrc;
    /// <summary>The system the movie was recorded on (NES unless the file has a "system" block).</summary>
    public ConsoleSystem System;
    /// <summary>The id of the plugin platform the movie was recorded on (its "platform" block), or null; when that platform is not
    /// installed, <see cref="System"/> is <see cref="Platforms.WireExternal"/>.</summary>
    public string? PlatformId;
    public Region Region;
    /// <summary>Chip revisions the movie was recorded with (Auto = the default console; stored in a "console" extension block only
    /// when not Auto, so default recordings keep their old layout). Applied before a power-on start.</summary>
    public CpuRevision CpuRevision;
    public PpuRevision PpuRevision;
    public InputConfig InputConfig;
    /// <summary>Output of <see cref="Nes.SaveState"/> when recording started mid-game; null = starts from power on.</summary>
    public byte[]? StartState;
    /// <summary>The BIOS the movie was recorded with (<see cref="IBiosCore.BiosId"/>), or null (a cartridge, or a movie from before it
    /// was stored). A power-on playback switches to it, or is refused when it is not available here.</summary>
    public uint? Bios;
    /// <summary>The recording had the Super NES MSU-1 chip (its files beside the game). Stored in an "msu1" extension block only when
    /// set, so other movies keep their layout. Playback warns when the game's files differ; a render refuses a mismatch.</summary>
    public bool MsuChip;
    public uint Rerecords;
    /// <summary>The enhancements (sprite limit, overclock) the movie was recorded with, applied during playback; off when the
    /// file has no "enhance" block.</summary>
    public Enhancements Enhancements;
    /// <summary>The core's emulation choices the movie was recorded with (<see cref="IMovieOptionsCore"/>), in an "options" block;
    /// null for a movie without it.</summary>
    public byte[]? Options;
    public string Author = "", Description = "";
    public readonly List<PortInput> Frames = new();
    /// <summary>Lag flag per frame (true = the game did not read the controllers in that frame); may be shorter than
    /// <see cref="Frames"/> (unknown beyond its end).</summary>
    public readonly List<bool> Lag = new();
    /// <summary>TAS editor markers: frame -> note.</summary>
    public readonly SortedDictionary<int, string> Markers = new();
    /// <summary>TAS editor branches (alternative input logs with the state at their frame).</summary>
    public readonly List<MovieBranch> Branches = new();

    /// <summary>Records the lag flag of a frame (extends <see cref="Lag"/> as needed).</summary>
    public void SetLag(int frame, bool lag)
    {
        if (frame < 0) return;
        while (Lag.Count <= frame) Lag.Add(false);
        Lag[frame] = lag;
    }
    public bool IsLag(int frame) => frame >= 0 && frame < Lag.Count && Lag[frame];
    /// <summary>Drops the lag information from <paramref name="frame"/> on.</summary>
    public void TrimLag(int frame) { if (frame < Lag.Count) Lag.RemoveRange(Math.Max(0, frame), Lag.Count - Math.Max(0, frame)); }
    public int LagFrameCount { get { int n = 0; foreach (var l in Lag) if (l) n++; return n; } }

    public int Length => Frames.Count;
    public double Seconds => Frames.Count / (System != ConsoleSystem.Nes ? ConsoleSystems.NominalFrameRate(System) : Region != Region.Ntsc ? 50.0070 : 60.0988);

    // ------------------------------------------------------------------ binary format
    public byte[] ToBytes()
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            bool v2 = Lag.Count > 0 || Markers.Count > 0 || Branches.Count > 0 || CpuRevision != CpuRevision.Auto || PpuRevision != PpuRevision.Auto
                || System != ConsoleSystem.Nes || Pictures.Count > 0 || Bios != null || HasTail() || !Enhancements.Shared.IsOff || MsuChip;
            w.Write(Encoding.ASCII.GetBytes("NMOV"));
            w.Write((ushort)(v2 ? Version2 : Version));
            w.Write(RomCrc);
            w.Write((byte)Region);
            w.Write((byte)(StartState == null ? 0 : 1));
            w.Write(Id.ToByteArray());
            w.Write((byte)InputConfig.Port1); w.Write((byte)InputConfig.Port2); w.Write((byte)InputConfig.Expansion); w.Write(InputConfig.FourScore);
            w.Write(Frames.Count);
            w.Write(Rerecords);
            w.Write(Author); w.Write(Description);
            if (StartState != null) { w.Write(StartState.Length); w.Write(StartState); }
            int n = Frames.Count;
            var raw = new byte[n * PortInput.Size];
            Span<byte> tmp = stackalloc byte[PortInput.Size];
            for (int f = 0; f < n; f++)
            {
                Frames[f].WriteTo(tmp);
                for (int b = 0; b < PortInput.Size; b++) raw[b * n + f] = tmp[b];
            }
            var comp = new MemoryStream();
            using (var z = new BrotliStream(comp, CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
            w.Write((byte)1); w.Write(raw.Length);
            if (v2) { w.Write((int)comp.Length); w.Write(comp.ToArray()); WriteExtensions(w); }
            else w.Write(comp.ToArray());
        }
        return ms.ToArray();
    }

    void WriteExtensions(BinaryWriter w)
    {
        var blocks = new List<(string, byte[])>();
        if (Lag.Count > 0)
        {
            var b = new byte[4 + (Lag.Count + 7) / 8];
            BitConverter.TryWriteBytes(b, Lag.Count);
            for (int i = 0; i < Lag.Count; i++) if (Lag[i]) b[4 + i / 8] |= (byte)(1 << (i & 7));
            blocks.Add(("lag", b));
        }
        if (CpuRevision != CpuRevision.Auto || PpuRevision != PpuRevision.Auto)
            blocks.Add(("console", new[] { (byte)CpuRevision, (byte)PpuRevision }));
        if (System != ConsoleSystem.Nes) blocks.Add(("system", new[] { Platforms.IsPlugin(System) ? Platforms.WireExternal : (byte)System }));
        if (Platforms.IsPlugin(System)) blocks.Add(("platform", Encoding.UTF8.GetBytes(Platforms.IdOf(System)))); // a plugin platform, by its id
        if (PicturesBlock() is { } pictures) blocks.Add(("pictures", pictures));
        if (Bios is { } bios) blocks.Add(("bios", BitConverter.GetBytes(bios)));
        if (MsuChip) blocks.Add(("msu1", new byte[] { 1 }));
        if (Options is { Length: > 0 and <= 64 } options) blocks.Add(("options", options));
        if (!Enhancements.Shared.IsOff)
        {
            var m = new MemoryStream();
            using (var mw = new BinaryWriter(m, Encoding.UTF8, true)) Enhancements.Write(mw);
            blocks.Add(("enhance", m.ToArray()));
        }
        if (HasTail()) blocks.Add(("tail", TailBlock()));
        if (Markers.Count > 0)
        {
            var m = new MemoryStream();
            using (var mw = new BinaryWriter(m, Encoding.UTF8, true))
            {
                mw.Write(Markers.Count);
                foreach (var (f, note) in Markers) { mw.Write(f); mw.Write(note ?? ""); }
            }
            blocks.Add(("markers", m.ToArray()));
        }
        if (Branches.Count > 0)
        {
            var m = new MemoryStream();
            using (var mw = new BinaryWriter(m, Encoding.UTF8, true))
            {
                mw.Write(Branches.Count);
                foreach (var br in Branches)
                {
                    mw.Write(br.Name ?? ""); mw.Write(br.Frame); mw.Write(br.Time.ToUnixTimeMilliseconds());
                    var inner = br.Input.ToBytes();
                    mw.Write(inner.Length); mw.Write(inner);
                    mw.Write(br.State?.Length ?? 0); if (br.State != null) mw.Write(br.State);
                }
            }
            blocks.Add(("branches", m.ToArray()));
        }
        w.Write((ushort)blocks.Count);
        foreach (var (tag, data) in blocks) { w.Write(tag); w.Write(data.Length); w.Write(data); }
    }

    void ReadExtensions(BinaryReader r)
    {
        int n = r.ReadUInt16();
        for (int i = 0; i < n; i++)
        {
            string tag = r.ReadString();
            int len = r.ReadInt32();
            if (len < 0 || len > r.BaseStream.Length - r.BaseStream.Position) throw new EndOfStreamException();
            var data = r.ReadBytes(len);
            using var br = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            switch (tag)
            {
                case "lag":
                {
                    int cnt = br.ReadInt32();
                    if (cnt < 0 || (cnt + 7) / 8 > len - 4) throw new InvalidDataException("Bad lag block");
                    Lag.Clear(); Lag.Capacity = cnt;
                    for (int k = 0; k < cnt; k++) Lag.Add((data[4 + k / 8] >> (k & 7) & 1) != 0);
                    break;
                }
                case "console":
                    if (len >= 2) { CpuRevision = (CpuRevision)data[0]; PpuRevision = (PpuRevision)data[1]; }
                    break;
                case "system":
                    if (len >= 1 && data[0] != Platforms.WireExternal) System = (ConsoleSystem)data[0];
                    else if (len >= 1 && PlatformId == null) System = (ConsoleSystem)Platforms.WireExternal; // the "platform" block names it
                    break;
                case "platform":
                    PlatformId = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 64));
                    System = Platforms.Find(PlatformId) is { IsBuiltIn: false } pe ? pe.System : (ConsoleSystem)Platforms.WireExternal;
                    break;
                case "pictures":
                    ReadPictures(data);
                    break;
                case "bios":
                    if (len >= 4) Bios = br.ReadUInt32();
                    break;
                case "msu1":
                    MsuChip = len >= 1 && data[0] == 1;
                    break;
                case "options":
                    Options = data.AsSpan(0, Math.Min(data.Length, 64)).ToArray();
                    break;
                case "enhance":
                    if (len >= 2) Enhancements = Enhancements.Read(br);
                    break;
                case "tail":
                    ReadTail(data);
                    break;
                case "markers":
                {
                    int cnt = br.ReadInt32();
                    for (int k = 0; k < cnt; k++) { int f = br.ReadInt32(); Markers[f] = br.ReadString(); }
                    break;
                }
                case "branches":
                {
                    int cnt = br.ReadInt32();
                    for (int k = 0; k < cnt; k++)
                    {
                        var b = new MovieBranch { Name = br.ReadString(), Frame = br.ReadInt32(), Time = DateTimeOffset.FromUnixTimeMilliseconds(br.ReadInt64()) };
                        int il = br.ReadInt32(); b.Input = FromBytes(br.ReadBytes(il));
                        int sl = br.ReadInt32(); b.State = sl > 0 ? br.ReadBytes(sl) : null;
                        Branches.Add(b);
                    }
                    break;
                }
            }
        }
    }

    public static Movie FromBytes(byte[] data)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "NMOV") throw new InvalidDataException("Not a movie file");
            int ver = r.ReadUInt16();
            if (ver != Version && ver != Version2) throw new InvalidDataException("Unsupported movie version " + ver);
            var m = new Movie { RomCrc = r.ReadUInt32(), Region = (Region)r.ReadByte() };
            byte start = r.ReadByte();
            var id = r.ReadBytes(16);
            if (id.Length != 16) throw new EndOfStreamException();
            m.Id = new Guid(id);
            m.InputConfig = new InputConfig { Port1 = (PortDevice)r.ReadByte(), Port2 = (PortDevice)r.ReadByte(), Expansion = (ExpansionDevice)r.ReadByte(), FourScore = r.ReadBoolean() };
            int n = r.ReadInt32();
            m.Rerecords = r.ReadUInt32();
            m.Author = r.ReadString(); m.Description = r.ReadString();
            if (n < 0 || n > 100_000_000) throw new InvalidDataException("Bad frame count");
            if (start == 1)
            {
                int sl = r.ReadInt32();
                if (sl < 0 || sl > data.Length - r.BaseStream.Position) throw new EndOfStreamException(); // a negative length threw ArgumentOutOfRange
                m.StartState = r.ReadBytes(sl);
            }
            byte comp = r.ReadByte(); int rawLen = r.ReadInt32();
            if (rawLen != n * PortInput.Size) throw new InvalidDataException("Bad payload size");
            byte[] raw;
            int storedLen = ver >= Version2 ? r.ReadInt32() : data.Length - (int)r.BaseStream.Position;
            if (storedLen < 0 || storedLen > data.Length - (int)r.BaseStream.Position) throw new EndOfStreamException();
            var rest = new MemoryStream(data, (int)r.BaseStream.Position, storedLen);
            if (comp == 1)
            {
                // grows with the data actually decompressed: the frame count in the header alone could ask for 1.2 GB
                using var z = new BrotliStream(rest, CompressionMode.Decompress);
                raw = ReadUpTo(z, rawLen);
            }
            else
            {
                if (rawLen > storedLen) throw new EndOfStreamException();
                raw = new byte[rawLen]; rest.ReadExactly(raw);
            }
            Span<byte> tmp = stackalloc byte[PortInput.Size];
            m.Frames.Capacity = n;
            for (int f = 0; f < n; f++)
            {
                for (int b = 0; b < PortInput.Size; b++) tmp[b] = raw[b * n + f];
                m.Frames.Add(PortInput.ReadFrom(tmp));
            }
            if (ver >= Version2)
            {
                r.BaseStream.Position += storedLen;
                m.ReadExtensions(r);
            }
            return m;
        }
        catch (EndOfStreamException) { throw new InvalidDataException("Movie file is truncated"); }
    }

    bool HasTail()
    {
        foreach (var f in Frames) if (!f.TailEmpty) return true;
        return false;
    }

    byte[] TailBlock()
    {
        int n = Frames.Count;
        const int T = InputFrame.TailBytes;
        var raw = new byte[n * T];
        for (int f = 0; f < n; f++)
        {
            var t = Frames[f].Tail;
            for (int b = 0; b < T; b++) raw[b * n + f] = t[b];
        }
        var comp = new MemoryStream();
        using (var z = new BrotliStream(comp, CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
        var block = new byte[5 + comp.Length];
        block[0] = TailFormat;
        BitConverter.TryWriteBytes(block.AsSpan(1), raw.Length);
        comp.ToArray().CopyTo(block, 5);
        return block;
    }

    /// <summary>The tail block's format: 1 = the 20 bytes of the 32-byte frames of earlier builds (the media command in the last
    /// two), 2 = the 52 bytes of the 64-byte frame (<see cref="InputFrame.Size"/>).</summary>
    const byte TailFormat = 2;

    void ReadTail(byte[] data)
    {
        int n = Frames.Count;
        if (data.Length < 5 || data[0] is not (1 or TailFormat)) throw new InvalidDataException("Bad tail block");
        // format 1: the earlier frame's tail; its bytes keep their places, its media command (its last two) moves to the new end
        int t = data[0] == 1 ? InputFrame.EarlierSize - InputFrame.PadBytes : InputFrame.TailBytes;
        if (BitConverter.ToInt32(data, 1) != (long)n * t) throw new InvalidDataException("Bad tail block");
        byte[] raw;
        using (var z = new BrotliStream(new MemoryStream(data, 5, data.Length - 5), CompressionMode.Decompress)) raw = ReadUpTo(z, n * t);
        const int Media = InputFrame.MediaOffset - InputFrame.PadBytes;
        for (int f = 0; f < n; f++)
        {
            var p = Frames[f];
            if (t == InputFrame.TailBytes)
                for (int b = 0; b < t; b++) p.Tail[b] = raw[b * n + f];
            else
            {
                for (int b = 0; b < t - 2; b++) p.Tail[b] = raw[b * n + f];
                p.Tail[Media] = raw[(t - 2) * n + f];
                p.Tail[Media + 1] = raw[(t - 1) * n + f];
            }
            Frames[f] = p;
        }
    }

    static byte[] ReadUpTo(Stream s, int len)
    {
        var ms = new MemoryStream(Math.Min(len, 1 << 20));
        var buf = new byte[81920];
        while (ms.Length < len)
        {
            int k = s.Read(buf, 0, (int)Math.Min(buf.Length, len - ms.Length));
            if (k == 0) throw new EndOfStreamException();
            ms.Write(buf, 0, k);
        }
        return ms.Length == ms.Capacity ? ms.GetBuffer() : ms.ToArray();
    }

    public static Movie Load(string path) => FromBytes(File.ReadAllBytes(path));
    public void Save(string path) => File.WriteAllBytes(path, ToBytes());

    // ------------------------------------------------------------------ FCEUX .fm2
    // fm2 button order in a pad field: R L D U T(start) S(select) B A
    const string Fm2Buttons = "RLDUTSBA";
    static readonly byte[] Fm2Bits = { Controller.Right, Controller.Left, Controller.Down, Controller.Up, Controller.Start, Controller.Select, Controller.B, Controller.A };

    /// <summary>One fm2 input row ("|cmd|RLDUTSBA|RLDUTSBA||" with 2 pads, 4 pad fields with Four Score), no newline.</summary>
    public static string Fm2Row(in PortInput f, int pads)
    {
        var sb = new StringBuilder(32);
        int cmd = (f.Has(PortInput.FlagReset) ? 1 : 0) | (f.Has(PortInput.FlagPower) ? 2 : 0);
        sb.Append('|').Append(cmd).Append('|');
        for (int i = 0; i < pads; i++)
        {
            for (int k = 0; k < 8; k++) sb.Append((f[i] & Fm2Bits[k]) != 0 ? Fm2Buttons[k] : '.');
            sb.Append('|');
        }
        if (pads == 2) sb.Append('|');
        return sb.ToString();
    }

    /// <summary>Parses an fm2 input row (see <see cref="Fm2Row"/>); false for a non-input line. Unknown command bits are reported in <paramref name="otherCmd"/>.</summary>
    public static bool TryParseFm2Row(string line, int pads, out PortInput p, out bool otherCmd)
    {
        p = default; otherCmd = false;
        line = line.Trim();
        if (line.Length == 0 || line[0] != '|') return false;
        var parts = line.Split('|');
        if (parts.Length < 4) return false;
        if (int.TryParse(parts[1].Trim(), out int cmd))
        {
            if ((cmd & 1) != 0) p.Flags |= PortInput.FlagReset;
            if ((cmd & 2) != 0) p.Flags |= PortInput.FlagPower;
            otherCmd = (cmd & ~3) != 0;
        }
        for (int i = 0; i < pads && 2 + i < parts.Length; i++)
        {
            var s = parts[2 + i];
            if (s.Length < 8) continue;
            byte b = 0;
            for (int k = 0; k < 8; k++) if (s[k] != '.' && s[k] != ' ') b |= Fm2Bits[k];
            p[i] = b;
        }
        return true;
    }

    /// <summary>
    /// Imports an FCEUX movie (standard controllers on ports 0/1, Four Score supported). Soft reset / power commands become
    /// <see cref="PortInput.FlagReset"/> / <see cref="PortInput.FlagPower"/>. Zapper ports and FDS commands are ignored with a warning.
    /// </summary>
    public static Movie FromFm2(string text, List<string>? warnings = null)
    {
        var m = new Movie();
        bool fourScore = false, pal = false, any = false;
        var ignored = new HashSet<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line[0] != '|')
            {
                int sp = line.IndexOf(' ');
                if (sp < 0) continue;
                string key = line[..sp].Trim().ToLowerInvariant(), val = line[(sp + 1)..].Trim();
                switch (key)
                {
                    case "fourscore": fourScore = val == "1"; break;
                    case "pal": pal = val == "1"; break;
                    case "rerecordcount": if (uint.TryParse(val, out var rr)) m.Rerecords = rr; break;
                    case "comment": if (val.StartsWith("author ", StringComparison.OrdinalIgnoreCase)) m.Author = val[7..]; else m.Description += (m.Description.Length > 0 ? "\n" : "") + val; break;
                    case "port0": case "port1": if (val != "1" && val != "0") ignored.Add("device on " + key + " (only standard controllers are supported)"); break;
                    case "fds": if (val == "1") ignored.Add("FDS movie"); break;
                    case "savestate": ignored.Add("embedded savestate (movie starts from power on)"); break;
                    case "romchecksum": case "guid": case "version": case "emuversion": case "romfilename": case "newppu": case "ramoption": case "subtitle": case "port2": case "length": break;
                }
                continue;
            }
            if (!TryParseFm2Row(line, fourScore ? 4 : 2, out var p, out bool other)) continue;
            if (other) ignored.Add("FDS/VS commands");
            m.Frames.Add(p);
            any = true;
        }
        if (!any) throw new InvalidDataException("No input frames found in the fm2 file");
        m.Region = pal ? Region.Pal : Region.Ntsc;
        m.InputConfig = new InputConfig { FourScore = fourScore };
        // fm2 states the power-on moment with command 2 on the first frame only when explicitly recorded; otherwise movies start from power on anyway.
        if (warnings != null) foreach (var w in ignored) warnings.Add("Ignored: " + w);
        return m;
    }

    /// <summary>Exports to FCEUX fm2 text (pads 1-2 or 1-4 with Four Score; other devices are dropped).</summary>
    public string ToFm2()
    {
        var sb = new StringBuilder();
        sb.Append("version 3\nemuVersion 22020\nrerecordCount ").Append(Rerecords).Append('\n');
        sb.Append("palFlag ").Append(Region == Region.Pal ? 1 : 0).Append('\n');
        sb.Append("romFilename movie\nguid ").Append(Id.ToString().ToUpperInvariant()).Append('\n');
        sb.Append("fourscore ").Append(InputConfig.FourScore ? 1 : 0).Append('\n');
        sb.Append("port0 1\nport1 1\nport2 0\n");
        if (Author.Length > 0) sb.Append("comment author ").Append(Author.Replace('\n', ' ')).Append('\n');
        int pads = InputConfig.FourScore ? 4 : 2;
        foreach (var f in Frames) sb.Append(Fm2Row(f, pads)).Append("|\n");
        return sb.ToString();
    }
}

/// <summary>A TAS editor branch: an alternative input log (with its markers) and the emulation state at <see cref="Frame"/>.</summary>
public sealed class MovieBranch
{
    public string Name = "";
    public int Frame;
    public DateTimeOffset Time = DateTimeOffset.UtcNow;
    public Movie Input = new();
    /// <summary><see cref="Nes.SaveState"/> at <see cref="Frame"/> (null = replay from the movie start).</summary>
    public byte[]? State;
}

public enum MovieMode { Idle, Recording, Playing }

/// <summary>
/// Sits between the host's input sampler and the core's ApplyInput: <c>nes.ApplyInput(session.Process(sampler.Sample()))</c>.
/// Works for any <see cref="IConsoleCore"/> (frames as <see cref="InputFrame"/>; the NES's <see cref="PortInput"/> overloads
/// convert losslessly). Not thread-safe by itself: call every member under the host's emulation lock (Process runs on the
/// emulation thread).
/// </summary>
public sealed class MovieSession
{
    public MovieMode Mode { get; private set; }
    public Movie? Movie { get; private set; }
    /// <summary>Read-only playback ignores live input and never modifies the movie. Read+write playback turns into recording when a
    /// state is loaded (rerecording) and when the movie ends.</summary>
    public bool ReadOnly = true;
    /// <summary>Frames already applied (= position within the movie).</summary>
    public int Frame { get; private set; }
    public bool Active => Mode != MovieMode.Idle;
    /// <summary>Raised when playback reaches the end of a read-only movie (the host usually pauses).</summary>
    public event Action<string>? Finished;
    /// <summary>The input handed to the core by the last <see cref="Process(in InputFrame)"/> call (for an input display).</summary>
    public InputFrame LastFrame { get; private set; }
    /// <summary><see cref="LastFrame"/> as NES input.</summary>
    public PortInput LastInput => PortInput.FromFrame(LastFrame);

    InputConfig _savedCfg;
    InputLayout _layout = NesInputLayout.Instance;
    byte _pendingReset; // 0 none, else the layout's reset / power flags

    public int Length => Movie?.Length ?? 0;

    public string Describe()
    {
        if (Movie == null) return "";
        return Mode == MovieMode.Recording ? $"REC {Frame}  rerec {Movie.Rerecords}"
            : Mode == MovieMode.Playing ? $"PLAY {Frame}/{Movie.Length}{(ReadOnly ? " (RO)" : " (RW)")}" : "";
    }

    /// <summary>"A B S T ^ v &lt; &gt;" style string of pressed buttons of one pad.</summary>
    public static string Buttons(byte b)
    {
        var s = new char[8];
        string names = "RLDUTSBA";
        byte[] bits = { Controller.Right, Controller.Left, Controller.Down, Controller.Up, Controller.Start, Controller.Select, Controller.B, Controller.A };
        for (int i = 0; i < 8; i++) s[i] = (b & bits[i]) != 0 ? names[i] : '.';
        return new string(s);
    }

    /// <summary>Starts recording. From power on: the console is power-cycled first. From now: the current state is embedded.</summary>
    public Movie StartRecording(IConsoleCore core, bool fromPowerOn, string author = "", string description = "")
    {
        ArgumentNullException.ThrowIfNull(core);
        if (!core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
        Stop(core);
        var m = new Movie { RomCrc = core.ContentCrc, System = core.System, Author = author, Description = description, Bios = (core as IBiosCore)?.BiosId,
            Options = (core as IMovieOptionsCore)?.MovieOptions };
        if (core is Nes nes) { m.Region = nes.Region; m.CpuRevision = nes.CpuRevision; m.PpuRevision = nes.PpuRevision; m.InputConfig = nes.InputConfig; }
        if (core is IEnhancedCore ec)
        {
            // what runs, and what the core is then held to: a hardcore switch that ends mid-recording must not unblock the overclock
            m.Enhancements = Enhancements.Applied(ec);
            ec.Enhancements = m.Enhancements with { ColourCorrection = ec.Enhancements.ColourCorrection };
        }
        if (fromPowerOn) core.PowerOn(); else m.StartState = core.SaveState();
        Begin(core, m, MovieMode.Recording);
        return m;
    }

    /// <summary>Loads the movie's start (power on or embedded state) and starts playing it.</summary>
    public void StartPlayback(IConsoleCore core, Movie m, bool readOnly = true)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(m);
        if (!core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
        if (m.System != core.System)
            throw new InvalidDataException($"This movie was recorded on the {Platforms.NameOf(m.System, m.PlatformId)}, not the {core.SystemName()}");
        if (m.RomCrc != 0 && m.RomCrc != core.ContentCrc)
            throw new InvalidDataException($"This movie was recorded with a different ROM (movie CRC {m.RomCrc:X8}, loaded ROM {core.ContentCrc:X8})");
        if (m.StartState == null) UseMovieBios(core, m); // a start state names its own BIOS (IBiosCore)
        Stop(core);
        var nes = core as Nes;
        InputConfig? cfg = nes?.InputConfig;
        if (nes != null) nes.InputConfig = m.InputConfig;
        (core as IMovieOptionsCore)?.PlayMovieOptions(m.Options); // before the start: a start state then has its own chip timing
        try
        {
            if (m.StartState != null) core.LoadState(m.StartState);
            else
            {
                if (nes != null)
                {
                    if (m.CpuRevision != nes.CpuRevision || m.PpuRevision != nes.PpuRevision) nes.SetRevisions(m.CpuRevision, m.PpuRevision, false);
                    if (m.Region != nes.Region) nes.Region = m.Region;
                }
                core.PowerOn();
            }
        }
        catch { if (nes != null) nes.InputConfig = cfg!.Value; (core as IMovieOptionsCore)?.EndMovieOptions(); throw; }
        // the movie's enhancements (the user's colour choice stays); the hosts put their own back when it ends (EnhancementGate)
        if (core is IEnhancedCore ec) ec.Enhancements = m.Enhancements.Shared with { ColourCorrection = ec.Enhancements.ColourCorrection };
        ReadOnly = readOnly;
        Begin(core, m, MovieMode.Playing, cfg);
    }

    /// <summary>Before a power-on playback: runs the game on the BIOS the movie was recorded with (<see cref="Movie.Bios"/>).
    /// Throws <see cref="InvalidDataException"/> naming it when it is not available here. Movies without the block play on the BIOS in use.</summary>
    public static void UseMovieBios(IConsoleCore core, Movie m)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(m);
        if (m.Bios is not { } id || core is not IBiosCore bc || bc.BiosId is not { } now || now == id) return;
        if (!bc.UseBios(id)) throw new InvalidDataException(BiosIds.Missing(core.System, id, "movie"));
    }

    void Begin(IConsoleCore core, Movie m, MovieMode mode, InputConfig? restore = null)
    {
        var nes = core as Nes;
        _savedCfg = restore ?? nes?.InputConfig ?? default;
        _layout = core.Input;
        Movie = m; Mode = mode; Frame = 0; _pendingReset = 0;
        if (nes != null) nes.ReduceSlowdownBlocked = true; // input replay must be exact; the host lifts it after the movie (Nes.Slowdown.cs)
    }

    public void Stop(IConsoleCore core)
    {
        if (Mode == MovieMode.Idle) return;
        if (core is Nes nes) nes.InputConfig = _savedCfg;
        (core as IMovieOptionsCore)?.EndMovieOptions();
        Mode = MovieMode.Idle;
    }

    /// <summary>Frames of the running movie are kept after Stop so the host can save it; call <see cref="Clear"/> to drop it.</summary>
    public void Clear() { Movie = null; Frame = 0; }

    /// <summary>
    /// A reset requested by the user while a movie is active must travel through the input stream, or playback would desync.
    /// Returns true when the request was queued (recording); false when the host should act directly (idle) - during playback it is refused (also false, see <see cref="Mode"/>).
    /// </summary>
    public bool QueueReset(bool power)
    {
        if (Mode != MovieMode.Recording) return false;
        _pendingReset |= power ? _layout.PowerFlag : _layout.ResetFlag;
        return true;
    }

    /// <summary>Returns the input to apply for the next frame.</summary>
    public InputFrame Process(in InputFrame live)
    {
        switch (Mode)
        {
            case MovieMode.Recording:
            {
                var p = live;
                p[_layout.FlagsOffset] |= _pendingReset; _pendingReset = 0;
                Movie!.Frames.Add(PortInput.FromFrame(p)); Frame++;
                return LastFrame = p;
            }
            case MovieMode.Playing:
            {
                var m = Movie!;
                if (Frame < m.Frames.Count) return LastFrame = m.Frames[Frame++].ToFrame();
                if (!ReadOnly) { Mode = MovieMode.Recording; return Process(live); } // keep going: append
                Mode = MovieMode.Idle;
                Finished?.Invoke("Movie finished (" + m.Frames.Count + " frames)");
                return LastFrame = live;
            }
            default:
                return LastFrame = live;
        }
    }

    /// <summary>NES hosts: <see cref="Process(in InputFrame)"/> with the NES's input type.</summary>
    public PortInput Process(in PortInput live) => PortInput.FromFrame(Process(live.ToFrame()));

    /// <summary>Call after the frame that followed <see cref="Process(in InputFrame)"/> ran: stores its lag flag in the movie.</summary>
    public void AfterFrame(IConsoleCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (Movie == null || Frame <= 0 || Mode == MovieMode.Idle) return;
        Movie.SetLag(Frame - 1, core.LagFrame); // derived data: also filled in during read-only playback
    }

    /// <summary>"REC", "PLAY RO", "PLAY RW" or "" (OSD).</summary>
    public string ModeText => Mode == MovieMode.Recording ? "REC" : Mode == MovieMode.Playing ? (ReadOnly ? "PLAY RO" : "PLAY RW") : "";

    // ------------------------------------------------------------------ save states
    /// <summary>20 bytes (movie id + frame position) to store next to a save state made while a movie is active; null otherwise.</summary>
    public byte[]? Marker()
    {
        if (Mode == MovieMode.Idle || Movie == null) return null;
        var b = new byte[20];
        Movie.Id.TryWriteBytes(b);
        BitConverter.TryWriteBytes(b.AsSpan(16), Frame);
        return b;
    }

    /// <summary>Call BEFORE loading a state. Returns an error text if the state cannot be loaded now (loading is then refused), else null.</summary>
    public string? ValidateLoad(byte[]? marker)
    {
        if (Mode == MovieMode.Idle) return null;
        if (marker == null || marker.Length != 20 || new Guid(marker.AsSpan(0, 16)) != Movie!.Id)
            return "This save state does not belong to the current movie (stop the movie first)";
        int f = BitConverter.ToInt32(marker, 16);
        if (f < 0 || f > Movie.Frames.Count) return "This save state is from a later, discarded part of the movie";
        return null;
    }

    /// <summary>Call after a successful load. Read-only playback just seeks; recording / read+write playback truncates the movie (rerecord).</summary>
    public void CommitLoad(byte[]? marker)
    {
        if (Mode == MovieMode.Idle || marker == null) return;
        int f = BitConverter.ToInt32(marker, 16);
        _pendingReset = 0;
        if (Mode == MovieMode.Playing && ReadOnly) { Frame = f; return; }
        Movie!.Frames.RemoveRange(f, Movie.Frames.Count - f);
        Movie.TrimLag(f);
        Movie.TrimPictures(f);
        foreach (var k in Movie.Markers.Keys.Where(k => k >= f).ToList()) Movie.Markers.Remove(k);
        Movie.Rerecords++;
        Frame = f;
        Mode = MovieMode.Recording;
    }
}
