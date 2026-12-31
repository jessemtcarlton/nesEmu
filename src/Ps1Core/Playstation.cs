using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NesCore.Media;
using NesCore.Systems;

namespace Ps1Core;

/// <summary>
/// The PlayStation as a BeamRacer core: a disc (.cue, .ccd, .iso, .chd, a zip, or an .m3u of several; the other discs of a set
/// in the Media menu), or a PS-X EXE, on the user's BIOS; two pads (digital or DualShock) and a memory card in slot 1 (the
/// game's battery save, 128 KB, the raw .mcr format); save states, rewind and run-ahead (the big memories are saved as
/// pages, the zero ones as a bit); the memory spaces for the debugger and RAM search.
/// </summary>
public sealed partial class Playstation : ICartridgeCore, IBiosCore, IMediaCore
{
    /// <summary>The disc images the core opens.</summary>
    public static readonly string[] DiscExtensions = [".cue", ".ccd", ".iso", ".chd", ".m3u"];
    /// <summary>Programs started in place of the shell.</summary>
    public static readonly string[] ExeExtensions = [".exe", ".psx", ".psexe"];

    /// <summary>The machine.</summary>
    public Psx Machine { get; } = new();

    /// <summary>The BIOS for a region ('U', 'E', 'J'; '?' any): set by the host (the library's BIOS store, the chosen file).</summary>
    [NonState] public Func<char, Ps1Bios?>? BiosFor;
    /// <summary>Skip the BIOS intro: the boot program starts when the BIOS would show its shell (no code is changed).</summary>
    [NonState] public bool FastBoot;
    /// <summary>A memory card in slot 2 (slot 1 always has one). Its contents travel with slot 1's in the battery save once it
    /// has been written (<see cref="GetBatteryRam"/>).</summary>
    public bool Card2Inserted { get => Machine.Sio.CardInserted[1]; set => Machine.Sio.CardInserted[1] = value; }
    /// <summary>The DualShocks start in analog mode at power on and reset (their Analog button still switches them).</summary>
    public bool PadsStartAnalog { get => Machine.Sio.AnalogAtStart; set => Machine.Sio.AnalogAtStart = value; }
    [NonState] Ps1Bios? _bios;
    [NonState] byte[]? _exe;

    [NonState] readonly MediaBay _media = new([new MediaSlot("cd", "CD drive", MediaKind.CdRom, NesCore.Systems.RomFiles.CdExtensions)]);
    [NonState] CdImage[] _discs = [];
    [NonState] bool _quietMedia;
    /// <summary>The disc in the drive by its index (-1: none): kept in states.</summary>
    int _discIndex = -1;

    [NonState] uint _contentCrc;
    [NonState] bool _loaded;
    [NonState] int _specDepth;
    [NonState] bool _specKeep;
    [NonState] MemoryStream? _stateBody;
    [NonState] MemorySpace[]? _memory;
    [NonState] byte[]? _bootState;

    public long Frames;
    public bool Lag;
    /// <summary>The pads' buttons as the frame gave them (the layout's order).</summary>
    public readonly ushort[] PadFrame = new ushort[8];
    long _padReadsAtFrame;

    public Playstation() => _media.Changed += OnMediaChanged;

    // ------------------------------------------------------------------ loading

    /// <summary>The game's discs (the first opened, or disc 1 of a set).</summary>
    public IReadOnlyList<CdImage> Discs => _discs;

    /// <summary>The BIOS in use, or null.</summary>
    public Ps1Bios? Bios => _bios;

    /// <summary>Loads a game of one or more discs with disc <paramref name="first"/> in the drive, and powers on. The core owns
    /// the discs from here. Throws <see cref="InvalidDataException"/> without a BIOS (<see cref="Ps1BiosFile.MissingMessage"/>), <see cref="InvalidDataException"/>
    /// for a disc that is not a PlayStation game (the discs are not closed then).</summary>
    public void LoadDiscs(IReadOnlyList<CdImage> discs, IReadOnlyList<(string Name, string FileName)> names, int first)
    {
        ArgumentNullException.ThrowIfNull(discs);
        ArgumentNullException.ThrowIfNull(names);
        if (discs.Count == 0 || names.Count != discs.Count || (uint)first >= (uint)discs.Count) throw new ArgumentException("No disc to load", nameof(discs));
        var disc = discs[first];
        if (disc.FirstDataTrack == null || !Ps1Disc.IsPlayStation(disc))
            throw new InvalidDataException("This disc is not a PlayStation game (its volume does not say PLAYSTATION).");
        var bios = PickBios(Ps1Bios.RegionForDisc(Ps1Disc.Region(disc)));
        CloseDiscs();
        _discs = [.. discs];
        var set = new MediaSet();
        for (int i = 0; i < _discs.Length; i++) set.Add(new MediaImage(names[i].Name, names[i].FileName, _discs[i].Identity()) { ReadOnly = true });
        _quietMedia = true;
        try { _media.Load(set); _media.Insert(0, first); }
        finally { _quietMedia = false; }
        _discIndex = first;
        _exe = null;
        _contentCrc = _discs[0].Id;
        Start(bios);
    }

    /// <summary>Loads a PS-X EXE: the BIOS boots without a disc and the program starts in place of its shell.</summary>
    public void LoadExe(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        if (exe.Length < 0x800 || !exe.AsSpan(0, 8).SequenceEqual("PS-X EXE"u8)) throw new InvalidDataException("Not a PlayStation program (no PS-X EXE header).");
        var bios = PickBios('?');
        CloseDiscs();
        _exe = exe;
        _discIndex = -1;
        _contentCrc = RomPatcher.Crc32(exe);
        Start(bios);
    }

    /// <summary>Starts the BIOS with the drive empty (its memory card and CD player shell).</summary>
    public void LoadBiosOnly()
    {
        var bios = PickBios('?');
        CloseDiscs();
        _exe = null;
        _discIndex = -1;
        _contentCrc = bios.Crc;
        Start(bios);
    }

    Ps1Bios PickBios(char region)
    {
        var bios = BiosFor?.Invoke(region);
        if (bios == null && region != '?') bios = BiosFor?.Invoke('?');
        return bios ?? throw new InvalidDataException(Ps1BiosFile.MissingMessage);
    }

    void Start(Ps1Bios bios)
    {
        _bios = bios;
        Machine.SetBios(bios.Image);
        Machine.HleEnabled = bios.IsBuiltIn;
        Machine.Gpu.ConsolePal = bios.Region == 'E';
        Machine.Cd.Insert(_discIndex >= 0 ? _discs[_discIndex] : null);
        _loaded = true;
        _bootState = null;
        PowerOn();
        using var boot = new MemoryStream();
        SaveStateRaw(boot);
        _bootState = boot.ToArray();
    }

    /// <summary>Closes the discs' files (another game was opened).</summary>
    public void CloseDiscs()
    {
        foreach (var d in _discs) d.Dispose();
        _discs = [];
        Machine.Cd.Insert(null);
        _media.Load(new MediaSet());
    }

    // ------------------------------------------------------------------ media

    public MediaBay? Media => _media;

    void OnMediaChanged(int slot)
    {
        if (_quietMedia || slot != 0) return;
        _discIndex = _media.Mounted(0);
        Machine.Cd.Insert(_discIndex >= 0 && _discIndex < _discs.Length ? _discs[_discIndex] : null);
        Machine.Cd.LidCycled();
    }

    void RestoreDisc()
    {
        if (_discIndex >= _discs.Length) _discIndex = _discs.Length - 1;
        Machine.Cd.Insert(_discIndex >= 0 ? _discs[_discIndex] : null);
        _quietMedia = true;
        try
        {
            if (_discIndex >= 0) _media.Insert(0, _discIndex);
            else if (_discs.Length > 0) _media.Apply(new MediaCommand(MediaAction.Eject, 0, 0));
        }
        finally { _quietMedia = false; }
    }

    // the shell hook: fast boot (the disc's boot program) or the loaded EXE starts where the BIOS would start its shell
    bool OnShell()
    {
        var m = Machine;
        bool started = false;
        if (_exe != null) started = m.StartExe(_exe);
        else if (FastBoot && m.Cd.Disc is { } disc && Ps1Disc.BootPath(disc) is { } boot && Ps1Disc.Read(disc, boot, Psx.RamSize) is { } exe)
            started = m.StartExe(exe);
        m.ShellHook = null;
        m.UpdateWatch();
        return started;
    }

    // ------------------------------------------------------------------ IConsoleCore

    public ConsoleSystem System => ConsoleSystem.PlayStation;
    public bool IsLoaded => _loaded;
    public uint ContentCrc => _contentCrc;
    public double FrameRate => Machine.Gpu.ConsolePal ? 53203425.0 / (314 * 3406) : ConsoleSystems.NominalFrameRate(ConsoleSystem.PlayStation);
    public string RegionName => _bios?.Region switch { 'E' => "PAL", 'J' => "Japan NTSC", _ => "NTSC" };
    public int FrameWidth => Machine.Gpu.FrameWidth;
    public int FrameHeight => Machine.Gpu.FrameHeight;
    public uint[] FrameBuffer => Machine.Gpu.FrameBuffer;
    public int AudioChannels => 2;
    public bool LagFrame => Lag;
    public long FrameCount => Frames;

    public InputLayout Input => Layout;

    /// <summary>The pad's buttons in the frame (bytes 0-1 pad 1, 2-3 pad 2).</summary>
    public static readonly string[] PadButtons =
        ["Up", "Down", "Left", "Right", "Cross", "Circle", "Square", "Triangle", "Start", "Select", "L1", "R1", "L2", "R2", "L3", "R3"];

    public const int FlagsByte = 11, AnalogByte = 4, StickByte = 5;

    /// <summary>The frame's layout (Ps1InputLayout.cs): pads, sticks, flags, multitap pads, the ports' devices. A property: the
    /// layout's constructor reads <see cref="PadButtons"/>, so a field here would be null when the layout is touched first.</summary>
    public static InputLayout Layout => Ps1InputLayout.Instance;

    /// <summary>The previous frame's Analog buttons (a press toggles the pad's analog mode).</summary>
    byte _analogHeld;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        _media.Apply(frame);
        for (int k = 0; k < 8; k++) PadFrame[k] = (ushort)Layout.GetButtons(frame, k);
        var sio = Machine.Sio;
        for (int p = 0; p < 2; p++)
        {
            for (int a = 0; a < 4; a++)
            {
                // the frame's sticks are signed with 0 the centre; the pad's are 0-255 with 80h the centre (left X, Y, right X, Y
                // in the frame, pad 2's right stick after the neGcons; right X, Y, left X, Y on the wire)
                int wire = a < 2 ? a + 2 : a - 2;
                sio.Sticks[p * 4 + wire] = (byte)((sbyte)frame[Ps1InputLayout.StickOffset(p, a)] + 0x80);
            }
        }
        byte analog = frame[AnalogByte];
        for (int p = 0; p < 2; p++)
        {
            bool down = (analog & (1 << p)) != 0, was = (_analogHeld & (1 << p)) != 0;
            if (down && !was && !sio.AnalogLocked[p]) sio.Analog[p] = !sio.Analog[p];
        }
        _analogHeld = analog;
        Span<ushort> players = stackalloc ushort[8];
        for (int k = 0; k < 8; k++) players[k] = WireBits(PadFrame[k]);
        sio.ApplyDevices(frame, players); // Sio.Devices.cs: the ports' plugs, mice, guns, multitaps
        DerivePads();
    }

    /// <summary>Player <paramref name="player"/> has a pad: a port's own pad, or a multitap's socket.</summary>
    internal bool PlayerHasPad(int player) => Sio.PlayerHasPad(Machine.Sio.Plug[0], Machine.Sio.Plug[1], player);

    internal bool DeviceConnected(string device)
    {
        var plug = Machine.Sio.Plug;
        return device switch
        {
            "Mouse (port 1)" => plug[0] == Sio.PlugMouse,
            "Mouse (port 2)" => plug[1] == Sio.PlugMouse,
            "Light gun (port 1)" => plug[0] is Sio.PlugGunCon or Sio.PlugJustifier,
            "Light gun (port 2)" => plug[1] is Sio.PlugGunCon or Sio.PlugJustifier,
            "NeGcon (port 1)" => plug[0] == Sio.PlugNeGcon,
            "NeGcon (port 2)" => plug[1] == Sio.PlugNeGcon,
            _ => false,
        };
    }

    void DerivePads()
    {
        var sio = Machine.Sio;
        for (int k = 0; k < 8; k++) sio.PlayerButtons[k] = WireBits(PadFrame[k]);
        // each port's own pad is its first player's (port 2's is player 5 behind a multitap in port 1)
        for (int p = 0; p < 2; p++) sio.Buttons[p] = sio.PlayerButtons[sio.PlayerOf(p, 0)];
    }

    /// <summary>The frame's order to the wire's bits (Select 0, L3 1, R3 2, Start 3, Up 4, Right 5, Down 6, Left 7, L2 8, R2 9,
    /// L1 10, R1 11, Triangle 12, Circle 13, Cross 14, Square 15).</summary>
    static ushort WireBits(uint f)
    {
        uint w = 0;
        if ((f & 0x0001) != 0) w |= 1 << 4;   // Up
        if ((f & 0x0002) != 0) w |= 1 << 6;   // Down
        if ((f & 0x0004) != 0) w |= 1 << 7;   // Left
        if ((f & 0x0008) != 0) w |= 1 << 5;   // Right
        if ((f & 0x0010) != 0) w |= 1 << 14;  // Cross
        if ((f & 0x0020) != 0) w |= 1 << 13;  // Circle
        if ((f & 0x0040) != 0) w |= 1 << 15;  // Square
        if ((f & 0x0080) != 0) w |= 1 << 12;  // Triangle
        if ((f & 0x0100) != 0) w |= 1 << 3;   // Start
        if ((f & 0x0200) != 0) w |= 1 << 0;   // Select
        if ((f & 0x0400) != 0) w |= 1 << 10;  // L1
        if ((f & 0x0800) != 0) w |= 1 << 11;  // R1
        if ((f & 0x1000) != 0) w |= 1 << 8;   // L2
        if ((f & 0x2000) != 0) w |= 1 << 9;   // R2
        if ((f & 0x4000) != 0) w |= 1 << 1;   // L3
        if ((f & 0x8000) != 0) w |= 1 << 2;   // R3
        return (ushort)w;
    }

    public uint GetPortButtons(int port) => (uint)port < 8 ? PadFrame[port] : 0u;

    public void SetPortButtons(int port, uint buttons)
    {
        if ((uint)port >= 8) return;
        PadFrame[port] = (ushort)buttons;
        DerivePads();
    }

    public bool RunFrame()
    {
        if (!_loaded) return false;
        long reads = Machine.Sio.PadReads;
        Machine.RunFrame();
        Frames++;
        Lag = Machine.Sio.PadReads == reads;
        _padReadsAtFrame = reads;
        PumpAudio();
        return true;
    }

    /// <summary>The reset button: the CPU and the chips start again, RAM keeps its contents (the BIOS clears what it uses).</summary>
    public void Reset()
    {
        var keep = (byte[])Machine.Ram.Clone();
        Machine.PowerOn();
        keep.CopyTo(Machine.Ram, 0);
        ArmShell();
    }

    public void PowerOn()
    {
        if (_bootState != null) { LoadStateRaw(_bootState); return; }
        Machine.PowerOn();
        Frames = 0;
        ArmShell();
    }

    void ArmShell()
    {
        // the built-in BIOS boots the disc itself, at once (fast boot has nothing to skip)
        Machine.ShellHook = _exe != null || (FastBoot && _bios?.IsBuiltIn != true) ? OnShell : null;
        Machine.UpdateWatch();
    }

    public bool CanRunAhead => _loaded;
    public bool Speculating => _specDepth > 0;

    public void BeginSpeculation()
    {
        if (_specDepth++ > 0) return;
        _specKeep = Machine.Spu.KeepOutput;
        Machine.Spu.KeepOutput = false;
        Machine.Gpu.SkipPicture = true;
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        Machine.Spu.KeepOutput = _specKeep;
        Machine.Gpu.SkipPicture = false;
    }

    // ------------------------------------------------------------------ battery: the memory cards

    byte[]? IConsoleCore.BatteryRam => GetBatteryRam();
    public bool HasBattery => true;

    /// <summary>Slot 1's card (128 KB, a raw .mcr), followed by slot 2's once anything has been written to it (256 KB): a save
    /// made without a second card stays a plain card image.</summary>
    public byte[]? GetBatteryRam()
    {
        var cards = Machine.Sio.Cards;
        bool second = cards.AsSpan(Sio.CardSize).IndexOfAnyExcept((byte)0) >= 0;
        return cards.AsSpan(0, second ? 2 * Sio.CardSize : Sio.CardSize).ToArray();
    }

    /// <summary>Loads the cards: a raw 128 KB .mcr / .mc is slot 1's (a shorter file fills the start, a DexDrive header is
    /// skipped), 256 KB both slots' (<see cref="GetBatteryRam"/>).</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        // a .gme (DexDrive) file has a 3904-byte header before the card image
        if (data.Length == Sio.CardSize + 3904 && data[..11].SequenceEqual("123-456-STD"u8)) data = data[3904..];
        int n = Math.Min(data.Length, data.Length >= 2 * Sio.CardSize ? 2 * Sio.CardSize : Sio.CardSize);
        data[..n].CopyTo(Machine.Sio.Cards);
        if (_loaded && _bootState != null)
        {
            var keep = _bootState;
            _bootState = null;
            LoadStateRaw(keep, true);
            data[..n].CopyTo(Machine.Sio.Cards);
            using var boot = new MemoryStream();
            SaveStateRaw(boot);
            _bootState = boot.ToArray();
        }
    }

    public uint? BiosId => _bios?.Crc;

    public bool UseBios(uint id)
    {
        if (_bios?.Crc == id) return true;
        var b = id == BiosIds.BuiltIn ? Ps1BuiltInBios.For(_bios?.Region ?? 'U') : BiosFor?.Invoke('?');
        if (b == null || b.Crc != id) return false;
        _bios = b;
        Machine.SetBios(b.Image);
        Machine.HleEnabled = b.IsBuiltIn;
        return true;
    }

    // ------------------------------------------------------------------ audio

    [NonState] readonly short[] _drain = new short[8192 * 2];
    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly object _ringLock = new();
    [NonState] long _resamplePhase;
    [NonState] float _prevL, _prevR;
    const int RingFrames = 16384;

    public int SampleRate { get; set; } = 48000;

    void PumpAudio()
    {
        int n = Machine.Spu.Drain(_drain);
        int rate = SampleRate <= 0 ? 48000 : SampleRate;
        lock (_ringLock)
        {
            for (int i = 0; i < n; i += 2)
            {
                float l = _drain[i] / 32768f, r = _drain[i + 1] / 32768f;
                _resamplePhase += rate;
                while (_resamplePhase >= 44100)
                {
                    _resamplePhase -= 44100;
                    float frac = 1f - (float)_resamplePhase / rate;
                    float ol = _prevL + (l - _prevL) * Math.Clamp(frac, 0f, 1f), or = _prevR + (r - _prevR) * Math.Clamp(frac, 0f, 1f);
                    int tail = (_ringHead + _ringCount) % RingFrames;
                    _ring[tail * 2] = ol;
                    _ring[tail * 2 + 1] = or;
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
        Machine.Spu.OutputCount = 0;
    }

    // ------------------------------------------------------------------ save states

    // the large memories are not in the reflection snapshot: SavePages writes them after it as 4 KB pages, the zero ones as a bit
    [NonState] Array[]? _excluded;
    Array[] Excluded => _excluded ??= [Machine.Ram, Machine.Gpu.Vram, Machine.Spu.Ram, Machine.Sio.Cards, Machine.Mdec.Input, Machine.Mdec.Output];
    const int PageBytes = 4096;
    const uint StateMagic = 0x58535350; // "PSSX"
    /// <summary>2: the named format (NesCore's StateFormat.cs), which later builds load by field name, then the pages. 1: the raw
    /// format, which carried only a hash of its layout; it loads through the layouts of the builds that wrote it
    /// (Resources/state-layouts.txt.gz, recovered from the git history by scripts/state-layouts.sh). The pages are the same in both.</summary>
    const int StateVersion = 2;
    const int StateLimit = 24 << 20;
    const string EarlierLayouts = "Ps1Core.state-layouts.txt.gz";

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
        if (all.Length < 4) throw new InvalidDataException("Bad save state");
        int len = BinaryPrimitives.ReadInt32LittleEndian(all[^4..]);
        if (len < 0 || len > all.Length - 4) throw new InvalidDataException("Bad save state");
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
            var mem = Bytes(arr);
            if (pos + 4 > sec.Length) throw new InvalidDataException("Bad save state");
            int pages = BinaryPrimitives.ReadInt32LittleEndian(sec[pos..]);
            if (pages != (mem.Length + PageBytes - 1) / PageBytes) throw new InvalidDataException("Bad save state");
            pos += 4;
            int mapBytes = (pages + 7) / 8;
            if (pos + mapBytes > sec.Length) throw new InvalidDataException("Bad save state");
            var bits = sec.Slice(pos, mapBytes);
            pos += mapBytes;
            for (int p = 0; p < pages; p++)
            {
                var page = mem.Slice(p * PageBytes, Math.Min(PageBytes, mem.Length - p * PageBytes));
                if ((bits[p >> 3] & (1 << (p & 7))) == 0) { page.Clear(); continue; }
                if (pos + page.Length > sec.Length) throw new InvalidDataException("Bad save state");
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
        Machine.Gpu.ShadowSaved(Machine.Cycles); // the enhanced picture is not in the state: kept here for a load of it
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        var snapshot = LoadPages(data);
        StateSnapshot.Load(this, snapshot, Excluded);
        Machine.AfterStateLoad();
        RestoreDisc();
        ArmShellAfterLoad();
        if (!keepAudio) ClearAudio();
    }

    // a state taken before the shell started keeps the hook armed (its program has not started yet)
    void ArmShellAfterLoad()
    {
        bool before = Machine.Cpu.Pc >= 0xBFC00000;
        Machine.ShellHook = (_exe != null || FastBoot) && before ? OnShell : null;
        Machine.UpdateWatch();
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

    /// <summary>Loads a file from <see cref="SaveState"/> of this or an earlier build: values are matched by field name, a field
    /// this build no longer has is skipped and one the state lacks gets its power-on value. A state of a later build loads the
    /// same way; one with a later format version is refused. Throws <see cref="InvalidDataException"/> for another game, a BIOS
    /// that is not here, a later format or a damaged file (the console is then unchanged).</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        if (data.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a PlayStation save state");
        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (version > StateVersion) throw new InvalidDataException("This save state was made by a newer version of the emulator");
        if (version < 1) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _contentCrc) throw new InvalidDataException("Save state is for another game");
        uint signature = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        uint bios = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
        byte[] raw = StateSnapshot.InflateBody(data, 20, StateLimit);
        // the whole snapshot is parsed before the console changes
        var state = StateSnapshot.ReadFile(version, raw[..PagesAt(raw)], signature, this, EarlierLayouts);
        if (bios != (BiosId ?? 0) && !UseBios(bios)) throw new InvalidDataException(BiosIds.Missing(System, bios, "save state"));
        var undo = new MemoryStream();
        SaveStateRaw(undo);
        try
        {
            state.Apply(this, PowerOn);
            LoadPages(raw);
            Machine.AfterStateLoad();
            RestoreDisc();
            ArmShellAfterLoad();
        }
        catch (Exception e) // any failure (also OOM, NullReference) restores the undo copy first
        {
            LoadStateRaw(undo.ToArray());
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        StateSnapshot.NamedLoadSucceeded();
        ClearAudio();
    }

    public uint StateHash()
    {
        uint h = 2166136261;
        var m = Machine;
        foreach (byte b in m.Ram) h = (h ^ b) * 16777619;
        foreach (ushort v in m.Gpu.Vram) h = (h ^ v) * 16777619;
        foreach (uint r in m.Cpu.R) h = (h ^ r) * 16777619;
        h = (h ^ m.Cpu.Pc) * 16777619;
        h = (h ^ (uint)m.Cycles) * 16777619;
        return h;
    }

    // ------------------------------------------------------------------ memory spaces

    IReadOnlyList<MemorySpace> IConsoleCore.Memory => _memory ??=
    [
        new MemorySpace("bus", MemoryKind.Bus, 0x20000000, a => Machine.Peek8((uint)a), (a, v) => Machine.Poke8((uint)a, v)),
        MemorySpace.OfArray("ram", MemoryKind.WorkRam, Machine.Ram, 0, searchable: true),
        MemorySpace.OfArray("scratchpad", MemoryKind.WorkRam, Machine.Scratch, 0),
        new MemorySpace("vram", MemoryKind.VideoRam, Gpu.VramWidth * Gpu.VramHeight * 2,
            a => (byte)(Machine.Gpu.Vram[a >> 1] >> ((a & 1) * 8)),
            (a, v) => { ref ushort w = ref Machine.Gpu.Vram[a >> 1]; w = (a & 1) == 0 ? (ushort)((w & 0xFF00) | v) : (ushort)((w & 0xFF) | v << 8); }),
        MemorySpace.OfArray("spu", MemoryKind.Other, Machine.Spu.Ram, 0),
        MemorySpace.OfArray("card1", MemoryKind.SaveRam, Machine.Sio.Cards, 0),
    ];
}
