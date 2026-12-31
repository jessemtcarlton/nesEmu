using System.Buffers.Binary;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace AtariCore;

/// <summary>The computer models: the memory, what PIA port B does, the OS ROM's size.</summary>
public enum Atari8Model
{
    /// <summary>400 / 800 with 48 KB: port B reads joysticks 3 and 4; the OS ROM at D800h-FFFFh.</summary>
    Atari800,
    /// <summary>800XL (64 KB): port B switches the OS ROM, BASIC and the self-test; the OS ROM at C000h-CFFFh and D800h-FFFFh.</summary>
    Xl,
    /// <summary>130XE (128 KB): the 800XL plus four 16 KB banks at 4000h-7FFFh (port B bits 2-5).</summary>
    Xe,
}

/// <summary>
/// The Atari 400/800/XL/XE computers: the 6502C, ANTIC, GTIA, POKEY and the PIA (<see cref="AnticMachine"/>), RAM, the OS ROM
/// (BeamRacer's own, <see cref="Atari8Os"/>, or the user's original run as a black box), BASIC (the user's original ROM only),
/// a cartridge, an SIO disk drive (.atr / .atx) and the cassette (.cas) through the shared media layer, and binary load files
/// (.xex) the built-in OS loads. Memory map, PIA and port B bits from the Altirra Hardware Reference Manual (chapters 2-3).
/// </summary>
public sealed partial class Atari8 : AnticMachine, ICartridgeCore, IBiosCore, IMediaCore
{
    public const int SlotDisk = 0, SlotTape = 1;
    public static readonly string[] DiskExtensions = [".atr", ".atx"];
    public static readonly string[] TapeExtensions = [".cas"];
    public static readonly string[] ProgramExtensions = [".xex", ".com", ".exe"];
    public static readonly string[] CartExtensions = [".car", ".rom", ".bin"];

    [NonState] public readonly Atari8Model Model;
    public readonly byte[] Ram = new byte[0x10000];
    /// <summary>The 130XE's four extra 16 KB banks (empty on the other models).</summary>
    public readonly byte[] ExtRam;
    [NonState] byte[] _os = Atari8Os.Image;
    [NonState] byte[]? _basic;
    [NonState] public Atari8Cart? Cart;
    [NonState] readonly MediaBay _media;
    [NonState] byte[]? _program;
    [NonState] bool _loaded;
    [NonState] uint _contentCrc;
    [NonState] MemorySpace[]? _memory;
    [NonState] MemoryStream? _stateBody;

    // PIA (port A: joysticks 1-2; port B: memory control on the XL / XE, joysticks 3-4 on the 800)
    public byte PortAOut, PortADdr, Pactl = 0x3C, PortBOut = 0xFF, PortBDdr, Pbctl = 0x3C;
    /// <summary>The joysticks: bit 0 up, 1 down, 2 left, 3 right (1 = pushed).</summary>
    public readonly byte[] Stick = new byte[4];
    public readonly byte[] Pads = new byte[2], KeyFrame = new byte[9];
    public bool ResetKey, BreakHeld;
    public int HeldKey = -1;
    public long Frames;
    public bool Lag;

    public Atari8(Atari8Model model = Atari8Model.Xl, bool pal = false)
    {
        Model = model;
        Pal = pal;
        ExtRam = new byte[model == Atari8Model.Xe ? 0x10000 : 0];
        _media = new MediaBay(
        [
            new MediaSlot("d1", "Disk drive 1", MediaKind.Floppy, DiskExtensions) { Writable = true },
            new MediaSlot("tape", "Program recorder", MediaKind.Tape, TapeExtensions),
        ]);
        _media.Changed += _ => DiskChanged();
    }

    // ---------------------------------------------------------------- firmware choice

    /// <summary>Which OS runs: BeamRacer's (null original) or the user's 10 KB (800) / 16 KB (XL / XE) OS ROM.</summary>
    [NonState] byte[]? _originalOs;
    [NonState] public bool UseBuiltInOs = true;

    /// <summary>Sets the user's original OS ROM (10 KB for the 800, 16 KB for the XL / XE) and BASIC (8 KB), null: none.</summary>
    public void SetOriginals(byte[]? os, byte[]? basic)
    {
        if (os != null && os.Length != (Model == Atari8Model.Atari800 ? 0x2800 : 0x4000))
            throw new InvalidDataException(Model == Atari8Model.Atari800 ? "The 400/800 OS ROM is 10 KB (10240 bytes)" : "The XL/XE OS ROM is 16 KB (16384 bytes)");
        if (basic != null && basic.Length != 0x2000) throw new InvalidDataException("The BASIC ROM is 8 KB (8192 bytes)");
        _originalOs = os;
        _basic = basic;
    }

    /// <summary>Use the original OS when it is set (else the built-in one).</summary>
    [NonState] public bool PreferOriginal;

    void SelectOs()
    {
        UseBuiltInOs = !PreferOriginal || _originalOs == null;
        if (UseBuiltInOs) _os = Atari8Os.Image;
        else if (_originalOs!.Length == 0x2800)
        {
            _os = new byte[0x4000];
            Array.Fill(_os, (byte)0xFF);
            _originalOs.CopyTo(_os, 0x1800); // D800h-FFFFh
        }
        else _os = _originalOs;
    }

    public uint? BiosId => UseBuiltInOs ? BiosIds.BuiltIn : Cartridge.Crc32Of(_originalOs!) is var c && c != 0 ? c : 1;

    /// <summary>The operating system <paramref name="id"/> is here to switch to (the built-in one, or the user's original).</summary>
    public bool CanUseBios(uint id) => id == BiosIds.BuiltIn || _originalOs != null && Cartridge.Crc32Of(_originalOs) == id;

    public bool UseBios(uint id)
    {
        if (!CanUseBios(id)) return false;
        if (id == BiosIds.BuiltIn) { UseBuiltInOs = true; _os = Atari8Os.Image; }
        else { PreferOriginal = true; SelectOs(); }
        return true;
    }

    // ---------------------------------------------------------------- loading

    /// <summary>Loads a file: a disk or tape (with the other images of its set), a binary load file, or a cartridge; powers on.</summary>
    public void Load(string fileName, byte[] data, MediaSet? media = null)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(data);
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        Cart = null;
        _program = null;
        _media.Load(new MediaSet());
        if (media is { Count: > 0 } || DiskExtensions.Contains(ext) && !LooksLikeCart(data) || TapeExtensions.Contains(ext) || AtariCas.LooksLike(data))
        {
            var set = media is { Count: > 0 } ? media : new MediaSet([new MediaImage(Path.GetFileNameWithoutExtension(fileName), fileName, data)]);
            _media.Load(set);
            var first = set[0];
            int slot = AtariCas.LooksLike(first.Data) ? SlotTape : SlotDisk;
            _media.Insert(slot, 0);
            _contentCrc = Cartridge.Crc32Of(first.Data);
        }
        else if (ProgramExtensions.Contains(ext) || AtariXex.LooksLike(data) && !(CartExtensions.Contains(ext) && data.Length is 0x2000 or 0x4000 or 0x8000 or 0x10000 or 0x20000))
        {
            if (AtariXex.Segments(data).Count == 0) throw new InvalidDataException("Not an Atari binary load file");
            _program = data;
            _contentCrc = Cartridge.Crc32Of(data);
        }
        else
        {
            Cart = Atari8Cart.Open(data);
            _contentCrc = Cartridge.Crc32Of(data);
        }
        SelectOs();
        _loaded = true;
        _bootState = null;
        PowerOn();
        using var boot = new MemoryStream();
        SaveStateRaw(boot);
        _bootState = boot.ToArray();
    }

    /// <summary>A "disk" that is really a cartridge dump (some sets name 8 KB cartridges .atx): no disk header, a cartridge size.</summary>
    public static bool LooksLikeCart(byte[] d) => !(d.Length >= 4 && (d[0] == 0x96 && d[1] == 2 || d[0] == 'A' && d[1] == 'T' && d[2] == '8' && d[3] == 'X'))
        && (d.Length is 0x2000 or 0x4000 || Atari8Cart.IsCar(d));

    [NonState] byte[]? _bootState;

    public MediaBay? Media => _media;
    [NonState] AtariDisk? _disk;
    [NonState] List<byte[]>? _tapeRecords;

    void DiskChanged()
    {
        var img = _media.Image(SlotDisk);
        _disk = img == null ? null : AtariDisk.Open(img);
        var tape = _media.Image(SlotTape);
        _tapeRecords = tape == null ? null : AtariCas.Records(tape.Data);
    }

    // ---------------------------------------------------------------- memory

    bool XlLike => Model != Atari8Model.Atari800;
    byte PortB => (byte)(PortBOut | ~PortBDdr);
    bool OsRomOn => !XlLike || (PortB & 1) != 0;
    bool BasicOn => XlLike && _basic != null && (PortB & 2) == 0;
    int XeBank => (PortB >> 2 & 3) * 0x4000;
    bool CpuExt => Model == Atari8Model.Xe && (PortB & 0x10) == 0;
    bool AnticExt => Model == Atari8Model.Xe && (PortB & 0x20) == 0;

    protected override byte ReadBus(int a)
    {
        if (a is >= 0xD000 and < 0xD800) return ReadIo(a);
        return Map(a, CpuExt);
    }

    public override byte PeekBus(int a)
    {
        a &= 0xFFFF;
        if (a is >= 0xD000 and < 0xD800)
            return (a & 0xFF00) switch
            {
                0xD000 => Gtia.Read(a & 0x1F),
                0xD200 => (a & 0x0F) == 0x0A ? (byte)0xFF : Pokey.Read(a & 0x0F),
                0xD300 => PeekPia(a & 3),
                0xD400 => (byte)0xFF,
                _ => (byte)0xFF,
            };
        return Map(a, AnticExt);
    }

    byte Map(int a, bool ext)
    {
        if (a < 0x4000) return Ram[a];
        if (a < 0x8000)
        {
            if (ext) return ExtRam[XeBank + a - 0x4000];
            if (XlLike && a is >= 0x5000 and < 0x5800 && (PortB & 0x80) == 0 && (PortB & 1) != 0) return _os[0x1000 + a - 0x5000];
            return Ram[a];
        }
        if (a < 0xA000)
        {
            if (Cart is { MapsRight: true } c) return c.ReadRight(a);
            return Ram[a];
        }
        if (a < 0xC000)
        {
            if (Cart is { MapsLeft: true } c) return c.ReadLeft(a);
            if (BasicOn) return _basic![a - 0xA000];
            return Ram[a];
        }
        if (a < 0xD000)
        {
            if (!XlLike) return 0xFF;
            return OsRomOn ? _os[a - 0xC000] : Ram[a];
        }
        return OsRomOn ? _os[a - 0xC000] : Ram[a];
    }

    byte ReadIo(int a)
    {
        switch (a & 0xFF00)
        {
            case 0xD000:
                InputRead |= (a & 0x1F) is >= 0x10 and <= 0x13 or 0x1F;
                return Gtia.Read(a & 0x1F);
            case 0xD200:
                if ((a & 0x0F) is 9 or 0x0F) InputRead = true;
                return Pokey.Read(a & 0x0F);
            case 0xD300:
                InputRead = true;
                return PeekPia(a & 3);
            case 0xD400: return ReadAntic(a & 0x0F);
            default: return DataBus;
        }
    }

    byte PeekPia(int r) => r switch
    {
        0 => (Pactl & 4) == 0 ? PortADdr : (byte)(PortAOut & PortADdr | StickPort(0) & ~PortADdr),
        1 => (Pbctl & 4) == 0 ? PortBDdr : XlLike ? PortB : (byte)(PortBOut & PortBDdr | StickPort(2) & ~PortBDdr),
        2 => Pactl,
        _ => Pbctl,
    };

    byte StickPort(int first) => (byte)~(Stick[first] & 0x0F | (Stick[first + 1] & 0x0F) << 4);

    protected override void WriteBus(int a, byte v)
    {
        if (a is >= 0xD000 and < 0xD800)
        {
            switch (a & 0xFF00)
            {
                case 0xD000:
                    WriteGtia(a & 0x1F, v);
                    if ((a & 0x1F) == 0x1F) ConsoleSpeaker(v);
                    return;
                case 0xD200: Pokey.Write(a & 0x0F, v); return;
                case 0xD300: WritePia(a & 3, v); return;
                case 0xD400: WriteAntic(a & 0x0F, v); return;
                case 0xD500: Cart?.WriteControl(a, v); return;
                default: return;
            }
        }
        if (a is >= 0x4000 and < 0x8000 && CpuExt) { ExtRam[XeBank + a - 0x4000] = v; return; }
        if (a is >= 0x8000 and < 0xA000 && Cart is { MapsRight: true }) return;
        if (a is >= 0xA000 and < 0xC000 && (Cart is { MapsLeft: true } || BasicOn)) return;
        if (a >= 0xC000)
        {
            if (!XlLike || OsRomOn) return;
        }
        if (XlLike && a is >= 0x5000 and < 0x5800 && (PortB & 0x80) == 0 && (PortB & 1) != 0) return;
        Ram[a] = v;
    }

    void WritePia(int r, byte v)
    {
        switch (r)
        {
            case 0: if ((Pactl & 4) == 0) PortADdr = v; else PortAOut = v; break;
            case 1: if ((Pbctl & 4) == 0) PortBDdr = v; else PortBOut = v; break;
            case 2: Pactl = (byte)(Pactl & 0xC0 | v & 0x3F); break;
            default: Pbctl = (byte)(Pbctl & 0xC0 | v & 0x3F); break;
        }
    }

    /// <summary>CONSOL bit 3 drives the keyboard speaker (the key click): not mixed into the sound (not built).</summary>
    static void ConsoleSpeaker(byte v) { _ = v; }

    public byte Peek(ushort a) => PeekBus(a);

    // ---------------------------------------------------------------- input

    public InputLayout Input => _layout ??= new InputLayout(
        [
            new InputPort("Joystick 1", JoyButtons, 0, 1),
            new InputPort("Joystick 2", JoyButtons, 1, 1),
        ], FlagsByte, PortInput.FlagReset, PortInput.FlagPower, null, Atari8Keyboard.Keyboard, DeviceSlots, PortPlugs);
    [NonState] InputLayout? _layout;

    /// <summary>The joystick's bits in the NES pad's order so the hosts' pad mapping applies: A / B = fire, Select = SELECT,
    /// Start = START (the console keys most programs wait for), then the directions.</summary>
    static readonly string[] JoyButtons = ["Fire", "Fire 2", "Select", "Start", "Up", "Down", "Left", "Right"];
    public const int FlagsByte = 11;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        _media.Apply(frame);
        Pads[0] = frame[0];
        Pads[1] = frame[1];
        var kb = Atari8Keyboard.Keyboard;
        for (int i = 0; i < KeyFrame.Length; i++) KeyFrame[i] = frame[kb.Offset + i];
        ApplyPorts(frame); // Atari8.Ports.cs: paddles and Trak-Balls
        DeriveInput();
        bool reset = KeyDown(Atari8Keyboard.Reset);
        if (reset && !ResetKey) Reset();
        ResetKey = reset;
    }

    bool KeyDown(int bit) => (KeyFrame[bit >> 3] & 1 << (bit & 7)) != 0;

    void DeriveInput()
    {
        for (int p = 0; p < 2; p++)
        {
            byte pad = Pads[p];
            Stick[p] = (byte)(pad >> 4 & 0x0F);
            Gtia.Trigger[p] = (pad & 3) != 0;
        }
        DerivePorts(); // Atari8.Ports.cs: what a paddle pair or a Trak-Ball puts on the port instead
        int consol = 0;
        if (KeyDown(Atari8Keyboard.Start) || ((Pads[0] | Pads[1]) & 0x08) != 0) consol |= 1;
        if (KeyDown(Atari8Keyboard.Select) || ((Pads[0] | Pads[1]) & 0x04) != 0) consol |= 2;
        if (KeyDown(Atari8Keyboard.Option)) consol |= 4;
        Gtia.ConsoleKeys = (byte)consol;
        // TRIG3 on the XL / XE says whether a cartridge is mapped (1 = present)
        if (XlLike) Gtia.Trigger[3] = Cart == null;
    }

    public uint GetPortButtons(int port) => port is 0 or 1 ? Pads[port] : 0u;

    public void SetPortButtons(int port, uint buttons)
    {
        if (port is not (0 or 1)) return;
        Pads[port] = (byte)buttons;
        DeriveInput();
    }

    /// <summary>POKEY's keyboard scan, once a line: the lowest held key code is latched (once per press: debounce) with
    /// Shift and Control; Break raises its own interrupt.</summary>
    protected override void OnLine()
    {
        TrackballLine(); // Atari8.Ports.cs
        if ((Pokey.Skctl & 2) == 0) { Pokey.KeyHeld = false; Pokey.ShiftHeld = false; HeldKey = -1; return; }
        bool shift = KeyDown(Atari8Keyboard.Shift), ctrl = KeyDown(Atari8Keyboard.Control);
        Pokey.ShiftHeld = shift;
        bool brk = KeyDown(Atari8Keyboard.Break);
        if (brk && !BreakHeld) Pokey.BreakKey();
        BreakHeld = brk;
        int code = -1;
        for (int i = 0; i < 8 && code < 0; i++)
        {
            byte b = KeyFrame[i];
            if (b == 0) continue;
            for (int j = 0; j < 8; j++)
                if ((b & 1 << j) != 0) { code = i * 8 + j; break; }
        }
        if (code < 0) { Pokey.KeyHeld = false; HeldKey = -1; return; }
        if (code != HeldKey)
        {
            InputRead = true;
            Pokey.KeyDown((byte)(code | (shift ? 0x40 : 0) | (ctrl ? 0x80 : 0)));
        }
        HeldKey = code;
    }

    // ---------------------------------------------------------------- running

    public bool IsLoaded => _loaded;
    public uint ContentCrc => _contentCrc;
    public ConsoleSystem System => ConsoleSystem.Atari8Bit;
    public int FrameWidth => Gtia.Width;
    public int FrameHeight => PictureHeight;
    public uint[] FrameBuffer => Video;
    public bool LagFrame => Lag;
    long ICartridgeCore.FrameCount => Frames;
    bool IConsoleCore.Speculating => Speculating;

    bool IConsoleCore.RunFrame()
    {
        if (!_loaded) return false;
        RunFrame();
        Frames++;
        Lag = !InputRead;
        return true;
    }

    protected override bool Trap() => UseBuiltInOs ? OsTrap() : OriginalOsTrap();

    /// <summary>The Reset key / the app's reset: the 800's reset NMI or the XL's reset line, which the OS takes as a warm start.</summary>
    public void Reset()
    {
        Cart?.Reset();
        Cpu.Reset();
    }

    public void PowerOn()
    {
        if (_bootState != null)
        {
            LoadStateRaw(_bootState);
            return;
        }
        Array.Clear(Ram);
        Array.Clear(ExtRam);
        PortAOut = PortADdr = PortBDdr = 0;
        PortBOut = 0xFF;
        Pactl = Pbctl = 0x3C;
        Array.Clear(Stick);
        HeldKey = -1;
        Frames = 0;
        Cart?.Reset();
        PowerOnChips();
        OsPowerOn();
        Cpu.PowerOn();
    }

    public bool CanRunAhead => _loaded;

    // ---------------------------------------------------------------- audio (POKEY's line samples, resampled)

    public int SampleRate { get; set; } = 48000;
    [NonState] float[] _lineSamples = new float[4096];
    [NonState] double _resamplePos;
    [NonState] float _lastSample;

    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        int n = ReadAudio(_lineSamples);
        if (n == 0) return 0;
        double step = (double)AudioSampleRate / SampleRate;
        int o = 0;
        while (o < dest.Length)
        {
            int i = (int)_resamplePos;
            if (i >= n) break;
            double f = _resamplePos - i;
            float a = i == 0 ? _lastSample : _lineSamples[i - 1], b = _lineSamples[i];
            dest[o++] = (float)(a + (b - a) * f);
            _resamplePos += step;
        }
        _resamplePos -= n;
        if (_resamplePos < 0) _resamplePos = 0;
        _lastSample = _lineSamples[n - 1];
        return o;
    }

    public void ClearAudio()
    {
        ReadAudio(_lineSamples);
        _resamplePos = 0;
    }

    // ---------------------------------------------------------------- battery (none)

    byte[]? IConsoleCore.BatteryRam => null;
    public bool HasBattery => false;
    public byte[]? GetBatteryRam() => null;
    public void LoadBatteryRam(ReadOnlySpan<byte> data) { }

    // ---------------------------------------------------------------- save states

    [NonState] static readonly Array[] Excluded = [];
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
        _cartBank = Cart?.Bank ?? 0;
        StateSnapshot.Save(this, body, Excluded);
    }

    int _cartBank;

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        StateSnapshot.Load(this, data, Excluded);
        using (var r = new BinaryReader(new MemoryStream(_mediaState))) _media.ReadState(r);
        if (Cart != null) Cart.Bank = _cartBank;
        DiskChanged();
        _casRecord = _tapeRecords != null && TapeRecord > 0 && TapeRecord <= _tapeRecords.Count ? _tapeRecords[TapeRecord - 1] : null;
        if (!keepAudio) ClearAudio();
    }

    const uint StateMagic = 0x38495441; // "ATI8"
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
        Span<byte> head = stackalloc byte[28];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _contentCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], StateSnapshot.LayoutSignature(this, Excluded));
        BinaryPrimitives.WriteInt32LittleEndian(head[16..], (int)Model);
        BinaryPrimitives.WriteUInt32LittleEndian(head[20..], BiosId ?? 0);
        BinaryPrimitives.WriteInt32LittleEndian(head[24..], Pal ? 1 : 0);
        ms.Write(head);
        using (var br = new global::System.IO.Compression.BrotliStream(ms, global::System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(_stateBody.GetBuffer(), 0, (int)_stateBody.Length);
        return ms.ToArray();
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        if (data.Length < 28 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not an Atari 8-bit save state");
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) != StateVersion) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _contentCrc) throw new InvalidDataException("Save state is for another game");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)) != StateSnapshot.LayoutSignature(this, Excluded)) throw new InvalidDataException("Save state is from another build");
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(16)) != (int)Model) throw new InvalidDataException("Save state is for another computer model");
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(24)) != (Pal ? 1 : 0)) throw new InvalidDataException("Save state is for another video standard");
        // the operating system it was made with is checked here and switched to after the load has gone through: a refused state leaves it alone
        uint bios = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
        if (bios != (BiosId ?? 0) && !CanUseBios(bios)) throw new InvalidDataException($"This state was made with {BiosIds.Describe(System, bios)}, which is not available here");
        byte[] raw = StateSnapshot.InflateBody(data, 28, StateLimit);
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
        foreach (byte b in Ram) B(b);
        B(Cpu.A); B(Cpu.X); B(Cpu.Y); B(Cpu.S); B(Cpu.P); B((byte)Cpu.PC); B((byte)(Cpu.PC >> 8));
        for (int i = 0; i < 8; i++) B((byte)(Cpu.Cycles >> (i * 8)));
        return h;
    }

    IReadOnlyList<MemorySpace> IConsoleCore.Memory => _memory ??=
    [
        new MemorySpace("bus", MemoryKind.Bus, 0x10000, a => PeekBus(a), (a, v) => WriteBus(a & 0xFFFF, v)),
        MemorySpace.OfArray("ram", MemoryKind.WorkRam, Ram, 0, searchable: true),
        MemorySpace.OfArray("achievements", MemoryKind.Achievements, Ram, 0),
    ];
}
