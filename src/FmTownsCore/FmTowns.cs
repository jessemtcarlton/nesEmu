using System.Buffers.Binary;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace FmTownsCore;

/// <summary>Which firmware the FM Towns runs: Auto = the user's original ROMs when they are set. BeamRacer has no boot ROM of
/// its own yet (docs/cleanroom/FMTOWNS.md lists what one must provide), so Built-in refuses to start.</summary>
public enum TownsFirmwareChoice { Auto, BuiltIn, Original }

/// <summary>
/// The FM Towns as a BeamRacer core: a CD image (.cue, .ccd, .iso, .chd) or a floppy image (.d88, .d77, .hdm) and the user's original
/// ROMs; the two floppy drives and the CD-ROM drive as removable media (part of the input, so swaps replay in movies and
/// netplay); the JIS keyboard, two Towns pads and the mouse (on pad port 2 while the frame says it is used); save states,
/// run-ahead and the memory spaces. The CMOS and the learning RAM are the battery save.
/// </summary>
public sealed partial class FmTowns : ICartridgeCore, IBiosCore, IMediaCore
{
    public const int SlotFloppy0 = 0, SlotFloppy1 = 1, SlotCd = 2;
    public static readonly string[] FloppyExtensions = [".d88", ".d77", ".hdm", ".xdf"];
    /// <summary>CD images the media bay holds (their small descriptor file; the tracks are read from the files it names).</summary>
    public static readonly string[] CdSheetExtensions = [".cue", ".ccd"];
    /// <summary>Every CD image the core opens (.iso and .chd: opened at load only, too large for the media bay).</summary>
    public static readonly string[] CdExtensions = [".cue", ".ccd", ".iso", ".chd"];

    /// <summary>The machine.</summary>
    public Towns Machine { get; } = new();

    [NonState] TownsRoms? _roms;
    [NonState] public TownsFirmwareChoice FirmwareChoice = TownsFirmwareChoice.Auto;
    [NonState] readonly MediaBay _media;
    [NonState] CdImage? _disc, _bootDisc; // the media bay's disc (a sheet's), the disc given at load when the bay has none (.iso)
    [NonState] string? _discPath;
    /// <summary>How the host opens a CD image by the name it gave (Android: through the document provider, the track files beside
    /// it); null opens the file at that path (<see cref="CdImage.Open"/>). Every disc goes through BeamRacer's shared CD image
    /// layer (docs/MEDIA.md, "CDs").</summary>
    [NonState] public Func<string, CdImage>? OpenDisc;

    // the folder of the file the game was loaded from: the media bay's images are named without it
    [NonState] string _mediaDir = "";

    CdImage OpenCd(string path)
    {
        if (OpenDisc is { } open) return open(path);
        return CdImage.Open(Path.IsPathRooted(path) || _mediaDir.Length == 0 ? path : Path.Combine(_mediaDir, path));
    }
    [NonState] uint _contentCrc;
    [NonState] bool _loaded;
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemoryStream? _stateBody;
    [NonState] MemorySpace[]? _memory;
    [NonState] byte[]? _bootState;

    public long Frames;
    public bool Lag;
    /// <summary>The pads as the frame gave them (NES order: A, B, Select, Run, Up, Down, Left, Right).</summary>
    public readonly byte[] PadFrame = new byte[2];
    byte[] _mediaState = [];

    public FmTowns()
    {
        _media = new MediaBay(
        [
            new MediaSlot("fd0", "Floppy drive 0", MediaKind.Floppy, FloppyExtensions) { Writable = true },
            new MediaSlot("fd1", "Floppy drive 1", MediaKind.Floppy, FloppyExtensions) { Writable = true },
            new MediaSlot("cd", "CD-ROM drive", MediaKind.CdRom, CdSheetExtensions),
        ]);
        _media.Changed += OnMediaChanged;
    }

    // ------------------------------------------------------------------ loading

    /// <summary>Sets the user's original ROMs (null: none).</summary>
    public void SetOriginals(TownsRoms? roms) => _roms = roms;

    /// <summary>The media a file starts: a floppy image and its siblings (the other disks of the set), or a CD's sheet (.cue /
    /// .ccd: its text, the tracks stay in their files). An .iso is not in the set (see <see cref="Load"/>).</summary>
    public static MediaSet OpenMedia(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (FloppyExtensions.Contains(ext)) return MediaSet.Open(path, FloppyExtensions);
        if (!CdSheetExtensions.Contains(ext)) return new MediaSet();
        var set = MediaSet.Open(path, CdSheetExtensions);
        // the game's own floppies beside its disc (a user disk: "Title (...)[UserDisk].d88"), for the floppy drives
        string title = TitleOf(Path.GetFileName(path));
        string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        try
        {
            var disks = Directory.EnumerateFiles(dir)
                .Where(f => FloppyExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()) && title.Length > 0
                    && TitleOf(Path.GetFileName(f)).Equals(title, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
            foreach (var f in disks)
                if (new FileInfo(f).Length <= MediaImage.MaxBytes) set.Add(new MediaImage(MediaSet.DisplayName(f), f, File.ReadAllBytes(f)));
        }
        catch (IOException) { } // an unreadable folder: the disc alone
        catch (UnauthorizedAccessException) { }
        return set;
    }

    /// <summary>A file name's title: the part before the first "(" or "[" (and the extension), trimmed.</summary>
    static string TitleOf(string fileName)
    {
        string n = Path.GetFileNameWithoutExtension(fileName);
        int cut = n.IndexOfAny(['(', '[']);
        return (cut >= 0 ? n[..cut] : n).Trim();
    }

    /// <summary>Loads a game from its file (a CD image or a floppy image; <paramref name="media"/>: the set the host opened,
    /// with its overlays) and powers on.</summary>
    public void Load(string path, MediaSet? media = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var roms = FirmwareChoice == TownsFirmwareChoice.BuiltIn ? null : _roms;
        if (roms == null)
            throw new InvalidDataException(FirmwareChoice == TownsFirmwareChoice.BuiltIn
                ? "BeamRacer has no FM Towns boot ROM of its own yet: choose the original ROMs (Emulation > FM Towns > Firmware)"
                : "The FM Towns ROMs are not set (Emulation > FM Towns > ROM folder: fmt_sys.rom, fmt_dos.rom, fmt_fnt.rom)");
        string ext = Path.GetExtension(path).ToLowerInvariant();
        media ??= OpenMedia(path);
        _mediaDir = Path.IsPathRooted(path) ? Path.GetDirectoryName(path) ?? "" : "";
        _bootDisc?.Dispose();
        _bootDisc = null;
        Machine.SetRoms(roms);
        _media.Load(media);
        if (ext is ".iso" or ".chd" || (CdExtensions.Contains(ext) && media.Count == 0))
        {
            // a disc the bay does not hold: an .iso or .chd, or a sheet the host opens itself (OpenDisc)
            _bootDisc = OpenCd(path);
            _contentCrc = _bootDisc.Id;
        }
        else if (media.Count > 0)
        {
            _media.Insert(_media.SlotFor(media[0].FileName), 0);
            // a CD game's own floppy beside it (its user disk) goes in drive A, as the game's manual asks: Wrestle Angels Special
            // stays on its first picture without it. The boot ROM tries the floppy drives before the CD, so a user disk with a
            // boot sector starts the game from the floppy (the disk is the game's, named for it)
            if (CdSheetExtensions.Contains(ext) && media.Count > 1) _media.Insert(SlotFloppy0, 1);
            _contentCrc = CdSheetExtensions.Contains(ext) ? (_disc?.Id ?? media[0].Crc) : media[0].Crc;
        }
        else throw new InvalidDataException("Not an FM Towns CD or floppy image");
        if (_bootDisc != null) Machine.Disc = _bootDisc;
        _loaded = true;
        _bootState = null;
        PowerOn();
        using var boot = new MemoryStream();
        SaveStateRaw(boot);
        _bootState = boot.ToArray();
    }

    // ------------------------------------------------------------------ media

    public MediaBay? Media => _media;

    void OnMediaChanged(int slot)
    {
        if (slot == SlotCd)
        {
            _disc?.Dispose();
            _disc = null;
            _discPath = null;
            var img = _media.Image(SlotCd);
            if (img != null)
            {
                try { _disc = OpenCd(img.FileName); _discPath = img.FileName; }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { _disc = null; }
            }
            Machine.Disc = _disc ?? (img == null ? _bootDisc : null);
            Machine.CdMediaChanged();
            return;
        }
        Machine.InsertFloppy(slot, _media.Image(slot), _media.WriteProtected(slot));
    }

    // ------------------------------------------------------------------ IConsoleCore

    public ConsoleSystem System => ConsoleSystem.FmTowns;
    public bool IsLoaded => _loaded;
    public uint ContentCrc => _contentCrc;
    public double FrameRate => ConsoleSystems.NominalFrameRate(ConsoleSystem.FmTowns);
    public string RegionName => "Japan";
    public int FrameWidth => Machine.FrameWidth;
    public int FrameHeight => Machine.FrameHeight;
    public uint[] FrameBuffer => Machine.FrameBuffer;
    public int SampleRate { get => Machine.SampleRate; set => Machine.SampleRate = value; }
    public int AudioChannels => 2;
    public int ReadSamples(float[] dest) => Machine.ReadSamples(dest);
    public void ClearAudio() => Machine.ClearAudio();
    public bool LagFrame => Lag;
    public long FrameCount => Frames;

    public InputLayout Input => Layout;

    /// <summary>The pad's frame bits in the NES pad's order, so the hosts' pad bindings apply.</summary>
    static readonly string[] PadButtons = ["A", "B", "Select", "Run", "Up", "Down", "Left", "Right"];

    /// <summary>Pads in bytes 0 and 1 (NES order), the mouse in 4-6, the flags in 11, the keyboard from 12.</summary>
    public static readonly InputLayout Layout = new(
        [
            new InputPort("Pad 1", PadButtons, 0, 1),
            new InputPort("Pad 2", PadButtons, 1, 1),
        ], FlagsByte, PortInput.FlagReset, PortInput.FlagPower,
        [
            new InputControl("Mouse", "X", InputControlKind.Axis, MouseXByte, Signed: true, Min: -128, Max: 127),
            new InputControl("Mouse", "Y", InputControlKind.Axis, MouseYByte, Signed: true, Min: -128, Max: 127),
            new InputControl("Mouse", "Left", InputControlKind.Button, MouseButtonsByte, 0x01),
            new InputControl("Mouse", "Right", InputControlKind.Button, MouseButtonsByte, 0x02),
            new InputControl("Mouse", "Connected", InputControlKind.Valid, MouseButtonsByte, 0x80),
        ], TownsKeyboard.Device);

    public const int FlagsByte = 11, MouseXByte = 4, MouseYByte = 5, MouseButtonsByte = 6;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        _media.Apply(frame);
        PadFrame[0] = frame[0];
        PadFrame[1] = frame[1];
        var kb = TownsKeyboard.Device;
        var m = Machine;
        for (int i = 0; i < m.KeysDown.Length && i < kb.Bytes; i++) m.KeysDown[i] = frame[kb.Offset + i];
        m.ScanKeys();
        byte mb = frame[MouseButtonsByte];
        m.MouseOnPort2 = (mb & 0x80) != 0;
        if (m.MouseOnPort2)
        {
            m.MouseDx = (sbyte)Math.Clamp(m.MouseDx + (sbyte)frame[MouseXByte], sbyte.MinValue, sbyte.MaxValue);
            m.MouseDy = (sbyte)Math.Clamp(m.MouseDy + (sbyte)frame[MouseYByte], sbyte.MinValue, sbyte.MaxValue);
            m.MouseButtons = (byte)(mb & 3);
        }
        DerivePads();
    }

    void DerivePads()
    {
        for (int p = 0; p < 2; p++)
        {
            byte f = PadFrame[p];
            // NES order (A, B, Select, Start, Up, Down, Left, Right) to the Towns pad's bits (up, down, left, right, A, B, Run, Select)
            Machine.Pads[p] = (byte)((f >> 4 & 0x0F) | (f & 1) << 4 | (f & 2) << 4 | (f & 8) << 3 | (f & 4) << 5);
        }
    }

    public uint GetPortButtons(int port) => port is 0 or 1 ? PadFrame[port] : 0u;

    public void SetPortButtons(int port, uint buttons)
    {
        if (port is not (0 or 1)) return;
        PadFrame[port] = (byte)buttons;
        DerivePads();
    }

    public bool RunFrame()
    {
        if (!_loaded) return false;
        int reads = Machine.InputReads;
        Machine.RunFrame();
        Frames++;
        Lag = Machine.InputReads == reads;
        return true;
    }

    public void Reset() => Machine.Reset();

    public void PowerOn()
    {
        if (_bootState != null) { LoadStateRaw(_bootState); return; }
        Machine.PowerOn();
        Frames = 0;
    }

    public bool CanRunAhead => _loaded;
    public bool Speculating => _specDepth > 0;

    public void BeginSpeculation()
    {
        if (_specDepth++ > 0) return;
        _specDiscard = Machine.DiscardOutput;
        Machine.DiscardOutput = true;
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        Machine.DiscardOutput = _specDiscard;
    }

    // ------------------------------------------------------------------ save states

    // the large memories (RAM, VRAM, sprite RAM: 7 MB, mostly zero) are not in the reflection snapshot: SavePages writes them
    // after it as 4 KB pages, the zero ones as a bit, so a rewind slot, a run-ahead copy and a netplay rollback stay small
    [NonState] Array[]? _excluded;
    Array[] Excluded => _excluded ??= [Machine.Ram, Machine.Vram, Machine.SpriteRam];
    [NonState] byte[][]? _paged;
    byte[][] Paged => _paged ??= [Machine.Ram, Machine.Vram, Machine.SpriteRam];
    const int PageBytes = 4096;
    const uint StateMagic = 0x4E575446; // "FTWN"
    const int StateVersion = 2;
    const int FixedState = 16 << 20; // the console's own state (6 MB of RAM and the rest); the media's overlays are added to it
    /// <summary>The most a state body may inflate to: the console's own state and the media's overlays at worst. A Brotli bomb is small and is refused here.</summary>
    int StateLimit => (int)global::System.Math.Min(int.MaxValue / 2, FixedState + _media.MaxStateBytes);

    /// <summary>Appends the paged memories to a snapshot: per memory its page count, a bitmap of the non-zero pages and those
    /// pages; then the section's length (an int at the very end, so a load finds where the snapshot stops).</summary>
    void SavePages(MemoryStream body)
    {
        long start = body.Length;
        body.Position = start;
        Span<byte> word = stackalloc byte[4];
        Span<byte> bitsAll = stackalloc byte[(Machine.Ram.Length / PageBytes + 7) / 8]; // the largest memory's bitmap
        foreach (var mem in Paged)
        {
            int pages = mem.Length / PageBytes;
            BinaryPrimitives.WriteInt32LittleEndian(word, pages);
            body.Write(word);
            long mapAt = body.Position;
            int mapBytes = (pages + 7) / 8;
            body.SetLength(mapAt + mapBytes);
            body.Position = mapAt + mapBytes; // the bitmap is filled in after the pages
            var bits = bitsAll[..mapBytes];
            bits.Clear();
            for (int p = 0; p < pages; p++)
            {
                var page = mem.AsSpan(p * PageBytes, PageBytes);
                if (page.IndexOfAnyExcept((byte)0) < 0) continue;
                bits[p >> 3] |= (byte)(1 << (p & 7));
                body.Write(page);
            }
            bits.CopyTo(body.GetBuffer().AsSpan((int)mapAt, mapBytes));
        }
        BinaryPrimitives.WriteInt32LittleEndian(word, (int)(body.Length - start));
        body.Write(word);
    }

    /// <summary>Splits a snapshot into its reflection part and restores the paged memories from the rest.</summary>
    ReadOnlyMemory<byte> LoadPages(ReadOnlyMemory<byte> data)
    {
        var all = data.Span;
        if (all.Length < 4) throw new InvalidDataException("Bad save state");
        int len = BinaryPrimitives.ReadInt32LittleEndian(all[^4..]);
        if (len < 0 || len > all.Length - 4) throw new InvalidDataException("Bad save state");
        int at = all.Length - 4 - len;
        var sec = all.Slice(at, len);
        int pos = 0;
        foreach (var mem in Paged)
        {
            int pages = BinaryPrimitives.ReadInt32LittleEndian(sec[pos..]);
            if (pages != mem.Length / PageBytes) throw new InvalidDataException("Bad save state");
            pos += 4;
            var bits = sec.Slice(pos, (pages + 7) / 8);
            pos += bits.Length;
            for (int p = 0; p < pages; p++)
            {
                var page = mem.AsSpan(p * PageBytes, PageBytes);
                if ((bits[p >> 3] & (1 << (p & 7))) == 0) { page.Clear(); continue; }
                sec.Slice(pos, PageBytes).CopyTo(page);
                pos += PageBytes;
            }
        }
        return data[..at];
    }

    public void SaveStateRaw(MemoryStream body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        using (var ms = new MemoryStream())
        {
            using (var w = new BinaryWriter(ms, global::System.Text.Encoding.UTF8, true)) _media.WriteState(w);
            _mediaState = ms.ToArray();
        }
        StateSnapshot.Save(this, body, Excluded);
        SavePages(body);
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        var snapshot = LoadPages(data);
        StateSnapshot.Load(this, snapshot, Excluded);
        using (var r = new BinaryReader(new MemoryStream(_mediaState))) _media.ReadState(r);
        // the drives' parsed disks and the CD reader follow the bay (their positions are in the machine's state)
        for (int d = 0; d < 2; d++)
        {
            var img = _media.Image(d);
            Machine.Fdc.Images[d] = img;
            Machine.Fdc.Disks[d] = img == null ? null : FloppyDisk.Parse(img.Data, img.FileName);
            Machine.Fdc.Protect[d] = _media.WriteProtected(d);
        }
        var cd = _media.Image(SlotCd);
        if (cd != null && (_disc == null || !string.Equals(_discPath, cd.FileName, StringComparison.OrdinalIgnoreCase)))
        {
            _disc?.Dispose();
            _discPath = null;
            try { _disc = OpenCd(cd.FileName); _discPath = cd.FileName; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { _disc = null; }
        }
        Machine.Disc = cd != null ? _disc : _bootDisc;
        Machine.AfterStateLoad();
        if (!keepAudio) ClearAudio();
    }

    public byte[] SaveState()
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        _stateBody ??= new MemoryStream();
        _stateBody.SetLength(0);
        SaveStateRaw(_stateBody);
        if (_stateBody.Length > StateLimit) throw new InvalidOperationException("The state is larger than it can be loaded: the media are larger than a state allows");
        using var ms = new MemoryStream();
        Span<byte> head = stackalloc byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _contentCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], StateSnapshot.LayoutSignature(this, Excluded));
        BinaryPrimitives.WriteUInt32LittleEndian(head[16..], BiosId ?? 0);
        ms.Write(head);
        using (var br = new global::System.IO.Compression.BrotliStream(ms, global::System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(_stateBody.GetBuffer(), 0, (int)_stateBody.Length);
        return ms.ToArray();
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        if (data.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not an FM Towns save state");
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) != StateVersion) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _contentCrc) throw new InvalidDataException("Save state is for another game");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)) != StateSnapshot.LayoutSignature(this, Excluded)) throw new InvalidDataException("Save state is from another build");
        uint bios = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
        if (bios != (BiosId ?? 0)) throw new InvalidDataException($"This state was made with {BiosIds.Describe(System, bios)}, which is not available here");
        byte[] raw = StateSnapshot.InflateBody(data, 20, StateLimit);
        var undo = new MemoryStream();
        SaveStateRaw(undo);
        try { LoadStateRaw(raw); }
        catch (Exception e) // any failure of the reader (also OOM, NullReference) restores the undo copy first
        {
            LoadStateRaw(undo.ToArray());
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        ClearAudio();
    }

    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        var m = Machine;
        foreach (byte b in m.Ram.AsSpan(0, 0x100000)) B(b);
        foreach (uint r in m.Cpu.Regs) { B((byte)r); B((byte)(r >> 8)); B((byte)(r >> 16)); B((byte)(r >> 24)); }
        uint eip = m.Cpu.Eip;
        B((byte)eip); B((byte)(eip >> 8)); B((byte)(eip >> 16)); B((byte)(eip >> 24));
        for (int i = 0; i < 8; i++) B((byte)(m.Cpu.Cycles >> (i * 8)));
        return h;
    }

    // ------------------------------------------------------------------ battery (the CMOS and the learning RAM) and BIOS identity

    byte[]? IConsoleCore.BatteryRam => GetBatteryRam();
    public bool HasBattery => true;

    public byte[]? GetBatteryRam() => [.. Machine.Cmos, .. Machine.LearnRam];

    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        int n = Math.Min(data.Length, Towns.CmosSize);
        data[..n].CopyTo(Machine.Cmos);
        if (data.Length > Towns.CmosSize) data[Towns.CmosSize..].Slice(0, Math.Min(data.Length - Towns.CmosSize, Towns.LearnRamSize)).CopyTo(Machine.LearnRam);
        // the boot state (power on) carries the battery too
        if (_loaded && _bootState != null)
        {
            using var boot = new MemoryStream();
            var keep = _bootState;
            _bootState = null;
            LoadStateRaw(keep, true);
            data[..n].CopyTo(Machine.Cmos);
            if (data.Length > Towns.CmosSize) data[Towns.CmosSize..].Slice(0, Math.Min(data.Length - Towns.CmosSize, Towns.LearnRamSize)).CopyTo(Machine.LearnRam);
            SaveStateRaw(boot);
            _bootState = boot.ToArray();
        }
    }

    public uint? BiosId => _roms?.Id;

    public bool UseBios(uint id) => _roms != null && _roms.Id == id;

    // ------------------------------------------------------------------ memory spaces

    IReadOnlyList<MemorySpace> IConsoleCore.Memory => _memory ??=
    [
        new MemorySpace("bus", MemoryKind.Bus, Towns.RamSize, a => Machine.Ram[a], (a, v) => Machine.Ram[a] = v),
        MemorySpace.OfArray("ram", MemoryKind.WorkRam, Machine.Ram, 0, searchable: true),
        MemorySpace.OfArray("vram", MemoryKind.VideoRam, Machine.Vram, 0),
        MemorySpace.OfArray("sprite", MemoryKind.Oam, Machine.SpriteRam, 0),
        MemorySpace.OfArray("cmos", MemoryKind.SaveRam, Machine.Cmos, 0),
    ];
}
