using System.Buffers.Binary;
using NesCore;
using NesCore.Systems;

namespace PmCore;

/// <summary>The Pokémon Mini as an <see cref="IConsoleCore"/>: rewind, run-ahead, netplay, movies, RAM search and achievements.
/// Picture 96x64, about 71.9 frames a second. Sound: interleaved stereo (the same on both sides).</summary>
public sealed partial class Pm : ICartridgeCore
{
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemorySpace[]? _memory;
    [NonState] byte[]? _memoryFor;
    [NonState] MemoryStream? _stateBody;

    ConsoleSystem IConsoleCore.System => ConsoleSystem.PokemonMini;
    /// <summary>CRC32 of the loaded file.</summary>
    public uint ContentCrc => _romCrc;
    public double FrameRate => DisplayRate;
    public string RegionName => "";
    int IConsoleCore.FrameWidth => Width;
    int IConsoleCore.FrameHeight => Height;
    uint[] IConsoleCore.FrameBuffer => FrameBuffer;

    /// <summary>Interleaved stereo.</summary>
    public int AudioChannels => 2;

    public InputLayout Input => PmInputLayout.Instance;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[PmInputLayout.FlagsByte];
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

    public bool CanRunAhead => IsLoaded;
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
        if (!IsLoaded) throw new InvalidOperationException("No game loaded");
        StateSnapshot.Save(this, body, Excluded);
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (!IsLoaded) throw new InvalidOperationException("No game loaded");
        StateSnapshot.Load(this, data, Excluded);
        _stateBiosId = _biosId; // a raw state is this instance's own
        AfterStateLoad();
        if (!keepAudio) ClearAudio();
    }

    /// <summary>What a state load does not restore: the CPU's interrupt request follows the controller.</summary>
    void AfterStateLoad() => UpdateIrq();

    /// <summary>Values a state could carry that the core would index with.</summary>
    bool StateIsConsistent() =>
        _prcCount is >= 1 and <= 0x41 && _prcAcc is >= 0 and < PrcCountCycles && _historyPos is >= 0 and < HistoryFrames
        && _eeAddr is >= 0 and < EepromSize && _eeBit is >= 0 and <= 9 && _eeState is >= EeIdle and <= EeRead
        && _acc256 is >= 0 and < Cycles256 && _secondAcc is >= 0 and < CpuClock && _prcFrame < 16;

    const uint StateMagic = 0x53534D50; // "PMSS"
    const int StateVersion = 1;
    const int MaxState = 1 << 20;
    const int HeaderSize = 20;

    /// <summary>A save-state file: header (magic, version, ROM CRC, layout signature, CRC of the raw state) then the
    /// Brotli-compressed raw state. The state names its BIOS (<see cref="BiosId"/>).</summary>
    public byte[] SaveState()
    {
        if (!IsLoaded) throw new InvalidOperationException("No game loaded");
        _stateBiosId = _biosId;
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
    /// build's layout, a damaged file or a BIOS that is not available here (the console is then unchanged). A state made with
    /// another available BIOS switches to it.</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!IsLoaded) throw new InvalidOperationException("No game loaded");
        if (data.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a Pokémon Mini save state");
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
        _stateBiosId = _biosId;
        var undo = new MemoryStream();
        StateSnapshot.Save(this, undo, Excluded);
        uint biosBefore = _biosId;
        try
        {
            StateSnapshot.Load(this, raw.ToArray(), Excluded);
            if (!StateIsConsistent()) throw new InvalidDataException("Save state values out of range");
            if (_stateBiosId != _biosId && !UseBios(_stateBiosId))
                throw new InvalidDataException(BiosIds.Missing(ConsoleSystem.PokemonMini, _stateBiosId, "save state"));
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException)
        {
            StateSnapshot.Load(this, undo.ToArray(), Excluded);
            if (_biosId != biosBefore) UseBios(biosBefore);
            _stateBiosId = _biosId;
            AfterStateLoad();
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        AfterStateLoad();
        ClearAudio();
    }

    /// <summary>FNV-1a over the emulated state: the CPU, RAM, registers, timers, PRC, LCD, EEPROM and keys (not the host-rate
    /// audio resampler).</summary>
    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        void W(long v) { for (int i = 0; i < 8; i++) B((byte)(v >> (i * 8))); }
        void A(byte[] a) { foreach (byte b in a) B(b); }
        var c = Cpu;
        W(c.A); W(c.B); W(c.H); W(c.L); W(c.IX); W(c.IY); W(c.SP); W(c.PC); W(c.BR); W(c.EP); W(c.XP); W(c.YP);
        W(c.CB); W(c.NB); W(c.SC); W(c.Cycles); W(c.Halted ? 1 : 0); W(c.IrqInhibit ? 1 : 0);
        A(_ram); A(_io); A(_irqActive); A(_gdram); A(_lcdHistory); A(_eeprom);
        foreach (ushort t in _timerCount) W(t);
        foreach (long t in _timerAccLo) W(t);
        foreach (long t in _timerAccHi) W(t);
        W(_pivotReached ? 1 : 0); W(_count256); W(_acc256); W(_seconds); W(_secondAcc);
        W(_prcCount); W(_prcAcc); W(_prcFrame); W(_prcActive ? 1 : 0); W(_prcBusy ? 1 : 0); W(_copyPending ? 1 : 0); W(_scrollX); W(_scrollY);
        W(_lcdPage); W(_lcdColumn); W(_lcdStartLine); W(_lcdContrast); W(_defaultContrast); W(_historyPos);
        W((_lcdReverse ? 1 : 0) | (_lcdInvert ? 2 : 0) | (_lcdAllOn ? 4 : 0) | (_lcdOn ? 8 : 0) | (_lcdScanReverse ? 16 : 0)
            | (_lcdRmw ? 32 : 0) | (_lcdContrastNext ? 64 : 0) | (_lcdBias ? 128 : 0));
        W(_eeState); W(_eeBit); W(_eeAddr); W(_eeShift); W(_eeOutByte);
        W((_eeScl ? 1 : 0) | (_eeSda ? 2 : 0) | (_eeOut ? 4 : 0) | (_eeSending ? 8 : 0) | (_eeMasterAck ? 16 : 0) | (_rumble ? 32 : 0));
        W(_buttons); W(_lastButtons); W(_poweredOff ? 1 : 0); W(_openBus); W(_biosId);
        return h;
    }

    // ---------------------------------------------------------------- battery

    long ICartridgeCore.FrameCount => FrameCount;

    /// <summary>Every Pokémon Mini has its 8 KiB EEPROM (in the console, not the cartridge): it is the battery save.</summary>
    public bool HasBattery => IsLoaded;

    /// <summary>The EEPROM, live.</summary>
    byte[]? IConsoleCore.BatteryRam => IsLoaded ? _eeprom : null;

    /// <summary>A copy of the EEPROM for the save file (8 KiB).</summary>
    public byte[]? GetBatteryRam() => IsLoaded ? _eeprom.ToArray() : null;

    /// <summary>Loads a save file (8 KiB; a shorter file fills the start, a longer one is cut).</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        if (!IsLoaded || data.Length == 0) return;
        int n = Math.Min(data.Length, EepromSize);
        data[..n].CopyTo(_eeprom);
    }

    // ---------------------------------------------------------------- memory

    /// <summary>Address spaces: "bus" (the 24-bit bus, peeked without side effects), "ram" (4 KiB at 1000h, searchable),
    /// "eeprom" (the 8 KiB save EEPROM, searchable) and "achievements" (RetroAchievements' map, rcheevos consoleinfo.c: the
    /// BIOS at 0, RAM at 1000h, as the CPU sees them).</summary>
    public IReadOnlyList<MemorySpace> Memory
    {
        get
        {
            if (_memory != null && _memoryFor == _rom) return _memory;
            _memoryFor = _rom;
            return _memory =
            [
                new MemorySpace("bus", MemoryKind.Bus, 0x1000000, a => Peek((uint)a), (a, v) => Poke((uint)a, v)),
                MemorySpace.OfArray("ram", MemoryKind.WorkRam, _ram, 0x1000, searchable: true),
                MemorySpace.OfArray("eeprom", MemoryKind.SaveRam, _eeprom, 0, searchable: true),
                // rcheevos' map: the CPU's addresses 0-1FFFh as they are (the BIOS, read-only, then RAM)
                new MemorySpace("achievements", MemoryKind.Achievements, 0x2000,
                    a => a < 0x1000 ? Peek((uint)a) : _ram[a & 0xFFF],
                    (a, v) => { if (a >= 0x1000) _ram[a & 0xFFF] = v; }),
            ];
        }
    }
}
