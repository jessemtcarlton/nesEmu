using System.Buffers.Binary;
using NesCore;
using NesCore.Systems;

namespace SnesCore;

/// <summary>
/// The Super NES input frame: five pads of 12 buttons, two bytes each (port 1 at bytes 0-1, port 2 at bytes 2-3, the
/// Multiplayer 5's pads 3-5 at bytes 4-9), bit 0..11 = B, Y, Select, Start, Up, Down, Left, Right, A, X, L, R (the order the pad
/// shifts them out); what the ports hold in byte 10 (port 1 in the low four bits: pad or mouse; port 2 in the high four: pad,
/// mouse, Multiplayer 5, Super Scope, Justifier, two Justifiers); the reset / power flags at byte 11 with the NES's bit values; the
/// mice of ports 1 and 2 at bytes 12 and 15, the light guns (the Super Scope or the blue Justifier, then the pink Justifier) at
/// bytes 18 and 23 (<see cref="InputDeviceSlot"/>).
/// </summary>
public sealed class SnesInputLayout : InputLayout
{
    static readonly string[] Buttons = ["B", "Y", "Select", "Start", "Up", "Down", "Left", "Right", "A", "X", "L", "R"];

    /// <summary>The frame byte of the plugs and of the flags.</summary>
    public const int PlugByte = 10, FlagsByte = 11;

    /// <summary>Port 1's and port 2's choices (<see cref="Snes.Port1Pad"/> ..., <see cref="Snes.Port2Pad"/> ...).</summary>
    public static readonly InputPlug[] PlugList =
    [
        new("Port 1", ["Pad", "Mouse"], PlugByte, 0),
        new("Port 2", ["Pad", "Mouse", "Multiplayer 5", "Super Scope", "Justifier", "Two Justifiers"], PlugByte, 4),
    ];

    /// <summary>The mice of ports 1 and 2.</summary>
    public static readonly InputDeviceSlot[] MouseSlots =
    [
        new("Mouse (port 1)", InputDeviceKind.Mouse, 0, 12, 0, 1 << Snes.Port1Mouse),
        new("Mouse (port 2)", InputDeviceKind.Mouse, 1, 15, 1, 1 << Snes.Port2Mouse),
    ];

    /// <summary>The light guns: the Super Scope or the blue Justifier (player 1), the pink Justifier (player 2).</summary>
    public static readonly InputDeviceSlot[] GunSlots =
    [
        new("Light gun", InputDeviceKind.LightGun, 0, 18, 1, 1 << Snes.Port2SuperScope | 1 << Snes.Port2Justifier | 1 << Snes.Port2TwoJustifiers),
        new("Justifier 2", InputDeviceKind.LightGun, 1, 23, 1, 1 << Snes.Port2TwoJustifiers),
    ];

    /// <summary>The one instance.</summary>
    public static readonly SnesInputLayout Instance = new();

    SnesInputLayout() : base([new InputPort("Pad 1", Buttons, 0, 2), new InputPort("Pad 2", Buttons, 2, 2), new InputPort("Pad 3", Buttons, 4, 2),
        new InputPort("Pad 4", Buttons, 6, 2), new InputPort("Pad 5", Buttons, 8, 2)], FlagsByte,
        PortInput.FlagReset, PortInput.FlagPower, slots: [.. MouseSlots, .. GunSlots], plugs: PlugList) { }

    /// <summary>The pads the plugs give (pads 3-5 with the Multiplayer 5 only).</summary>
    public override bool PortPlugged(in InputFrame plugs, int port) => Snes.PortHasPad(PlugList[0].Read(plugs), PlugList[1].Read(plugs), port);

    /// <summary>Pads 1 and 2 unless a mouse or gun takes their port; pads 3-5 on the Multiplayer 5 only.</summary>
    public override bool PortConnected(IConsoleCore core, int port) => core is not Snes s || s.PortHasPad(port);

    /// <summary>The mice and guns plugged in now.</summary>
    public override bool DeviceConnected(IConsoleCore core, string device) => core is Snes s && s.DeviceConnected(device);
}

/// <summary>The Super NES as an <see cref="IConsoleCore"/>: rewind, run-ahead, netplay, movies, RAM search and achievements.
/// Picture: <see cref="FrameWidth"/> is 256 or 512 (hi-res) and <see cref="FrameHeight"/> 224, 239, 448 or 478 (overscan,
/// interlace); hosts show it at a 4:3 picture (a 256-pixel line has an 8:7 pixel aspect ratio; a 512-pixel line 4:7). Audio:
/// stereo, interleaved.</summary>
public sealed partial class Snes : ICartridgeCore
{
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemorySpace[]? _memory;
    [NonState] SnesCartridge? _memoryFor;

    ConsoleSystem IConsoleCore.System => ConsoleSystem.SuperNes;
    public bool IsLoaded => Cart != null;
    /// <summary>CRC32 of the loaded file.</summary>
    public uint ContentCrc => _romCrc;
    public double FrameRate => Pal ? PalFrameRate : NtscFrameRate;
    public string RegionName => Pal ? "PAL" : "NTSC";
    int IConsoleCore.FrameWidth => FrameWidth;
    int IConsoleCore.FrameHeight => FrameHeight;
    uint[] IConsoleCore.FrameBuffer => FrameBuffer;

    public int SampleRate { get => Apu.SampleRate; set => Apu.SampleRate = value; }
    public int AudioChannels => 2;
    /// <summary>Interleaved left/right floats; returns the number of floats written.</summary>
    public int ReadSamples(float[] dest) => Apu.ReadSamples(dest);
    public void ClearAudio() => Apu.ClearAudio();

    public InputLayout Input => SnesInputLayout.Instance;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[11];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        SetButtons(0, (ushort)(frame[0] | frame[1] << 8));
        SetButtons(1, (ushort)(frame[2] | frame[3] << 8));
        ApplyDevices(frame); // Snes.Ports.cs
    }

    /// <summary>A pad answers as port <paramref name="port"/>'s player (the input display).</summary>
    internal bool PortHasPad(int port) => PortHasPad(_plug1, _plug2, port);

    /// <summary>Port <paramref name="port"/> has a pad with port 1 holding <paramref name="plug1"/> and port 2 <paramref name="plug2"/>.</summary>
    internal static bool PortHasPad(int plug1, int plug2, int port) => port switch
    {
        0 => plug1 == Port1Pad,
        1 => plug2 is Port2Pad or Port2Multitap,
        _ => plug2 == Port2Multitap,
    };

    internal bool DeviceConnected(string device) => device switch
    {
        "Mouse (port 1)" => _plug1 == Port1Mouse,
        "Mouse (port 2)" => _plug2 == Port2Mouse,
        "Light gun" => _plug2 is Port2SuperScope or Port2Justifier or Port2TwoJustifiers,
        "Justifier 2" => _plug2 == Port2TwoJustifiers,
        _ => false,
    };

    public uint GetPortButtons(int port) => (uint)port < 2 ? GetButtons(port) : (uint)port < 5 ? _tapPad[port - 2] : 0u;
    public void SetPortButtons(int port, uint buttons)
    {
        if ((uint)port < 2) SetButtons(port, (ushort)buttons);
        else if ((uint)port < 5) _tapPad[port - 2] = (ushort)(buttons & 0x0FFF);
    }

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
        _specDiscard = Apu.DiscardOutput;
        Apu.DiscardOutput = true;
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        Apu.DiscardOutput = _specDiscard;
    }

    // ---------------------------------------------------------------- save states

    Array[] Excluded => Cart == null ? [] : [Cart.Rom];

    public void SaveStateRaw(MemoryStream body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        WriteBody(body);
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        ApplyBody(data, null);
        if (!keepAudio) Apu.ClearAudio();
    }

    const uint StateMagic = 0x53534E53; // "SNSS"
    /// <summary>2: the named format (NesCore's StateFormat.cs), which later builds load by field name. 1: the raw format, which
    /// carried only a hash of its layout; it loads through the layouts of the builds that wrote it (Resources/state-layouts.txt.gz,
    /// recovered from the git history).</summary>
    const int StateVersion = 2;
    const int MaxState = 8 << 20;
    /// <summary>The MSU-1 chip's part of a version 2 state: this magic, then the chip's named body.</summary>
    const uint MsuNamedMagic = 0x3253534D; // "MSS2"
    const string EarlierLayouts = "SnesCore.state-layouts.txt.gz";

    /// <summary>A save-state file: header (magic, version, ROM CRC, this build's layout signature) then the Brotli-compressed
    /// body: the length of the console's named body, that body, and the MSU-1 chip's part when the game has the chip.</summary>
    public byte[] SaveState()
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        byte[] main = StateSnapshot.SaveNamed(this, Excluded, out uint signature);
        using var body = new MemoryStream();
        using (var bw = new BinaryWriter(body, System.Text.Encoding.UTF8, true))
        {
            bw.Write(main.Length);
            bw.Write(main);
            if (Msu != null)
            {
                bw.Write(MsuNamedMagic);
                bw.Write(StateSnapshot.SaveNamed(Msu, Array.Empty<Array>(), out _));
            }
        }
        using var ms = new MemoryStream();
        Span<byte> head = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _romCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], signature);
        ms.Write(head);
        using (var br = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(body.GetBuffer(), 0, (int)body.Length);
        return ms.ToArray();
    }

    /// <summary>Loads a file from <see cref="SaveState"/> of this or an earlier build: values are matched by field name, a field
    /// this build no longer has is skipped and one the state lacks gets its power-on value. A state of a later build loads the
    /// same way (its new fields are skipped); one with a later format version is refused. Throws
    /// <see cref="InvalidDataException"/> for another game, a later format or a damaged file (the console is then unchanged).</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        if (data.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a Super NES save state");
        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (version > StateVersion) throw new InvalidDataException("This save state was made by a newer version of the emulator");
        if (version < 1) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _romCrc) throw new InvalidDataException("Save state is for another game");
        uint signature = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        byte[] raw = StateSnapshot.InflateBody(data, 16, MaxState);
        // the whole file is parsed before the console changes
        var (main, chip) = version == 1 ? ParseEarlier(raw, signature) : ParseNamed(raw);
        var undo = new MemoryStream();
        WriteBody(undo);
        uint crc = _romCrc;
        try
        {
            main.Apply(this, PowerOn);
            // the header's CRC was checked above; the body carries its own, which must agree (else the console would go on with
            // another game's CRC: enhancements, saves and netplay go by it)
            if (_romCrc != crc) throw new InvalidDataException("Save state is for another game");
            if (!StateIsConsistent()) throw new InvalidDataException("Save state values out of range");
            Board?.AfterStateLoad();
            if (Msu != null)
            {
                // a state without the chip's part (made before the chip, or without its files) leaves the chip at power on
                if (chip != null) chip.Apply(Msu, Msu.Reset);
                else Msu.Reset();
                if (!Msu.StateIsConsistent()) throw new InvalidDataException("Save state values out of range (the MSU-1 part)");
                Apu.Msu = Msu;
                Msu.AfterStateLoad();
            }
            AddOnStateLoaded();
        }
        catch (Exception e) // any failure (also OOM, NullReference) restores the undo copy first
        {
            ApplyBody(undo.ToArray(), null);
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        StateSnapshot.NamedLoadSucceeded();
        Apu.ClearAudio();
    }

    /// <summary>A version 2 body: the console's named body, then the chip's part.</summary>
    (NamedState Main, NamedState? Chip) ParseNamed(byte[] raw)
    {
        if (raw.Length < 4) throw new InvalidDataException("Damaged save state");
        int length = BinaryPrimitives.ReadInt32LittleEndian(raw);
        if (length < 0 || length > raw.Length - 4) throw new InvalidDataException("Damaged save state");
        var main = StateSnapshot.ReadNamed(raw.AsSpan(4, length).ToArray(), typeof(Snes));
        int rest = 4 + length;
        if (rest == raw.Length) return (main, null);
        if (raw.Length - rest < 4 || BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(rest)) != MsuNamedMagic)
            throw new InvalidDataException("Damaged save state (the MSU-1 part)");
        if (Msu == null) throw new InvalidDataException(MsuFilesMissing);
        return (main, StateSnapshot.ReadNamed(raw.AsSpan(rest + 4).ToArray(), typeof(SnesMsu1)));
    }

    /// <summary>A version 1 body: the console's raw body with this file's layout signature, then the chip's raw part with its own
    /// signature (<see cref="MsuSectionMagic"/>, signature, length, body). Both are read with the layouts of the builds that
    /// wrote version 1 states.</summary>
    (NamedState Main, NamedState? Chip) ParseEarlier(byte[] raw, uint signature)
    {
        var asm = typeof(Snes).Assembly;
        var main = StateSnapshot.ReadEarlier(raw, signature, this, asm, EarlierLayouts, out int used, exact: false);
        if (used == raw.Length) return (main, null);
        var rest = raw.AsSpan(used);
        if (rest.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(rest) != MsuSectionMagic)
            throw new InvalidDataException("Damaged save state (the MSU-1 part)");
        uint chipSignature = BinaryPrimitives.ReadUInt32LittleEndian(rest[4..]);
        int length = BinaryPrimitives.ReadInt32LittleEndian(rest[8..]);
        if (length != rest.Length - 12) throw new InvalidDataException("Damaged save state (the MSU-1 part)");
        if (Msu == null) throw new InvalidDataException(MsuFilesMissing);
        return (main, StateSnapshot.ReadEarlier(rest[12..].ToArray(), chipSignature, Msu, asm, EarlierLayouts));
    }

    /// <summary>FNV-1a over the emulated state: both CPUs, the clocks, every RAM and the PPU registers that shape the picture
    /// (not the host-rate audio resampler).</summary>
    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        void W(long v) { for (int i = 0; i < 8; i++) B((byte)(v >> (i * 8))); }
        void A(byte[] a) { foreach (byte b in a) B(b); }
        var c = Cpu;
        W(c.A); W(c.X); W(c.Y); W(c.S); W(c.D); W(c.PC); B(c.DBR); B(c.PBR); B(c.P); B(c.E ? (byte)1 : (byte)0);
        W(_clock); W(_h); W(_v); B(_nmitimen); W(_pad[0]); W(_pad[1]); W(_joy[0]); W(_joy[1]);
        var s = Apu.Smp;
        B(s.A); B(s.X); B(s.Y); B(s.SP); B(s.Psw); W(s.PC); W(Apu.Cycles);
        A(_wram); A(_sram); A(Ppu.Vram); A(Ppu.Oam); A(Ppu.Cgram); A(Apu.Ram); A(Apu.Dsp.Regs);
        if (Msu != null) W(Msu.HashKey);
        B(Ppu.Inidisp); B(Ppu.Bgmode); B(Ppu.Tm); B(Ppu.Ts);
        if (_sa1 != null)
        {
            var sc = _sa1.Cpu;
            W(sc.A); W(sc.X); W(sc.Y); W(sc.S); W(sc.D); W(sc.PC); B(sc.DBR); B(sc.PBR); B(sc.P); B(sc.E ? (byte)1 : (byte)0); W(_sa1.Clock);
            A(_sa1.IRam);
        }
        return h;
    }

    /// <summary>Battery-backed cartridge RAM (live), or null when the game has none.</summary>
    byte[]? IConsoleCore.BatteryRam => Cart is { HasBattery: true } ? _sram : null;

    long ICartridgeCore.FrameCount => FrameCount;

    /// <summary>The cartridge has battery-backed RAM.</summary>
    public bool HasBattery => Cart is { HasBattery: true };

    /// <summary>A copy of the cartridge RAM for the .srm file, or null when the game has none.</summary>
    public byte[]? GetBatteryRam() => HasBattery ? (byte[])_sram.Clone() : null;

    /// <summary>Loads a .srm file: as much of it as the cartridge RAM holds (a shorter file fills the start).</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        if (!HasBattery) return;
        data[..Math.Min(data.Length, _sram.Length)].CopyTo(_sram);
    }

    /// <summary>Super NES address spaces: "bus" (the CPU's 24-bit space, peeked without side effects for RAM and ROM),
    /// "wram" (128 KiB at $7E0000, searchable), "sram" (cartridge RAM, searchable), "vram", "cgram", "oam", "aram" (the
    /// sound module's 64 KiB), "iram" (the SA-1's 2 KiB, searchable, on SA-1 cartridges) and "achievements" (the RetroAchievements Super NES map: work RAM at 0, cartridge RAM at $20000).</summary>
    public IReadOnlyList<MemorySpace> Memory
    {
        get
        {
            if (_memory != null && _memoryFor == Cart) return _memory;
            var list = new List<MemorySpace>
            {
                new("bus", MemoryKind.Bus, 0x1000000, PeekBus, PokeBus),
                MemorySpace.OfArray("wram", MemoryKind.WorkRam, _wram, 0x7E0000, searchable: true),
            };
            if (_sram.Length > 0) list.Add(MemorySpace.OfArray("sram", MemoryKind.SaveRam, _sram, 0, searchable: true));
            list.Add(MemorySpace.OfArray("vram", MemoryKind.VideoRam, Ppu.Vram));
            list.Add(MemorySpace.OfArray("cgram", MemoryKind.Palette, Ppu.Cgram));
            list.Add(MemorySpace.OfArray("oam", MemoryKind.Oam, Ppu.Oam));
            list.Add(MemorySpace.OfArray("aram", MemoryKind.Other, Apu.Ram));
            if (_sa1 != null) list.Add(MemorySpace.OfArray("iram", MemoryKind.Other, _sa1.IRam, 0x3000, searchable: true));
            list.Add(new MemorySpace("achievements", MemoryKind.Achievements, 0x20000 + _sram.Length,
                a => a < 0x20000 ? _wram[a] : _sram[a - 0x20000], (a, v) => { if (a < 0x20000) _wram[a] = v; else _sram[a - 0x20000] = v; }));
            _memoryFor = Cart;
            return _memory = list.ToArray();
        }
    }

    /// <summary>The CPU address space without timing or register side effects (I/O reads as open bus).</summary>
    public byte PeekBus(int address)
    {
        if (Cart == null) return 0;
        uint addr = (uint)address & 0xFFFFFF;
        uint bank = addr >> 16;
        int a = (int)(addr & 0xFFFF);
        if (Coprocessor is SnesSuperFx fx && Cart.KindAt(addr) == SnesCartridge.PageChip) return fx.Peek(Cart.ChipRegisterAt(addr), _mdr);
        if ((bank & 0x40) == 0)
        {
            if (a < 0x2000) return _wram[a];
            if (a < 0x6000) return _sa1 != null ? _sa1.Peek(addr, _mdr) : _mdr;
        }
        else if ((bank & 0xFE) == 0x7E) return _wram[(int)(addr & 0x1FFFF)];
        return Board != null ? Board.Peek(addr, _mdr) : _sa1 != null ? _sa1.Peek(addr, _mdr) : Cart.Read(addr, _mdr);
    }

    /// <summary>Changes RAM at a CPU address (work RAM and cartridge RAM only).</summary>
    public void PokeBus(int address, byte value)
    {
        if (Cart == null) return;
        uint addr = (uint)address & 0xFFFFFF;
        uint bank = addr >> 16;
        int a = (int)(addr & 0xFFFF);
        if ((bank & 0x40) == 0 && a < 0x2000) _wram[a] = value;
        else if ((bank & 0xFE) == 0x7E) _wram[(int)(addr & 0x1FFFF)] = value;
        else if (Board != null) Board.Poke(addr, value);
        else if (_sa1 != null) _sa1.Poke(addr, value);
        else if (Cart.KindAt(addr) == SnesCartridge.PageSram) Cart.Write(addr, value);
    }
}
