using System.Buffers.Binary;
using NesCore;
using NesCore.Systems;

namespace PceCore;

/// <summary>
/// The input frame of the PC Engine: five pads (the multitap's) at bytes 0-1, 2-3, 4-5, 6-7 and 8-9 (bits 0-13: Up, Down, Left,
/// Right, I, II, Select, Run, III, IV, V, VI, Turbo I, Turbo II); what the port holds at byte 10 (pad or mouse); reset / power at
/// byte 11 with the NES's bit values; the mouse at byte 12 (<see cref="InputDeviceSlot"/>). Pads 2-5 answer only with the multitap
/// plugged in.
/// </summary>
public sealed class PceInputLayout : InputLayout
{
    static readonly string[] Buttons = ["Up", "Down", "Left", "Right", "I", "II", "Select", "Run", "III", "IV", "V", "VI", "Turbo I", "Turbo II"];

    /// <summary>The frame bytes of the plug and the flags.</summary>
    public const int PlugByte = 10, FlagsByte = 11;

    /// <summary>The joypad port's choices (<see cref="Pce.PortPad"/>, <see cref="Pce.PortMouse"/>).</summary>
    public static readonly InputPlug PortPlug = new("Port", ["Pad", "Mouse"], PlugByte, 0);

    /// <summary>The PC Engine Mouse.</summary>
    public static readonly InputDeviceSlot Mouse = new("Mouse", InputDeviceKind.Mouse, 0, 12, 0, 1 << Pce.PortMouse);

    /// <summary>The one instance.</summary>
    public static readonly PceInputLayout Instance = new();

    PceInputLayout() : base([new InputPort("Pad 1", Buttons, 0, 2), new InputPort("Pad 2", Buttons, 2, 2), new InputPort("Pad 3", Buttons, 4, 2),
        new InputPort("Pad 4", Buttons, 6, 2), new InputPort("Pad 5", Buttons, 8, 2)], FlagsByte, PortInput.FlagReset, PortInput.FlagPower,
        slots: [Mouse], plugs: [PortPlug]) { }

    /// <summary>Pads 2-5 are on the multitap; pad 1 unless the mouse takes the port.</summary>
    public override bool PortConnected(IConsoleCore core, int port) => core is not Pce p ? port == 0 : port == 0 ? !p.MouseConnected : p.Multitap;

    /// <summary>The mouse when it is plugged in.</summary>
    public override bool DeviceConnected(IConsoleCore core, string device) => core is Pce p && device == Mouse.Device && p.MouseConnected;
}

/// <summary>The PC Engine / TurboGrafx-16 and SuperGrafx as an <see cref="IConsoleCore"/>: rewind, run-ahead, netplay, movies, RAM
/// search and achievements. Picture 256, 342 or 512 dots wide (the dot clock) and 240 lines, all the same width on a television
/// (hosts show it at 4:3); 59.82 frames a second (60.05 with 262-line frames). Sound stereo.</summary>
public sealed partial class Pce : ICartridgeCore
{
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemorySpace[]? _memory;

    /// <summary>NTSC frame rate with 263-line frames.</summary>
    public static readonly double NominalFrameRate = MasterClock / (LineClocks * 263.0);

    /// <summary>The system the loaded game runs as.</summary>
    public ConsoleSystem ConsoleSystem => Cd != null ? ConsoleSystem.PcEngineCd : SuperGrafx ? ConsoleSystem.SuperGrafx : ConsoleSystem.PcEngine;

    ConsoleSystem IConsoleCore.System => ConsoleSystem;
    public bool IsLoaded => _cart != null;
    /// <summary>CRC32 of the HuCard image (after the header and bit order were undone; for a CD game, of its identity).</summary>
    public uint ContentCrc => _romCrc;
    public double FrameRate => MasterClock / (LineClocks * (double)Vce.LinesPerFrame);
    public string RegionName => TurboGrafx ? "TurboGrafx-16" : "PC Engine";
    int IConsoleCore.FrameWidth => FrameWidth;
    int IConsoleCore.FrameHeight => Height;
    uint[] IConsoleCore.FrameBuffer => FrameBuffer;

    int IConsoleCore.SampleRate { get => SampleRate; set => SampleRate = value; }
    public int AudioChannels => 2;

    public InputLayout Input => PceInputLayout.Instance;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[PceInputLayout.FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        for (int i = 0; i < MaxPads; i++) SetButtons(i, (ushort)(frame[i * 2] | (frame[i * 2 + 1] & 0x3F) << 8));
        ApplyDevices(frame); // Pce.Input.cs: the mouse
    }

    /// <summary>The mouse answers on the port.</summary>
    public bool MouseConnected => MouseOn;

    public uint GetPortButtons(int port) => GetButtons(port);
    public void SetPortButtons(int port, uint buttons) => SetButtons(port, (ushort)buttons);

    bool IConsoleCore.RunFrame()
    {
        RunFrame();
        return true;
    }

    public bool CanRunAhead => _cart != null;
    public bool Speculating => _specDepth > 0;

    public void BeginSpeculation()
    {
        if (_specDepth++ > 0) return;
        _specDiscard = DiscardOutput;
        DiscardOutput = true;
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        DiscardOutput = _specDiscard;
    }

    // ---------------------------------------------------------------- save states

    static readonly Array[] Excluded = [];

    public void SaveStateRaw(MemoryStream body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (_cart == null) throw new InvalidOperationException("No game loaded");
        StateSnapshot.Save(this, body, Excluded);
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (_cart == null) throw new InvalidOperationException("No game loaded");
        StateSnapshot.Load(this, data, Excluded);
        AfterStateLoad();
        if (!keepAudio) ClearAudio();
    }

    void AfterStateLoad()
    {
        Cpu.Attach(this);
        Vce.Invalidate();
        Remap();
        Cd?.AfterStateLoad();
    }

    /// <summary>Values a state could carry that the core would index with.</summary>
    bool StateIsConsistent() =>
        Vdc1.IsConsistent() && Vdc2.IsConsistent() && Vce.IsConsistent() && Psg.IsConsistent() && Cpu.Mpr.Length == 8
        && _ram.Length == (SuperGrafx ? 0x8000 : 0x2000) && _cardRam.Length == (_cart!.Mapper == PceMapper.Populous ? 0x8000 : 0)
        && _bram.Length == 0x800 && _vpc.Length == 8 && _sf2Bank < 4 && _pads.Length == MaxPads && SixButton.Length == MaxPads
        && _tapIndex is >= 0 and <= MaxPads && _lineClock is >= -64 and < LineClocks && _timerClock is >= 0 and < 3072 * 4
        && _audioPending is >= 0 and < 1 << 20 && _stepPhase is >= 0 and < StepsPerSample
        && (Cd == null || Cd.IsConsistent());

    const uint StateMagic = 0x53454350; // "PCES"
    /// <summary>2: the named format (NesCore's StateFormat.cs), which later builds load by field name. 1: the raw format, which
    /// carried only a hash of its layout; it loads through the layouts of the builds that wrote it (Resources/state-layouts.txt.gz,
    /// recovered from the git history by scripts/state-layouts.sh).</summary>
    const int StateVersion = 2;
    const int MaxState = 4 << 20;
    const string EarlierLayouts = "PceCore.state-layouts.txt.gz";

    /// <summary>A save-state file: header (magic, version, game CRC, this build's layout signature, console flags, CD BIOS) then
    /// the Brotli-compressed named state.</summary>
    public byte[] SaveState()
    {
        if (_cart == null) throw new InvalidOperationException("No game loaded");
        byte[] body = StateSnapshot.SaveNamed(this, Excluded, out uint signature);
        using var ms = new MemoryStream();
        Span<byte> head = stackalloc byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _romCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], signature);
        BinaryPrimitives.WriteInt32LittleEndian(head[16..], ConsoleFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(head[20..], Cd?.BiosId ?? 0);
        ms.Write(head);
        using (var br = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(body);
        return ms.ToArray();
    }

    int ConsoleFlags => (SuperGrafx ? 1 : 0) | (Cd != null ? 2 : 0);

    /// <summary>Loads a file from <see cref="SaveState"/> of this or an earlier build: values are matched by field name, a field
    /// this build no longer has is skipped and one the state lacks gets its power-on value. A state of a later build loads the
    /// same way; one with a later format version is refused. Throws <see cref="InvalidDataException"/> for another game or
    /// console, a later format or a damaged file (the console is then unchanged).</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (_cart == null) throw new InvalidOperationException("No game loaded");
        if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a PC Engine save state");
        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (version > StateVersion) throw new InvalidDataException("This save state was made by a newer version of the emulator");
        if (version < 1) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _romCrc) throw new InvalidDataException("Save state is for another game");
        uint signature = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(16)) != ConsoleFlags) throw new InvalidDataException("Save state is for another console");
        uint bios = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
        if (Cd != null && bios != Cd.BiosId && !PceCd.CanUseBios(bios))
            throw new InvalidDataException(BiosIds.Missing(ConsoleSystem.PcEngineCd, bios, "save state"));
        byte[] raw = StateSnapshot.InflateBody(data, 24, MaxState);
        // the whole file is parsed before the console changes
        var state = StateSnapshot.ReadFile(version, raw, signature, this, EarlierLayouts);
        var undo = new MemoryStream();
        StateSnapshot.Save(this, undo, Excluded);
        try
        {
            state.Apply(this, PowerOn);
            if (!StateIsConsistent()) throw new InvalidDataException("Save state values out of range");
        }
        catch (Exception e) // any failure (also OOM, NullReference) restores the undo copy first
        {
            StateSnapshot.Load(this, undo.ToArray(), Excluded);
            AfterStateLoad();
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        StateSnapshot.NamedLoadSucceeded();
        if (Cd != null && bios != Cd.BiosId) Cd.UseBios(bios);
        AfterStateLoad();
        ClearAudio();
    }

    /// <summary>FNV-1a over the emulated state: the CPU, the clocks, the RAMs, the video chips' memories and registers, the timer,
    /// the pads and the CD unit (not the host-rate audio filters).</summary>
    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        void W(long v) { for (int i = 0; i < 8; i++) B((byte)(v >> (i * 8))); }
        void A(byte[] a) { foreach (byte b in a) B(b); }
        void U(ushort[] a) { foreach (ushort w in a) W(w); }
        var c = Cpu;
        W(c.A); W(c.X); W(c.Y); W(c.S); W(c.P); W(c.PC); A(c.Mpr); W(c.HighSpeed ? 1 : 0); W(c.IrqLines); W(c.IrqDisable);
        A(_ram); A(_cardRam); A(_bram); A(_vpc);
        U(Vdc1.Vram); U(Vdc1.Sat); U(Vdc1.Regs); W(Vdc1.Status);
        if (SuperGrafx) { U(Vdc2.Vram); U(Vdc2.Sat); U(Vdc2.Regs); W(Vdc2.Status); }
        U(Vce.Palette); W(Vce.Control);
        W(_lineClock); W(_timerClock); W(_timerCounter); W(_timerReload); W(_timerOn ? 1 : 0); W(_sf2Bank);
        foreach (ushort p in _pads) W(p);
        W(FrameCount);
        Cd?.Hash(A, W);
        return h;
    }

    // ---------------------------------------------------------------- battery

    long ICartridgeCore.FrameCount => FrameCount;

    /// <summary>Every game can keep backup RAM (the CD unit's, or a Tennokoe Bank / backup booster's for a HuCard); a save is
    /// written once the game has stored something there.</summary>
    public bool HasBattery => _cart != null;

    /// <summary>The live backup RAM, or null before the game has written to it.</summary>
    byte[]? IConsoleCore.BatteryRam => HasBattery && _bramUsed ? _bram : null;

    /// <summary>A copy of the backup RAM (2 KB) for the save file, or null when the game has not used it.</summary>
    public byte[]? GetBatteryRam() => HasBattery && _bramUsed ? _bram.ToArray() : null;

    /// <summary>Loads a save file (2 KB of backup RAM; a longer one's first 2 KB).</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        if (_cart == null || data.Length == 0) return;
        data[..Math.Min(data.Length, _bram.Length)].CopyTo(_bram);
        _bramUsed = true;
    }

    // ---------------------------------------------------------------- memory

    /// <summary>Address spaces: "bus" (the 2 MB physical space, peeked without side effects), "ram" (work RAM at 1F0000h,
    /// searchable), "bram" (backup RAM, searchable), "vram" and "vram2" (the SuperGrafx's second VDC), "palette", and
    /// "achievements" (the RetroAchievements map: work RAM at 0, the CD unit's 64 KB at 2000h, the Super System Card's 192 KB at
    /// 12000h, backup RAM at 42000h).</summary>
    public IReadOnlyList<MemorySpace> Memory
    {
        get
        {
            if (_memory != null) return _memory;
            var list = new List<MemorySpace>
            {
                new("bus", MemoryKind.Bus, 0x200000, Peek, (a, v) => { int p = (a >> 13) & 0xFF; if (p is >= 0xF8 and < 0xFC) _ram[SuperGrafx ? a & 0x7FFF : a & 0x1FFF] = v; }),
                MemorySpace.OfArray("ram", MemoryKind.WorkRam, _ram, 0x1F0000, searchable: true),
                MemorySpace.OfArray("bram", MemoryKind.SaveRam, _bram, 0x1EE000, searchable: true),
                new("vram", MemoryKind.VideoRam, 0x10000, a => (byte)(Vdc1.Vram[(a >> 1) & 0x7FFF] >> ((a & 1) * 8))),
                new("palette", MemoryKind.Palette, 1024, a => (byte)(Vce.Palette[(a >> 1) & 0x1FF] >> ((a & 1) * 8))),
            };
            if (SuperGrafx) list.Add(new("vram2", MemoryKind.VideoRam, 0x10000, a => (byte)(Vdc2.Vram[(a >> 1) & 0x7FFF] >> ((a & 1) * 8))));
            if (Cd != null) list.Add(MemorySpace.OfArray("cdram", MemoryKind.WorkRam, Cd.Ram, 0x100000, searchable: true));
            list.Add(new MemorySpace("achievements", MemoryKind.Achievements, 0x42800, AchievementsRead, AchievementsWrite));
            return _memory = list.ToArray();
        }
    }

    byte AchievementsRead(int a)
    {
        if (a < 0x2000) return _ram[a];
        if (a < 0x12000) return Cd != null ? Cd.Ram[a - 0x2000] : (byte)0;
        if (a < 0x42000) return Cd != null && Cd.SuperRam.Length > 0 ? Cd.SuperRam[a - 0x12000] : (byte)0;
        return a < 0x42800 ? _bram[a - 0x42000] : (byte)0;
    }

    void AchievementsWrite(int a, byte v)
    {
        if (a < 0x2000) _ram[a] = v;
        else if (a < 0x12000) { if (Cd != null) Cd.Ram[a - 0x2000] = v; }
        else if (a < 0x42000) { if (Cd != null && Cd.SuperRam.Length > 0) Cd.SuperRam[a - 0x12000] = v; }
        else if (a < 0x42800) _bram[a - 0x42000] = v;
    }
}
