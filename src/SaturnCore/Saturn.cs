using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NesCore.Media;
using NesCore.Systems;

namespace SaturnCore;

/// <summary>
/// The Sega Saturn as a BeamRacer core (in progress): a disc (.cue, .ccd, .iso, .chd) on the user's BIOS, two digital pads
/// through the SMPC, the 32 KB backup RAM as the game's battery save; save states, rewind and run-ahead (the big memories
/// saved as pages, the zero ones as a bit); the memory spaces for the debugger and RAM search. The machine is
/// <see cref="SaturnBus"/> (docs/site/cores/saturn.md).
/// </summary>
public sealed partial class Saturn : ICartridgeCore, IBiosCore, IMediaCore
{
    public static readonly string[] DiscExtensions = [".cue", ".ccd", ".iso", ".chd"];

    public SaturnBus Machine { get; } = new();

    /// <summary>The BIOS: set by the host (the chosen file, the library's store). Null: none, and loading fails with
    /// <see cref="SaturnBiosFile.MissingMessage"/>.</summary>
    [NonState] public Func<SaturnBios?>? BiosProvider;
    /// <summary>The console's area code for INTBACK (1 Japan, 4 North America, 0Ch Europe, ...; the Saturn settings' region).</summary>
    [NonState] public byte AreaCode = 4;
    /// <summary>The battery-kept clock's time at power on, as the console's own clock would have it (null: the clock is
    /// unset, and the BIOS asks for the language and the time first). The apps give the computer's local time; the tests a
    /// fixed one.</summary>
    [NonState] public DateTime? ClockAtPowerOn;
    [NonState] SaturnBios? _bios;
    [NonState] readonly MediaBay _media = new([new MediaSlot("cd", "CD drive", MediaKind.CdRom, RomFiles.CdExtensions)]);
    [NonState] CdImage[] _discs = [];
    [NonState] bool _quietMedia;
    int _discIndex = -1;

    [NonState] uint _contentCrc;
    [NonState] bool _loaded;
    [NonState] int _specDepth;
    [NonState] MemoryStream? _stateBody;
    [NonState] MemorySpace[]? _memory;
    [NonState] byte[]? _bootState;
    [NonState] readonly uint[] _frame = new uint[Vdp2.MaxWidth * Vdp2.MaxHeight];

    public long Frames;
    public bool Lag;
    public readonly ushort[] PadFrame = new ushort[2];

    public Saturn() => _media.Changed += OnMediaChanged;

    // ------------------------------------------------------------------ loading

    public IReadOnlyList<CdImage> Discs => _discs;
    public SaturnBios? Bios => _bios;

    /// <summary>Loads a game of one or more discs with disc <paramref name="first"/> in the drive, and powers on; the core owns
    /// the discs from here. Throws <see cref="InvalidDataException"/> without a BIOS (<see cref="SaturnBiosFile.MissingMessage"/>)
    /// and for a disc that is not a Saturn game (the discs are not closed then).</summary>
    public void LoadDiscs(IReadOnlyList<CdImage> discs, IReadOnlyList<(string Name, string FileName)> names, int first)
    {
        ArgumentNullException.ThrowIfNull(discs);
        ArgumentNullException.ThrowIfNull(names);
        if (discs.Count == 0 || names.Count != discs.Count || (uint)first >= (uint)discs.Count) throw new ArgumentException("No disc to load", nameof(discs));
        if (!IsSaturnDisc(discs[first])) throw new InvalidDataException("This disc is not a Saturn game (its first sector does not start SEGA SEGASATURN).");
        var bios = BiosProvider?.Invoke() ?? throw new InvalidDataException(SaturnBiosFile.MissingMessage);
        CloseDiscs();
        _discs = [.. discs];
        var set = new MediaSet();
        for (int i = 0; i < _discs.Length; i++) set.Add(new MediaImage(names[i].Name, names[i].FileName, _discs[i].Identity()) { ReadOnly = true });
        _quietMedia = true;
        try { _media.Load(set); _media.Insert(0, first); }
        finally { _quietMedia = false; }
        _discIndex = first;
        _contentCrc = _discs[0].Id;
        Start(bios);
    }

    /// <summary>Starts the BIOS with the drive empty (its CD player and memory manager).</summary>
    public void LoadBiosOnly()
    {
        var bios = BiosProvider?.Invoke() ?? throw new InvalidDataException(SaturnBiosFile.MissingMessage);
        CloseDiscs();
        _discIndex = -1;
        _program = null;
        _setup = null;
        _contentCrc = bios.Crc;
        Start(bios);
    }

    /// <summary>A program with no BIOS at all (the tests): <paramref name="image"/> is put at <paramref name="address"/> in
    /// work RAM, the reset vectors point at it (PC <paramref name="entry"/>, stack at the top of high work RAM) and the master
    /// starts there. <paramref name="setup"/> runs after each power on (before the boot state is taken), to put more in
    /// memory or set registers.</summary>
    public void LoadProgram(byte[] image, uint address, uint entry, Action<SaturnBus>? setup = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        var rom = new byte[SaturnBios.Size];
        BinaryPrimitives.WriteUInt32BigEndian(rom, entry);
        BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(4), 0x06100000);
        CloseDiscs();
        _discIndex = -1;
        _program = (image, address);
        _setup = setup;
        _contentCrc = RomPatcher.Crc32(image);
        Start(SaturnBios.FromImage(rom));
    }
    [NonState] (byte[] Image, uint Address)? _program;
    [NonState] Action<SaturnBus>? _setup;

    /// <summary>A disc whose first data sector starts "SEGA SEGASATURN ".</summary>
    public static bool IsSaturnDisc(CdImage disc)
    {
        ArgumentNullException.ThrowIfNull(disc);
        if (disc.FirstDataTrack is not { } t) return false;
        Span<byte> user = stackalloc byte[2048];
        return disc.ReadUser(t.Start, user) && user[..16].SequenceEqual("SEGA SEGASATURN "u8);
    }

    void Start(SaturnBios bios)
    {
        _bios = bios;
        Machine.SetBios(bios.Image);
        Machine.Cd.Insert(_discIndex >= 0 ? _discs[_discIndex] : null);
        // an empty backup RAM (no battery file yet) starts formatted: games refuse one that is not ("the system memory is not
        // ready for use", Mega Man 8, Road Rash, Gals Panic SS)
        if (!Machine.Backup.AsSpan().ContainsAnyExcept((byte)0)) FormattedBackup().CopyTo(Machine.Backup, 0);
        _loaded = true;
        _bootState = null;
        PowerOn();
        using var boot = new MemoryStream();
        SaveStateRaw(boot);
        _bootState = boot.ToArray();
    }

    public void CloseDiscs()
    {
        foreach (var d in _discs) d.Dispose();
        _discs = [];
        Machine.Cd.Insert(null);
        _media.Load(new MediaSet());
    }

    /// <summary>A disc for the tests (not owned: the caller closes it).</summary>
    public void InsertTestDisc(CdImage? disc) => Machine.Cd.Insert(disc);

    // ------------------------------------------------------------------ media

    public MediaBay? Media => _media;

    void OnMediaChanged(int slot)
    {
        if (_quietMedia || slot != 0) return;
        _discIndex = _media.Mounted(0);
        Machine.Cd.Insert(_discIndex >= 0 && _discIndex < _discs.Length ? _discs[_discIndex] : null);
    }

    void RestoreDisc()
    {
        if (_discIndex >= _discs.Length) _discIndex = _discs.Length - 1;
        var keep = Machine.Cd.Disc;
        Machine.Cd.Disc = _discIndex >= 0 ? _discs[_discIndex] : keep;
        _quietMedia = true;
        try
        {
            if (_discIndex >= 0) _media.Insert(0, _discIndex);
        }
        finally { _quietMedia = false; }
    }

    // ------------------------------------------------------------------ IConsoleCore

    public ConsoleSystem System => ConsoleSystem.Saturn;
    public bool IsLoaded => _loaded;
    public uint ContentCrc => _contentCrc;
    public double FrameRate => Machine.ClockHz / (double)(Machine.LineStates * Machine.LinesPerFrame);
    public string RegionName => AreaCode switch { 1 => "Japan NTSC", 0x0C => "PAL", _ => "NTSC" };
    public int FrameWidth => Machine.Vdp2.Width;
    public int FrameHeight => Machine.Vdp2.Height;
    public uint[] FrameBuffer => _frame;
    public int AudioChannels => 2;
    public bool LagFrame => Lag;
    public long FrameCount => Frames;

    public InputLayout Input => Layout;

    /// <summary>The digital pad's buttons in the frame (bytes 0-1 pad 1, 2-3 pad 2), the reset and power flags in byte 11 (where
    /// the Super NES and Mega Drive frames have them, so the apps' frame of two 16-bit pads carries them as it is).</summary>
    public static readonly string[] PadButtons = ["Up", "Down", "Left", "Right", "A", "B", "C", "X", "Y", "Z", "L", "R", "Start"];
    public const int FlagsByte = 11;

    public static readonly InputLayout Layout = new(
        [new InputPort("Pad 1", PadButtons, 0, 2), new InputPort("Pad 2", PadButtons, 2, 2)], FlagsByte, PortInput.FlagReset, PortInput.FlagPower);

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Machine.Smpc.ResetButton();
        _media.Apply(frame);
        PadFrame[0] = (ushort)(frame[0] | frame[1] << 8);
        PadFrame[1] = (ushort)(frame[2] | frame[3] << 8);
        Machine.Smpc.Pads[0] = PadFrame[0];
        Machine.Smpc.Pads[1] = PadFrame[1];
    }

    public uint GetPortButtons(int port) => port is 0 or 1 ? PadFrame[port] : 0u;

    public void SetPortButtons(int port, uint buttons)
    {
        if (port is not (0 or 1)) return;
        PadFrame[port] = (ushort)buttons;
        Machine.Smpc.Pads[port] = (ushort)buttons;
    }

    public bool RunFrame()
    {
        if (!_loaded) return false;
        long reads = Machine.Smpc.PadReads;
        Machine.RunFrame();
        Frames++;
        Lag = Machine.Smpc.PadReads == reads;
        if (_specDepth == 0) CopyFrame();
        PumpAudio();
        return true;
    }

    void CopyFrame()
    {
        var v = Machine.Vdp2;
        int w = v.Width, h = v.Height;
        for (int y = 0; y < h; y++)
        {
            var src = v.Frame.AsSpan(y * Vdp2.MaxWidth, w);
            var dst = _frame.AsSpan(y * w, w);
            for (int x = 0; x < w; x++) dst[x] = 0xFF000000u | (uint)src[x];
        }
    }

    /// <summary>The reset button: an NMI when the game allowed it (RESENAB), as on the console.</summary>
    public void Reset() => Machine.Smpc.ResetButton();

    public void PowerOn()
    {
        if (_bootState != null) { LoadStateRaw(_bootState); return; }
        Machine.Smpc.AreaCode = AreaCode;
        // the PAL areas (Asia PAL Ah, Europe Ch, South America PAL Dh: SMPC manual, area codes) run at 50 Hz
        Machine.Pal = AreaCode is 0x0A or 0x0C or 0x0D;
        Machine.PowerOn();
        if (ClockAtPowerOn is { } c)
        {
            Machine.Smpc.TimeSet = true;
            Machine.Smpc.RtcSeconds = Smpc.SecondsOf(Math.Clamp(c.Year, 1980, 2099), c.Month, c.Day, c.Hour, c.Minute, c.Second);
        }
        if (_program is { } p)
        {
            for (int i = 0; i < p.Image.Length; i++) Machine.Poke8(p.Address + (uint)i, p.Image[i]);
            _setup?.Invoke(Machine);
        }
        Frames = 0;
    }

    public bool CanRunAhead => _loaded;
    public bool Speculating => _specDepth > 0;
    public void BeginSpeculation() => _specDepth++;
    public void EndSpeculation() { if (_specDepth > 0) _specDepth--; }

    // ------------------------------------------------------------------ battery: the backup RAM

    byte[]? IConsoleCore.BatteryRam => GetBatteryRam();
    public bool HasBattery => true;
    public byte[]? GetBatteryRam() => (byte[])Machine.Backup.Clone();

    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        int n = Math.Min(data.Length, SaturnBus.BackupSize);
        data[..n].CopyTo(Machine.Backup);
        if (_loaded && _bootState != null)
        {
            var keep = _bootState;
            _bootState = null;
            LoadStateRaw(keep, true);
            data[..n].CopyTo(Machine.Backup);
            using var boot = new MemoryStream();
            SaveStateRaw(boot);
            _bootState = boot.ToArray();
        }
    }

    /// <summary>An empty backup RAM as the BIOS formats it (unverified: "BackUpRam Format" repeated over the first 64 bytes). The
    /// BIOS did not format an all-zero one when booting a disc, and Mega Man 8, Road Rash, Sonic R and Gals Panic SS then stop
    /// at "the system memory is not ready for use"; with this header they go on. An empty backup RAM is given it at load.</summary>
    public static byte[] FormattedBackup()
    {
        var b = new byte[SaturnBus.BackupSize];
        var head = "BackUpRam Format"u8;
        for (int i = 0; i < 64; i++) b[i] = head[i % 16];
        return b;
    }

    public uint? BiosId => _bios?.Crc;

    public bool UseBios(uint id)
    {
        if (_bios?.Crc == id) return true;
        var b = BiosProvider?.Invoke();
        if (b == null || b.Crc != id) return false;
        _bios = b;
        Machine.SetBios(b.Image);
        return true;
    }

    // ------------------------------------------------------------------ audio

    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly object _ringLock = new();
    [NonState] long _resamplePhase;
    [NonState] float _prevL, _prevR;
    const int RingFrames = 16384;

    public int SampleRate { get; set; } = 48000;

    void PumpAudio()
    {
        var s = Machine.Scsp;
        int rate = SampleRate <= 0 ? 48000 : SampleRate;
        lock (_ringLock)
        {
            while (s.OutRead != s.OutWrite)
            {
                float l = s.Out[s.OutRead] / 32768f, r = s.Out[s.OutRead + 1] / 32768f;
                s.OutRead = (s.OutRead + 2) % s.Out.Length;
                if (_specDepth > 0) continue;
                _resamplePhase += rate;
                while (_resamplePhase >= Scsp.SampleRate)
                {
                    _resamplePhase -= Scsp.SampleRate;
                    float frac = Math.Clamp(1f - (float)_resamplePhase / rate, 0f, 1f);
                    int tail = (_ringHead + _ringCount) % RingFrames;
                    _ring[tail * 2] = _prevL + (l - _prevL) * frac;
                    _ring[tail * 2 + 1] = _prevR + (r - _prevR) * frac;
                    if (_ringCount < RingFrames) _ringCount++;
                    else _ringHead = (_ringHead + 1) % RingFrames;
                }
                _prevL = l; _prevR = r;
            }
        }
    }

    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        lock (_ringLock)
        {
            int n = Math.Min(dest.Length / 2, _ringCount);
            for (int i = 0; i < n; i++)
            {
                int k = (_ringHead + i) % RingFrames;
                dest[i * 2] = _ring[k * 2];
                dest[i * 2 + 1] = _ring[k * 2 + 1];
            }
            _ringHead = (_ringHead + n) % RingFrames;
            _ringCount -= n;
            return n * 2;
        }
    }

    public void ClearAudio()
    {
        lock (_ringLock) { _ringHead = _ringCount = 0; }
        Machine.Scsp.OutRead = Machine.Scsp.OutWrite;
    }

    // ------------------------------------------------------------------ save states

    [NonState] Array[]? _excluded;
    Array[] Excluded => _excluded ??=
    [
        Machine.LowWram, Machine.HighWram, Machine.Vdp1.Vram, Machine.Vdp1.Fb0, Machine.Vdp1.Fb1, Machine.Vdp2.Vram, Machine.Scsp.Ram,
        Machine.Cd.Buffer,
    ];
    const int PageBytes = 4096;
    const uint StateMagic = 0x54415353; // "SSAT"
    /// <summary>2: the named format (NesCore's StateFormat.cs), which later builds load by field name, then the pages. 1: the raw
    /// format of the test builds before the apps opened Saturn discs; no app wrote one, so it is refused.</summary>
    const int StateVersion = 2;
    const int StateLimit = 32 << 20;

    static Span<byte> Bytes(Array a) => a switch
    {
        byte[] b => b,
        ushort[] u => MemoryMarshal.AsBytes(u.AsSpan()),
        uint[] w => MemoryMarshal.AsBytes(w.AsSpan()),
        _ => throw new InvalidOperationException("A paged memory is a byte, ushort or uint array"),
    };

    void SavePages(MemoryStream body)
    {
        long start = body.Length;
        body.Position = start;
        Span<byte> word = stackalloc byte[4];
        foreach (var arr in Excluded)
        {
            var mem = Bytes(arr);
            int pages = (mem.Length + PageBytes - 1) / PageBytes;
            BinaryPrimitives.WriteInt32LittleEndian(word, pages);
            body.Write(word);
            long mapAt = body.Position;
            int mapBytes = (pages + 7) / 8;
            var bits = new byte[mapBytes];
            body.SetLength(mapAt + mapBytes);
            body.Position = mapAt + mapBytes;
            for (int p = 0; p < pages; p++)
            {
                var page = mem.Slice(p * PageBytes, Math.Min(PageBytes, mem.Length - p * PageBytes));
                if (page.IndexOfAnyExcept((byte)0) < 0) continue;
                bits[p >> 3] |= (byte)(1 << (p & 7));
                body.Write(page);
            }
            bits.CopyTo(body.GetBuffer().AsSpan((int)mapAt, mapBytes));
        }
        BinaryPrimitives.WriteInt32LittleEndian(word, (int)(body.Length - start));
        body.Write(word);
    }

    /// <summary>Where the pages start in a body: what comes before them is the snapshot.</summary>
    static int PagesAt(ReadOnlySpan<byte> all)
    {
        if (all.Length < 4) throw new InvalidDataException("Save state is truncated or corrupt");
        int len = BinaryPrimitives.ReadInt32LittleEndian(all[^4..]);
        if (len < 0 || len > all.Length - 4) throw new InvalidDataException("Save state is truncated or corrupt");
        return all.Length - 4 - len;
    }

    ReadOnlyMemory<byte> LoadPages(ReadOnlyMemory<byte> data)
    {
        var all = data.Span;
        int at = PagesAt(all);
        var sec = all[at..^4];
        int pos = 0;
        foreach (var arr in Excluded)
        {
            if (pos + 4 > sec.Length) throw new InvalidDataException("Save state is truncated or corrupt");
            int pages = BinaryPrimitives.ReadInt32LittleEndian(sec[pos..]);
            pos += 4;
            var mem = Bytes(arr);
            if (pages != (mem.Length + PageBytes - 1) / PageBytes) throw new InvalidDataException("Save state is truncated or corrupt");
            int mapBytes = (pages + 7) / 8;
            if (pos + mapBytes > sec.Length) throw new InvalidDataException("Save state is truncated or corrupt");
            var bits = sec.Slice(pos, mapBytes);
            pos += mapBytes;
            for (int p = 0; p < pages; p++)
            {
                var page = mem.Slice(p * PageBytes, Math.Min(PageBytes, mem.Length - p * PageBytes));
                if ((bits[p >> 3] & (1 << (p & 7))) == 0) { page.Clear(); continue; }
                if (pos + page.Length > sec.Length) throw new InvalidDataException("Save state is truncated or corrupt");
                sec.Slice(pos, page.Length).CopyTo(page);
                pos += page.Length;
            }
        }
        return data[..at];
    }

    public void SaveStateRaw(MemoryStream body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        StateSnapshot.Save(this, body, Excluded);
        SavePages(body);
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        var snapshot = LoadPages(data);
        StateSnapshot.Load(this, snapshot, Excluded, Machine.IsConsistent);
        Machine.AfterStateLoad();
        Machine.Cd.AfterStateLoad();
        RestoreDisc();
        if (!keepAudio) ClearAudio();
    }

    /// <summary>A save-state file: header (magic, version, content CRC, this build's layout signature, BIOS) then the
    /// Brotli-compressed named state and the pages.</summary>
    public byte[] SaveState()
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        _stateBody ??= new MemoryStream();
        _stateBody.SetLength(0);
        _stateBody.Write(StateSnapshot.SaveNamed(this, Excluded, out uint signature));
        SavePages(_stateBody);
        using var ms = new MemoryStream();
        Span<byte> head = stackalloc byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _contentCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], signature);
        BinaryPrimitives.WriteUInt32LittleEndian(head[16..], BiosId ?? 0);
        ms.Write(head);
        using (var br = new global::System.IO.Compression.BrotliStream(ms, global::System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(_stateBody.GetBuffer(), 0, (int)_stateBody.Length);
        return ms.ToArray();
    }

    /// <summary>Loads a file from <see cref="SaveState"/> of this or a later build: values are matched by field name, a field this
    /// build does not have is skipped and one the state lacks gets its power-on value; a later format version is refused. Throws
    /// <see cref="InvalidDataException"/> for another game, a BIOS that is not here, another format or a damaged file (the console
    /// is then unchanged).</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        if (data.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a Saturn save state");
        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (version > StateVersion) throw new InvalidDataException("This save state was made by a newer version of the emulator");
        if (version < 2) throw new InvalidDataException("This save state was made by a test build of the Saturn core, whose layout is incompatible");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _contentCrc) throw new InvalidDataException("Save state is for another game");
        uint bios = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
        byte[] raw = StateSnapshot.InflateBody(data, 20, StateLimit);
        // the whole snapshot is parsed before the console changes
        var state = StateSnapshot.ReadNamed(raw[..PagesAt(raw)], GetType());
        if (bios != (BiosId ?? 0) && !UseBios(bios)) throw new InvalidDataException(BiosIds.Missing(System, bios, "save state"));
        var undo = new MemoryStream();
        SaveStateRaw(undo);
        try
        {
            state.Apply(this, PowerOn);
            LoadPages(raw);
            if (!Machine.IsConsistent()) throw new InvalidDataException("Bad save state: a value is out of range");
            Machine.AfterStateLoad();
            Machine.Cd.AfterStateLoad();
            RestoreDisc();
        }
        catch (Exception e) // any failure (also OOM, NullReference) restores the undo copy first
        {
            LoadStateRaw(undo.ToArray());
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        StateSnapshot.NamedLoadSucceeded();
        ClearAudio();
    }

    /// <summary>FNV-1a over the whole raw state (every saved field and memory, as a save state holds them).</summary>
    public uint StateHash()
    {
        _hashBody ??= new MemoryStream();
        _hashBody.SetLength(0);
        SaveStateRaw(_hashBody);
        uint h = 2166136261;
        foreach (byte b in _hashBody.GetBuffer().AsSpan(0, (int)_hashBody.Length)) h = (h ^ b) * 16777619;
        return h;
    }

    [NonState] MemoryStream? _hashBody;

    // ------------------------------------------------------------------ memory spaces

    IReadOnlyList<MemorySpace> IConsoleCore.Memory => _memory ??=
    [
        new MemorySpace("bus", MemoryKind.Bus, 0x08000000, a => Machine.Peek8((uint)a), (a, v) => Machine.Poke8((uint)a, v)),
        MemorySpace.OfArray("high wram", MemoryKind.WorkRam, Machine.HighWram, 0x06000000, searchable: true),
        MemorySpace.OfArray("low wram", MemoryKind.WorkRam, Machine.LowWram, 0x00200000, searchable: true),
        MemorySpace.OfArray("vdp1 vram", MemoryKind.VideoRam, Machine.Vdp1.Vram, 0x05C00000),
        MemorySpace.OfArray("vdp2 vram", MemoryKind.VideoRam, Machine.Vdp2.Vram, 0x05E00000),
        MemorySpace.OfArray("sound ram", MemoryKind.Other, Machine.Scsp.Ram, 0x05A00000),
        MemorySpace.OfArray("backup", MemoryKind.SaveRam, Machine.Backup, 0),
    ];
}
