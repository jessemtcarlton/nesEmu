using System.Buffers.Binary;
using NesCore;
using NesCore.Systems;

namespace GbaCore;

/// <summary>
/// The Game Boy Advance input frame: one pad, two bytes, bit 0..9 = A, B, Select, Start, Right, Left, Up, Down, R, L (the
/// KEYINPUT order), and the reset / power flags at byte 11 with the NES's bit values.
/// </summary>
public sealed class GbaInputLayout : InputLayout
{
    static readonly string[] Buttons = ["A", "B", "Select", "Start", "Right", "Left", "Up", "Down", "R", "L"];

    /// <summary>The one instance.</summary>
    public static readonly GbaInputLayout Instance = new();

    GbaInputLayout() : base([new InputPort("Pad", Buttons, 0, 2)], 11, PortInput.FlagReset, PortInput.FlagPower) { }
}

/// <summary>The Game Boy Advance as an <see cref="IConsoleCore"/>: rewind, run-ahead, netplay, movies, RAM search and
/// achievements. Picture 240x160 (square pixels), 59.7275 frames a second; audio stereo, interleaved.</summary>
public sealed partial class Gba : ICartridgeCore, IBiosCore
{
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemorySpace[]? _memory;
    [NonState] GbaCartridge? _memoryFor;
    [NonState] byte[]? _memorySave;
    [NonState] MemoryStream? _stateBody;

    ConsoleSystem IConsoleCore.System => ConsoleSystem.GameBoyAdvance;
    public bool IsLoaded => Cart != null;
    /// <summary>CRC32 of the loaded ROM.</summary>
    public uint ContentCrc => _romCrc;
    public double FrameRate => FrameRateHz;
    public string RegionName => "";
    int IConsoleCore.FrameWidth => ScreenWidth;
    int IConsoleCore.FrameHeight => ScreenHeight;
    uint[] IConsoleCore.FrameBuffer => FrameBuffer;

    public int SampleRate { get => Apu.SampleRate; set => Apu.SampleRate = value; }
    public int AudioChannels => 2;
    /// <summary>Interleaved left/right floats; returns the number of floats written.</summary>
    public int ReadSamples(float[] dest) => Apu.ReadSamples(dest);
    public void ClearAudio() => Apu.ClearAudio();

    public InputLayout Input => GbaInputLayout.Instance;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[11];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        Buttons = (ushort)(frame[0] | frame[1] << 8);
    }

    public uint GetPortButtons(int port) => port == 0 ? _buttons : 0u;
    public void SetPortButtons(int port, uint buttons) { if (port == 0) Buttons = (ushort)buttons; }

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
        if (!keepAudio) Apu.ClearAudio();
    }

    /// <summary>Values derived from registers that a state load does not restore.</summary>
    void AfterStateLoad()
    {
        SetWaitcnt(_waitcnt);
        SetMemoryControl(_memCtrl);
        UpdateNextEvent();
    }

    const uint StateMagic = 0x53414247; // "GBAS"
    const int StateVersion = 2; // 2: the header names the BIOS (IBiosCore); version 1 states still load, without that check
    const int MaxState = 8 << 20;

    // ---------------------------------------------------------------- BIOS identity (IBiosCore)

    /// <summary>0 = the built-in BIOS, else the CRC32 of the user's gba_bios.bin; null without a game.</summary>
    public uint? BiosId => Cart == null ? null : BuiltInBios ? BiosIds.BuiltIn : _biosCrc;

    public bool UseBios(uint id)
    {
        if (BiosId == id) return true;
        if (id == BiosIds.BuiltIn) { SetBios(null); return true; }
        var image = FindOriginalBios(id);
        if (image == null) return false;
        SetBios(image);
        return true;
    }

    /// <summary>The user's gba_bios.bin (<see cref="GbaBiosFile.Find"/>: the host's BIOS folder, set file, next to BeamRacer) when
    /// its CRC32 is <paramref name="crc"/>; else null.</summary>
    static byte[]? FindOriginalBios(uint crc) => GbaBiosFile.Find(null) is { } b && Crc32(b) == crc ? b : null;

    /// <summary>A save-state file: header (magic, version, ROM CRC, layout signature, BIOS identity) then the Brotli-compressed raw state.</summary>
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
        BinaryPrimitives.WriteUInt32LittleEndian(head[16..], BuiltInBios ? BiosIds.BuiltIn : _biosCrc);
        ms.Write(head);
        using (var br = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(_stateBody.GetBuffer(), 0, (int)_stateBody.Length);
        return ms.ToArray();
    }

    /// <summary>Loads a file from <see cref="SaveState"/>; throws <see cref="InvalidDataException"/> for another game, another
    /// build's layout or a damaged file (the console is then unchanged). A state made with another BIOS switches to that BIOS
    /// (<see cref="IBiosCore"/>), or is refused with a message naming it when it is not available here.</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        if (data.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a Game Boy Advance save state");
        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (version is < 1 or > StateVersion) throw new InvalidDataException("Unsupported save state version");
        int headSize = version >= 2 ? 20 : 16;
        if (data.Length < headSize) throw new InvalidDataException("Save state is truncated");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _romCrc) throw new InvalidDataException("Save state is for another game");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)) != StateSnapshot.LayoutSignature(this, Excluded))
            throw new InvalidDataException("Save state is from another build");
        // the BIOS it was made with (version 1 did not say: such a state runs on the BIOS in use, as it always did)
        uint? bios = version >= 2 ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16)) : null;
        byte[]? biosImage = null;
        if (bios is { } id && id != BiosId && id != BiosIds.BuiltIn)
            biosImage = FindOriginalBios(id) ?? throw new InvalidDataException(BiosIds.Missing(ConsoleSystem.GameBoyAdvance, id, "save state"));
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
            StateSnapshot.Load(this, raw.ToArray(), Excluded);
            if (!StateIsConsistent()) throw new InvalidDataException("Save state values out of range");
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException)
        {
            StateSnapshot.Load(this, undo.ToArray(), Excluded);
            AfterStateLoad();
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        if (bios is { } use && use != BiosId) SetBios(use == BiosIds.BuiltIn ? null : biosImage); // the state goes on with its own BIOS
        AfterStateLoad();
        Apu.ClearAudio();
    }

    /// <summary>FNV-1a over the emulated state: the CPU, the clock, every RAM, the backup memory and the registers that shape
    /// the picture (not the host-rate audio resampler).</summary>
    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        void W(long v) { for (int i = 0; i < 8; i++) B((byte)(v >> (i * 8))); }
        void A(byte[] a) { foreach (byte b in a) B(b); }
        var c = Cpu;
        for (int i = 0; i < 16; i++) W(c.R[i]);
        W(c.Cpsr); W(_now); W(_ie); W(_if); B(_ime ? (byte)1 : (byte)0); W(_buttons);
        A(_ewram); A(_iwram); A(Ppu.Vram); A(Ppu.Oam); A(Ppu.Palette); A(Save.Data);
        foreach (ushort v in _io) W(v);
        return h;
    }

    // ---------------------------------------------------------------- battery

    long ICartridgeCore.FrameCount => FrameCount;

    /// <summary>The cartridge has backup memory (or may have: games without an ID string are given one on first use).</summary>
    public bool HasBattery => Cart != null && (Save.Kind != GbaSaveKind.None || Save.Detecting);

    /// <summary>The backup memory, live (empty until a game without an ID string first uses it).</summary>
    byte[]? IConsoleCore.BatteryRam => HasBattery && Save.Data.Length > 0 ? Save.Data : null;

    /// <summary>A copy of the backup memory for the .sav file, or null when there is none yet.</summary>
    public byte[]? GetBatteryRam() => HasBattery && Save.Data.Length > 0 ? (byte[])Save.Data.Clone() : null;

    /// <summary>Loads a .sav file (its size also tells the kind of backup memory when the ROM does not).</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        if (Cart == null) return;
        Save.LoadBattery(data);
        Save.Dirty = false;
    }

    // ---------------------------------------------------------------- memory

    /// <summary>Game Boy Advance address spaces: "bus" (the CPU's 32-bit space, peeked without side effects; 0x00000000-
    /// 0x0FFFFFFF), "ewram" (256 KiB at 0x02000000, searchable), "iwram" (32 KiB at 0x03000000, searchable), "save" (backup
    /// memory, searchable), "vram", "palette", "oam" and "achievements" (the RetroAchievements GBA map: IWRAM at 0, EWRAM at
    /// 0x8000, the backup memory at 0x48000).</summary>
    public IReadOnlyList<MemorySpace> Memory
    {
        get
        {
            if (_memory != null && _memoryFor == Cart && _memorySave == Save.Data) return _memory;
            var list = new List<MemorySpace>
            {
                new("bus", MemoryKind.Bus, 0x10000000, a => PeekByte((uint)a), (a, v) => PokeByte((uint)a, v)),
                MemorySpace.OfArray("ewram", MemoryKind.WorkRam, _ewram, 0x02000000, searchable: true),
                MemorySpace.OfArray("iwram", MemoryKind.WorkRam, _iwram, 0x03000000, searchable: true),
            };
            var save = Save.Data;
            if (save.Length > 0) list.Add(MemorySpace.OfArray("save", MemoryKind.SaveRam, save, 0, searchable: true));
            list.Add(MemorySpace.OfArray("vram", MemoryKind.VideoRam, Ppu.Vram, 0x06000000));
            list.Add(MemorySpace.OfArray("palette", MemoryKind.Palette, Ppu.Palette, 0x05000000));
            list.Add(MemorySpace.OfArray("oam", MemoryKind.Oam, Ppu.Oam, 0x07000000));
            list.Add(new MemorySpace("achievements", MemoryKind.Achievements, 0x48000 + Math.Min(save.Length, 0x10000),
                a => a < 0x8000 ? _iwram[a] : a < 0x48000 ? _ewram[a - 0x8000] : a - 0x48000 < save.Length ? save[a - 0x48000] : (byte)0,
                (a, v) =>
                {
                    if (a < 0x8000) _iwram[a] = v;
                    else if (a < 0x48000) _ewram[a - 0x8000] = v;
                    else if (a - 0x48000 < save.Length) save[a - 0x48000] = v;
                }));
            _memoryFor = Cart;
            _memorySave = save;
            return _memory = list.ToArray();
        }
    }
}
