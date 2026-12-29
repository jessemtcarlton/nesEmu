using System.Globalization;
using System.Text.RegularExpressions;
using Mos6502Core;
using NesCore;
using NesCore.Systems;

namespace CommodoreCore;

/// <summary>The VIC-20's RAM expansions: none, 3K at 0400h, and 8K blocks at 2000h (BLK1), 4000h (BLK2), 6000h (BLK3) and
/// A000h (BLK5, normally the cartridge's).</summary>
[Flags]
public enum Vic20Memory
{
    None = 0,
    Ram3K = 1,
    Blk1 = 2,
    Blk2 = 4,
    Blk3 = 8,
    Blk5 = 16,
    Ram8K = Blk1,
    Ram16K = Blk1 | Blk2,
    Ram24K = Blk1 | Blk2 | Blk3,
    Ram32K = Blk1 | Blk2 | Blk3 | Blk5,
}

/// <summary>
/// The Commodore VIC-20: the 6502, 5 KB of RAM (1 KB at 0000h, 4 KB at 1000h) and the expansions, the VIC 6560 / 6561 (video and
/// sound), the 1 K x 4 colour RAM, two VIA 6522s (VIA 1 at 9110h: joystick, serial bus inputs and ATN, RESTORE, the cassette
/// sense and motor, its interrupt to the NMI; VIA 2 at 9120h: the keyboard matrix, the joystick's right, the cassette read line,
/// the serial clock and data outputs, its interrupt to the IRQ), cartridges as ROM in the expansion blocks, the datasette and a
/// disk drive on the serial bus. Memory map and wiring: the VIC-20 Programmer's Reference Guide.
/// </summary>
public sealed partial class Vic20 : CbmMachine, IMos6502Bus, IVicBus
{
    public readonly Vic6560 Vic;
    public readonly Via6522 Via1 = new(), Via2 = new();
    public readonly byte[] ColorRam = new byte[0x400];
    public readonly IecBus Iec = new();
    public readonly VirtualDrive Drive8 = new(8);
    public Drive1541? TrueDrive;
    /// <summary>The true drive's 6502 for Lua (CbmMachine.Scripting.cs) while it is on.</summary>
    protected override Drive1541? ScriptDrive => UseTrueDrive ? TrueDrive : null;
    [NonState] readonly bool _pal;
    [NonState] byte[] _kernal = [], _basic = [], _chargen = [];
    [NonState] byte[]? _driveRom;
    [NonState] public bool UseTrueDrive = true;
    /// <summary>The cartridge ROM by 8 KB block (index = address >> 13), null where none.</summary>
    [NonState] readonly byte[]?[] _rom = new byte[]?[8];
    /// <summary>The expansion asked for (Auto picks one for the program / cartridge).</summary>
    [NonState] public Vic20Memory? MemoryOverride;
    [NonState] Vic20Memory _autoMemory;
    public Vic20Memory Expansion;
    double _driveFrac;
    long _driveSynced;
    bool _restoreLevel;

    public Vic20(bool pal = false) : base(CbmKind.Vic20)
    {
        _pal = pal;
        Vic = new Vic6560(pal ? VicModel.Pal6561 : VicModel.Ntsc6560) { Bus = this };
        Cpu.Attach(this);
        Drive8.Attach(Iec);
    }

    public override ConsoleSystem System => ConsoleSystem.Vic20;
    public override bool Pal => _pal;
    public double ClockHz => Vic.ClockHz;
    public override double FrameRate => (double)Vic.ClockHz / (Vic.CyclesPerLine * Vic.LinesPerFrame);
    protected override (uint[] Pixels, int Width, int Height) ChipFrame => (Vic.FrameBuffer, Vic.FrameWidth, Vic.FrameHeight);
    public override InputKeyboard Keyboard => CbmKeyboard.Vic20;
    public VicBorder Border { get => Vic.Border; set => Vic.Border = value; }
    public override int SampleRate { get => Vic.SampleRate; set => Vic.SampleRate = value; }
    public override int ReadSamples(float[] dest) => Vic.ReadSamples(dest);
    public override void ClearAudio() => Vic.ClearAudio();

    public void SetDriveRom(byte[]? rom) => _driveRom = rom is { Length: 0x4000 } ? rom : null;

    public override (ushort BasicStart, ushort BasicEnd, byte ScreenPage) Memory
    {
        get
        {
            // the documented layouts: unexpanded 1001h-1DFFh, screen 1E00h; +3K 0401h; +8K or more 1201h, screen 1000h
            if ((Expansion & Vic20Memory.Blk1) != 0)
            {
                int top = 0x4000;
                if ((Expansion & Vic20Memory.Blk2) != 0) top = 0x6000;
                if ((Expansion & (Vic20Memory.Blk2 | Vic20Memory.Blk3)) == (Vic20Memory.Blk2 | Vic20Memory.Blk3)) top = 0x8000;
                return (0x1201, (ushort)top, 0x10);
            }
            return ((Expansion & Vic20Memory.Ram3K) != 0 ? (ushort)0x0401 : (ushort)0x1001, 0x1E00, 0x1E);
        }
    }

    // ------------------------------------------------------------------ content

    [GeneratedRegex(@"\(SYS (\d+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex SysTag();

    [GeneratedRegex(@"\$([0-9A-Fa-f]{4})")]
    private static partial Regex AddressTag();

    protected override bool LoadContent(string fileName, byte[] data, List<(string Name, byte[] Data)> others)
    {
        Array.Clear(_rom);
        _autoMemory = Vic20Memory.None;
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (data.Length == 0) { _autoMemory = Vic20Memory.Ram24K; return true; } // disk / tape: most programs want the memory
        if (ext is ".prg" or ".p00" or ".t64")
        {
            var p = ext == ".t64" ? T64.Read(data)[0] : CbmProgram.FromPrg("", data);
            _autoMemory = p.LoadAddress switch
            {
                0x0401 => Vic20Memory.Ram3K,
                0x1201 => Vic20Memory.Ram24K,
                >= 0x2000 and < 0x8000 => Vic20Memory.Ram24K,
                >= 0xA000 and < 0xC000 => Vic20Memory.Blk5,
                _ => Vic20Memory.None,
            };
            return true;
        }
        bool any = false;
        if (CrtFile.IsCrt(data))
        {
            var crt = new CrtFile(data);
            if (!crt.Vic20) throw new InvalidDataException("This is a C64 cartridge");
            foreach (var c in crt.Chips) PutRom(c.Address, c.Data);
            any = true;
        }
        else
        {
            foreach (var (name, bytes) in others.Prepend((fileName, data)))
                if (RomAddress(name, bytes) is int at) { PutRom(at, bytes); any = true; }
        }
        if (!any) return false;
        // a program that starts with SYS (named "(SYS n)") instead of an autostart header
        if (SysTag().Match(fileName) is { Success: true } m) AutoType("SYS" + m.Groups[1].Value + "\r");
        return true;
    }

    /// <summary>The address a raw cartridge file goes to: by its extension (.20, .40, .60, .70, .a0, .b0 = the high byte) or a
    /// "$A000" in its name; a lone 8 KB / 4 KB .bin / .rom goes to A000h.</summary>
    static int? RomAddress(string name, byte[] data)
    {
        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext.Length == 3 && int.TryParse(ext.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hi) && hi is >= 0x20 and <= 0xB0)
            return hi << 8;
        if (AddressTag().Match(name) is { Success: true } m) return int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if (ext is ".bin" or ".rom" or ".crt" && data.Length is 0x1000 or 0x2000 or 0x4000) return 0xA000;
        return null;
    }

    void PutRom(int at, byte[] data)
    {
        // a ROM with its two-byte load address first (some dumps): drop it
        if (data.Length % 0x1000 == 2) { at = data[0] | data[1] << 8; data = data[2..]; }
        // a 16 KB dump of a cartridge with two 8 KB chips: the first at its address, the second at A000h (the set names it by the
        // first, e.g. ".60" = 6000h + A000h); told by the second half's autostart signature or a first chip that would run into
        // the I/O area
        if (data.Length == 0x4000 && at < 0xA000 && (at + 0x4000 > 0x8000 || IsAutostart(data.AsSpan(0x2000))))
        {
            PutRom(at, data[..0x2000]);
            PutRom(0xA000, data[0x2000..]);
            return;
        }
        for (int off = 0; off < data.Length; off += 0x2000)
        {
            int a = at + off;
            int blk = a >> 13;
            if (blk >= 8) break;
            var b = _rom[blk] ??= Filled();
            int n = Math.Min(0x2000 - (a & 0x1FFF), data.Length - off);
            Array.Copy(data, off, b, a & 0x1FFF, n);
            // a 4 KB ROM appears twice in its 8 KB block (A12 not decoded)
            if (n == 0x1000 && data.Length == 0x1000) Array.Copy(data, 0, b, (a & 0x1FFF) ^ 0x1000, 0x1000);
        }
    }

    // "A0CBM" at offset 4 (A004h): the KERNAL's cartridge autostart check
    static bool IsAutostart(ReadOnlySpan<byte> rom) => rom.Length >= 9 && rom[4] == 0x41 && rom[5] == 0x30 && rom[6] == 0xC3 && rom[7] == 0xC2 && rom[8] == 0xCD;

    static byte[] Filled() { var b = new byte[0x2000]; Array.Fill(b, (byte)0xFF); return b; }

    protected override void SelectRoms()
    {
        if (UseBuiltIn) { _kernal = BuiltIn.Kernal; _basic = BuiltIn.Basic; _chargen = CbmFont.Rom; }
        else { _kernal = Originals!.Kernal; _basic = Originals.Basic; _chargen = Originals.Chargen; }
    }

    protected override void PowerOnChips()
    {
        SelectRoms();
        Expansion = MemoryOverride ?? _autoMemory;
        // a cartridge in a block takes it from the RAM
        for (int b = 1; b < 6; b++) if (_rom[b] != null) Expansion &= ~BlockFlag(b);
        Array.Clear(ColorRam);
        TrueDrive = !UseBuiltIn && UseTrueDrive && (_driveRom ?? Originals?.Drive) is { Length: 0x4000 } dr ? new Drive1541(dr) : null;
        TrueDrive?.Attach(Iec);
        TrueDrive?.PowerOn();
        DiskChanged();
        ResetChips();
    }

    static Vic20Memory BlockFlag(int blk) => blk switch { 1 => Vic20Memory.Blk1, 2 => Vic20Memory.Blk2, 3 => Vic20Memory.Blk3, 5 => Vic20Memory.Blk5, _ => 0 };

    protected override void ResetChips()
    {
        Vic.Reset();
        Via1.Reset();
        Via2.Reset();
        Iec.ComputerAtn = Iec.ComputerClk = Iec.ComputerData = false;
        TrueDrive?.Reset();
        Drive8.Reset();
        Tape.Motor = false;
    }

    protected override bool HasTrueDrive => TrueDrive != null;

    protected override void DiskChanged()
    {
        var img = Media!.Image(SlotDisk);
        bool wp = Media.WriteProtected(SlotDisk);
        Drive8.Insert(img, wp);
        TrueDrive?.Insert(img, wp);
    }

    protected override void AfterStateLoad()
    {
        base.AfterStateLoad();
        var img = Media!.Image(SlotDisk);
        bool wp = Media.WriteProtected(SlotDisk);
        Drive8.AfterStateLoad(img, wp);
        TrueDrive?.AfterStateLoad(img, wp);
    }

    public override void InitIo()
    {
        // VIA 2: keyboard columns out (port B), rows in (port A); timer 1 free running for the 60 Hz interrupt
        Write(0x9122, 0xFF); Write(0x9123, 0x00); Write(0x9120, 0xFF);
        StartIrqTimer();
        // serial clock and data released (CA2 / CB2 high outputs)
        Write(0x912C, 0xDE);
        // VIA 1: joystick and serial inputs, ATN out (bit 7); CA2 the cassette motor off (high)
        Write(0x9113, 0x80); Write(0x9111, 0x00); Write(0x911E, 0x7F); Write(0x911C, 0xFE);
        Write(0x911E, 0x82); // the RESTORE key's NMI (CA1)
        InitVideo();
    }

    public override void StartIrqTimer()
    {
        int t = _pal ? 0x4829 : 0x4295; // a 60 Hz interrupt at either clock
        Write(0x912E, 0x7F); Write(0x912B, 0x40);
        Write(0x9124, (byte)t); Write(0x9125, (byte)(t >> 8));
        Write(0x912E, 0xC0);
    }

    public override void InitVideo()
    {
        // the VIC: screen origin, 22 x 23 characters, the screen at HIBASE (0288h; the original CINT, run as a black box with
        // HIBASE 0, sets 9002h to 16h) and characters (ROM at 8000h), our colours
        var (x, y) = Vic.DefaultScreenOrigin;
        _ = x; _ = y;
        byte page = Ram[0x0288];
        Write(0x9000, (byte)(_pal ? 0x0C : 0x05));
        Write(0x9001, (byte)(_pal ? 0x26 : 0x19));
        Write(0x9002, (byte)(0x16 | (page == 0x1E ? 0x80 : 0x00) | 0)); // 22 columns, bit 7 = screen address bit 9
        Write(0x9003, 0x2E); // 23 rows, 8x8 characters
        Write(0x9005, (byte)(page == 0x1E ? 0xF0 : 0xC0));
        Write(0x900E, 0x00);
        // the documented power-on colours: white background, cyan border (bits 7-4 background, bit 3 normal, bits 2-0 border); the
        // Scott Adams adventures print in black and blue on it
        Write(0x900F, 0x1B);
    }

    // ------------------------------------------------------------------ memory

    bool RamAt(int a) => (a >> 10) switch
    {
        0 => true,
        1 or 2 or 3 => (Expansion & Vic20Memory.Ram3K) != 0,
        4 or 5 or 6 or 7 => true,
        _ => (a >> 13) switch
        {
            1 => (Expansion & Vic20Memory.Blk1) != 0,
            2 => (Expansion & Vic20Memory.Blk2) != 0,
            3 => (Expansion & Vic20Memory.Blk3) != 0,
            5 => (Expansion & Vic20Memory.Blk5) != 0,
            _ => false,
        },
    };

    protected override bool KernalVisible(ushort pc) => pc >= 0xE000;

    public override byte Read(ushort a)
    {
        int blk = a >> 13;
        switch (blk)
        {
            case 4:
                if (a < 0x9000) return _chargen[a & 0xFFF];
                return IoRead(a);
            case 6: return _basic[a & 0x1FFF];
            case 7: return _kernal[a & 0x1FFF];
        }
        if (_rom[blk] is { } r) return r[a & 0x1FFF];
        return RamAt(a) ? Ram[a] : (byte)(a >> 8); // unmapped: the last byte on the bus (the address's high byte, roughly)
    }

    public override void Write(ushort a, byte v)
    {
        int blk = a >> 13;
        if (blk == 4) { if (a >= 0x9000) IoWrite(a, v); return; }
        if (blk >= 6 || _rom[blk] != null) return;
        if (RamAt(a)) Ram[a] = v;
    }

    public override byte Peek(ushort a)
    {
        if (a is >= 0x9000 and < 0x9800)
        {
            if (a < 0x9100) return Vic.Peek(a & 15);
            if (a < 0x9400) return (a & 0x10) != 0 ? Via1.Peek(a & 15) : (a & 0x20) != 0 ? Via2.Peek(a & 15) : (byte)0xFF;
            return (byte)(ColorRam[a & 0x3FF] | 0xF0);
        }
        return Read(a);
    }

    byte IoRead(ushort a)
    {
        if (a < 0x9100) return Vic.Read(a & 15);
        if (a < 0x9400)
        {
            byte v = 0xFF;
            if ((a & 0x10) != 0) { SyncDrive(); UpdateVia1(); InputRead = true; v &= Via1.Read(a & 15); }
            if ((a & 0x20) != 0) { UpdateVia2(); InputRead = true; v &= Via2.Read(a & 15); }
            return v;
        }
        if (a < 0x9800) return (byte)(ColorRam[a & 0x3FF] | (a >> 8 & 0xF0));
        return (byte)(a >> 8);
    }

    void IoWrite(ushort a, byte v)
    {
        if (a < 0x9100) { Vic.Write(a & 15, v); return; }
        if (a < 0x9400)
        {
            if ((a & 0x10) != 0) { SyncDrive(); Via1.Write(a & 15, v); }
            if ((a & 0x20) != 0) { SyncDrive(); Via2.Write(a & 15, v); }
            UpdateIec();
            Tape.Motor = !Via1.CA2Out;
            return;
        }
        if (a < 0x9800) ColorRam[a & 0x3FF] = (byte)(v & 0x0F);
    }

    void UpdateVia1()
    {
        // PA0 serial CLK in, PA1 DATA in, PA2-5 joystick up / down / left / fire, PA6 cassette sense (0 = PLAY), PA7 ATN out
        int pa = 0xFF;
        if (Iec.ClkLow) pa &= ~0x01;
        if (Iec.DataLow) pa &= ~0x02;
        byte j = Joy[1];
        if ((j & 1) != 0) pa &= ~0x04;
        if ((j & 2) != 0) pa &= ~0x08;
        if ((j & 4) != 0) pa &= ~0x10;
        if ((j & 16) != 0) pa &= ~0x20;
        if (Tape.PlayPressed) pa &= ~0x40;
        Via1.PortAIn = (byte)pa;
    }

    void UpdateVia2()
    {
        // port B drives the keyboard's columns, port A reads its rows; PB7 also the joystick's right
        byte pb = Via2.PortBOut, pa = Via2.PortAOut;
        byte rows = CbmKeyboard.Sense(Keys, pb);
        byte cols = CbmKeyboard.SenseReverse(Keys, pa);
        if ((Joy[1] & 8) != 0) cols &= 0x7F;
        Via2.PortAIn = rows;
        Via2.PortBIn = cols;
    }

    void UpdateIec()
    {
        Iec.ComputerAtn = (Via1.PortAOut & 0x80) != 0;
        Iec.ComputerClk = Via2.CA2Out;
        Iec.ComputerData = Via2.CB2Out;
    }

    void SyncDrive()
    {
        long now = Cpu.Cycles;
        long d = now - _driveSynced;
        if (d <= 0) return;
        _driveSynced = now;
        _driveFrac += d * (1000000.0 / ClockHz);
        int n = (int)_driveFrac;
        if (n <= 0) return;
        _driveFrac -= n;
        if (TrueDrive != null) TrueDrive.Run(n);
        else Drive8.Run(n);
    }

    // ------------------------------------------------------------------ the VIC's bus (A13 inverted to the CPU's A15)

    /// <summary>The character ROM the machine runs with (the built-in font or the original), 4 KB: the upper-case set, then the
    /// lower-case set.</summary>
    public ReadOnlySpan<byte> CharacterRom => _chargen;

    public byte VicRead(int address)
    {
        int a = (address & 0x2000) != 0 ? address & 0x1FFF : 0x8000 | (address & 0x1FFF);
        if (a >= 0x8000) return a < 0x9000 ? _chargen[a & 0xFFF] : (byte)0xFF;
        if (a < 0x0400 || a >= 0x1000) return Ram[a];
        return 0xFF; // the 3K expansion is on the expansion port: the VIC does not see it
    }

    public byte ColorRead(int address) => ColorRam[address & 0x3FF];

    // ------------------------------------------------------------------ the CPU's bus

    byte IMos6502Bus.Read(ushort address)
    {
        byte v = Read(address);
        Clock();
        return v;
    }

    void IMos6502Bus.Write(ushort address, byte value)
    {
        Write(address, value);
        Clock();
    }

    void Clock()
    {
        Vic.Tick();
        Via1.Tick();
        Via2.Tick();
        if (Tape.Motor && Tape.Loaded)
        {
            Tape.Tick();
            Via2.SetCA1(Tape.ReadLine);
        }
        Cpu.IrqLine = Via2.Irq;
        Cpu.NmiLine = Via1.Irq;
    }

    protected override void RestorePressed() { }

    protected override void ApplyMachineInput(in InputFrame frame)
    {
        // RESTORE pulls VIA 1's CA1 low while held
        bool level = !RestoreKey;
        if (level != _restoreLevel) { _restoreLevel = level; Via1.SetCA1(level); }
    }

    protected override void RunUntilFrame()
    {
        Vic.FrameReady = false;
        Vic.MuteAudio = DiscardOutput;
        int guard = 0;
        while (!Vic.FrameReady && ++guard < 40000)
        {
            StepCpu();
            if (TrueDrive != null || Iec.AtnLow) SyncDrive();
        }
        SyncDrive();
    }

    public override void FlushMedia() => TrueDrive?.Flush();

    protected override void DiscardChanged() => Vic.MuteAudio = DiscardOutput; // the picture is still drawn: run-ahead shows the last speculative frame

    // ------------------------------------------------------------------ the disk for the built-in firmware

    protected override CbmProgram? DiskLoad(string name, out int error)
    {
        error = 0;
        if (!Drive8.HasDisk) { error = 5; return null; }
        var data = Drive8.LoadFile(name, out ushort at);
        if (data == null) { error = 4; return null; }
        return new CbmProgram(name, at, data);
    }

    protected override int DiskSave(string name, ushort start, byte[] data)
    {
        if (!Drive8.HasDisk) return 5;
        var file = new byte[data.Length + 2];
        file[0] = (byte)start; file[1] = (byte)(start >> 8);
        data.CopyTo(file, 2);
        return Drive8.SaveFile(name, file) ? 0 : 4;
    }

    protected override byte[]? DiskDirectory() => Drive8.HasDisk ? Drive8.DirectoryListing() : null;
    protected override string DiskStatus() => Drive8.Status;
    protected override void DiskCommand(string command) => Drive8.Command(command);

    public override uint StateHash()
    {
        uint h = base.StateHash();
        foreach (byte b in ColorRam) h = (h ^ b) * 16777619;
        return h;
    }
}
