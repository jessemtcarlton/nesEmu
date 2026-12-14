using System.IO.Compression;
using System.Text;

namespace NesCore;

/// <summary>
/// An input recording (".nesmov"). Layout (little endian): "NMOV", u16 version, u32 ROM CRC32, u8 region, u8 start type
/// (0 = power on, 1 = embedded save state), 16-byte id, InputConfig (Port1, Port2, Expansion, FourScore: 4 bytes), u32 frame count,
/// u32 rerecords, author + description (length-prefixed UTF-8), [u32 length + save state blob], u8 compression (0 raw, 1 Brotli),
/// u32 raw size, payload. The payload is the PortInput stream stored column-wise (all byte 0 of every frame, then byte 1, ...) so
/// it compresses very well. Deterministic: feed the frames to <see cref="Nes.ApplyInput"/> before each RunFrame.
/// </summary>
public sealed class Movie
{
    public const string Extension = ".nesmov";
    const int Version = 1;

    /// <summary>Stable identity; save states made during the movie refer to it (see <see cref="MovieSession"/>).</summary>
    public Guid Id = Guid.NewGuid();
    /// <summary>CRC32 of the ROM the movie was made with (0 = unknown, e.g. imported from fm2: not checked).</summary>
    public uint RomCrc;
    public Region Region;
    public InputConfig InputConfig;
    /// <summary>Output of <see cref="Nes.SaveState"/> when recording started mid-game; null = starts from power on.</summary>
    public byte[]? StartState;
    public uint Rerecords;
    public string Author = "", Description = "";
    public readonly List<PortInput> Frames = new();

    public int Length => Frames.Count;
    public double Seconds => Frames.Count / (Region == Region.Pal ? 50.0070 : 60.0988);

    // ------------------------------------------------------------------ binary format
    public byte[] ToBytes()
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write(Encoding.ASCII.GetBytes("NMOV"));
            w.Write((ushort)Version);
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
            w.Write((byte)1); w.Write(raw.Length); w.Write(comp.ToArray());
        }
        return ms.ToArray();
    }

    public static Movie FromBytes(byte[] data)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "NMOV") throw new InvalidDataException("Not a movie file");
            int ver = r.ReadUInt16();
            if (ver != Version) throw new InvalidDataException("Unsupported movie version " + ver);
            var m = new Movie { RomCrc = r.ReadUInt32(), Region = (Region)r.ReadByte() };
            byte start = r.ReadByte();
            m.Id = new Guid(r.ReadBytes(16));
            m.InputConfig = new InputConfig { Port1 = (PortDevice)r.ReadByte(), Port2 = (PortDevice)r.ReadByte(), Expansion = (ExpansionDevice)r.ReadByte(), FourScore = r.ReadBoolean() };
            int n = r.ReadInt32();
            m.Rerecords = r.ReadUInt32();
            m.Author = r.ReadString(); m.Description = r.ReadString();
            if (n < 0 || n > 100_000_000) throw new InvalidDataException("Bad frame count");
            if (start == 1) { int sl = r.ReadInt32(); m.StartState = r.ReadBytes(sl); if (m.StartState.Length != sl) throw new EndOfStreamException(); }
            byte comp = r.ReadByte(); int rawLen = r.ReadInt32();
            if (rawLen != n * PortInput.Size) throw new InvalidDataException("Bad payload size");
            byte[] raw;
            var rest = new MemoryStream(data, (int)r.BaseStream.Position, data.Length - (int)r.BaseStream.Position);
            if (comp == 1)
            {
                raw = new byte[rawLen];
                using var z = new BrotliStream(rest, CompressionMode.Decompress);
                z.ReadExactly(raw);
            }
            else { raw = new byte[rawLen]; rest.ReadExactly(raw); }
            Span<byte> tmp = stackalloc byte[PortInput.Size];
            m.Frames.Capacity = n;
            for (int f = 0; f < n; f++)
            {
                for (int b = 0; b < PortInput.Size; b++) tmp[b] = raw[b * n + f];
                m.Frames.Add(PortInput.ReadFrom(tmp));
            }
            return m;
        }
        catch (EndOfStreamException) { throw new InvalidDataException("Movie file is truncated"); }
    }

    public static Movie Load(string path) => FromBytes(File.ReadAllBytes(path));
    public void Save(string path) => File.WriteAllBytes(path, ToBytes());

    // ------------------------------------------------------------------ FCEUX .fm2
    // fm2 button order in a pad field: R L D U T(start) S(select) B A
    const string Fm2Buttons = "RLDUTSBA";
    static readonly byte[] Fm2Bits = { Controller.Right, Controller.Left, Controller.Down, Controller.Up, Controller.Start, Controller.Select, Controller.B, Controller.A };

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
            var parts = line.Split('|');
            if (parts.Length < 4) continue;
            var p = new PortInput();
            if (int.TryParse(parts[1].Trim(), out int cmd))
            {
                if ((cmd & 1) != 0) p.Flags |= PortInput.FlagReset;
                if ((cmd & 2) != 0) p.Flags |= PortInput.FlagPower;
                if ((cmd & ~3) != 0) ignored.Add("FDS/VS commands");
            }
            int pads = fourScore ? 4 : 2;
            for (int i = 0; i < pads && 2 + i < parts.Length; i++)
            {
                var s = parts[2 + i];
                if (s.Length < 8) continue;
                byte b = 0;
                for (int k = 0; k < 8; k++) if (s[k] != '.' && s[k] != ' ') b |= Fm2Bits[k];
                p[i] = b;
            }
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
        foreach (var f in Frames)
        {
            int cmd = (f.Has(PortInput.FlagReset) ? 1 : 0) | (f.Has(PortInput.FlagPower) ? 2 : 0);
            sb.Append('|').Append(cmd).Append('|');
            int pads = InputConfig.FourScore ? 4 : 2;
            for (int i = 0; i < pads; i++)
            {
                for (int k = 0; k < 8; k++) sb.Append((f[i] & Fm2Bits[k]) != 0 ? Fm2Buttons[k] : '.');
                sb.Append('|');
            }
            if (pads == 2) sb.Append('|');
            sb.Append("|\n");
        }
        return sb.ToString();
    }
}

public enum MovieMode { Idle, Recording, Playing }

/// <summary>
/// Sits between the host's input sampler and <see cref="Nes.ApplyInput"/>: <c>nes.ApplyInput(session.Process(sampler.Sample()))</c>.
/// Not thread-safe by itself: call every member under the host's emulation lock (Process runs on the emulation thread).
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
    /// <summary>The input handed to the core by the last <see cref="Process"/> call (for an input display).</summary>
    public PortInput LastInput { get; private set; }

    InputConfig _savedCfg;
    int _pendingReset; // 0 none, else PortInput flags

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
    public Movie StartRecording(Nes nes, bool fromPowerOn, string author = "", string description = "")
    {
        if (!nes.IsLoaded) throw new InvalidOperationException("No ROM loaded");
        Stop(nes);
        var m = new Movie { RomCrc = nes.Cart!.Crc, Region = nes.Region, InputConfig = nes.InputConfig, Author = author, Description = description };
        if (fromPowerOn) nes.PowerOn(); else m.StartState = nes.SaveState();
        Begin(nes, m, MovieMode.Recording);
        return m;
    }

    /// <summary>Loads the movie's start (power on or embedded state) and starts playing it.</summary>
    public void StartPlayback(Nes nes, Movie m, bool readOnly = true)
    {
        if (!nes.IsLoaded) throw new InvalidOperationException("No ROM loaded");
        if (m.RomCrc != 0 && m.RomCrc != nes.Cart!.Crc)
            throw new InvalidDataException($"This movie was recorded with a different ROM (movie CRC {m.RomCrc:X8}, loaded ROM {nes.Cart.Crc:X8})");
        Stop(nes);
        var cfg = nes.InputConfig;
        nes.InputConfig = m.InputConfig;
        try
        {
            if (m.StartState != null) nes.LoadState(m.StartState);
            else { if (m.Region != nes.Region) nes.Region = m.Region; nes.PowerOn(); }
        }
        catch { nes.InputConfig = cfg; throw; }
        ReadOnly = readOnly;
        Begin(nes, m, MovieMode.Playing, cfg);
    }

    void Begin(Nes nes, Movie m, MovieMode mode, InputConfig? restore = null)
    {
        _savedCfg = restore ?? nes.InputConfig;
        Movie = m; Mode = mode; Frame = 0; _pendingReset = 0;
    }

    public void Stop(Nes nes)
    {
        if (Mode == MovieMode.Idle) return;
        nes.InputConfig = _savedCfg;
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
        _pendingReset |= power ? PortInput.FlagPower : PortInput.FlagReset;
        return true;
    }

    /// <summary>Returns the input to apply for the next frame.</summary>
    public PortInput Process(in PortInput live)
    {
        switch (Mode)
        {
            case MovieMode.Recording:
            {
                var p = live;
                p.Flags |= (byte)_pendingReset; _pendingReset = 0;
                Movie!.Frames.Add(p); Frame++;
                return LastInput = p;
            }
            case MovieMode.Playing:
            {
                var m = Movie!;
                if (Frame < m.Frames.Count) return LastInput = m.Frames[Frame++];
                if (!ReadOnly) { Mode = MovieMode.Recording; return Process(live); } // keep going: append
                Mode = MovieMode.Idle;
                Finished?.Invoke("Movie finished (" + m.Frames.Count + " frames)");
                return LastInput = live;
            }
            default:
                return LastInput = live;
        }
    }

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
        Movie.Rerecords++;
        Frame = f;
        Mode = MovieMode.Recording;
    }
}
