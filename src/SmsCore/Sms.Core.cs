using System.Buffers.Binary;
using NesCore;
using NesCore.Systems;

namespace SmsCore;

/// <summary>
/// The input frame of the Sega 8-bit consoles: pad 1 at byte 0 (bit 0..6 = Up, Down, Left, Right, 1, 2, Pause, or Start on the
/// Game Gear), pad 2 at byte 1 (Up, Down, Left, Right, 1, 2); the Light Phaser on port A at bytes 6 / 7 (aim x, y in picture
/// pixels) with byte 11 bit 0 = trigger, bit 3 = aim valid, bit 6 = phaser plugged in; reset / power at byte 11 with the NES's
/// bit values (as the NES's Zapper fields, so the hosts' Zapper sampling fills them); what ports A and B hold at byte 12 (port A
/// in the low four bits: the pad or the Paddle Control) and the paddles' knobs at bytes 13 and 15 (<see cref="InputDeviceSlot"/>).
/// </summary>
public sealed class SmsInputLayout : InputLayout
{
    static readonly string[] Pad1Sms = ["Up", "Down", "Left", "Right", "1", "2", "Pause"];
    static readonly string[] Pad1Gg = ["Up", "Down", "Left", "Right", "1", "2", "Start"];
    static readonly string[] Pad2 = ["Up", "Down", "Left", "Right", "1", "2"];

    /// <summary>Frame byte 11: the phaser's trigger, aim and plugged-in bits.</summary>
    public const byte FlagTrigger = PortInput.FlagTrigger, FlagAim = PortInput.FlagZapperAim, FlagPhaser = 0x40;
    public const int PhaserX = 6, PhaserY = 7, FlagsByte = 11;

    public const string LightPhaser = "Light Phaser";

    /// <summary>The frame byte of the ports' plugs.</summary>
    public const int PlugByte = 12;

    static readonly string[] PortChoices = ["Pad", "Paddle Control"];

    /// <summary>Port A's and port B's choices (<see cref="Sms.PortPad"/>, <see cref="Sms.PortPaddle"/>).</summary>
    public static readonly InputPlug[] PlugList = [new("Port A", PortChoices, PlugByte, 0), new("Port B", PortChoices, PlugByte, 4)];

    /// <summary>The Paddle Controls of ports A and B (an axis: 0 anticlockwise .. 255 clockwise; its button).</summary>
    public static readonly InputDeviceSlot[] PaddleSlots =
    [
        new("Paddle Control (port A)", InputDeviceKind.Axis, 0, 13, 0, 1 << Sms.PortPaddle),
        new("Paddle Control (port B)", InputDeviceKind.Axis, 1, 15, 1, 1 << Sms.PortPaddle),
    ];

    /// <summary>Master System and SG-1000: two pads, Pause on pad 1; the Light Phaser on port A as a device.</summary>
    public static readonly SmsInputLayout MasterSystem = new([new InputPort("Pad 1", Pad1Sms, 0, 1), new InputPort("Pad 2", Pad2, 1, 1)],
    [
        new(LightPhaser, "X", InputControlKind.Axis, PhaserX, Max: 255), new(LightPhaser, "Y", InputControlKind.Axis, PhaserY, Max: 239),
        new(LightPhaser, "Aim", InputControlKind.Valid, FlagsByte, FlagAim), new(LightPhaser, "Trigger", InputControlKind.Button, FlagsByte, FlagTrigger),
    ], PaddleSlots, PlugList);
    /// <summary>Game Gear: one pad with Start.</summary>
    public static readonly SmsInputLayout GameGear = new([new InputPort("Pad", Pad1Gg, 0, 1)], [], null, null);

    SmsInputLayout(InputPort[] ports, InputControl[] controls, InputDeviceSlot[]? slots, InputPlug[]? plugs)
        : base(ports, FlagsByte, PortInput.FlagReset, PortInput.FlagPower, controls, null, slots, plugs) { }

    /// <summary>Port A's pad is unplugged while the Light Phaser or a paddle takes its place.</summary>
    public override bool PortConnected(IConsoleCore core, int port) =>
        !(port == 0 && core is Sms { PhaserConnected: true }) && !(core is Sms s && s.PortDevice(port) != Sms.PortPad);

    public override bool DeviceConnected(IConsoleCore core, string device) => core is Sms s && (device == LightPhaser ? s.PhaserConnected
        : device == PaddleSlots[0].Device ? s.PortDevice(0) == Sms.PortPaddle : device == PaddleSlots[1].Device && s.PortDevice(1) == Sms.PortPaddle);

    /// <summary>The layout of a model.</summary>
    public static SmsInputLayout For(SmsModel model) => model == SmsModel.GameGear ? GameGear : MasterSystem;
}

/// <summary>The SG-1000, Master System and Game Gear as an <see cref="IConsoleCore"/>: rewind, run-ahead, netplay, movies, RAM
/// search and achievements. Picture 256x192 (224 / 240 in the tall modes; 8:7 pixels like the NES) or 160x144 on the Game Gear
/// (square pixels); 59.92 or 49.70 frames a second. Sound mono, stereo on the Game Gear.</summary>
public sealed partial class Sms : ICartridgeCore, IDevicePlugCore
{
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemorySpace[]? _memory;
    [NonState] SmsCartridge? _memoryFor;
    [NonState] MemoryStream? _stateBody;

    /// <summary>The system the loaded game runs as.</summary>
    public ConsoleSystem ConsoleSystem => Model switch
    {
        SmsModel.Sg1000 => ConsoleSystem.Sg1000,
        SmsModel.GameGear => ConsoleSystem.GameGear,
        _ => ConsoleSystem.MasterSystem,
    };

    ConsoleSystem IConsoleCore.System => ConsoleSystem;
    public bool IsLoaded => Cart != null;
    /// <summary>CRC32 of the loaded file.</summary>
    public uint ContentCrc => _romCrc;
    public double FrameRate => Pal ? PalFrameRate : NtscFrameRate;
    public string RegionName => (Japanese ? "Japan " : "") + (Pal ? "PAL" : "NTSC");
    int IConsoleCore.FrameWidth => FrameWidth;
    int IConsoleCore.FrameHeight => FrameHeight;
    uint[] IConsoleCore.FrameBuffer => FrameBuffer;

    int IConsoleCore.SampleRate { get => SampleRate; set => SampleRate = value; }
    public int AudioChannels => Channels;

    public InputLayout Input => SmsInputLayout.For(Model);

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[SmsInputLayout.FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        ApplyPorts(frame); // Sms.Paddle.cs
        SetButtons(0, frame[0]);
        SetButtons(1, Model == SmsModel.GameGear ? (byte)0 : (byte)(frame[1] & 0x3F));
        bool phaser = Model != SmsModel.GameGear && (flags & SmsInputLayout.FlagPhaser) != 0;
        SetPhaser(phaser, (flags & SmsInputLayout.FlagAim) != 0, frame[SmsInputLayout.PhaserX], frame[SmsInputLayout.PhaserY],
            (flags & SmsInputLayout.FlagTrigger) != 0);
    }

    public uint GetPortButtons(int port) => GetButtons(port);
    public void SetPortButtons(int port, uint buttons) => SetButtons(port, (byte)buttons);

    bool IConsoleCore.RunFrame()
    {
        RunFrame();
        return true;
    }

    public bool CanRunAhead => Cart != null;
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
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        StateSnapshot.Save(this, body, Excluded);
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        StateSnapshot.Load(this, data, Excluded);
        AfterStateLoad();
        if (!keepAudio) ClearAudio();
    }

    /// <summary>Tables derived from registers that a state load does not restore.</summary>
    void AfterStateLoad() => Remap();

    /// <summary>Values a state could carry that the core would index with.</summary>
    bool StateIsConsistent() =>
        Vdp.Vram.Length == 0x4000 && Vdp.Cram.Length == (Model == SmsModel.GameGear ? 64 : 32) && Vdp.Line >= 0 && Vdp.Line < Vdp.TotalLines
        && (!_mapperOpen || _mapper == SmsMapper.Sega) && Enum.IsDefined(_mapper) && Enum.IsDefined(Model)
        && _psgPhase is >= 0 and < 16 && _samplePhase is >= 0 and < CyclesPerSample && Fm.IsConsistent()
        && Vdp.IsConsistent() && Psg.IsConsistent();

    const uint StateMagic = 0x53534D53; // "SMSS"
    const int StateVersion = 1;
    const int MaxState = 2 << 20;

    /// <summary>A save-state file: header (magic, version, ROM CRC, layout signature, model) then the Brotli-compressed raw state.</summary>
    public byte[] SaveState()
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        _stateBody ??= new MemoryStream();
        _stateBody.SetLength(0);
        StateSnapshot.Save(this, _stateBody, Excluded);
        using var ms = new MemoryStream();
        Span<byte> head = stackalloc byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _romCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], StateSnapshot.LayoutSignature(this, Excluded));
        BinaryPrimitives.WriteInt32LittleEndian(head[16..], (int)Model);
        ms.Write(head);
        using (var br = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(_stateBody.GetBuffer(), 0, (int)_stateBody.Length);
        return ms.ToArray();
    }

    /// <summary>Loads a file from <see cref="SaveState"/>; throws <see cref="InvalidDataException"/> for another game or model,
    /// another build's layout or a damaged file (the console is then unchanged).</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        if (data.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a Master System / Game Gear / SG-1000 save state");
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) != StateVersion) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _romCrc) throw new InvalidDataException("Save state is for another game");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)) != StateSnapshot.LayoutSignature(this, Excluded))
            throw new InvalidDataException("Save state is from another build");
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(16)) != (int)Model) throw new InvalidDataException("Save state is for another console");
        using var raw = new MemoryStream();
        try
        {
            using var br = new System.IO.Compression.BrotliStream(new MemoryStream(data, 20, data.Length - 20), System.IO.Compression.CompressionMode.Decompress);
            var buf = new byte[81920];
            int n;
            while ((n = br.Read(buf)) > 0)
            {
                raw.Write(buf, 0, n);
                if (raw.Length > MaxState) throw new InvalidDataException("Save state too large");
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { throw new InvalidDataException("Damaged save state", e); }
        var undo = new MemoryStream();
        StateSnapshot.Save(this, undo, Excluded);
        try
        {
            StateSnapshot.Load(this, raw.ToArray(), Excluded, StateIsConsistent);
        }
        catch (Exception e) // any failure of the reader (also OOM, NullReference) restores the undo copy first
        {
            StateSnapshot.Load(this, undo.ToArray(), Excluded);
            AfterStateLoad();
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        AfterStateLoad();
        ClearAudio();
    }

    /// <summary>FNV-1a over the emulated state: the CPU, the clock, the RAMs, the VDP's memories and registers, the mapper and
    /// the pads (not the host-rate audio resampler).</summary>
    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        void W(long v) { for (int i = 0; i < 8; i++) B((byte)(v >> (i * 8))); }
        void A(byte[] a) { foreach (byte b in a) B(b); }
        var c = Cpu;
        W(c.AF); W(c.BC); W(c.DE); W(c.HL); W(c.IX); W(c.IY); W(c.SP); W(c.PC); W(c.AF2); W(c.BC2); W(c.DE2); W(c.HL2);
        W(c.I); W(c.R); W(c.IM); W(c.Iff1 ? 1 : 0); W(c.Cycles);
        A(_ram); A(_cartRam); A(_eeprom.Data); A(Vdp.Vram); A(Vdp.Cram); A(Vdp.Regs); A(_bank); A(_pad);
        W(Vdp.Line); W((long)_mapper);
        return h;
    }

    // ---------------------------------------------------------------- battery

    long ICartridgeCore.FrameCount => FrameCount;

    /// <summary>Cartridges on the Sega and Codemasters mappers may carry battery RAM; the header does not say, so a save file is
    /// loaded for any of them, and one is written only once the game has switched its RAM on (<see cref="GetBatteryRam"/>).</summary>
    public bool HasBattery => Cart != null && _mapper is SmsMapper.Sega or SmsMapper.Codemasters;

    /// <summary>The cartridge RAM, live (32 KB behind the Sega mapper, 8 KB on a Codemasters cartridge), or null when the game
    /// has not used any.</summary>
    byte[]? IConsoleCore.BatteryRam => !HasBattery || !_cartRamUsed ? null : Cart!.HasEeprom ? _eeprom.Data : _cartRam;

    /// <summary>A copy of the cartridge RAM for the .sav file: 32 KB (Sega), 8 KB (Codemasters), the 128-byte EEPROM of the Game
    /// Gear baseball games; null when there is none yet.</summary>
    public byte[]? GetBatteryRam() => !HasBattery || !_cartRamUsed ? null
        : Cart!.HasEeprom ? _eeprom.Data.ToArray() : _cartRam.AsSpan(0, _mapper == SmsMapper.Codemasters ? 0x2000 : 0x8000).ToArray();

    /// <summary>Loads a .sav file (8, 16 or 32 KB; other emulators save 8 KB for most games).</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        if (Cart == null || data.Length == 0) return;
        if (Cart.HasEeprom)
        {
            data[..Math.Min(data.Length, _eeprom.Data.Length)].CopyTo(_eeprom.Data);
            _cartRamUsed = true;
            return;
        }
        int n = Math.Min(data.Length, _cartRam.Length);
        data[..n].CopyTo(_cartRam);
        // an 8 KB save fills both halves of a 16 KB bank, as the 8 KB chip mirrors on the cartridge
        if (n == 0x2000) { data[..n].CopyTo(_cartRam.AsSpan(0x2000)); }
        _cartRamUsed = true;
    }

    // ---------------------------------------------------------------- memory

    /// <summary>Address spaces: "bus" (the Z80's 64 KB, peeked without side effects), "ram" (8 KB at C000h, searchable),
    /// "cartram" (the cartridge RAM, searchable, once used), "vram", "cram" and "achievements" (the RetroAchievements map:
    /// system RAM at 0, cartridge RAM at 2000h; on the SG-1000 the expansion RAM at 2000h / 4000h).</summary>
    public IReadOnlyList<MemorySpace> Memory
    {
        get
        {
            if (_memory != null && _memoryFor == Cart) return _memory;
            var list = new List<MemorySpace>
            {
                new("bus", MemoryKind.Bus, 0x10000, a => Peek((ushort)a), (a, v) => Write((ushort)a, v)),
                MemorySpace.OfArray("ram", MemoryKind.WorkRam, _ram, 0xC000, searchable: true),
                MemorySpace.OfArray("cartram", MemoryKind.SaveRam, _cartRam, 0, searchable: true),
                MemorySpace.OfArray("vram", MemoryKind.VideoRam, Vdp.Vram, 0),
                new("cram", MemoryKind.Palette, 64, a => Vdp.Cram[a % Vdp.Cram.Length], (a, v) => Vdp.Cram[a % Vdp.Cram.Length] = v),
            };
            if (Model == SmsModel.Sg1000)
            {
                bool low = _rom.Length <= 0x2000;
                list.Add(new MemorySpace("achievements", MemoryKind.Achievements, 0x6000,
                    a => a < 0x2000 ? _ram[a] : a < 0x4000 ? (low ? _cartRam[a - 0x2000] : (byte)0) : (!low ? _cartRam[a - 0x4000] : (byte)0),
                    (a, v) =>
                    {
                        if (a < 0x2000) _ram[a] = v;
                        else if (a < 0x4000) { if (low) _cartRam[a - 0x2000] = v; }
                        else if (!low) _cartRam[a - 0x4000] = v;
                    }));
            }
            else
            {
                list.Add(new MemorySpace("achievements", MemoryKind.Achievements, 0xA000,
                    a => a < 0x2000 ? _ram[a] : _cartRam[a - 0x2000],
                    (a, v) => { if (a < 0x2000) _ram[a] = v; else _cartRam[a - 0x2000] = v; }));
            }
            _memoryFor = Cart;
            return _memory = list.ToArray();
        }
    }
}
