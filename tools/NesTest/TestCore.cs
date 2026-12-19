using NesCore.Systems;

/// <summary>
/// A tiny deterministic console that is not a NES, for proving the system-neutral services (coretest): 160x144 picture, 2 ports
/// of 10 buttons (two bytes each, like a GBA pad), 256 bytes of RAM of which 32 are battery backed, mono audio. Every frame mixes
/// the applied buttons into the state through a xorshift generator, so any lost or misplaced input changes every later frame.
/// It reads the pads only on frames where the generator says so (lag frames happen), and a reset/power request in the input
/// frame resets/power-cycles it. Nothing here models real hardware.
/// </summary>
sealed class TestCore : IConsoleCore
{
    public const int Width = 160, Height = 144, SamplesPerFrame = 735;
    static readonly string[] PadButtons = { "A", "B", "Select", "Start", "Right", "Left", "Up", "Down", "R", "L" };
    static readonly InputLayout Layout = new(new[]
    {
        new InputPort("Player 1", PadButtons, 0, 2), new InputPort("Player 2", PadButtons, 2, 2),
    }, 11, 0x01, 0x02);

    // ---- state (everything below is saved)
    readonly byte[] _ram = new byte[256];
    uint _rng = 1;
    long _frame;
    int _x = 80, _y = 72;
    readonly uint[] _pads = new uint[2];
    bool _lag;
    int _resets;

    // ---- not state
    readonly uint[] _fb = new uint[Width * Height];
    readonly float[] _audio = new float[1 << 16];
    int _audioCount;
    int _specDepth;
    bool _savedDiscard, _discard;
    readonly byte[] _battery = new byte[32];

    public TestCore(uint crc = 0x7E57C0DE) { ContentCrc = crc; PowerOn(); }

    public ConsoleSystem System => ConsoleSystem.Test;
    public bool IsLoaded => true;
    public uint ContentCrc { get; }
    public double FrameRate => ConsoleSystems.NominalFrameRate(ConsoleSystem.GameBoy);
    public string RegionName => "";
    public int FrameWidth => Width;
    public int FrameHeight => Height;
    public uint[] FrameBuffer => _fb;
    public int SampleRate { get; set; } = 44100;
    public int AudioChannels => 1;
    public InputLayout Input => Layout;
    public bool LagFrame => _lag;
    public bool CanRunAhead => true;
    public bool Speculating => _specDepth > 0;
    public byte[]? BatteryRam => _battery;
    /// <summary>Frames run while speculating (run-ahead / rollback), for the test.</summary>
    public long SpeculativeFrames;
    public int Resets => _resets;

    public int ReadSamples(float[] dest)
    {
        int n = Math.Min(dest.Length, _audioCount);
        Array.Copy(_audio, dest, n);
        Array.Copy(_audio, n, _audio, 0, _audioCount - n);
        _audioCount -= n;
        return n;
    }

    public void ClearAudio() => _audioCount = 0;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[Layout.FlagsOffset];
        if ((flags & Layout.PowerFlag) != 0) PowerOn();
        else if ((flags & Layout.ResetFlag) != 0) Reset();
        for (int p = 0; p < 2; p++) _pads[p] = Layout.GetButtons(frame, p);
    }

    public uint GetPortButtons(int port) => (uint)port < 2 ? _pads[port] : 0;
    public void SetPortButtons(int port, uint buttons) { if ((uint)port < 2) _pads[port] = buttons; }

    uint Next() { _rng ^= _rng << 13; _rng ^= _rng >> 17; _rng ^= _rng << 5; return _rng; }

    public bool RunFrame()
    {
        if (Speculating) SpeculativeFrames++;
        uint r = Next();
        _lag = (r & 7) == 0;
        if (!_lag)
        {
            // pads are "read": they move the dot and feed the generator
            uint a = _pads[0], b = _pads[1];
            if ((a & 0x10) != 0) _x++; if ((a & 0x20) != 0) _x--; if ((a & 0x40) != 0) _y--; if ((a & 0x80) != 0) _y++;
            _x = (_x + Width) % Width; _y = (_y + Height) % Height;
            _rng ^= a * 2654435761u ^ b * 40503u;
            _ram[(byte)(a ^ b ^ (uint)_frame)] += (byte)(a | 1);
        }
        _ram[_frame & 0xFF] ^= (byte)r;
        _battery[_frame & 31] = _ram[(_frame * 7) & 0xFF];
        _frame++;
        for (int i = 0; i < _fb.Length; i++) _fb[i] = 0xFF000000u | (uint)(_ram[(i + _frame) & 0xFF] * 0x010101);
        _fb[_y * Width + _x] = 0xFFFF0000u;
        if (!_discard)
            for (int i = 0; i < SamplesPerFrame && _audioCount < _audio.Length; i++)
                _audio[_audioCount++] = (_ram[(i + _rng) & 0xFF] - 128) / 128f;
        return true;
    }

    public void Reset() { _x = 80; _y = 72; _resets++; }

    public void PowerOn()
    {
        Array.Clear(_ram); Array.Clear(_pads);
        _rng = 1; _frame = 0; _x = 80; _y = 72; _lag = false; _resets = 0;
    }

    public void BeginSpeculation()
    {
        if (_specDepth++ > 0) return;
        _savedDiscard = _discard; _discard = true;
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        _discard = _savedDiscard;
    }

    // ---- states
    void Write(BinaryWriter w)
    {
        w.Write(_ram); w.Write(_rng); w.Write(_frame); w.Write(_x); w.Write(_y); w.Write(_pads[0]); w.Write(_pads[1]); w.Write(_lag);
        w.Write(_resets); w.Write(_battery);
    }

    void Read(BinaryReader r)
    {
        r.ReadExactly(_ram); _rng = r.ReadUInt32(); _frame = r.ReadInt64(); _x = r.ReadInt32(); _y = r.ReadInt32();
        _pads[0] = r.ReadUInt32(); _pads[1] = r.ReadUInt32(); _lag = r.ReadBoolean(); _resets = r.ReadInt32(); r.ReadExactly(_battery);
    }

    public byte[] SaveState()
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, global::System.Text.Encoding.UTF8, true)) { w.Write(0x54534554u); w.Write(ContentCrc); Write(w); }
        return ms.ToArray();
    }

    public void LoadState(byte[] data)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        if (data.Length < 8 || r.ReadUInt32() != 0x54534554u) throw new InvalidDataException("Not a test core state");
        if (r.ReadUInt32() != ContentCrc) throw new InvalidDataException("This save state belongs to a different game");
        Read(r);
        ClearAudio();
    }

    public void SaveStateRaw(MemoryStream body)
    {
        body.SetLength(0);
        using var w = new BinaryWriter(body, global::System.Text.Encoding.UTF8, true);
        Write(w);
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        using var r = new BinaryReader(new MemoryStream(data.ToArray()));
        Read(r);
        if (!keepAudio) ClearAudio();
    }

    public uint StateHash()
    {
        var ms = new MemoryStream();
        SaveStateRaw(ms);
        uint h = 2166136261;
        foreach (var b in ms.ToArray()) h = (h ^ b) * 16777619;
        return h;
    }

    public IReadOnlyList<MemorySpace> Memory => _memory ??= new[]
    {
        MemorySpace.OfArray("ram", MemoryKind.WorkRam, _ram, 0xC000, searchable: true),
        MemorySpace.OfArray("save", MemoryKind.SaveRam, _battery, 0xA000, searchable: true),
        new MemorySpace("achievements", MemoryKind.Achievements, 0x120, a => a < 0x100 ? _ram[a] : _battery[a - 0x100]),
    };
    MemorySpace[]? _memory;

    /// <summary>The frame's input as a frame: port buttons at their offsets.</summary>
    public static InputFrame Frame(uint p1, uint p2 = 0)
    {
        var f = new InputFrame();
        Layout.SetButtons(ref f, 0, p1);
        Layout.SetButtons(ref f, 1, p2);
        return f;
    }
}
