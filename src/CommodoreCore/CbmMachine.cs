using System.Buffers.Binary;
using Mos6502Core;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace CommodoreCore;

/// <summary>Which firmware a Commodore machine runs: Auto = the user's originals when they are set, else BeamRacer's own.</summary>
public enum CbmFirmwareChoice { Auto, BuiltIn, Original }

/// <summary>The user's original ROMs (read from their files, run as black boxes).</summary>
public sealed record CbmRoms(byte[] Kernal, byte[] Basic, byte[] Chargen, byte[]? Drive = null)
{
    /// <summary>The identity of this set for states / netplay (CRC32 over the three computer ROMs).</summary>
    public uint Id => Cartridge.Crc32Of([.. Kernal, .. Basic, .. Chargen]) is var c && c != BiosIds.BuiltIn ? c : 1;
}

/// <summary>
/// What the VIC-20 and the C64 share as BeamRacer cores: loading programs, tapes, disks and cartridges, the firmware choice,
/// the keyboard and joysticks from the input frame, removable media (the disk drive and the datasette) as part of the input,
/// typing commands after power-on (autostart), save states, run-ahead and the memory spaces.
/// </summary>
public abstract partial class CbmMachine : ICartridgeCore, IBiosCore, IMediaCore, ICbmFirmwareHost
{
    public const int SlotDisk = 0, SlotTape = 1;
    public static readonly string[] DiskExtensions = [".d64", ".g64", ".nib", ".d71", ".d81"];
    public static readonly string[] TapeExtensions = [".tap", ".t64"];

    /// <summary>BeamRacer's own KERNAL and BASIC (their state is part of the machine's).</summary>
    protected readonly CbmFirmware BuiltIn;
    [NonState] protected CbmRoms? Originals;
    [NonState] public CbmFirmwareChoice FirmwareChoice = CbmFirmwareChoice.Auto;
    [NonState] protected bool UseBuiltIn = true;
    [NonState] readonly MediaBay _media;
    [NonState] uint _contentCrc;
    [NonState] bool _loaded;
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemorySpace[]? _memory;
    [NonState] protected string ContentName = "";

    public Mos6502 Cpu { get; }
    public readonly byte[] Ram = new byte[0x10000];
    /// <summary>The joysticks: bit 0 up, 1 down, 2 left, 3 right, 4 fire (1 = pressed).</summary>
    public readonly byte[] Joy = new byte[2];
    /// <summary>The keyboard matrix from the input: byte d = the sense lines key presses connect to drive line d.</summary>
    public readonly byte[] Keys = new byte[8];
    public bool RestoreKey, ShiftLockKey;
    public long Frames;
    public bool Lag;
    protected bool InputRead;
    public readonly Datasette Tape = new();
    /// <summary>Text the machine types once its firmware waits for input (autostart).</summary>
    [StateSized] byte[] _autoType = [];
    int _autoPos, _autoWait;
    [NonState] public bool DiscardOutput;
    /// <summary>A debugging hook run before every CPU instruction (NesTest cbmprobe's trace); null in normal use.</summary>
    [NonState] public Action<CbmMachine>? BeforeInstruction;

    protected CbmMachine(CbmKind kind)
    {
        Kind = kind;
        Cpu = new Mos6502(new NullBus());
        _media = new MediaBay(
        [
            new MediaSlot("disk8", "Disk drive 8", MediaKind.Floppy, DiskExtensions) { Writable = true },
            new MediaSlot("tape", "Datasette", MediaKind.Tape, TapeExtensions),
        ]);
        _media.Changed += OnMediaChanged;
        BuiltIn = new CbmFirmware(kind);
        BuiltIn.Attach(this);
    }

    sealed class NullBus : IMos6502Bus { public byte Read(ushort a) => 0; public void Write(ushort a, byte v) { } }

    // ------------------------------------------------------------------ the machine's side (implemented by VIC-20 / C64)

    public CbmKind Kind { get; }
    public abstract ConsoleSystem System { get; }
    public abstract bool Pal { get; }
    public abstract double FrameRate { get; }
    /// <summary>The video chip's picture (its own size, set by its border mode).</summary>
    protected abstract (uint[] Pixels, int Width, int Height) ChipFrame { get; }
    /// <summary>The picture the apps show: the chip's, at most 240 lines (the middle ones: the borders' extra lines are cut), so
    /// it fits the apps' 240-line picture as the other consoles do.</summary>
    public int FrameWidth => _outW;
    public int FrameHeight => _outH;
    public uint[] FrameBuffer => _out;
    [NonState] uint[] _out = new uint[512 * 240];
    [NonState] int _outW = 320, _outH = 200;
    public const int MaxLines = 240;

    /// <summary>Lines cut from the top of the chip's picture to make <see cref="FrameBuffer"/> (the viewers' frame position).</summary>
    protected int FrameTopCut { get { var (_, _, h) = ChipFrame; return (h - Math.Min(h, MaxLines)) / 2; } }

    void PresentFrame()
    {
        var (px, w, h) = ChipFrame;
        if (w <= 0 || h <= 0 || px.Length < w * h) return;
        int oh = Math.Min(h, MaxLines), top = (h - oh) / 2;
        if (_out.Length < w * oh) _out = new uint[w * oh];
        Array.Copy(px, top * w, _out, 0, w * oh);
        _outW = w; _outH = oh;
    }
    public abstract InputKeyboard Keyboard { get; }
    public abstract (ushort BasicStart, ushort BasicEnd, byte ScreenPage) Memory { get; }
    public abstract byte Read(ushort address);
    public abstract void Write(ushort address, byte value);
    public byte RamPeek(ushort address) => Ram[address];
    public virtual void RamPoke(ushort address, byte value) => Ram[address] = value;
    public abstract void InitIo();
    public abstract void InitVideo();
    public abstract void StartIrqTimer();
    /// <summary>The CPU-view read without side effects (debuggers, RAM search).</summary>
    public abstract byte Peek(ushort address);
    /// <summary>Runs the machine until the video chip finished a frame.</summary>
    protected abstract void RunUntilFrame();
    /// <summary>Power-on of the chips (RAM pattern, registers) for the current content.</summary>
    protected abstract void PowerOnChips();
    /// <summary>Points the ROM fields at the firmware UseBuiltIn names (power-on and every UseBios).</summary>
    protected abstract void SelectRoms();
    protected abstract void ResetChips();
    /// <summary>Applies the machine's own part of a frame (joysticks to ports, paddles).</summary>
    protected virtual void ApplyMachineInput(in InputFrame frame) { }
    public abstract int SampleRate { get; set; }
    public abstract int ReadSamples(float[] dest);
    public abstract void ClearAudio();
    /// <summary>A cartridge or program the machine loads itself (by extension); false when it is not its content.</summary>
    protected abstract bool LoadContent(string fileName, byte[] data, List<(string Name, byte[] Data)> others);
    /// <summary>The KERNAL ROM is visible at the CPU's PC (the built-in firmware's routines run there).</summary>
    protected abstract bool KernalVisible(ushort pc);

    // ------------------------------------------------------------------ loading

    /// <summary>Loads a file (or the files of one zip: a multi-chip VIC-20 cartridge) and powers on. Disks and tapes go into the
    /// drive / datasette with the other images of their set; programs are put into memory and RUN; cartridges are plugged in.</summary>
    public void Load(string fileName, byte[] data, List<(string Name, byte[] Data)>? others = null, MediaSet? media = null)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(data);
        others ??= [];
        _contentCrc = Cartridge.Crc32Of(media is { Count: > 0 } ms ? ms[0].Data : data);
        ContentName = Path.GetFileNameWithoutExtension(fileName);
        _autoType = [];
        _autoPos = 0;
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        _pendingProgram = null;
        _media.Load(new MediaSet());
        Tape.Insert(null);
        if (DiskExtensions.Contains(ext) || TapeExtensions.Contains(ext) && ext != ".t64" || media != null)
        {
            var set = media ?? new MediaSet([new MediaImage(Path.GetFileNameWithoutExtension(fileName), fileName, data)]);
            _media.Load(set);
            int slot = TapeExtensions.Contains(ext) ? SlotTape : SlotDisk;
            if (set.Count > 0) _media.Insert(slot, 0);
            // the C64's disk games want ",8,1" (load where the file says); the VIC-20's programs move with its memory expansion, so
            // they load relocated to the start of BASIC
            AutoType(slot == SlotTape ? "LOAD\rRUN\r" : Kind == CbmKind.C64 ? "LOAD\"*\",8,1\rRUN\r" : "LOAD\"*\",8\rRUN\r");
            LoadContent(fileName, [], others);
        }
        else if (ext == ".t64" || ext is ".prg" or ".p00")
        {
            _pendingProgram = ext == ".t64" ? T64.Read(data)[0] : CbmProgram.FromPrg(ContentName, data);
            LoadContent(fileName, data, others);
        }
        else if (!LoadContent(fileName, data, others))
            throw new InvalidDataException("Not a program, tape, disk or cartridge this machine can use");
        _loaded = true;
        SelectFirmware();
        _bootState = null;
        _bootProgram = _pendingProgram;
        PowerOn();
        using var boot = new MemoryStream();
        SaveStateRaw(boot);
        _bootState = boot.ToArray();
    }

    // the machine as it powered on with this content (a power cycle goes back to it: the same autostart, RAM pattern and chips
    // whatever ran before, so a movie from power on replays on any machine with the same content)
    [NonState] byte[]? _bootState;
    [NonState] CbmProgram? _bootProgram;

    [NonState] CbmProgram? _pendingProgram;

    /// <summary>Types text once the firmware waits for input ("\r" = RETURN).</summary>
    public void AutoType(string text)
    {
        _autoType = Petscii.FromText(text.Replace("\r", "\n", StringComparison.Ordinal));
        _autoPos = 0;
        _autoWait = 0;
    }

    void SelectFirmware()
    {
        UseBuiltIn = FirmwareChoice == CbmFirmwareChoice.BuiltIn || Originals == null;
        if (FirmwareChoice == CbmFirmwareChoice.Original && Originals == null)
            throw new InvalidDataException("The original KERNAL, BASIC and character ROMs are not set (Emulation > Commodore > Firmware)");
    }

    /// <summary>Sets the user's original ROMs (null: none).</summary>
    public void SetOriginals(CbmRoms? roms) => Originals = roms;

    // the frame-level autostart: when the editor waits for a key (blink on, buffer empty), the next characters go into the
    // keyboard buffer at 0277h (C6h = count), ten at most, as the documented buffer holds; the program is put into memory first
    void AutoStartStep()
    {
        if (_autoPos >= _autoType.Length && _pendingProgram == null) return;
        bool waiting = Ram[0xCC] == 0 && Ram[0xC6] == 0;
        if (!waiting) { _autoWait = 0; return; }
        if (++_autoWait < 3) return; // the editor settles for a few frames
        _autoWait = 0;
        if (_pendingProgram is { } p)
        {
            _pendingProgram = null;
            var (start, _, _) = Memory;
            int at = p.LoadAddress;
            for (int i = 0; i < p.Data.Length && at + i < 0x10000; i++) RamPoke((ushort)(at + i), p.Data[i]);
            int end = Math.Min(0xFFFF, at + p.Data.Length);
            Ram[0xAE] = (byte)end; Ram[0xAF] = (byte)(end >> 8);
            if (at == start || at == 0x0801 || at == 0x1001 || at == 0x1201 || at == 0x0401)
            {
                Ram[0x2D] = (byte)end; Ram[0x2E] = (byte)(end >> 8);
                Ram[0x2F] = (byte)end; Ram[0x30] = (byte)(end >> 8);
                Ram[0x31] = (byte)end; Ram[0x32] = (byte)(end >> 8);
                AutoType("RUN\r");
            }
            else AutoType("SYS" + at.ToString(global::System.Globalization.CultureInfo.InvariantCulture) + "\r");
            return;
        }
        int n = 0;
        while (_autoPos < _autoType.Length && n < 10)
        {
            byte ch = _autoType[_autoPos++];
            Ram[0x0277 + n++] = ch == 10 ? (byte)13 : ch;
            if (ch == 10) break; // one line at a time: the next waits for the editor again
        }
        Ram[0xC6] = (byte)n;
    }

    // ------------------------------------------------------------------ media

    public MediaBay? Media => _media;

    void OnMediaChanged(int slot)
    {
        if (slot == SlotTape)
        {
            var img = _media.Image(SlotTape);
            if (img == null) { Tape.Insert(null); return; }
            if (TapImage.IsTap(img.Data)) Tape.Insert(new TapImage(img.Data));
            else Tape.Insert(null); // a .t64 is read by the firmware's LOAD
        }
        else DiskChanged();
    }

    /// <summary>Writes what the drive holds (the track under the true 1541's head) into the disk image, before the overlay is saved.</summary>
    public virtual void FlushMedia() { }

    /// <summary>The disk in drive 8 changed (the drive re-reads it).</summary>
    // a machine with a true 1541 (the originals and a drive ROM) says so: its state holds the drive, so the setting is named on a refusal
    protected virtual bool HasTrueDrive => false;
    protected virtual void DiskChanged() { }

    // ------------------------------------------------------------------ the firmware host's file access

    public virtual CbmProgram? LoadFile(int device, string name, out int error)
    {
        error = 0;
        if (device == 1)
        {
            var img = _media.Image(SlotTape);
            if (img == null) { error = 5; return null; }
            if (T64.IsT64(img.Data))
            {
                List<CbmProgram> files;
                try { files = T64.Read(img.Data); }
                catch (InvalidDataException) { error = 4; return null; }
                var f = files.FirstOrDefault(x => name.Length == 0 || Petscii.Matches(x.Name, name));
                if (f == null) error = 4;
                return f;
            }
            var r = CbmTapeDecoder.LoadProgram(Tape.Pulses, Tape.Position, name);
            if (r == null) { error = 4; return null; }
            Tape.Seek(r.Value.End);
            return r.Value.Program;
        }
        if (device == 8) return DiskLoad(name, out error);
        error = 5;
        return null;
    }

    public virtual int SaveFile(int device, string name, ushort start, byte[] data) => device == 8 ? DiskSave(name, start, data) : 5;
    public virtual byte[]? Directory(int device) => device == 8 ? DiskDirectory() : null;
    public virtual string DriveStatus(int device) => device == 8 ? DiskStatus() : "74,DRIVE NOT READY,00,00";
    public virtual void DriveCommand(int device, string command) { if (device == 8) DiskCommand(command); }

    protected virtual CbmProgram? DiskLoad(string name, out int error) { error = 5; return null; }
    protected virtual int DiskSave(string name, ushort start, byte[] data) => 5;
    protected virtual byte[]? DiskDirectory() => null;
    protected virtual string DiskStatus() => "74,DRIVE NOT READY,00,00";
    protected virtual void DiskCommand(string command) { }

    // ------------------------------------------------------------------ IConsoleCore

    public bool IsLoaded => _loaded;
    public uint ContentCrc => _contentCrc;
    public string RegionName => Pal ? "PAL" : "NTSC";
    public int AudioChannels => 1;
    public bool LagFrame => Lag;
    long ICartridgeCore.FrameCount => Frames;
    public long FrameCount => Frames;

    public InputLayout Input => _layout ??= BuildLayout();
    [NonState] InputLayout? _layout;

    InputLayout BuildLayout() => new(
        [
            new InputPort("Joystick (port 2)", JoyButtons, 0, 1),
            new InputPort("Joystick (port 1)", JoyButtons, 1, 1),
        ], FlagsByte, PortInput.FlagReset, PortInput.FlagPower, null, Keyboard, LayoutSlots, LayoutPlugs);

    /// <summary>The machine's mice and other devices in the frame (the C64's 1351), and the ports' choices.</summary>
    protected virtual IReadOnlyList<InputDeviceSlot>? LayoutSlots => null;
    /// <inheritdoc cref="LayoutSlots"/>
    protected virtual IReadOnlyList<InputPlug>? LayoutPlugs => null;

    /// <summary>The joystick's frame bits, in the NES pad's order so the hosts' pad mapping applies: A = fire, B = fire, Select
    /// = SPACE, Start = RETURN (the keys most programs wait for), then the directions.</summary>
    static readonly string[] JoyButtons = ["Fire", "Fire 2", "Space", "Return", "Up", "Down", "Left", "Right"];
    public const int FlagsByte = 11;
    /// <summary>The joystick that player 1 holds is in port 2 (most C64 games read port 2); swapped: in port 1.</summary>
    [NonState] public bool SwapJoysticks;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[FlagsByte];
        if ((flags & PortInput.FlagPower) != 0) PowerOn();
        else if ((flags & PortInput.FlagReset) != 0) Reset();
        _media.Apply(frame);
        Pads[0] = frame[0]; Pads[1] = frame[1];
        var kb = Keyboard;
        for (int d = 0; d < 8; d++) KeyFrame[d] = frame[kb.Offset + d];
        ShiftLockKey = kb.IsDown(frame, CbmKeyboard.ShiftLock);
        DeriveInput();
        bool restore = kb.IsDown(frame, CbmKeyboard.Restore);
        if (restore && !RestoreKey) RestorePressed();
        RestoreKey = restore;
        ApplyMachineInput(frame);
    }

    /// <summary>The frame's pad and keyboard bytes as they came (rewind replays the pads alone through SetPortButtons).</summary>
    public readonly byte[] Pads = new byte[2], KeyFrame = new byte[8];

    // the joysticks and the matrix from the raw bytes
    void DeriveInput()
    {
        byte a = Pads[0], b = Pads[1];
        if (SwapJoysticks) (a, b) = (b, a);
        Joy[1] = JoyBits(a); // port 2
        Joy[0] = JoyBits(b); // port 1
        KeyFrame.CopyTo(Keys, 0);
        // the pad's Select / Start press SPACE / RETURN
        if (((a | b) & 0x04) != 0) Press("Space");
        if (((a | b) & 0x08) != 0) Press("Return");
        if (ShiftLockKey) Press("LeftShift");
    }

    void Press(string key)
    {
        if (Keyboard.Find(key) is { } k) Keys[k.Bit >> 3] |= (byte)(1 << (k.Bit & 7));
    }

    static byte JoyBits(byte pad) => (byte)(((pad >> 4) & 0x0F) | ((pad & 0x03) != 0 ? 0x10 : 0));

    protected virtual void RestorePressed() { }

    public uint GetPortButtons(int port) => port is 0 or 1 ? Pads[port] : 0u;
    public void SetPortButtons(int port, uint buttons)
    {
        if (port is not (0 or 1)) return;
        Pads[port] = (byte)buttons;
        DeriveInput();
    }

    public bool RunFrame()
    {
        if (!_loaded) return false;
        InputRead = false;
        AutoStartStep();
        RunUntilFrame();
        PresentFrame();
        Frames++;
        Lag = !InputRead;
        return true;
    }

    /// <summary>One CPU instruction, the built-in firmware's routines included (the machines' frame loops call this).</summary>
    protected void StepCpu()
    {
        if (UseBuiltIn && KernalVisible(Cpu.PC))
        {
            int guard = 0;
            while (KernalVisible(Cpu.PC) && BuiltIn.TryTrap(Cpu.PC) && ++guard < 8) { }
        }
        BeforeInstruction?.Invoke(this);
        Cpu.Step();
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
            _pendingProgram = _bootProgram;
            PresentFrame();
            return;
        }
        Array.Fill(Ram, (byte)0);
        // the RAM chips power on in a pattern of 64-byte runs of 00h and FFh (documented for the C64); programs rarely rely on it
        for (int i = 0; i < Ram.Length; i += 128) Array.Fill(Ram, (byte)0xFF, i + 64, 64);
        Keys.AsSpan().Clear();
        Frames = 0;
        PowerOnChips();
        Cpu.PowerOn();
        PresentFrame();
    }

    public bool CanRunAhead => _loaded;
    public bool Speculating => _specDepth > 0;

    public void BeginSpeculation()
    {
        if (_specDepth++ > 0) return;
        _specDiscard = DiscardOutput;
        DiscardOutput = true;
        DiscardChanged();
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        DiscardOutput = _specDiscard;
        DiscardChanged();
    }

    protected virtual void DiscardChanged() { }

    // ------------------------------------------------------------------ save states

    static readonly Array[] Excluded = [];

    /// <summary>The media bay's state (what is inserted, the images' written sectors), carried in the snapshot.</summary>
    [StateSized] byte[] _mediaState = [];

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
        AfterStateLoad();
        if (!keepAudio) ClearAudio();
    }

    /// <summary>Tables a state load does not restore (memory maps), and the tape's pulses for the mounted tape.</summary>
    protected virtual void AfterStateLoad()
    {
        var img = _media.Image(SlotTape);
        int pos = Tape.Position, rem = Tape.Remaining;
        bool motor = Tape.Motor;
        Tape.Insert(img != null && TapImage.IsTap(img.Data) ? new TapImage(img.Data) : null, pos);
        Tape.Remaining = rem;
        Tape.Motor = motor;
    }

    const uint StateMagic = 0x4D424D43; // "CMBM"
    /// <summary>2: the named format (NesCore's StateFormat.cs), which later builds load by field name. 1: the raw format, which
    /// carried only a hash of its layout; it loads through the layouts of the builds that wrote it (Resources/state-layouts.txt.gz,
    /// recovered from the git history by scripts/state-layouts.sh).</summary>
    const int StateVersion = 2;
    const string EarlierLayouts = "CommodoreCore.state-layouts.txt.gz";
    const string DriveType = "CommodoreCore.Drive1541";
    const int FixedState = 8 << 20; // the console's own state (a few hundred KB); the media's overlays are added to it
    /// <summary>The most a state body may inflate to: the console's own state and the media's overlays at worst. A Brotli bomb is small and is refused here.</summary>
    int StateLimit => (int)global::System.Math.Min(int.MaxValue / 2, FixedState + _media.MaxStateBytes);

    /// <summary>A save-state file: header (magic, version, content CRC, this build's layout signature, machine, firmware) then
    /// the Brotli-compressed named state.</summary>
    public byte[] SaveState()
    {
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        using (var ms = new MemoryStream())
        {
            using (var w = new BinaryWriter(ms, global::System.Text.Encoding.UTF8, true)) _media.WriteState(w);
            _mediaState = ms.ToArray();
        }
        byte[] body = StateSnapshot.SaveNamed(this, Excluded, out uint signature);
        if (body.Length > StateLimit) throw new InvalidOperationException("The state is larger than it can be loaded: the media are larger than a state allows");
        using var file = new MemoryStream();
        Span<byte> head = stackalloc byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _contentCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], signature);
        BinaryPrimitives.WriteInt32LittleEndian(head[16..], (int)System);
        BinaryPrimitives.WriteUInt32LittleEndian(head[20..], BiosId ?? 0);
        file.Write(head);
        using (var br = new global::System.IO.Compression.BrotliStream(file, global::System.IO.Compression.CompressionLevel.Fastest, true))
            br.Write(body);
        return file.ToArray();
    }

    /// <summary>Loads a file from <see cref="SaveState"/> of this or an earlier build: values are matched by field name, a field
    /// this build no longer has is skipped and one the state lacks gets its power-on value. A state of a later build loads the
    /// same way; one with a later format version is refused. Throws <see cref="InvalidDataException"/> for another program or
    /// machine, a 1541 drive the state was not made with (or without), firmware that is not here, a later format or a damaged
    /// file (the console is then unchanged).</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_loaded) throw new InvalidOperationException("Nothing loaded");
        if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != StateMagic) throw new InvalidDataException("Not a Commodore save state");
        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (version > StateVersion) throw new InvalidDataException("This save state was made by a newer version of the emulator");
        if (version < 1) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != _contentCrc) throw new InvalidDataException("Save state is for another game");
        uint signature = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(16)) != (int)System) throw new InvalidDataException("Save state is for another machine");
        byte[] raw = StateSnapshot.InflateBody(data, 24, StateLimit);
        // the whole file is parsed before the console changes
        var state = StateSnapshot.ReadFile(version, raw, signature, this, EarlierLayouts);
        // the drive first: where the firmware choice is the cause, the message names the 1541 and the setting
        if (state.Holds(DriveType) != HasTrueDrive) throw DriveMismatch();
        // the firmware it was made with is checked here and switched to after the load has gone through: a refused state leaves it alone
        uint bios = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
        if (bios != (BiosId ?? 0) && !CanUseBios(bios)) throw new InvalidDataException($"This state was made with {BiosIds.Describe(System, bios)}, which is not available here");
        var undo = new MemoryStream();
        SaveStateRaw(undo);
        try
        {
            state.Apply(this, PowerOn);
            using (var r = new BinaryReader(new MemoryStream(_mediaState))) _media.ReadState(r);
            AfterStateLoad();
        }
        catch (Exception e) // any failure (also OOM, NullReference) restores the undo copy first
        {
            LoadStateRaw(undo.ToArray());
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        StateSnapshot.NamedLoadSucceeded();
        if (bios != (BiosId ?? 0)) UseBios(bios);
        ClearAudio();
    }

    InvalidDataException DriveMismatch() => new(HasTrueDrive
        ? "Save state does not match this machine: the 1541 drive is on here (the original firmware with a 1541 ROM runs it), and the state was made without one. Set the Firmware setting to the one the state was made with"
        : "Save state does not match this machine: the 1541 drive is off here (the built-in firmware is in use, or no 1541 ROM is set), and the state was made with one. Set the Firmware setting to the one the state was made with, and import the 1541 drive ROM if none is set (desktop: Firmware, Set 1541 drive ROM; Android: Import 1541 drive ROM)");

    public virtual uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        foreach (byte b in Ram) B(b);
        B(Cpu.A); B(Cpu.X); B(Cpu.Y); B(Cpu.S); B(Cpu.P); B((byte)Cpu.PC); B((byte)(Cpu.PC >> 8));
        for (int i = 0; i < 8; i++) B((byte)(Cpu.Cycles >> (i * 8)));
        return h;
    }

    // ------------------------------------------------------------------ battery (none) and BIOS identity

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1033", Justification = "no battery on either machine; GetBatteryRam is the visible form")]
    byte[]? IConsoleCore.BatteryRam => null;
    public bool HasBattery => false;
    public byte[]? GetBatteryRam() => null;
    public void LoadBatteryRam(ReadOnlySpan<byte> data) { }

    public uint? BiosId => UseBuiltIn ? BiosIds.BuiltIn : Originals?.Id;

    /// <summary>The firmware <paramref name="id"/> is here to switch to (the built-in one, or the user's originals).</summary>
    public bool CanUseBios(uint id) => id == BiosIds.BuiltIn || Originals != null && Originals.Id == id;

    public bool UseBios(uint id)
    {
        if (!CanUseBios(id)) return false;
        UseBuiltIn = id == BiosIds.BuiltIn;
        SelectRoms(); // the KERNAL the CPU traps over and the ROM the bus reads come from the same firmware
        return true;
    }

    // ------------------------------------------------------------------ memory spaces

    IReadOnlyList<MemorySpace> IConsoleCore.Memory => _memory ??=
    [
        new MemorySpace("bus", MemoryKind.Bus, 0x10000, a => Peek((ushort)a), (a, v) => Write((ushort)a, v)),
        MemorySpace.OfArray("ram", MemoryKind.WorkRam, Ram, 0, searchable: true),
        MemorySpace.OfArray("achievements", MemoryKind.Achievements, Ram, 0),
    ];
}
