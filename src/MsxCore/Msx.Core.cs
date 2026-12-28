using System.Buffers.Binary;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace MsxCore;

// The system-neutral contract: loading, input (joysticks, mouse, keyboard, media commands), frames, states, battery RAM, the BIOS
// identity and the memory spaces.
public sealed partial class Msx : ICartridgeCore, IBiosCore, IMediaCore
{
    public const int SlotDisk = 0, SlotTape = 1;
    public static readonly string[] DiskExtensions = [".dsk"];
    public static readonly string[] TapeExtensions = [".cas"];
    public static readonly string[] CartridgeExtensions = [".rom", ".mx1", ".mx2", ".ri"];

    [NonState] readonly MediaBay _media = new(
    [
        new MediaSlot("diskA", "Disk drive A", MediaKind.Floppy, DiskExtensions) { Writable = true },
        new MediaSlot("tape", "Cassette", MediaKind.Tape, TapeExtensions),
    ]);
    public readonly MsxCassette Tape = new();
    [NonState] uint _contentCrc;
    [NonState] bool _loaded;
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemoryStream? _stateBody;
    [NonState] MemorySpace[]? _memory;
    [NonState] byte[]? _bootState;
    [NonState] MsxRoms? _originals;
    [NonState] public MsxFirmwareChoice FirmwareChoice = MsxFirmwareChoice.Auto;
    [NonState] bool _useBuiltIn = true;
    /// <summary>The cartridge's name (for the board's detection) and the battery RAM's owner.</summary>
    [NonState] public string ContentName = "";
    public bool Lag;
    [NonState] bool _inputRead;

    /// <summary>Loads a cartridge, disk or tape (by extension; a zip's first image of each kind; <paramref name="media"/> the
    /// disk or tape set the host opened) and powers on.</summary>
    public void Load(string fileName, byte[] data, MediaSet? media = null, MsxMapper? mapper = null)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(data);
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        ContentName = Path.GetFileNameWithoutExtension(fileName);
        _contentCrc = Cartridge.Crc32Of(media is { Count: > 0 } ms ? ms[0].Data : data);
        Cart = null;
        _media.Load(new MediaSet());
        Disk.Present = false;
        Tape.Insert(null);
        if (DiskExtensions.Contains(ext) || TapeExtensions.Contains(ext) || media != null)
        {
            var set = media ?? new MediaSet([new MediaImage(ContentName, fileName, data)]);
            _media.Load(set);
            bool tape = TapeExtensions.Contains(Path.GetExtension(set.Count > 0 ? set[0].FileName : fileName).ToLowerInvariant());
            if (set.Count > 0) _media.Insert(tape ? SlotTape : SlotDisk, 0);
            if (!tape)
            {
                if (data.Length > 0 && data.Length < 0x2000 && media == null) throw new InvalidDataException("This disk image is too small to be a disk");
                Disk.Present = true;
            }
        }
        else
        {
            if (data.Length < 16) throw new InvalidDataException("This file is too small to be an MSX cartridge");
            bool guess = false;
            var kind = mapper ?? MsxCartridge.Detect(data, ContentName, out guess);
            Cart = new MsxCartridge(data, kind, guess);
        }
        Slots[1 * 4] = (MsxSlotDevice?)Cart ?? EmptySlot.Instance;
        UpdateFmSlot();
        _loaded = true;
        ApplyEnhancements(); // Msx.Enhance.cs
        SelectFirmware();
        _bootState = null;
        PowerOn();
        using var boot = new MemoryStream();
        SaveStateRaw(boot);
        _bootState = boot.ToArray();
    }

    /// <summary>The user's original ROMs (null: none).</summary>
    public void SetOriginals(MsxRoms? roms) => _originals = roms;

    void SelectFirmware()
    {
        if (FirmwareChoice == MsxFirmwareChoice.Original && _originals == null)
            throw new InvalidDataException("The original MSX BIOS is not set (Emulation > MSX > BIOS)");
        _useBuiltIn = FirmwareChoice == MsxFirmwareChoice.BuiltIn || _originals == null;
        ApplyFirmware();
    }

    void ApplyFirmware()
    {
        var o = _useBuiltIn ? null : _originals;
        _mainRom.Replace(o?.Main is { Length: 0x8000 } m ? m : Bios.MainRom);
        _mainRom.TrapsOn = o == null;
        if (_subRom != null)
        {
            _subRom.Replace(o?.Sub is { Length: 0x4000 } s ? s : Bios.SubRom);
            _subRom.TrapsOn = o?.Sub == null;
        }
        Disk.UseOriginal(o?.Disk);
        UpdatePages();
    }

    // ------------------------------------------------------------------ media

    public MediaBay? Media => _media;

    void OnMediaChanged(int slot)
    {
        if (slot == SlotTape) Tape.Insert(_media.Image(SlotTape)?.Data);
        else Disk.MediaChanged();
    }

    // ------------------------------------------------------------------ IConsoleCore

    public ConsoleSystem System => Model == MsxModel.Msx2 ? ConsoleSystem.Msx2 : ConsoleSystem.Msx;
    public bool IsLoaded => _loaded;
    public uint ContentCrc => _contentCrc;
    public bool Pal => Vdp.Pal;
    public double FrameRate => ClockHz / (CyclesPerLine * Vdp.TotalLines);
    public string RegionName => (Region switch { MsxRegion.Japan => "Japan", MsxRegion.Europe => "Europe", _ => "USA" }) + (Pal ? " 50 Hz" : " 60 Hz");
    public int FrameWidth => Vdp.FrameWidth;
    public int FrameHeight => Vdp.FrameHeight;
    public uint[] FrameBuffer => Vdp.Frame;
    public int AudioChannels => 1;
    public bool LagFrame => Lag;
    public long FrameCount => Frames;

    public InputLayout Input => _layout ??= BuildLayout();
    [NonState] InputLayout? _layout;
    public InputKeyboard Keyboard => MsxKeyboard.For(Region);

    InputLayout BuildLayout() => new(
        [
            new InputPort("Joystick 1", JoyButtons, 0, 1),
            new InputPort("Joystick 2", JoyButtons, 1, 1),
        ], FlagsByte, PortInput.FlagReset, PortInput.FlagPower, null, Keyboard);

    /// <summary>The joystick's frame bits, in the NES pad's order so the hosts' pad mapping applies: A = trigger A, B = trigger B,
    /// Select = SPACE, Start = RETURN (the keys MSX games start with), then the directions.</summary>
    static readonly string[] JoyButtons = ["Trigger A", "Trigger B", "Space", "Return", "Up", "Down", "Left", "Right"];
    public const int FlagsByte = 11;
    /// <summary>Frame bytes 2-3 / 4-5: a mouse's movement on port 1 / 2 (signed X, Y) when one is plugged in.</summary>
    public const int MouseByte = 2;
    /// <summary>What is plugged into each joystick port: false = a joystick, true = a mouse (MSX2).</summary>
    [NonState] public readonly bool[] MousePort = new bool[2];
    /// <summary>Player 1's pad also works the cursor keys (for the many games that read only the keyboard).</summary>
    [NonState] public bool PadCursorKeys = true;

    /// <summary>The frame's pad and keyboard bytes as they came (rewind replays the pads alone through SetPortButtons).</summary>
    public readonly byte[] Pads = new byte[2], KeyFrame = new byte[MsxKeyboard.Rows];
    public readonly sbyte[] MouseMove = new sbyte[4];

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        _media.Apply(frame);
        Pads[0] = frame[0]; Pads[1] = frame[1];
        for (int i = 0; i < 4; i++) MouseMove[i] = (sbyte)frame[MouseByte + i];
        for (int r = 0; r < MsxKeyboard.Rows; r++) KeyFrame[r] = frame[MsxKeyboard.Offset + r];
        DeriveInput();
    }

    void DeriveInput()
    {
        KeyFrame.CopyTo(Keys, 0);
        for (int p = 0; p < 2; p++)
        {
            byte pad = Pads[p];
            Joy[p] = (byte)(((pad >> 4) & 0x0F) | ((pad & 1) != 0 ? 0x10 : 0) | ((pad & 2) != 0 ? 0x20 : 0));
            if ((pad & 0x04) != 0) Keys[8] |= 0x01; // Select: SPACE
            if ((pad & 0x08) != 0) Keys[7] |= 0x80; // Start: RETURN
            if (p == 0 && PadCursorKeys)
            {
                if ((pad & 0x10) != 0) Keys[8] |= 0x20;
                if ((pad & 0x20) != 0) Keys[8] |= 0x40;
                if ((pad & 0x40) != 0) Keys[8] |= 0x10;
                if ((pad & 0x80) != 0) Keys[8] |= 0x80;
            }
        }
    }

    public uint GetPortButtons(int port) => port is 0 or 1 ? Pads[port] : 0u;
    public void SetPortButtons(int port, uint buttons)
    {
        if (port is not (0 or 1)) return;
        Pads[port] = (byte)buttons;
        DeriveInput();
    }

    /// <summary>The program read the keyboard or a joystick this frame (the lag counter).</summary>
    public void NoteInputRead() => _inputRead = true;

    public bool RunFrame()
    {
        if (!_loaded) return false;
        _inputRead = false;
        RunUntilFrame();
        if (Model == MsxModel.Msx2) Rtc.Advance((long)CyclesPerLine * Vdp.TotalLines);
        Frames++;
        Lag = !_inputRead;
        return true;
    }

    public void Reset()
    {
        ResetChips();
        Cpu.Reset();
    }

    public void PowerOn()
    {
        if (_bootState != null)
        {
            LoadStateRaw(_bootState);
            return;
        }
        Array.Clear(Keys);
        Frames = 0;
        Cpu.PowerOn();
        PowerOnChips();
        Tape.Rewind();
        Disk.PowerOn();
    }

    public bool CanRunAhead => _loaded;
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

    // ------------------------------------------------------------------ save states

    [NonState] Array[]? _excluded;
    Array[] Excluded => _excluded ??= [Bios.MainRom, Bios.SubRom];
    byte[] _mediaState = [];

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
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        StateSnapshot.Load(this, data, Excluded);
        using (var r = new BinaryReader(new MemoryStream(_mediaState))) _media.ReadState(r);
        Tape.Insert(_media.Image(SlotTape)?.Data, Tape.Position);
        Disk.AfterStateLoad();
        UpdateFmSlot();
        (Vdp as V9938)?.AfterStateLoad();
        if (!keepAudio) ClearAudio();
    }

    const uint StateMagic = 0x4258534D; // "MSXB"
    const int StateVersion = 1;
    const int FixedState = 8 << 20; // the console's own state (a few hundred KB); the media's overlays are added to it
    /// <summary>The most a state body may inflate to: the console's own state and the media's overlays at worst. A Brotli bomb is small and is refused here.</summary>
    int StateLimit => (int)global::System.Math.Min(int.MaxValue / 2, FixedState + _media.MaxStateBytes);

    public byte[] SaveState()
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        _stateBody ??= new MemoryStream();
        _stateBody.SetLength(0);
        SaveStateRaw(_stateBody);
        if (_stateBody.Length > StateLimit) throw new InvalidOperationException("The state is larger than it can be loaded: the media are larger than a state allows");
        using var ms = new MemoryStream();
        Span<byte> head = stackalloc byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _contentCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], StateSnapshot.LayoutSignature(this, Excluded));
        BinaryPrimitives.WriteInt32LittleEndian(head[16..], (int)System);
        BinaryPrimitives.WriteUInt32LittleEndian(head[20..], BiosId ?? 0);
        ms.Write(head);
        using (var br = new global::System.IO.Compression.BrotliStream(ms, global::System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(_stateBody.GetBuffer(), 0, (int)_stateBody.Length);
        return ms.ToArray();
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not an MSX save state");
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) != StateVersion) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _contentCrc) throw new InvalidDataException("Save state is for another game");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)) != StateSnapshot.LayoutSignature(this, Excluded)) throw new InvalidDataException("Save state is from another build");
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(16)) != (int)System) throw new InvalidDataException("Save state is for another machine");
        // the firmware it was made with is checked here and switched to after the load has gone through: a refused state leaves it alone
        uint bios = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
        if (bios != (BiosId ?? 0) && !CanUseBios(bios)) throw new InvalidDataException($"This state was made with {BiosIds.Describe(System, bios)}, which is not available here");
        byte[] raw = StateSnapshot.InflateBody(data, 24, StateLimit);
        var undo = new MemoryStream();
        SaveStateRaw(undo);
        try { LoadStateRaw(raw); }
        catch (Exception e) // any failure of the reader (also OOM, NullReference) restores the undo copy first
        {
            LoadStateRaw(undo.ToArray());
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        if (bios != (BiosId ?? 0)) UseBios(bios);
        ClearAudio();
    }

    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        foreach (byte b in WorkRam) B(b);
        B(Cpu.A); B(Cpu.F); B(Cpu.B); B(Cpu.C); B((byte)Cpu.SP); B((byte)(Cpu.SP >> 8)); B((byte)Cpu.PC); B((byte)(Cpu.PC >> 8));
        for (int i = 0; i < 8; i++) B((byte)(Cpu.Cycles >> (i * 8)));
        return h;
    }

    /// <summary>The machine's main RAM (the MSX1's 64 KB, the MSX2's 256 KB mapper).</summary>
    public byte[] WorkRam => Ram?.Data ?? Mapper!.Data;

    // ------------------------------------------------------------------ battery RAM and the BIOS identity

    [global::System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1033", Justification = "GetBatteryRam is the visible form")]
    byte[]? IConsoleCore.BatteryRam => Cart?.Sram;
    public bool HasBattery => Cart?.Sram != null;
    public byte[]? GetBatteryRam() => Cart?.Sram is { } s ? (byte[])s.Clone() : null;
    public void LoadBatteryRam(ReadOnlySpan<byte> data) => Cart?.LoadSram(data);

    public uint? BiosId => _useBuiltIn ? BiosIds.BuiltIn : _originals?.Id;

    /// <summary>The firmware <paramref name="id"/> is here to switch to (the built-in one, or the user's originals).</summary>
    public bool CanUseBios(uint id) => id == BiosIds.BuiltIn || _originals != null && _originals.Id == id;

    public bool UseBios(uint id)
    {
        if (!CanUseBios(id)) return false;
        _useBuiltIn = id == BiosIds.BuiltIn;
        ApplyFirmware();
        return true;
    }

    // ------------------------------------------------------------------ memory spaces

    IReadOnlyList<MemorySpace> IConsoleCore.Memory => _memory ??= BuildMemory();

    MemorySpace[] BuildMemory()
    {
        var l = new List<MemorySpace>
        {
            new("bus", MemoryKind.Bus, 0x10000, a => Peek((ushort)a), (a, v) => Write((ushort)a, v)),
            MemorySpace.OfArray("ram", MemoryKind.WorkRam, WorkRam, 0, searchable: true),
            MemorySpace.OfArray("vram", MemoryKind.VideoRam, Vdp.Vram, 0),
            // the 64 KB of RAM as the CPU sees it with RAM in every page (MSX2: the memory mapper's segments as now selected)
            Ram != null ? MemorySpace.OfArray("achievements", MemoryKind.Achievements, WorkRam, 0)
                : new("achievements", MemoryKind.Achievements, 0x10000, a => Mapper!.Read((ushort)a), (a, v) => Mapper!.Write((ushort)a, v)),
        };
        if (Cart?.Sram is { } s) l.Add(MemorySpace.OfArray("sram", MemoryKind.SaveRam, s, 0, searchable: true));
        return [.. l];
    }
}
