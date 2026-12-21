using System.Buffers.Binary;
using NesCore;
using NesCore.Systems;

namespace VbCore;

/// <summary>The Virtual Boy as an <see cref="IConsoleCore"/>: rewind, run-ahead, netplay, movies, RAM search and achievements.
/// Picture 384x224 (square pixels) in the eye mode of <see cref="DisplayMode"/>, or 768x224 for the two-picture modes; 50.27
/// frames a second. Sound: interleaved stereo.</summary>
public sealed partial class Vb : ICartridgeCore, IStereoCore
{
    /// <summary>Both eyes every frame while a game is loaded.</summary>
    public bool StereoActive => IsLoaded;
    StereoEye IStereoCore.LastFrameEye => IsLoaded ? StereoEye.Both : StereoEye.None;
    int IStereoCore.EyeWidth => Vip.Width;
    int IStereoCore.EyeHeight => Vip.Height;
    ReadOnlySpan<uint> IStereoCore.EyePicture(StereoEye eye) => Vip.EyePicture(eye == StereoEye.Right);
    bool IStereoCore.EyesAreRedMonochrome => true;

    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemorySpace[]? _memory;
    [NonState] byte[]? _memoryFor;
    [NonState] MemoryStream? _stateBody;

    ConsoleSystem IConsoleCore.System => ConsoleSystem.VirtualBoy;
    /// <summary>CRC32 of the loaded file.</summary>
    public uint ContentCrc => _romCrc;
    public double FrameRate => DisplayRate;
    public string RegionName => "";
    int IConsoleCore.FrameWidth => FrameWidth;
    int IConsoleCore.FrameHeight => FrameHeight;
    uint[] IConsoleCore.FrameBuffer => FrameBuffer;

    /// <summary>Output sample rate the host wants.</summary>
    public int SampleRate { get => Vsu.SampleRate; set => Vsu.SampleRate = value; }
    /// <summary>Interleaved stereo.</summary>
    public int AudioChannels => 2;
    public int ReadSamples(float[] dest) => Vsu.ReadSamples(dest);
    public void ClearAudio() => Vsu.ClearAudio();

    public InputLayout Input => VbInputLayout.Instance;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[VbInputLayout.FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        Buttons = (ushort)(frame[0] | frame[1] << 8);
    }

    public uint GetPortButtons(int port) => port == 0 ? _pad : 0u;
    public void SetPortButtons(int port, uint buttons) { if (port == 0) Buttons = (ushort)buttons; }

    bool IConsoleCore.RunFrame()
    {
        RunFrame();
        return true;
    }

    public bool CanRunAhead => IsLoaded;
    public bool Speculating => _specDepth > 0;

    public void BeginSpeculation()
    {
        if (_specDepth++ > 0) return;
        _specDiscard = Vsu.DiscardOutput;
        Vsu.DiscardOutput = true;
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        Vsu.DiscardOutput = _specDiscard;
    }

    // ---------------------------------------------------------------- save states

    static readonly Array[] Excluded = [];

    public void SaveStateRaw(MemoryStream body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!IsLoaded) throw new InvalidOperationException("No game loaded");
        StateSnapshot.Save(this, body, Excluded);
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (!IsLoaded) throw new InvalidOperationException("No game loaded");
        StateSnapshot.Load(this, data, Excluded);
        AfterStateLoad();
        if (!keepAudio) ClearAudio();
    }

    /// <summary>What a state load does not restore: the CPU's interrupt request follows the components.</summary>
    void AfterStateLoad() => UpdateIrq();

    /// <summary>Values a state could carry that the core would index with.</summary>
    bool StateIsConsistent() => Vip.IsConsistent() && Vsu.IsConsistent() && _tick is >= 0 and < 5;

    const uint StateMagic = 0x53534256; // "VBSS"
    const int StateVersion = 1;
    const int MaxState = 2 << 20;
    const int HeaderSize = 20;

    /// <summary>A save-state file: header (magic, version, ROM CRC, layout signature, CRC of the raw state) then the
    /// Brotli-compressed raw state.</summary>
    public byte[] SaveState()
    {
        if (!IsLoaded) throw new InvalidOperationException("No game loaded");
        _stateBody ??= new MemoryStream();
        _stateBody.SetLength(0);
        StateSnapshot.Save(this, _stateBody, Excluded);
        using var ms = new MemoryStream();
        Span<byte> head = stackalloc byte[HeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _romCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], StateSnapshot.LayoutSignature(this, Excluded));
        BinaryPrimitives.WriteUInt32LittleEndian(head[16..], Cartridge.Crc32Of(_stateBody.GetBuffer().AsSpan(0, (int)_stateBody.Length)));
        ms.Write(head);
        using (var br = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(_stateBody.GetBuffer(), 0, (int)_stateBody.Length);
        return ms.ToArray();
    }

    /// <summary>Loads a file from <see cref="SaveState"/>; throws <see cref="InvalidDataException"/> for another game, another
    /// build's layout or a damaged file (the console is then unchanged).</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!IsLoaded) throw new InvalidOperationException("No game loaded");
        if (data.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a Virtual Boy save state");
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) != StateVersion) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _romCrc) throw new InvalidDataException("Save state is for another game");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)) != StateSnapshot.LayoutSignature(this, Excluded))
            throw new InvalidDataException("Save state is from another build");
        using var raw = new MemoryStream();
        try
        {
            using var br = new System.IO.Compression.BrotliStream(new MemoryStream(data, HeaderSize, data.Length - HeaderSize), System.IO.Compression.CompressionMode.Decompress);
            var buf = new byte[81920];
            int n;
            while ((n = br.Read(buf)) > 0)
            {
                raw.Write(buf, 0, n);
                if (raw.Length > MaxState) throw new InvalidDataException("Save state too large");
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { throw new InvalidDataException("Damaged save state", e); }
        if (Cartridge.Crc32Of(raw.GetBuffer().AsSpan(0, (int)raw.Length)) != BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16)))
            throw new InvalidDataException("Damaged save state");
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
        AfterStateLoad();
        ClearAudio();
    }

    /// <summary>FNV-1a over the emulated state: the CPU, the memories, the VIP's and the sound unit's registers, the timer and
    /// the pad (not the host-rate audio resampler).</summary>
    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        void W(long v) { for (int i = 0; i < 8; i++) B((byte)(v >> (i * 8))); }
        void A(byte[] a) { foreach (byte b in a) B(b); }
        var c = Cpu;
        foreach (uint r in c.R) W(r);
        W(c.PC); W(c.Psw); W(c.Eipc); W(c.Eipsw); W(c.Fepc); W(c.Fepsw); W(c.Ecr); W(c.Adtre); W(c.Chcw); W(c.Sr29); W(c.Sr31);
        W(c.Cycles); W(c.Halted ? 1 : 0);
        A(_wram); A(_sram); A(Vip.Vram);
        W(Vip.IntPnd); W(Vip.IntEnb); W(Vip.DpCtrl); W(Vip.BrtA); W(Vip.BrtB); W(Vip.BrtC); W(Vip.FrmCyc); W(Vip.XpEn ? 1 : 0);
        foreach (ushort s in Vip.Spt) W(s);
        foreach (ushort s in Vip.Gplt) W(s);
        foreach (ushort s in Vip.Jplt) W(s);
        W(Vip.Bkcol);
        W(_timerCounter); W(_timerReload); W(_tcr); W(_scr); W(_padData); W(_pad); W(_wcr); W(_ccr); W(_ccsr);
        Vsu.Hash(ref h);
        return h;
    }

    // ---------------------------------------------------------------- battery

    long ICartridgeCore.FrameCount => FrameCount;

    /// <summary>Every game pak is given 8 KiB of battery-backed RAM at 06000000h (the size commercial game paks with RAM carry;
    /// the ROM header does not say whether a game pak has any). A save file is written only once the game has written to it.</summary>
    public bool HasBattery => IsLoaded;

    /// <summary>The game pak RAM, live, or null while the game has not written to it.</summary>
    byte[]? IConsoleCore.BatteryRam => IsLoaded && _sramUsed ? _sram : null;

    /// <summary>A copy of the game pak RAM for the .sav file (8 KiB), or null while the game has not used it.</summary>
    public byte[]? GetBatteryRam() => IsLoaded && _sramUsed ? _sram.ToArray() : null;

    /// <summary>Loads a .sav file (8 KiB; a shorter file fills the start, a longer one is cut).</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        if (!IsLoaded || data.Length == 0) return;
        int n = Math.Min(data.Length, _sram.Length);
        data[..n].CopyTo(_sram);
        _sramUsed = true;
    }

    // ---------------------------------------------------------------- memory

    /// <summary>Address spaces: "bus" (the 27-bit bus, peeked without side effects), "wram" (64 KiB at 05000000h, searchable),
    /// "sram" (the game pak RAM at 06000000h, searchable), "vram" (the VIP's 256 KiB) and "achievements" (the RetroAchievements
    /// layout: WRAM at 0, game pak RAM at 10000h).</summary>
    public IReadOnlyList<MemorySpace> Memory
    {
        get
        {
            if (_memory != null && _memoryFor == _rom) return _memory;
            _memoryFor = _rom;
            return _memory =
            [
                new MemorySpace("bus", MemoryKind.Bus, 0x08000000, a => Peek((uint)a), (a, v) => Poke((uint)a, v)),
                MemorySpace.OfArray("wram", MemoryKind.WorkRam, _wram, 0x05000000, searchable: true),
                new MemorySpace("sram", MemoryKind.SaveRam, SramSize, a => _sram[a], (a, v) => { _sram[a] = v; _sramUsed = true; },
                    baseAddress: 0x06000000, searchable: true),
                MemorySpace.OfArray("vram", MemoryKind.VideoRam, Vip.Vram, 0),
                new MemorySpace("achievements", MemoryKind.Achievements, 0x10000 + SramSize,
                    a => a < 0x10000 ? _wram[a] : _sram[a - 0x10000],
                    (a, v) => { if (a < 0x10000) _wram[a] = v; else { _sram[a - 0x10000] = v; _sramUsed = true; } }),
            ];
        }
    }
}
