using System.Buffers.Binary;
using NesCore;
using NesCore.Systems;

namespace MdCore;

/// <summary>
/// The input frame of the Mega Drive: pads 1-4 at bytes 0-7 and pads 5-8 at bytes 12-19 (bits 0-11: Up, Down, Left, Right, A, B,
/// C, Start, X, Y, Z, Mode; pads 3-8 on the Team Player or the EA 4-Way Play), what the ports hold at byte 8 (port 1 in the low
/// four bits: pad, Mega Mouse, Team Player, 4-Way Play; port 2 in the high four: pad, Mega Mouse, Team Player, Menacer, Justifier,
/// two Justifiers), reset / power at byte 11 with the NES's bit values, the mice of ports 1 and 2 at bytes 20 and 23, the light
/// guns (the Menacer or the blue Justifier, then the pink one) at bytes 26 and 31.
/// </summary>
public sealed class MdInputLayout : InputLayout
{
    static readonly string[] Buttons = ["Up", "Down", "Left", "Right", "A", "B", "C", "Start", "X", "Y", "Z", "Mode"];

    /// <summary>The frame bytes of the plugs and the flags.</summary>
    public const int PlugByte = 8, FlagsByte = 11;

    /// <summary>Port 1's and port 2's choices (<see cref="Md.Port1Pad"/> ..., <see cref="Md.Port2Pad"/> ...).</summary>
    public static readonly InputPlug[] PlugList =
    [
        new("Port 1", ["Pad", "Mega Mouse", "Team Player", "EA 4-Way Play"], PlugByte, 0),
        new("Port 2", ["Pad", "Mega Mouse", "Team Player", "Menacer", "Justifier", "Two Justifiers"], PlugByte, 4),
    ];

    /// <summary>The mice of ports 1 and 2.</summary>
    public static readonly InputDeviceSlot[] MouseSlots =
    [
        new("Mouse (port 1)", InputDeviceKind.Mouse, 0, 20, 0, 1 << Md.Port1Mouse),
        new("Mouse (port 2)", InputDeviceKind.Mouse, 1, 23, 1, 1 << Md.Port2Mouse),
    ];

    /// <summary>The light guns: the Menacer or the blue Justifier (player 1), the pink Justifier (player 2).</summary>
    public static readonly InputDeviceSlot[] GunSlots =
    [
        new("Light gun", InputDeviceKind.LightGun, 0, 26, 1, 1 << Md.Port2Menacer | 1 << Md.Port2Justifier | 1 << Md.Port2TwoJustifiers),
        new("Justifier 2", InputDeviceKind.LightGun, 1, 31, 1, 1 << Md.Port2TwoJustifiers),
    ];

    /// <summary>The one instance.</summary>
    public static readonly MdInputLayout Instance = new();

    MdInputLayout() : base([new InputPort("Pad 1", Buttons, 0, 2), new InputPort("Pad 2", Buttons, 2, 2), new InputPort("Pad 3", Buttons, 4, 2),
        new InputPort("Pad 4", Buttons, 6, 2), new InputPort("Pad 5", Buttons, 12, 2), new InputPort("Pad 6", Buttons, 14, 2),
        new InputPort("Pad 7", Buttons, 16, 2), new InputPort("Pad 8", Buttons, 18, 2)], FlagsByte,
        PortInput.FlagReset, PortInput.FlagPower, slots: [.. MouseSlots, .. GunSlots], plugs: PlugList) { }

    /// <summary>The pads the plugs give (a Team Player's or the 4-Way Play's sockets only with it).</summary>
    public override bool PortPlugged(in InputFrame plugs, int port) => Md.PlayerHasPad(PlugList[0].Read(plugs), PlugList[1].Read(plugs), port);

    /// <summary>The pads the ports and multitaps hold.</summary>
    public override bool PortConnected(IConsoleCore core, int port) => core is not Md m || m.PlayerHasPad(port);

    /// <summary>The mice and guns plugged in now.</summary>
    public override bool DeviceConnected(IConsoleCore core, string device) => core is Md m && m.DeviceConnected(device);
}

/// <summary>The Mega Drive / Genesis as an <see cref="IConsoleCore"/>: rewind, run-ahead, netplay, movies, RAM search and
/// achievements. Picture 320x224 (H40) or 256x224 (H32), 240 lines in PAL's V30 mode, 448 / 480 in double-resolution interlace;
/// hosts show it at 4:3. 59.92 or 49.70 frames a second. Sound stereo.</summary>
public sealed partial class Md : ICartridgeCore, IBiosCore, NesCore.Media.IMediaCore
{
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemorySpace[]? _memory;
    [NonState] MdCartridge? _memoryFor;
    [NonState] MemoryStream? _stateBody;

    ConsoleSystem IConsoleCore.System => Mcd != null ? ConsoleSystem.SegaCd : Mars != null ? ConsoleSystem.Sega32X : ConsoleSystem.MegaDrive;
    public bool IsLoaded => Cart != null;
    /// <summary>CRC32 of the ROM image (de-interleaved).</summary>
    public uint ContentCrc => _romCrc;
    public double FrameRate => Pal ? PalFrameRate : NtscFrameRate;
    public string RegionName => Japanese ? "Japan NTSC" : Pal ? "PAL" : "NTSC";
    int IConsoleCore.FrameWidth => FrameWidth;
    int IConsoleCore.FrameHeight => FrameHeight;
    uint[] IConsoleCore.FrameBuffer => FrameBuffer;

    int IConsoleCore.SampleRate { get => SampleRate; set => SampleRate = value; }
    public int AudioChannels => 2;

    public InputLayout Input => MdInputLayout.Instance;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[MdInputLayout.FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        SetButtons(0, (ushort)(frame[0] | frame[1] << 8));
        SetButtons(1, (ushort)(frame[2] | frame[3] << 8));
        ApplyDevices(frame); // Md.Ports.cs
        Mcd?.Media.Apply(frame); // a disc change (Sega CD)
    }

    /// <summary>Player <paramref name="player"/> has a pad: on a port without a mouse or gun, or on a multitap's socket.</summary>
    internal bool PlayerHasPad(int player) => PlayerHasPad(_plug1, _plug2, player);

    /// <summary>Player <paramref name="player"/> has a pad with port 1 holding <paramref name="plug1"/> and port 2 <paramref name="plug2"/>.</summary>
    internal static bool PlayerHasPad(int plug1, int plug2, int player)
    {
        bool tap1 = plug1 is Port1TeamPlayer or Port1EaFourWay;
        if (tap1 ? player < 4 : player == 0) return tap1 || plug1 == Port1Pad;
        if (plug1 == Port1EaFourWay) return false;
        int first = tap1 ? 4 : 1;
        return plug2 switch { Port2Pad => player == first, Port2TeamPlayer => player >= first && player < first + 4, _ => false };
    }

    internal bool DeviceConnected(string device) => device switch
    {
        "Mouse (port 1)" => _plug1 == Port1Mouse,
        "Mouse (port 2)" => _plug2 == Port2Mouse,
        "Light gun" => _plug2 is Port2Menacer or Port2Justifier or Port2TwoJustifiers,
        "Justifier 2" => _plug2 == Port2TwoJustifiers,
        _ => false,
    };

    /// <summary>The Sega CD's drive and the game's discs; null for a cartridge.</summary>
    public NesCore.Media.MediaBay? Media => Mcd?.Media;

    public uint GetPortButtons(int port) => GetButtons(port);
    public void SetPortButtons(int port, uint buttons) => SetAnyButtons(port, (ushort)buttons);
    public bool LagFrame => Lagged;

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

    void AfterStateLoad()
    {
        Vdp.AfterStateLoad();
        Cpu.Attach(this);
        Mars?.AfterStateLoad();
        Mcd?.AfterStateLoad();
    }

    /// <summary>Values a state could carry that the core would index with.</summary>
    bool StateIsConsistent() =>
        Vdp.IsConsistent() && Ym.IsConsistent() && _eeprom.IsConsistent() && _ram.Length == 0x10000 && _zram.Length == 0x2000
        && _bank.Length == 8 && _bank.All(b => b < 64) && _pad.Length == 2 && _ioData.Length == 3 && _ioCtrl.Length == 3
        && _thCount.Length == 2 && _thCount.All(c => c is >= 0 and <= 4) && SixButton.Length == 2
        && _sram.Length == (Cart!.Save is MdSaveKind.None or MdSaveKind.Eeprom ? 0 : Cart.SaveSize)
        && _eeprom.Data.Length == (Cart.Save == MdSaveKind.Eeprom ? Cart.EepromWiring.Size : 128)
        && _ymPhase is >= 0 and < YmClocks && _psgPhase is >= 0 and < PsgClocks && _z80Bank is >= 0 and < 0x200
        && (Mars == null || Mars.IsConsistent()) && (Mcd == null || Mcd.IsConsistent())
        // the frame loop runs the 68000 from the line start up to its clock: a line start far from the clock would run the CPU for
        // as long as the state's number says (two frames of slack is far more than a frame ever runs ahead)
        && Cpu.Cycles is >= 0 and < long.MaxValue / 8 && Math.Abs(_lineStart - Now) <= 2L * 313 * MdVdp.LineClocks;

    const uint StateMagic = 0x5344444D; // "MDDS"
    const uint MarsStateMagic = 0x5358324D; // "M2XS": a 32X game's state, whose header also names the boot ROMs (IBiosCore)
    const uint McdStateMagic = 0x5344434D; // "MCDS": a Sega CD game's state, whose header also names the boot ROM
    const int StateVersion = 1;
    // a Sega CD state is version 2: the drive, decoder (WA and PT count over 16 bits) and the 1M-mode swap's end changed, so a
    // version 1 Sega CD state (made by earlier builds) is refused with a message rather than run on the new drive
    const int McdStateVersion = 2;
    const int MaxState = 4 << 20;

    int StateHeaderSize => Mars != null || Mcd != null ? 24 : 20;
    uint StateMagicNow => Mcd != null ? McdStateMagic : Mars != null ? MarsStateMagic : StateMagic;

    /// <summary>A save-state file: header (magic, version, ROM CRC, layout signature, region; for a 32X game the boot ROMs'
    /// identity) then the Brotli-compressed raw state.</summary>
    public byte[] SaveState()
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        _stateBody ??= new MemoryStream();
        _stateBody.SetLength(0);
        StateSnapshot.Save(this, _stateBody, Excluded);
        using var ms = new MemoryStream();
        Span<byte> head = stackalloc byte[StateHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagicNow);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], Mcd != null ? McdStateVersion : StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _romCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], StateSnapshot.LayoutSignature(this, Excluded));
        BinaryPrimitives.WriteInt32LittleEndian(head[16..], (Pal ? 1 : 0) | (Japanese ? 2 : 0));
        if (Mars != null) BinaryPrimitives.WriteUInt32LittleEndian(head[20..], Mars.Bios.Id);
        if (Mcd != null) BinaryPrimitives.WriteUInt32LittleEndian(head[20..], Mcd.Bios.Id);
        ms.Write(head);
        using (var br = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(_stateBody.GetBuffer(), 0, (int)_stateBody.Length);
        return ms.ToArray();
    }

    /// <summary>Loads a file from <see cref="SaveState"/>; throws <see cref="InvalidDataException"/> for another game or region,
    /// another build's layout or a damaged file (the console is then unchanged). A 32X state made with other boot ROMs switches
    /// to them, or is refused with a message naming them when they are not available here.</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        int headSize = StateHeaderSize;
        uint magic = StateMagicNow;
        if (data.Length < headSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != magic)
            throw new InvalidDataException(Mcd != null ? "Not a Sega CD save state" : Mars != null ? "Not a 32X save state" : "Not a Mega Drive save state");
        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (Mcd != null && version == StateVersion)
            throw new InvalidDataException("This Sega CD save state was made by an earlier build (the drive and decoder changed); it cannot be loaded");
        if (version != (Mcd != null ? McdStateVersion : StateVersion)) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _romCrc) throw new InvalidDataException("Save state is for another game");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)) != StateSnapshot.LayoutSignature(this, Excluded))
            throw new InvalidDataException("Save state is from another build");
        int region = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(16));
        if (region != ((Pal ? 1 : 0) | (Japanese ? 2 : 0))) throw new InvalidDataException("Save state is for a console of another region");
        MarsBios? bios = null;
        if (Mars != null)
        {
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
            if (id != Mars.Bios.Id)
                bios = id == BiosIds.BuiltIn ? MarsBios.BuiltIn
                    : MarsBiosFile.Find(null) is { } b && b.Id == id ? b
                    : throw new InvalidDataException(MissingMarsBios(id, "save state"));
        }
        McdBios? cdBios = null;
        if (Mcd != null)
        {
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
            if (id != Mcd.Bios.Id)
                cdBios = id == BiosIds.BuiltIn ? McdBios.BuiltIn
                    : McdBiosFile.Find(null, Japanese ? MdRegion.Japan : Pal ? MdRegion.Europe : MdRegion.Usa) is { } b && b.Id == id ? b
                    : throw new InvalidDataException(BiosIds.Missing(ConsoleSystem.SegaCd, id, "save state"));
        }
        using var raw = new MemoryStream();
        try
        {
            using var br = new System.IO.Compression.BrotliStream(new MemoryStream(data, headSize, data.Length - headSize), System.IO.Compression.CompressionMode.Decompress);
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
        if (bios != null) Mars!.UseBios(bios);
        if (cdBios != null) Mcd!.UseBios(cdBios);
        AfterStateLoad();
        ClearAudio();
    }

    static string MissingMarsBios(uint id, string what) => BiosIds.Missing(ConsoleSystem.Sega32X, id, what);

    /// <summary>FNV-1a over the emulated state: both CPUs, the clocks, the RAMs, the VDP's memories and registers, the sound
    /// chips' timing, the mapper and the pads (not the host-rate audio filters).</summary>
    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        void W(long v) { for (int i = 0; i < 8; i++) B((byte)(v >> (i * 8))); }
        void A(byte[] a) { foreach (byte b in a) B(b); }
        var c = Cpu;
        for (int i = 0; i < 8; i++) { W(c.D[i]); W(c.A[i]); }
        W(c.PC); W(c.SR); W(c.USP); W(c.SSP); W(c.Cycles);
        var z = Z80;
        W(z.AF); W(z.BC); W(z.DE); W(z.HL); W(z.IX); W(z.IY); W(z.SP); W(z.PC); W(z.Cycles);
        A(_ram); A(_zram); A(_sram); A(_eeprom.Data); A(Vdp.Vram); A(Vdp.Regs); A(_bank);
        foreach (ushort w in Vdp.Cram) W(w);
        foreach (ushort w in Vdp.Vsram) W(w);
        W(Vdp.Line); W(_z80Bank); W(_pad[0]); W(_pad[1]); W(_audioAt);
        Mars?.Hash(A, W);
        Mcd?.Hash(A, W);
        return h;
    }

    // ---------------------------------------------------------------- battery

    long ICartridgeCore.FrameCount => FrameCount;

    /// <summary>The cartridge has battery RAM or an EEPROM (by its header).</summary>
    public bool HasBattery => Cart != null && (_saveKind != MdSaveKind.None || Mcd != null);

    /// <summary>The live save memory, or null before the game has written to it.</summary>
    byte[]? IConsoleCore.BatteryRam => Mcd != null ? McdSave() : !HasBattery || !_sramUsed ? null : _saveKind == MdSaveKind.Eeprom ? _eeprom.Data : _sram;

    /// <summary>A copy of the save for the .sav file: the RAM's own bytes (8-bit RAM without the unused byte of each word),
    /// the EEPROM's bytes; null when there is none yet.</summary>
    public byte[]? GetBatteryRam() => Mcd != null ? McdSave().ToArray() : !HasBattery || !_sramUsed ? null : _saveKind == MdSaveKind.Eeprom ? _eeprom.Data.ToArray() : _sram.ToArray();

    /// <summary>A Sega CD's save: the internal backup RAM (8 KB), then the RAM cartridge's bytes when there is one (the live
    /// array without a cartridge).</summary>
    byte[] McdSave()
    {
        var cd = Mcd!;
        if (cd.CartRam.Length == 0) return cd.BackupRam;
        var all = new byte[cd.BackupRam.Length + cd.CartRam.Length];
        cd.BackupRam.CopyTo(all, 0);
        cd.CartRam.CopyTo(all, cd.BackupRam.Length);
        return all;
    }

    /// <summary>Loads a .sav file: this core's own layout, or one with both bytes of each word (twice the size; the used byte
    /// of each is taken), as other emulators write 8-bit RAM.</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        if (Cart == null || data.Length == 0 || !HasBattery) return;
        if (Mcd is { } cd)
        {
            data[..Math.Min(data.Length, cd.BackupRam.Length)].CopyTo(cd.BackupRam);
            if (data.Length > cd.BackupRam.Length && cd.CartRam.Length > 0)
                data[cd.BackupRam.Length..][..Math.Min(data.Length - cd.BackupRam.Length, cd.CartRam.Length)].CopyTo(cd.CartRam);
            return;
        }
        if (_saveKind == MdSaveKind.Eeprom)
        {
            data[..Math.Min(data.Length, _eeprom.Data.Length)].CopyTo(_eeprom.Data);
        }
        else if (_saveKind != MdSaveKind.Word && data.Length >= _sram.Length * 2 && data.Length > _sram.Length)
        {
            int off = _saveKind == MdSaveKind.OddBytes ? 1 : 0;
            for (int i = 0; i < _sram.Length; i++) _sram[i] = data[i * 2 + off];
        }
        else data[..Math.Min(data.Length, _sram.Length)].CopyTo(_sram);
        _sramUsed = true;
    }

    // ---------------------------------------------------------------- memory

    /// <summary>Address spaces: "bus" (the 68000's 16 MB: ROM and RAM peeked without side effects), "ram" (64 KB at FF0000h,
    /// searchable), "z80ram" (8 KB, searchable), "sram" (the cartridge's save RAM), "vram", "cram", "vsram" and "achievements"
    /// (the RetroAchievements map: the 68000 RAM at 0 with the bytes of each word swapped, as RetroAchievements lays it out,
    /// then the save RAM at 10000h). A 32X game adds "sdram" (256 KB, searchable) and its "achievements" map is the 68000 RAM
    /// then the SDRAM at 10000h.</summary>
    public IReadOnlyList<MemorySpace> Memory
    {
        get
        {
            if (_memory != null && _memoryFor == Cart) return _memory;
            var list = new List<MemorySpace>
            {
                new("bus", MemoryKind.Bus, 0x1000000, a => PeekBus((uint)a), (a, v) => { if ((uint)a >= 0xE00000) _ram[a & 0xFFFF] = v; }),
                MemorySpace.OfArray("ram", MemoryKind.WorkRam, _ram, 0xFF0000, searchable: true),
                MemorySpace.OfArray("z80ram", MemoryKind.WorkRam, _zram, 0, searchable: true),
                new("sram", MemoryKind.SaveRam, Math.Max(1, _sram.Length), a => a < _sram.Length ? _sram[a] : (byte)0, _sram.Length == 0 ? null : (a, v) => { if (a < _sram.Length) _sram[a] = v; }),
                MemorySpace.OfArray("vram", MemoryKind.VideoRam, Vdp.Vram, 0),
                new("cram", MemoryKind.Palette, 128, a => (byte)(a % 2 == 0 ? Vdp.Cram[a / 2 % 64] >> 8 : Vdp.Cram[a / 2 % 64]), Vdp.PokeCram),
                new("vsram", MemoryKind.VideoRam, 80, a => (byte)(a % 2 == 0 ? Vdp.Vsram[a / 2 % 40] >> 8 : Vdp.Vsram[a / 2 % 40]), Vdp.PokeVsram),
                new("achievements", MemoryKind.Achievements, 0x20000,
                    a => a < 0x10000 ? _ram[a ^ 1] : a - 0x10000 < _sram.Length ? _sram[a - 0x10000] : (byte)0,
                    (a, v) => { if (a < 0x10000) _ram[a ^ 1] = v; else if (a - 0x10000 < _sram.Length) _sram[a - 0x10000] = v; }),
            };
            if (Mcd is { } cd)
            {
                // the Sega CD: program RAM, Word RAM and the backup RAM (searchable), and the RetroAchievements map: the 68000 RAM
                // at 0, the program RAM at 10000h, the first 128 KB of Word RAM at 90000h (rcheevos consoleinfo.c's regions), all
                // with the bytes of each word swapped (the swap of the last two: unverified)
                var prg = cd.ProgramRam;
                var wram = cd.WordRam;
                list.Insert(3, MemorySpace.OfArray("prgram", MemoryKind.WorkRam, prg, 0, searchable: true));
                list.Insert(4, MemorySpace.OfArray("wordram", MemoryKind.WorkRam, cd.WordRam, 0x200000, searchable: true));
                list.Insert(5, MemorySpace.OfArray("bram", MemoryKind.SaveRam, cd.BackupRam, 0));
                list[^1] = new("achievements", MemoryKind.Achievements, 0xB0000,
                    a => a < 0x10000 ? _ram[a ^ 1] : a < 0x90000 ? prg[(a - 0x10000) ^ 1] : wram[(a - 0x90000) ^ 1],
                    (a, v) => { if (a < 0x10000) _ram[a ^ 1] = v; else if (a < 0x90000) prg[(a - 0x10000) ^ 1] = v; else wram[(a - 0x90000) ^ 1] = v; });
            }
            if (Mars is { } mars)
            {
                // the 32X: SDRAM (searchable, as the SH-2s see it at 06000000h), and the RetroAchievements map in place of the
                // Mega Drive's: the 68000 RAM at 0, the SDRAM at 10000h, both with the bytes of each word swapped
                var sd = mars.Sdram;
                list.Insert(3, MemorySpace.OfArray("sdram", MemoryKind.WorkRam, sd, 0x06000000, searchable: true));
                list[^1] = new("achievements", MemoryKind.Achievements, 0x50000,
                    a => a < 0x10000 ? _ram[a ^ 1] : sd[(a - 0x10000) ^ 1],
                    (a, v) => { if (a < 0x10000) _ram[a ^ 1] = v; else sd[(a - 0x10000) ^ 1] = v; });
            }
            _memoryFor = Cart;
            return _memory = list.ToArray();
        }
    }

    byte PeekBus(uint a)
    {
        a &= 0xFFFFFF;
        if (a >= 0xE00000) return _ram[a & 0xFFFF];
        if (Mcd != null) return a < 0x800000 ? Mcd.Peek(a) : (byte)0;
        if (a < 0x400000) { int o = RomOffset(a); return o < _rom.Length ? _rom[o] : (byte)0; }
        return 0;
    }
}
