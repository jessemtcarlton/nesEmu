using Mos6502Core;
using NesCore;
using NesCore.Systems;

namespace CommodoreCore;

/// <summary>
/// The Commodore 64: the 6510 with its processor port, 64 KB of RAM, the PLA's memory banking (the Programmer's Reference
/// Guide's memory map and the documented LORAM / HIRAM / CHAREN / EXROM / GAME table), the VIC-II, the SID, two CIAs (keyboard
/// and joysticks, serial bus and video bank), the colour RAM, the expansion port (<see cref="C64Cartridge"/>), the datasette and
/// a disk drive on the serial bus. Every CPU bus cycle runs the chips one cycle; the VIC-II's BA line holds the CPU (RDY) on
/// badlines and sprite fetches.
/// </summary>
public sealed partial class C64 : CbmMachine, IMos6502Bus, IVicIIBus
{
    public readonly VicII Vic;
    public readonly Sid Sid;
    public readonly Cia6526 Cia1 = new(), Cia2 = new();
    public readonly byte[] ColorRam = new byte[0x400];
    public C64Cartridge? Cart;
    public readonly IecBus Iec = new();
    public readonly VirtualDrive Drive8 = new(8);
    public Drive1541? TrueDrive;
    /// <summary>The true drive's 6502 for Lua (CbmMachine.Scripting.cs) while it is on.</summary>
    protected override Drive1541? ScriptDrive => UseTrueDrive ? TrueDrive : null;
    [NonState] readonly bool _pal;
    [NonState] byte[] _kernal = [], _basic = [], _chargen = [];
    [NonState] byte[]? _driveRom;
    [NonState] public bool UseTrueDrive = true;

    public byte PortDdr = 0x2F, PortData = 0x37;
    int _sidPending;
    long _todClock;
    double _driveFrac;
    int _restorePulse;

    public C64(bool pal = true, SidModel sid = SidModel.Mos6581) : base(CbmKind.C64)
    {
        _pal = pal;
        Vic = new VicII(pal ? VicIIModel.Pal6569 : VicIIModel.Ntsc6567R8) { Bus = this };
        Sid = new Sid(sid) { ClockRate = ClockHz };
        Cpu.Attach(this);
        Drive8.Attach(Iec);
        Cia1.NewModel = Cia2.NewModel = false;
    }

    public override ConsoleSystem System => ConsoleSystem.Commodore64;
    public override bool Pal => _pal;
    public double ClockHz => _pal ? 985248.0 : 1022727.0;
    public override double FrameRate => ClockHz / (Vic.CyclesPerLine * Vic.LinesPerFrame);
    protected override (uint[] Pixels, int Width, int Height) ChipFrame => (Vic.FrameBuffer, Vic.FrameWidth, Vic.FrameHeight);
    public override InputKeyboard Keyboard => CbmKeyboard.C64;
    public VicIIBorder Border { get => Vic.Border; set => Vic.Border = value; }

    public SidModel SidModel { get => Sid.Model; set => Sid.Model = value; }

    public override (ushort BasicStart, ushort BasicEnd, byte ScreenPage) Memory =>
        (0x0801, (ushort)(Cart is { Exrom: true } ? 0x8000 : 0xA000), 0x04);

    public override int SampleRate { get => Sid.SampleRate; set => Sid.SampleRate = value; }
    public override int ReadSamples(float[] dest) => Sid.ReadSamples(dest);
    public override void ClearAudio() => Sid.ClearAudio();

    /// <summary>The user's 1541 ROM (16 KB) for the true drive; null: the virtual drive.</summary>
    public void SetDriveRom(byte[]? rom) => _driveRom = rom is { Length: 0x4000 } ? rom : null;

    // ------------------------------------------------------------------ content

    protected override bool LoadContent(string fileName, byte[] data, List<(string Name, byte[] Data)> others)
    {
        Cart = null;
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (data.Length == 0 || ext is ".prg" or ".p00" or ".t64") return true;
        if (CrtFile.IsCrt(data))
        {
            var crt = new CrtFile(data);
            if (crt.Vic20) throw new InvalidDataException("This is a VIC-20 cartridge");
            Cart = new C64Cartridge(crt);
            return true;
        }
        if ((ext is ".bin" or ".rom" or ".80") && C64Cartridge.RawImage(data) is { } image)
        {
            Cart = C64Cartridge.FromBin(image);
            return true;
        }
        return false;
    }

    protected override void SelectRoms()
    {
        if (UseBuiltIn) { _kernal = BuiltIn.Kernal; _basic = BuiltIn.Basic; _chargen = CbmFont.Rom; }
        else { _kernal = Originals!.Kernal; _basic = Originals.Basic; _chargen = Originals.Chargen; }
    }

    protected override void PowerOnChips()
    {
        SelectRoms();
        Array.Clear(ColorRam);
        PortDdr = 0; PortData = 0;
        _sidPending = 0;
        // a 1571 or 1581 disk is served by the drive written in C# (its DOS is the 1571's or 1581's): the 1541 cannot read it
        TrueDrive = !UseBuiltIn && UseTrueDrive && !WideDisk && (_driveRom ?? Originals?.Drive) is { Length: 0x4000 } dr ? new Drive1541(dr) : null;
        TrueDrive?.Attach(Iec);
        TrueDrive?.PowerOn();
        Drive8.Reset();
        DiskChanged();
        ResetChips();
    }

    protected override void ResetChips()
    {
        Vic.Reset();
        Sid.Reset();
        Cia1.Reset();
        Cia2.Reset();
        Cart?.Reset();
        // the reset clears the processor port's direction register (all inputs, the pull-ups map the ROMs in); its output latch
        // holds 1s in LORAM / HIRAM: Pitfall II sets the direction to 2Fh before it writes 01h and keeps running from its ROM, which
        // needs those two bits only. The latch as a whole is 37h, the value IOINIT writes (unverified beyond LORAM / HIRAM; see
        // docs/cleanroom/COMMODORE.md)
        PortDdr = 0; PortData = 0x37;
        Iec.ComputerAtn = Iec.ComputerClk = Iec.ComputerData = false;
        TrueDrive?.Reset();
        Drive8.Reset();
        Tape.Motor = false;
    }

    protected override bool HasTrueDrive => TrueDrive != null;

    /// <summary>The disk in the drive at power-on is a 1571 or 1581 one (.d71, .d81).</summary>
    bool WideDisk => Media?.Image(SlotDisk) is { } img && CbmGeometry.Of(img.Length, out _) is { Kind: not CbmGeometry.DriveKind.D1541 };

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

    public override void InitVideo()
    {
        // the VIC-II: 25 rows, screen on, 40 columns, screen at 0400h and characters at 1000h (the ROM); the documented power-on
        // colours, light blue border on blue (programs that print in black or blue rely on them)
        Write(0xD011, 0x1B); Write(0xD016, 0xC8); Write(0xD018, 0x14);
        Write(0xD020, 14); Write(0xD021, 6);
        Write(0xD015, 0); Write(0xD01A, 0); Write(0xD019, 0xFF);
    }

    public override void StartIrqTimer()
    {
        // CIA 1's timer A, continuous, its interrupt enabled
        int t = _pal ? 0x4025 : 0x4295;
        Write(0xDC0D, 0x7F); Write(0xDC04, (byte)t); Write(0xDC05, (byte)(t >> 8));
        Write(0xDC0D, 0x81); Write(0xDC0E, 0x11);
    }

    public override void InitIo()
    {
        // the SID silent
        for (int r = 0; r < 25; r++) Write((ushort)(0xD400 + r), 0);
        // CIA 1: keyboard columns out, rows in
        Write(0xDC02, 0xFF); Write(0xDC03, 0); Write(0xDC00, 0x7F);
        StartIrqTimer();
        InitVideo();
        // CIA 2: VIC bank 0, the serial lines released, NMIs off
        Write(0xDD0D, 0x7F); Write(0xDD02, 0x3F); Write(0xDD00, 0x07); Write(0xDD03, 0);
        // the processor port
        PortDdr = 0x2F; PortData = 0x37;
    }

    // ------------------------------------------------------------------ the PLA

    bool LoRam => (PortValue & 1) != 0;
    bool HiRam => (PortValue & 2) != 0;
    bool CharEn => (PortValue & 4) != 0;
    byte PortValue => (byte)((PortData & PortDdr) | (0x17 & ~PortDdr));
    bool Ultimax => Cart is { Ultimax: true };

    protected override bool KernalVisible(ushort pc) => pc >= 0xE000 && HiRam && !Ultimax;

    public override byte Read(ushort a)
    {
        switch (a >> 12)
        {
            case 0:
                if (a == 0) return PortDdr;
                if (a == 1) return PortRead();
                if (Ultimax || a >= 0x1000) goto default;
                return Ram[a];
            case 8: case 9:
                if (Cart != null && (Ultimax || Cart.Exrom && LoRam && HiRam)) return Cart.ReadRomL(a, Vic.LastBusValue);
                if (Ultimax) return Vic.LastBusValue;
                return Ram[a];
            case 0xA: case 0xB:
                if (Ultimax) return Vic.LastBusValue;
                if (Cart is { Exrom: true, Game: true } && HiRam) return Cart.ReadRomH(a, Vic.LastBusValue);
                if (LoRam && HiRam && !(Cart is { Exrom: true, Game: true })) return _basic[a & 0x1FFF];
                return Ram[a];
            case 0xC:
                if (Ultimax) return Vic.LastBusValue;
                return Ram[a];
            case 0xD:
                if (Ultimax) return IoRead(a);
                if (!LoRam && !HiRam) return Ram[a];
                return CharEn ? IoRead(a) : _chargen[a & 0xFFF];
            case 0xE: case 0xF:
                if (Ultimax) return Cart!.ReadRomH(a, Vic.LastBusValue);
                if (HiRam) return _kernal[a & 0x1FFF];
                return Ram[a];
            default:
                if (Ultimax && a >= 0x1000) return Vic.LastBusValue;
                return Ram[a];
        }
    }

    byte PortRead()
    {
        // bit 4: cassette sense (0 = PLAY pressed); bits 6-7 read 0 here
        byte inputs = (byte)(0x07 | (Tape.PlayPressed ? 0 : 0x10) | (PortData & 0x20));
        return (byte)((PortData & PortDdr) | (inputs & ~PortDdr & 0x3F));
    }

    public override void Write(ushort a, byte v)
    {
        if (a < 2)
        {
            if (a == 0) PortDdr = v; else PortData = v;
            Ram[a] = Vic.LastBusValue;
            Tape.Motor = (PortValue & 0x20) == 0;
            return;
        }
        int page = a >> 12;
        if (Ultimax)
        {
            // Ultimax: only the first 4 KB of RAM, the I/O and the cartridge are mapped
            if (page == 0xD) IoWrite(a, v);
            else if (page == 0) Ram[a] = v;
            else if (page is 8 or 9) Cart?.WriteRomL(a, v);
            return;
        }
        if (page == 0xD && CharEn && (LoRam || HiRam)) { IoWrite(a, v); return; }
        // a cartridge's RAM at 8000h (Action Replay) takes the write; the C64's RAM below it gets it too
        if (page is 8 or 9 && Cart != null && (Cart.Exrom && LoRam && HiRam)) Cart.WriteRomL(a, v);
        if (page is 0xA or 0xB && Cart is { Exrom: true, Game: true } && HiRam) Cart.WriteRomH(a, v);
        Ram[a] = v;
    }

    public override byte Peek(ushort a)
    {
        if (a >> 12 == 0xD && (Ultimax || CharEn && (LoRam || HiRam)))
        {
            return (a & 0xFC00) switch
            {
                0xD000 => Vic.Peek(a & 0x3F),
                0xD400 => Sid.Peek(a & 0x1F),
                0xD800 => (byte)(ColorRam[a & 0x3FF] | 0xF0),
                _ => (a & 0xFF00) == 0xDC00 ? Cia1.Peek(a & 15) : (a & 0xFF00) == 0xDD00 ? Cia2.Peek(a & 15) : (byte)0xFF,
            };
        }
        return Read(a);
    }

    byte IoRead(ushort a)
    {
        switch (a & 0xFF00)
        {
            case 0xD000: case 0xD100: case 0xD200: case 0xD300:
                return Vic.Read(a & 0x3F);
            case 0xD400: case 0xD500: case 0xD600: case 0xD700:
                SyncSid();
                if ((a & 0x1F) is 0x19 or 0x1A) UpdatePots(); // C64.Mouse.cs: the POT lines of the port CIA 1 selects
                return Sid.Read(a & 0x1F);
            case 0xD800: case 0xD900: case 0xDA00: case 0xDB00:
                return (byte)(ColorRam[a & 0x3FF] & 0x0F | Vic.LastBusValue & 0xF0);
            case 0xDC00:
                InputRead = true;
                UpdateCia1Ports();
                return Cia1.Read(a & 15);
            case 0xDD00:
                SyncDrive();
                UpdateCia2Ports();
                return Cia2.Read(a & 15);
            case 0xDE00:
                return Cart?.ReadIo1(a, Vic.LastBusValue) ?? Vic.LastBusValue;
            default:
                return Cart?.ReadIo2(a, Vic.LastBusValue) ?? Vic.LastBusValue;
        }
    }

    void IoWrite(ushort a, byte v)
    {
        switch (a & 0xFF00)
        {
            case 0xD000: case 0xD100: case 0xD200: case 0xD300:
                Vic.Write(a & 0x3F, v); break;
            case 0xD400: case 0xD500: case 0xD600: case 0xD700:
                SyncSid();
                Sid.Write(a & 0x1F, v); break;
            case 0xD800: case 0xD900: case 0xDA00: case 0xDB00:
                ColorRam[a & 0x3FF] = (byte)(v & 0x0F); break;
            case 0xDC00:
                Cia1.Write(a & 15, v); break;
            case 0xDD00:
                SyncDrive();
                Cia2.Write(a & 15, v);
                UpdateIec();
                break;
            case 0xDE00:
                Cart?.WriteIo1(a, v); break;
            default:
                Cart?.WriteIo2(a, v); break;
        }
    }

    void UpdateCia1Ports()
    {
        // keyboard: port A drives the columns, port B reads the rows; the joysticks pull port A (port 2) and port B (port 1) low
        byte pa = Cia1.PortAOut, pb = Cia1.PortBOut;
        byte rows = CbmKeyboard.Sense(Keys, pa);
        byte cols = CbmKeyboard.SenseReverse(Keys, pb);
        Cia1.PortBIn = (byte)(rows & ~Joy[0] & 0xFF);
        Cia1.PortAIn = (byte)(cols & ~Joy[1] & 0xFF);
        UpdatePots(); // C64.Mouse.cs: port A bits 7-6 pick the port whose POT lines the SID reads
    }

    void UpdateCia2Ports()
    {
        // PA6 CLK in, PA7 DATA in (the line's level)
        byte pa = 0x3F;
        if (!Iec.ClkLow) pa |= 0x40;
        if (!Iec.DataLow) pa |= 0x80;
        Cia2.PortAIn = pa;
    }

    void UpdateIec()
    {
        byte pa = Cia2.PortAOut;
        Iec.ComputerAtn = (pa & 0x08) != 0;
        Iec.ComputerClk = (pa & 0x10) != 0;
        Iec.ComputerData = (pa & 0x20) != 0;
    }

    void SyncSid()
    {
        if (_sidPending > 0) { Sid.Clock(_sidPending); _sidPending = 0; }
    }

    long _driveSynced;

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

    // ------------------------------------------------------------------ the VIC-II's bus

    /// <summary>The character ROM the machine runs with (the built-in font or the original), 4 KB: the upper-case set, then the
    /// lower-case set.</summary>
    public ReadOnlySpan<byte> CharacterRom => _chargen;

    public byte VicRead(int address)
    {
        int bank = 3 - (Cia2.PortAOut & 3);
        int a = bank << 14 | address & 0x3FFF;
        if (Ultimax && (address & 0x3000) == 0x3000) return Cart!.ReadRomH(0xE000 | address & 0x1FFF, 0xFF);
        if ((bank & 1) == 0 && (address & 0x3000) == 0x1000 && !Ultimax) return _chargen[address & 0xFFF];
        return Ram[a];
    }

    public byte ColorRead(int address) => ColorRam[address & 0x3FF];

    // ------------------------------------------------------------------ the CPU's bus: one call = one cycle

    byte IMos6502Bus.Read(ushort address)
    {
        // RDY low: the 6510 holds its read. Bauer 2.4.3: the "p" cycles after BA falls are the 6510's accesses "only performed
        // if they are write accesses"; the processor's address is still on the bus while AEC is high, but the held read is not
        // performed, so it clears nothing a read clears (CIA ICR, VIC-II collisions); only the read once RDY is high again
        // counts. Turbo tape loaders that poll DC0Dh with the screen on lost a FLAG edge that fell just before a held read
        // (Silent Service: one edge in 4,000, its block checksum failed and the loader reset the machine). While AEC is low the
        // VIC-II owns the bus
        if (!Cpu.Rdy)
        {
            byte held = Vic.LastBusValue;
            if (Vic.Aec) Vic.CpuData = held = Peek(address);
            Clock();
            return held;
        }
        byte v = Read(address);
        Vic.CpuData = v;
        Clock();
        return v;
    }

    void IMos6502Bus.Write(ushort address, byte value)
    {
        Write(address, value);
        Vic.CpuData = value;
        Clock();
    }

    void Clock()
    {
        Vic.Tick();
        Cia1.Tick();
        Cia2.Tick();
        _sidPending++;
        Cart?.Tick();
        if (Tape.Motor && Tape.Loaded)
        {
            Tape.Tick();
            Cia1.SetFlag(Tape.ReadLine);
        }
        if (++_todClock >= (long)(ClockHz / (_pal ? 50 : 60)))
        {
            _todClock = 0;
            Cia1.TodPulse(_pal);
            Cia2.TodPulse(_pal);
        }
        if (_restorePulse > 0) _restorePulse--;
        Cpu.IrqLine = Vic.Irq || Cia1.Irq;
        Cpu.NmiLine = Cia2.Irq || _restorePulse > 0;
        Cpu.Rdy = Vic.Ba;
    }

    protected override void RestorePressed() => _restorePulse = 200;

    protected override void RunUntilFrame()
    {
        Vic.FrameReady = false;
        int guard = 0;
        while (!Vic.FrameReady && ++guard < 40000)
        {
            StepCpu();
            if (TrueDrive != null || Iec.AtnLow || Drive8.LedOn) SyncDrive();
        }
        SyncSid();
        SyncDrive();
    }

    public override void FlushMedia() => TrueDrive?.Flush();

    protected override void DiscardChanged() => Sid.DiscardOutput = DiscardOutput; // the picture is still drawn: run-ahead shows the last speculative frame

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
