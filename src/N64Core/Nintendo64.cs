using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NesCore.Systems;

namespace N64Core;

/// <summary>
/// The Nintendo 64 as a BeamRacer core: a cartridge (.z64, .v64 or .n64, converted to the console's byte order), booted
/// through its own IPL3 without Nintendo's PIF ROM; up to four controllers with the analog stick and C buttons, each with a
/// Controller Pak or a Rumble Pak; the cartridge's EEPROM, SRAM or FlashRAM and the Controller Paks as the battery save;
/// the Expansion Pak (8 MB of RDRAM) on or off; save states, rewind and run-ahead (the big memories are saved as pages, the
/// zero ones as a bit); the memory spaces for the debugger and RAM search.
/// </summary>
public sealed partial class Nintendo64 : ICartridgeCore, IDisposable
{
    /// <summary>The cartridge file types.</summary>
    public static readonly string[] Extensions = [".z64", ".v64", ".n64"];

    /// <summary>The machine.</summary>
    public N64 Machine { get; } = new();

    /// <summary>The Expansion Pak is in (8 MB of RDRAM; off: 4 MB). Takes effect at power on.</summary>
    [NonState] public bool ExpansionPak = true;
    /// <summary>The save type the user chose (Auto: the game list, else the game's access).</summary>
    [NonState] public N64SaveType SaveOverride = N64SaveType.Auto;
    /// <summary>Boot past the cartridge's IPL3 (its work done here): off by default, the IPL3 runs as on the console.</summary>
    [NonState] public bool SkipIpl3;
    /// <summary>The accessory in each controller's slot (a host setting).</summary>
    [NonState] public readonly N64Pak[] Paks = [N64Pak.ControllerPak, N64Pak.None, N64Pak.None, N64Pak.None];
    /// <summary>The controllers plugged in, 1-4 (a host setting; the game sees them at power on).</summary>
    [NonState] public int Controllers = 4;

    [NonState] uint _contentCrc;
    [NonState] bool _loaded;
    [NonState] int _specDepth;
    [NonState] bool _specKeep;
    [NonState] MemoryStream? _stateBody;
    [NonState] MemorySpace[]? _memory;
    [NonState] byte[]? _bootState;

    public long Frames;
    public bool Lag;
    /// <summary>The pads' buttons as the frame gave them (the layout's order). Four entries; a state of a build with two pads
    /// (before 4 controllers) brings two, and the load gives the array its four back (<see cref="LoadState"/>).</summary>
    public ushort[] PadFrame = new ushort[4];

    // ------------------------------------------------------------------ loading

    /// <summary>The cartridge loaded.</summary>
    public Cartridge Cart => Machine.Cart;

    /// <summary>Loads a cartridge and powers on. Throws <see cref="InvalidDataException"/> for a file that is not an N64 ROM.</summary>
    public void LoadRom(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        Machine.Rdp.WaitIdle();
        Machine.Cart.Load(file);
        _contentCrc = RomPatcher.Crc32(Machine.Cart.Rom);
        Machine.Cart.ConfiguredSave = SaveOverride != N64SaveType.Auto ? SaveOverride : SaveList.Lookup(Machine.Cart.GameCode);
        Machine.Cart.ClearSaves();
        ControllerPakFormat.FormatAll(Machine.Pif.PakData); // new paks come formatted
        _loaded = true;
        _bootState = null;
        PowerOn();
        using var boot = new MemoryStream();
        SaveStateRaw(boot);
        _bootState = boot.ToArray();
    }

    /// <summary>Ends the RDP's worker threads (a console that is thrown away). The console still runs after it, drawing on the
    /// emulation thread.</summary>
    public void Dispose() => Machine.Rdp.StopWorkers();

    void Boot(int resetType)
    {
        var m = Machine;
        m.Vi.TvType = m.Cart.Pal ? 0 : 1;
        // the CIC 6105's IPL3 needs the PIF's answer to its challenge, whose transform is not publicly described (n64brew
        // "CIC-NUS"): those games boot past their IPL3, as do games whose IPL3 is not known
        if (SkipIpl3 || m.Cart.Cic is N64Cic.Unknown or N64Cic.Cic6105) m.BootDirect(resetType);
        else m.BootIpl3(resetType);
    }

    // ------------------------------------------------------------------ IConsoleCore

    public ConsoleSystem System => ConsoleSystem.Nintendo64;
    public bool IsLoaded => _loaded;
    public uint ContentCrc => _contentCrc;
    public double FrameRate
    {
        get
        {
            var vi = Machine.Vi;
            // a field: the half-lines over two (and one more in the odd field) at the VI clock
            double lineClocks = (vi.HSync & 0xFFF) >= 256 ? (vi.HSync & 0xFFF) + 1 : vi.TvType == 0 ? 3178 : 3094;
            double halfLines = (vi.VSync & 0x3FF) >= 32 ? (vi.VSync & 0x3FF) + 1 : vi.TvType == 0 ? 625 : 525;
            return vi.Clock / (lineClocks * halfLines / 2.0);
        }
    }
    public string RegionName => Machine.Vi.TvType switch { 0 => "PAL", 2 => "MPAL", _ => "NTSC" };
    public int FrameWidth => Machine.Vi.FrameWidth;
    public int FrameHeight => Machine.Vi.FrameHeight;
    public uint[] FrameBuffer => Machine.Vi.FrameBuffer;
    public int AudioChannels => 2;
    public bool LagFrame => Lag;
    public long FrameCount => Frames;

    public InputLayout Input => Layout;

    /// <summary>The pad's buttons in the frame (bytes 0-1 pad 1, 2-3 pad 2, 12-13 pad 3, 14-15 pad 4).</summary>
    public static readonly string[] PadButtons =
        ["A", "B", "Z", "Start", "Up", "Down", "Left", "Right", "L", "R", "C Up", "C Down", "C Left", "C Right"];

    public const int StickByte = N64InputLayout.StickByte, FlagsByte = N64InputLayout.FlagsByte;

    /// <summary>The frame's layout (N64InputLayout.cs): four pads with their sticks, the flags.</summary>
    public static readonly InputLayout Layout = N64InputLayout.Instance;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        for (int p = 0; p < 4; p++) PadFrame[p] = (ushort)Layout.GetButtons(frame, p);
        var pif = Machine.Pif;
        for (int p = 0; p < 4; p++)
        {
            // the hardware's stick spans about -80 to +80 (n64brew "Controller"): the frame's full range is scaled to it
            int at = N64InputLayout.StickOf(p);
            pif.StickX[p] = (sbyte)((sbyte)frame[at] * 85 / 128);
            pif.StickY[p] = (sbyte)((sbyte)frame[at + 1] * 85 / 128);
        }
        DerivePads();
    }

    void DerivePads()
    {
        var pif = Machine.Pif;
        for (int p = 0; p < 4; p++)
        {
            uint f = PadFrame[p];
            // the frame's order to the joybus word (A 8000h, B 4000h, Z 2000h, Start 1000h, up / down / left / right 800h-100h,
            // L 20h, R 10h, C up / down / left / right 8h-1h)
            uint w = 0;
            if ((f & 0x0001) != 0) w |= 0x8000;
            if ((f & 0x0002) != 0) w |= 0x4000;
            if ((f & 0x0004) != 0) w |= 0x2000;
            if ((f & 0x0008) != 0) w |= 0x1000;
            if ((f & 0x0010) != 0) w |= 0x0800;
            if ((f & 0x0020) != 0) w |= 0x0400;
            if ((f & 0x0040) != 0) w |= 0x0200;
            if ((f & 0x0080) != 0) w |= 0x0100;
            if ((f & 0x0100) != 0) w |= 0x0020;
            if ((f & 0x0200) != 0) w |= 0x0010;
            if ((f & 0x0400) != 0) w |= 0x0008;
            if ((f & 0x0800) != 0) w |= 0x0004;
            if ((f & 0x1000) != 0) w |= 0x0002;
            if ((f & 0x2000) != 0) w |= 0x0001;
            pif.Buttons[p] = (ushort)w;
        }
    }

    public uint GetPortButtons(int port) => (uint)port < 4 ? PadFrame[port] : 0u;

    public void SetPortButtons(int port, uint buttons)
    {
        if ((uint)port >= 4) return;
        PadFrame[port] = (ushort)buttons;
        DerivePads();
    }

    /// <summary>Whether a Rumble Pak's motor in <paramref name="port"/> is running (the host's rumble).</summary>
    public bool RumbleOn(int port) => (uint)port < 4 && Machine.Pif.Paks[port] == N64Pak.RumblePak && Machine.Pif.Rumble[port];

    public bool RunFrame()
    {
        if (!_loaded) return false;
        long reads = Machine.Pif.PadReads;
        bool done = Machine.RunFrame();
        if (!done) return false;
        Frames++;
        Lag = Machine.Pif.PadReads == reads;
        PumpAudio();
        return true;
    }

    /// <summary>The reset button: an NMI; the IPL3 runs again with the reset type set, RDRAM keeps its contents.</summary>
    public void Reset()
    {
        var m = Machine;
        m.Rdp.WaitIdle();
        var keep = (byte[])m.Rdram.Clone();
        var paks = (byte[])m.Pif.PakData.Clone();
        PowerOnMachine();
        keep.CopyTo(m.Rdram, 0);
        paks.CopyTo(m.Pif.PakData, 0);
        m.Cpu.InvalidateDecode();
        Boot(1);
    }

    void PowerOnMachine()
    {
        var m = Machine;
        m.PowerOn();
        m.RdramSize = ExpansionPak ? (uint)N64.RdramMax : 4u << 20;
        m.Cart.Reset();
        for (int i = 0; i < 4; i++) m.Pif.Paks[i] = Paks[i];
        m.Pif.Connected = (1 << Math.Clamp(Controllers, 1, 4)) - 1;
    }

    public void PowerOn()
    {
        if (_bootState != null) { LoadStateRaw(_bootState); return; }
        PowerOnMachine();
        Frames = 0;
        Boot(0);
    }

    public bool CanRunAhead => _loaded;
    public bool Speculating => _specDepth > 0;

    public void BeginSpeculation()
    {
        if (_specDepth++ > 0) return;
        _specKeep = Machine.Ai.KeepOutput;
        Machine.Ai.KeepOutput = false;
        Machine.Vi.SkipPicture = true;
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        Machine.Ai.KeepOutput = _specKeep;
        Machine.Vi.SkipPicture = false;
    }

    // ------------------------------------------------------------------ battery: the cartridge's save and the Controller Paks

    byte[]? IConsoleCore.BatteryRam => GetBatteryRam();
    public bool HasBattery => true;

    /// <summary>The battery file's footer when Controller Paks follow the cartridge's save: "BRN64PAK", the cartridge part's
    /// length and the pak count (little-endian). Without paks the file is the raw save other tools use (.eep, .sra, .fla).</summary>
    static ReadOnlySpan<byte> PakMagic => "BRN64PAK"u8;
    const int FooterBytes = 16;

    /// <summary>The cartridge's save (EEPROM, SRAM or FlashRAM, in the raw format other tools use), followed by the Controller
    /// Paks (32 KB each) and a footer once one has been written; without either, null.</summary>
    public byte[]? GetBatteryRam()
    {
        var cart = Machine.Cart.SaveData;
        var pif = Machine.Pif;
        int paks = 0;
        for (int p = 3; p >= 0; p--)
            if (!ControllerPakFormat.IsBlank(pif.PakData.AsSpan(p * Pif.PakSize, Pif.PakSize))) { paks = p + 1; break; }
        if (cart.Length == 0 && paks == 0) return null;
        if (paks == 0) return cart.ToArray();
        var data = new byte[cart.Length + paks * Pif.PakSize + FooterBytes];
        cart.CopyTo(data);
        pif.PakData.AsSpan(0, paks * Pif.PakSize).CopyTo(data.AsSpan(cart.Length));
        var foot = data.AsSpan(data.Length - FooterBytes);
        PakMagic.CopyTo(foot);
        BinaryPrimitives.WriteInt32LittleEndian(foot[8..], cart.Length);
        BinaryPrimitives.WriteInt32LittleEndian(foot[12..], paks);
        return data;
    }

    /// <summary>Loads a save: the cartridge's raw save (its size names its type: 512 or 2048 bytes EEPROM, 32 KB SRAM, 128 KB
    /// FlashRAM), or one with Controller Paks and the footer after it. Throws <see cref="InvalidDataException"/> for any other.</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        var cart = Machine.Cart;
        var pif = Machine.Pif;
        int cartSize = data.Length, paks = 0;
        if (data.Length >= FooterBytes && data[^FooterBytes..^(FooterBytes - 8)].SequenceEqual(PakMagic))
        {
            var foot = data[^FooterBytes..];
            cartSize = BinaryPrimitives.ReadInt32LittleEndian(foot[8..]);
            paks = BinaryPrimitives.ReadInt32LittleEndian(foot[12..]);
            if (paks is < 1 or > 4 || cartSize < 0 || cartSize + paks * Pif.PakSize + FooterBytes != data.Length)
                throw new InvalidDataException("This Nintendo 64 save's Controller Pak section is damaged.");
        }
        if (cartSize is not (0 or 512 or 2048 or Cartridge.SramSize or Cartridge.FlashSize))
            throw new InvalidDataException($"A Nintendo 64 save is 512 or 2048 bytes (EEPROM), 32 KB (SRAM) or 128 KB (FlashRAM); this one has {cartSize} bytes.");
        if (cartSize > 0) cart.LoadSave(data[..cartSize]);
        ControllerPakFormat.FormatAll(pif.PakData);
        data.Slice(cartSize, paks * Pif.PakSize).CopyTo(pif.PakData);
        if (_loaded && _bootState != null)
        {
            // the boot state (power on) carries the save too
            var keepEeprom = (byte[])cart.Eeprom.Clone();
            var keepSram = (byte[])cart.Sram.Clone();
            var keepFlash = (byte[])cart.Flash.Clone();
            var keepPaks = (byte[])pif.PakData.Clone();
            var type = cart.SaveType;
            var keep = _bootState;
            _bootState = null;
            LoadStateRaw(keep, true);
            keepEeprom.CopyTo(cart.Eeprom, 0); keepSram.CopyTo(cart.Sram, 0); keepFlash.CopyTo(cart.Flash, 0);
            keepPaks.CopyTo(pif.PakData, 0);
            cart.SaveType = type;
            using var boot = new MemoryStream();
            SaveStateRaw(boot);
            _bootState = boot.ToArray();
        }
    }

    // ------------------------------------------------------------------ audio

    [NonState] readonly short[] _drain = new short[16384 * 2];
    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly object _ringLock = new();
    [NonState] long _resamplePhase;
    [NonState] float _prevL, _prevR;
    const int RingFrames = 16384;

    public int SampleRate { get; set; } = 48000;

    void PumpAudio()
    {
        int n = Machine.Ai.Drain(_drain);
        int rate = SampleRate <= 0 ? 48000 : SampleRate;
        lock (_ringLock)
        {
            for (int i = 0; i < n; i += 2)
            {
                float l = _drain[i] / 32768f, r = _drain[i + 1] / 32768f;
                _resamplePhase += rate;
                while (_resamplePhase >= Ai.OutRate)
                {
                    _resamplePhase -= Ai.OutRate;
                    float frac = 1f - (float)_resamplePhase / rate;
                    float ol = _prevL + (l - _prevL) * Math.Clamp(frac, 0f, 1f), or = _prevR + (r - _prevR) * Math.Clamp(frac, 0f, 1f);
                    int tail = (_ringHead + _ringCount) % RingFrames;
                    _ring[tail * 2] = ol;
                    _ring[tail * 2 + 1] = or;
                    if (_ringCount < RingFrames) _ringCount++;
                    else _ringHead = (_ringHead + 1) % RingFrames;
                }
                _prevL = l; _prevR = r;
            }
        }
    }

    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        lock (_ringLock)
        {
            int n = Math.Min(dest.Length / 2, _ringCount);
            for (int i = 0; i < n; i++)
            {
                int k = (_ringHead + i) % RingFrames;
                dest[i * 2] = _ring[k * 2];
                dest[i * 2 + 1] = _ring[k * 2 + 1];
            }
            _ringHead = (_ringHead + n) % RingFrames;
            _ringCount -= n;
            return n * 2;
        }
    }

    public void ClearAudio()
    {
        lock (_ringLock) { _ringHead = _ringCount = 0; }
        Machine.Ai.ClearOutput();
    }

    // ------------------------------------------------------------------ save states

    // the large memories are not in the reflection snapshot: SavePages writes them after it as 4 KB pages, the zero ones as a bit
    [NonState] Array[]? _excluded;
    Array[] Excluded => _excluded ??= [Machine.Rdram, Machine.Rdp.Hidden, Machine.Cart.Flash, Machine.Cart.Sram, Machine.Pif.PakData];
    const int PageBytes = 4096;
    const uint StateMagic = 0x34364E42; // "BN64"
    /// <summary>2: the named format (NesCore's StateFormat.cs), which later builds load by field name, then the pages. 1: the raw
    /// format of the builds before it, which carried only a hash of its layout; it loads through the layouts of the builds that
    /// wrote it (Resources/state-layouts.txt.gz, recovered from the git history by scripts/state-layouts.sh). The pages are the
    /// same in both.</summary>
    const int StateVersion = 2;
    const int StateLimit = 40 << 20;
    const string EarlierLayouts = "N64Core.state-layouts.txt.gz";

    static Span<byte> Bytes(Array a) => a switch
    {
        byte[] b => b,
        ushort[] u => MemoryMarshal.AsBytes(u.AsSpan()),
        _ => throw new InvalidOperationException("A paged memory is a byte or ushort array"),
    };

    void SavePages(MemoryStream body)
    {
        long start = body.Length;
        body.Position = start;
        Span<byte> word = stackalloc byte[4];
        foreach (var arr in Excluded)
        {
            var mem = Bytes(arr);
            int pages = (mem.Length + PageBytes - 1) / PageBytes;
            BinaryPrimitives.WriteInt32LittleEndian(word, pages);
            body.Write(word);
            long mapAt = body.Position;
            int mapBytes = (pages + 7) / 8;
            var bits = new byte[mapBytes];
            body.SetLength(mapAt + mapBytes);
            body.Position = mapAt + mapBytes;
            for (int p = 0; p < pages; p++)
            {
                var page = mem.Slice(p * PageBytes, Math.Min(PageBytes, mem.Length - p * PageBytes));
                if (page.IndexOfAnyExcept((byte)0) < 0) continue;
                bits[p >> 3] |= (byte)(1 << (p & 7));
                body.Write(page);
            }
            bits.CopyTo(body.GetBuffer().AsSpan((int)mapAt, mapBytes));
        }
        BinaryPrimitives.WriteInt32LittleEndian(word, (int)(body.Length - start));
        body.Write(word);
    }

    /// <summary>Where the pages start in a body: what comes before them is the snapshot.</summary>
    static int PagesAt(ReadOnlySpan<byte> all)
    {
        if (all.Length < 4) throw new InvalidDataException("Bad save state");
        int len = BinaryPrimitives.ReadInt32LittleEndian(all[^4..]);
        if (len < 0 || len > all.Length - 4) throw new InvalidDataException("Bad save state");
        return all.Length - 4 - len;
    }

    ReadOnlyMemory<byte> LoadPages(ReadOnlyMemory<byte> data)
    {
        var all = data.Span;
        int at = PagesAt(all);
        var sec = all[at..^4];
        int pos = 0;
        foreach (var arr in Excluded)
        {
            var mem = Bytes(arr);
            if (pos + 4 > sec.Length) throw new InvalidDataException("Bad save state");
            int pages = BinaryPrimitives.ReadInt32LittleEndian(sec[pos..]);
            if (pages != (mem.Length + PageBytes - 1) / PageBytes) throw new InvalidDataException("Bad save state");
            pos += 4;
            int mapBytes = (pages + 7) / 8;
            if (pos + mapBytes > sec.Length) throw new InvalidDataException("Bad save state");
            var bits = sec.Slice(pos, mapBytes);
            pos += mapBytes;
            for (int p = 0; p < pages; p++)
            {
                var page = mem.Slice(p * PageBytes, Math.Min(PageBytes, mem.Length - p * PageBytes));
                if ((bits[p >> 3] & (1 << (p & 7))) == 0) { page.Clear(); continue; }
                if (pos + page.Length > sec.Length) throw new InvalidDataException("Bad save state");
                sec.Slice(pos, page.Length).CopyTo(page);
                pos += page.Length;
            }
        }
        return data[..at];
    }

    public void SaveStateRaw(MemoryStream body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        Machine.Rdp.WaitIdle();
        StateSnapshot.Save(this, body, Excluded);
        SavePages(body);
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        Machine.Rdp.WaitIdle();
        var snapshot = LoadPages(data);
        StateSnapshot.Load(this, snapshot, Excluded, StateIsConsistent);
        Machine.AfterStateLoad();
        if (!keepAudio) ClearAudio();
    }

    /// <summary>The values a loaded state may use as indexes are in range.</summary>
    bool StateIsConsistent()
    {
        var m = Machine;
        return m.RdramSize is (4u << 20) or N64.RdramMax && m.Rdp.PartialCount is >= 0 and <= 44 && m.Ai.Queued is >= 0 and <= 2
            && m.Vi.Line >= 0 && m.Vi.Line < 1024 && m.Rdp.ColorWidth is > 0 and <= 1024 && m.Rdp.TexWidth is > 0 and <= 1024;
    }

    /// <summary>A save-state file: header (magic, version, content CRC, this build's layout signature) then the Brotli-compressed
    /// named state and the pages.</summary>
    public byte[] SaveState()
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        Machine.Rdp.WaitIdle();
        _stateBody ??= new MemoryStream();
        _stateBody.SetLength(0);
        _stateBody.Write(StateSnapshot.SaveNamed(this, Excluded, out uint signature));
        SavePages(_stateBody);
        using var ms = new MemoryStream();
        Span<byte> head = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _contentCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], signature);
        ms.Write(head);
        using (var br = new global::System.IO.Compression.BrotliStream(ms, global::System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(_stateBody.GetBuffer(), 0, (int)_stateBody.Length);
        return ms.ToArray();
    }

    /// <summary>Loads a file from <see cref="SaveState"/> of this or an earlier build: values are matched by field name, a field
    /// this build no longer has is skipped and one the state lacks gets its power-on value. A state of a later build loads the
    /// same way; one with a later format version is refused. Throws <see cref="InvalidDataException"/> for another game, a later
    /// format or a damaged file (the console is then unchanged).</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        if (data.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a Nintendo 64 save state");
        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (version > StateVersion) throw new InvalidDataException("This save state was made by a newer version of the emulator");
        if (version < 1) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _contentCrc) throw new InvalidDataException("Save state is for another game");
        uint signature = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        byte[] raw = StateSnapshot.InflateBody(data, 16, StateLimit);
        // the whole snapshot is parsed before the console changes
        var state = StateSnapshot.ReadFile(version, raw[..PagesAt(raw)], signature, this, EarlierLayouts);
        Machine.Rdp.WaitIdle();
        var undo = new MemoryStream();
        SaveStateRaw(undo);
        try
        {
            state.Apply(this, PowerOn);
            if (PadFrame.Length != 4) Array.Resize(ref PadFrame, 4); // a state of the two-pad builds
            LoadPages(raw);
            if (!StateIsConsistent()) throw new InvalidDataException("Bad save state: a value is out of range");
            Machine.AfterStateLoad();
        }
        catch (Exception e) // any failure (also OOM, NullReference) restores the undo copy first
        {
            LoadStateRaw(undo.ToArray());
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        StateSnapshot.NamedLoadSucceeded();
        ClearAudio();
    }

    public uint StateHash()
    {
        uint h = 2166136261;
        var m = Machine;
        Machine.Rdp.WaitIdle();
        var words = MemoryMarshal.Cast<byte, uint>(m.Rdram.AsSpan(0, (int)m.RdramSize));
        foreach (uint w in words) h = (h ^ w) * 16777619;
        foreach (ulong r in m.Cpu.R) h = (h ^ (uint)r ^ (uint)(r >> 32)) * 16777619;
        h = (h ^ m.Cpu.Pc) * 16777619;
        h = (h ^ (uint)m.Cycles) * 16777619;
        return h;
    }

    // ------------------------------------------------------------------ memory spaces

    IReadOnlyList<MemorySpace> IConsoleCore.Memory => _memory ??=
    [
        new MemorySpace("bus", MemoryKind.Bus, 0x20000000, a => Machine.Peek8((uint)a | 0x80000000), (a, v) => Machine.Poke8((uint)a | 0x80000000, v)),
        MemorySpace.OfArray("rdram", MemoryKind.WorkRam, Machine.Rdram, 0, searchable: true),
        MemorySpace.OfArray("dmem", MemoryKind.WorkRam, Machine.Rsp.Mem, 0),
        MemorySpace.OfArray("tmem", MemoryKind.VideoRam, Machine.Rdp.Tmem, 0),
        MemorySpace.OfArray("eeprom", MemoryKind.SaveRam, Machine.Cart.Eeprom, 0),
        MemorySpace.OfArray("sram", MemoryKind.SaveRam, Machine.Cart.Sram, 0),
        MemorySpace.OfArray("pak1", MemoryKind.SaveRam, Machine.Pif.PakData, 0),
    ];
}
