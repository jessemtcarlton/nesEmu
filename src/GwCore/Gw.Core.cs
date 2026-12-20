using System.Buffers.Binary;
using NesCore;
using NesCore.Systems;

namespace GwCore;

/// <summary>The Game &amp; Watch as an <see cref="IConsoleCore"/>: rewind, run-ahead, movies and RAM search. Picture 288 x 152
/// (a generic segment grid), 64 frames a second. Sound: the buzzer, the same on both sides of interleaved stereo.</summary>
public sealed partial class Gw : ICartridgeCore
{
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemorySpace[]? _memory;
    [NonState] byte[]? _memoryFor;
    [NonState] MemoryStream? _stateBody;

    ConsoleSystem IConsoleCore.System => ConsoleSystem.GameAndWatch;
    /// <summary>CRC32 of the loaded ROM.</summary>
    public uint ContentCrc => _romCrc;
    public double FrameRate => DisplayRate;
    public string RegionName => "";
    int IConsoleCore.FrameWidth => FrameWidth;
    int IConsoleCore.FrameHeight => FrameHeight;
    uint[] IConsoleCore.FrameBuffer => FrameBuffer;

    /// <summary>Output sample rate the host wants.</summary>
    public int SampleRate { get => _buzzer.SampleRate; set => _buzzer.SampleRate = value; }
    /// <summary>Interleaved stereo (the buzzer on both sides).</summary>
    public int AudioChannels => 2;
    public int ReadSamples(float[] dest) => _buzzer.ReadSamples(dest);
    public void ClearAudio() => _buzzer.Clear();

    /// <summary>Drop all sound output (headless tests).</summary>
    public bool DiscardAudio { get => _buzzer.DiscardOutput; set => _buzzer.DiscardOutput = value; }

    public InputLayout Input => GwInputLayout.Instance;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[GwInputLayout.FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        Buttons = (uint)(frame[0] | (frame[1] << 8));
    }

    public uint GetPortButtons(int port) => port == 0 ? _buttons : 0u;
    public void SetPortButtons(int port, uint buttons) { if (port == 0) Buttons = buttons; }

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
        _specDiscard = _buzzer.DiscardOutput;
        _buzzer.DiscardOutput = true;
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        _buzzer.DiscardOutput = _specDiscard;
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

    /// <summary>What a state load does not restore: the chip's input lines follow the restored buttons.</summary>
    void AfterStateLoad() => GwKeyMap.Apply(Cpu, _keyLines, _buttons);

    /// <summary>Values a state could carry that the core would index with.</summary>
    bool StateIsConsistent() => Cpu.IsConsistent() && _overrun is >= 0 and < 2 && _buttons < 0x200;

    const uint StateMagic = 0x53535747; // "GWSS"
    const int StateVersion = 1;
    const int MaxState = 1 << 20;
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
    /// build's layout or a damaged file (the unit is then unchanged).</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!IsLoaded) throw new InvalidOperationException("No game loaded");
        if (data.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a Game & Watch save state");
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) != StateVersion) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _romCrc) throw new InvalidDataException("Save state is for another game");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)) != StateSnapshot.LayoutSignature(this, Excluded))
            throw new InvalidDataException("Save state is from another build");
        using var raw = new MemoryStream();
        try
        {
            using var br = new System.IO.Compression.BrotliStream(new MemoryStream(data, HeaderSize, data.Length - HeaderSize), System.IO.Compression.CompressionMode.Decompress);
            var buf = new byte[16384];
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

    /// <summary>FNV-1a over the emulated state: the chip's registers, memory and latches, the frame phase and the buttons (not
    /// the host-rate audio filter).</summary>
    public uint StateHash()
    {
        uint h = 2166136261;
        Cpu.Hash(ref h);
        h = (h ^ (byte)_overrun) * 16777619;
        h = (h ^ (byte)_buttons) * 16777619;
        h = (h ^ (byte)(_buttons >> 8)) * 16777619;
        return h;
    }

    // ---------------------------------------------------------------- battery

    long ICartridgeCore.FrameCount => FrameCount;

    /// <summary>A Game &amp; Watch keeps its memory only while its batteries are in: no save file.</summary>
    public bool HasBattery => false;

    byte[]? IConsoleCore.BatteryRam => null;

    /// <summary>Always null: there is no battery save.</summary>
    public byte[]? GetBatteryRam() => null;

    /// <summary>Ignored: there is no battery save.</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data) { }

    // ---------------------------------------------------------------- memory

    /// <summary>Address spaces: "bus" (the data memory as the CPU addresses it, BM * 16 + BL, one nibble a byte), "ram" (the
    /// same 128 nibbles, searchable) and "rom" (the program ROM as dumped, 64 bytes a page indexed by PL; peek only).</summary>
    public IReadOnlyList<MemorySpace> Memory
    {
        get
        {
            if (_memory != null && _memoryFor == _rom) return _memory;
            _memoryFor = _rom;
            var ram = Cpu.Ram;
            var rom = _rom;
            return _memory =
            [
                new MemorySpace("bus", MemoryKind.Bus, ram.Length, a => ram[a], (a, v) => ram[a] = (byte)(v & 15)),
                new MemorySpace("ram", MemoryKind.WorkRam, ram.Length, a => ram[a], (a, v) => ram[a] = (byte)(v & 15), searchable: true),
                new MemorySpace("rom", MemoryKind.Other, rom.Length, a => rom[a]),
            ];
        }
    }
}
