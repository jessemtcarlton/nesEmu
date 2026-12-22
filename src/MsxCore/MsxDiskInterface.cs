using NesCore;
using NesCore.Media;

namespace MsxCore;

/// <summary>
/// The disk interface cartridge: a WD2793 floppy controller (its registers at 7FF8h-7FFFh, the common interface layout:
/// command / status, track, sector, data, then side, drive and motor, and the DRQ / INTRQ lines at 7FFFh; unverified) for
/// programs that drive the chip themselves, and BeamRacer's disk ROM in 4000h-7FFFh: the driver entries of the MSX disk ROM
/// (DSKIO 4010h, DSKCHG 4013h, GETDPB 4016h, CHOICE 4019h, DSKFMT 401Ch) and the start-up's INIT (it hooks H.PHYD and H.STKE)
/// as C# routines, the disk boot (sector 0 to C000h and its boot hook at C01Eh, MSX2 Technical Handbook chapter 3) and BeamRacer
/// DOS (<see cref="MsxDos"/>: the system calls at F37Dh and 0005h). It is in the machine only while a disk is in (or with the
/// original disk ROM). One drive, A:; the image is the bay's (<see cref="Msx.SlotDisk"/>), writes go to its overlay.
/// </summary>
public sealed partial class MsxDiskInterface : MsxFirmwareRom
{
    [NonState] readonly Msx _m;
    [NonState] public bool Present;
    [NonState] readonly byte[] _builtIn;
    public readonly MsxDos Dos;

    // the controller
    public byte Status, Track, Sector, DataReg, Command, Side, DriveReg;
    bool _drq, _intrq;
    int _bufPos, _bufLen;
    bool _writing;
    readonly byte[] _buf = new byte[1024];
    int _headTrack;
    bool _stepIn = true;
    /// <summary>The disk was changed since DSKCHG last asked.</summary>
    public bool Changed;

    const int Base0 = 0x4000;
    // the disk ROM's entries
    const int DskioAt = 0x4010, DskchgAt = 0x4013, GetdpbAt = 0x4016, ChoiceAt = 0x4019, DskfmtAt = 0x401C, MtoffAt = 0x401F,
        InitAt = 0x4030, BootAt = 0x4040, BootAgainAt = 0x4050;

    public MsxDiskInterface(Msx machine) : this(machine, new Action?[0x4000]) { }

    MsxDiskInterface(Msx machine, Action?[] traps) : base(BuildRom(), Base0, traps)
    {
        _m = machine;
        _builtIn = Image;
        Dos = new MsxDos(machine, this);
        traps[DskioAt - Base0] = Dskio;
        traps[DskchgAt - Base0] = Dskchg;
        traps[GetdpbAt - Base0] = Getdpb;
        traps[ChoiceAt - Base0] = () => _m.Cpu.HL = 0;
        traps[DskfmtAt - Base0] = () => { _m.Cpu.A = 16; SetCarry(true); };
        traps[MtoffAt - Base0] = () => { };
        traps[InitAt - Base0] = Init;
        traps[BootAt - Base0] = Boot;
        traps[BootAgainAt - Base0] = AfterBootHook;
    }

    static byte[] BuildRom()
    {
        var r = new byte[0x4000];
        Array.Fill(r, (byte)0xFF);
        r[0] = (byte)'A'; r[1] = (byte)'B';
        r[2] = InitAt & 0xFF; r[3] = InitAt >> 8;
        for (int i = 4; i < 16; i++) r[i] = 0;
        foreach (int at in new[] { DskioAt, DskchgAt, GetdpbAt, ChoiceAt, DskfmtAt, MtoffAt, InitAt, BootAt, BootAgainAt })
        {
            // each entry: the routine runs at its address, then this RET
            r[at - Base0] = 0xC9;
        }
        "BeamRacer disk ROM"u8.CopyTo(r.AsSpan(0x100));
        return r;
    }

    /// <summary>The user's original disk ROM in this place (null: BeamRacer's).</summary>
    public void UseOriginal(byte[]? rom)
    {
        Replace(rom is { Length: 0x4000 } ? rom : _builtIn);
        TrapsOn = rom is not { Length: 0x4000 };
    }

    MediaImage? Disk => Present ? _m.Media?.Image(Msx.SlotDisk) : null;
    bool WriteProtected => _m.Media?.WriteProtected(Msx.SlotDisk) ?? true;

    public void MediaChanged() { Changed = true; Dos.DiskChanged(); }
    public void AfterStateLoad() { }
    public new void PowerOn() { base.PowerOn(); Status = Track = Sector = DataReg = Command = Side = DriveReg = 0; _drq = _intrq = false; _headTrack = 0; Changed = true; Dos.PowerOn(); }
    public void FrameTick() { }

    // ------------------------------------------------------------------ the geometry

    /// <summary>Sectors per track and sides of the image: from its boot sector when it is an MSX-DOS one, else from its size
    /// (360 KB: one side, 720 KB: two; 9 sectors a track).</summary>
    public (int spt, int sides) Geometry
    {
        get
        {
            var d = Disk?.Data;
            if (d == null) return (9, 2);
            if (d.Length >= 0x20 && d[0] is 0xEB or 0xE9)
            {
                int spt = d[0x18] | d[0x19] << 8, sides = d[0x1A] | d[0x1B] << 8;
                if (spt is >= 8 and <= 18 && sides is 1 or 2) return (spt, sides);
            }
            return d.Length <= 368640 ? (d.Length <= 327680 ? 8 : 9, 1) : (d.Length <= 655360 ? 8 : 9, 2);
        }
    }

    /// <summary>Reads logical sector <paramref name="n"/> into <paramref name="dst"/> (512 bytes); false past the image.</summary>
    public bool ReadSector(int n, Span<byte> dst)
    {
        var d = Disk?.Data;
        if (d == null || n < 0 || (long)(n + 1) * 512 > d.Length) return false;
        d.AsSpan(n * 512, 512).CopyTo(dst);
        return true;
    }

    /// <summary>Writes logical sector <paramref name="n"/> (through the image's overlay); false when protected or past the end.</summary>
    public bool WriteSector(int n, ReadOnlySpan<byte> src)
    {
        var img = Disk;
        if (img == null || WriteProtected || n < 0 || (long)(n + 1) * 512 > img.Data.Length) return false;
        img.Write(n * 512, src[..512]);
        return true;
    }

    // ------------------------------------------------------------------ the WD2793

    public override byte Read(ushort a)
    {
        if (!Present) return 0xFF;
        if (a >= 0x7FF8 && TrapsOn)
        {
            switch (a)
            {
                case 0x7FF8: _intrq = false; return StatusNow();
                case 0x7FF9: return Track;
                case 0x7FFA: return Sector;
                case 0x7FFB: return ReadData();
                case 0x7FFC: return (byte)(0xFE | Side);
                case 0x7FFD: return DriveReg;
                case 0x7FFF: return (byte)((_drq ? 0 : 0x80) | (_intrq ? 0 : 0x40) | 0x3F);
                default: return 0xFF;
            }
        }
        return base.Read(a);
    }

    public override byte Peek(ushort a) => a >= 0x7FF8 ? (byte)0xFF : Read(a);

    public override void Write(ushort a, byte v)
    {
        if (!Present || !TrapsOn) return;
        switch (a)
        {
            case 0x7FF8: FdcCommand(v); break;
            case 0x7FF9: Track = v; break;
            case 0x7FFA: Sector = v; break;
            case 0x7FFB: WriteData(v); break;
            case 0x7FFC: Side = (byte)(v & 1); break;
            case 0x7FFD: DriveReg = v; break;
        }
    }

    byte StatusNow()
    {
        bool typeI = (Command & 0x80) == 0;
        int s = Status & 0x01; // busy
        if (Disk == null) s |= 0x80; // not ready
        if (typeI)
        {
            if (_headTrack == 0) s |= 0x04;
            if (WriteProtected) s |= 0x40;
            s |= 0x20; // head loaded
            s |= Status & 0x18;
        }
        else
        {
            if (_drq) s |= 0x02;
            s |= Status & 0x5C;
        }
        return (byte)s;
    }

    void FdcCommand(byte v)
    {
        if ((v & 0xF0) == 0xD0)
        {
            // force interrupt: stops the command
            Status &= 0xFE; _drq = false; _bufLen = 0; _intrq = (v & 0x0F) != 0;
            Command = v;
            return;
        }
        if ((Status & 1) != 0) return;
        Command = v;
        Status = 0;
        _intrq = false;
        switch (v >> 4)
        {
            case 0: _headTrack = 0; Track = 0; Done(); break; // restore
            case 1: _headTrack = Math.Clamp((int)DataReg, 0, 85); Track = DataReg; Done(); break; // seek
            case 2: case 3: Step(_stepIn ? 1 : -1, (v & 0x10) != 0); break;
            case 4: case 5: Step(1, (v & 0x10) != 0); break;
            case 6: case 7: Step(-1, (v & 0x10) != 0); break;
            case 8: case 9: SectorRead(); break;
            case 10: case 11: SectorWrite(); break;
            case 12: ReadAddress(); break;
            default: Status = 0x04; Done(); break; // read / write track: not supported (lost data)
        }
    }

    void Step(int dir, bool update)
    {
        _stepIn = dir > 0;
        _headTrack = Math.Clamp(_headTrack + dir, 0, 85);
        if (update) Track = (byte)Math.Clamp(Track + dir, 0, 255);
        Done();
    }

    void Done() { Status &= 0xFE; _drq = false; _intrq = true; }

    int LogicalSector(int sector)
    {
        var (spt, sides) = Geometry;
        if (sector < 1 || sector > spt) return -1;
        int side = sides == 2 ? Side : 0;
        if (sides == 1 && Side != 0) return -1;
        return (_headTrack * sides + side) * spt + sector - 1;
    }

    void SectorRead()
    {
        int n = LogicalSector(Sector);
        if (n < 0 || !ReadSector(n, _buf)) { Status = 0x10; Done(); return; } // record not found
        _bufPos = 0; _bufLen = 512; _writing = false;
        Status = 0x01; _drq = true;
    }

    void SectorWrite()
    {
        if (WriteProtected) { Status = 0x40; Done(); return; }
        if (LogicalSector(Sector) < 0) { Status = 0x10; Done(); return; }
        _bufPos = 0; _bufLen = 512; _writing = true;
        Status = 0x01; _drq = true;
    }

    void ReadAddress()
    {
        _buf[0] = (byte)_headTrack; _buf[1] = Side; _buf[2] = 1; _buf[3] = 2; _buf[4] = 0; _buf[5] = 0;
        _bufPos = 0; _bufLen = 6; _writing = false;
        Sector = (byte)_headTrack;
        Status = 0x01; _drq = true;
    }

    byte ReadData()
    {
        if (!_drq || _writing) return DataReg;
        DataReg = _buf[_bufPos++];
        if (_bufPos >= _bufLen)
        {
            _drq = false;
            // multi-sector reads go on with the next sector
            if ((Command & 0xF0) == 0x90 && Sector < Geometry.spt) { Sector++; SectorRead(); return DataReg; }
            Done();
        }
        return DataReg;
    }

    void WriteData(byte v)
    {
        DataReg = v;
        if (!_drq || !_writing) return;
        _buf[_bufPos++] = v;
        if (_bufPos < _bufLen) return;
        _drq = false;
        int n = LogicalSector(Sector);
        if (n < 0 || !WriteSector(n, _buf)) Status = 0x10;
        Done();
    }

    // ------------------------------------------------------------------ the disk ROM's routines

    Z80Core.Z80 Cpu => _m.Cpu;
    void SetCarry(bool c) => Cpu.F = c ? (byte)(Cpu.F | 1) : (byte)(Cpu.F & ~1);

    /// <summary>Writes a byte for the disk routines: to RAM when the address is in page 1 (where this ROM is), else as the CPU sees it.</summary>
    void PutByte(int a, byte v)
    {
        if (a is >= 0x4000 and < 0x8000) _m.WriteSlot(_m.RamSlot, (ushort)a, v);
        else _m.Write((ushort)a, v);
    }

    byte GetByte(int a) => a is >= 0x4000 and < 0x8000 ? _m.ReadSlot(_m.RamSlot, (ushort)a) : _m.Read((ushort)a);

    /// <summary>DSKIO (4010h): carry set = write, clear = read; A = drive, B = sectors, C = media ID, DE = first logical sector,
    /// HL = address. Returns carry and A = error (0 write protected, 2 not ready, 8 record not found), B = sectors not done.</summary>
    void Dskio()
    {
        bool write = (Cpu.F & 1) != 0;
        int count = Cpu.B, sector = Cpu.DE, addr = Cpu.HL;
        if (Cpu.A != 0 || Disk == null) { Cpu.A = 2; SetCarry(true); return; }
        if (write && WriteProtected) { Cpu.A = 0; SetCarry(true); return; }
        Span<byte> s = stackalloc byte[512];
        while (count > 0)
        {
            if (write)
            {
                for (int i = 0; i < 512; i++) s[i] = GetByte(addr + i);
                if (!WriteSector(sector, s)) break;
            }
            else
            {
                if (!ReadSector(sector, s)) break;
                for (int i = 0; i < 512; i++) PutByte((addr + i) & 0xFFFF, s[i]);
            }
            addr += 512; sector++; count--;
            Cpu.Cycles += 2000; // a sector's worth of time (roughly; the drive's rotation is not modelled)
        }
        Cpu.B = (byte)count;
        if (count > 0) { Cpu.A = 8; SetCarry(true); return; }
        Cpu.A = 0;
        SetCarry(false);
    }

    /// <summary>DSKCHG (4013h): B = 1 not changed, FFh changed (the DPB at HL updated, as GETDPB).</summary>
    void Dskchg()
    {
        if (Disk == null) { Cpu.A = 2; SetCarry(true); return; }
        if (Changed)
        {
            Changed = false;
            Cpu.B = 0xFF;
            FillDpb(Cpu.HL);
        }
        else Cpu.B = 1;
        SetCarry(false);
    }

    /// <summary>GETDPB (4016h): the drive's DPB at HL + 1 for the media ID in B (from the disk's boot sector when it has one).</summary>
    void Getdpb()
    {
        FillDpb(Cpu.HL);
        SetCarry(false);
    }

    void FillDpb(int at)
    {
        var g = Dos.Layout();
        int i = at + 1;
        void P(int v) => PutByte(i++ & 0xFFFF, (byte)v);
        P(g.Media); P(0x00); P(0x02);
        P(0x0F); P(0x04);                    // directory mask / shift (16 entries a sector)
        P(g.SecPerCluster - 1); P(g.SecPerCluster == 1 ? 1 : g.SecPerCluster == 2 ? 2 : 3);
        P(g.Reserved); P(g.Reserved >> 8);
        P(g.Fats);
        P(Math.Min(g.DirEntries, 255));
        P(g.DataStart); P(g.DataStart >> 8);
        P(g.Clusters + 1); P((g.Clusters + 1) >> 8);
        P(g.SecPerFat);
        P(g.DirStart); P(g.DirStart >> 8);
    }

    /// <summary>The start-up's INIT: hooks H.PHYD (the BIOS's PHYDIO) to DSKIO and H.STKE to the disk boot.</summary>
    void Init()
    {
        byte id = _m.Bios.SlotIdOf(_m.DiskSlot);
        void Hook(int at, int target)
        {
            _m.Write((ushort)at, 0xF7); _m.Write((ushort)(at + 1), id);
            _m.Write((ushort)(at + 2), (byte)target); _m.Write((ushort)(at + 3), (byte)(target >> 8));
            _m.Write((ushort)(at + 4), 0xC9);
        }
        Hook(MsxBios.HPhyd, DskioAt);
        Hook(MsxBios.HStke, BootAt);
        Dos.InstallEntry();
    }

    /// <summary>The disk boot (from H.STKE once the cartridges are started): sector 0 to C000h; a boot sector (EBh / E9h first)
    /// gets its boot hook C01Eh called with carry clear (a game's own boot code takes over there); when it returns BeamRacer DOS
    /// starts the disk's program (<see cref="MsxDos.Start"/>).</summary>
    void Boot()
    {
        // H.STKE is called once: unhook it
        for (int i = 0; i < 5; i++) _m.Write((ushort)(MsxBios.HStke + i), 0xC9);
        Span<byte> s = stackalloc byte[512];
        if (!ReadSector(0, s) || s[0] is not (0xEB or 0xE9)) { Dos.Start(); return; }
        for (int i = 0; i < 512; i++) _m.Write((ushort)(0xC000 + i), s[i]);
        // the disk ROM stays in page 1 for the hook (it may call DSKIO directly); its return comes back here
        Push(BootAgainAt);
        Cpu.PC = 0xC01E;
        SetCarry(false);
    }

    void AfterBootHook()
    {
        Dos.Start();
    }

    void Push(int v)
    {
        Cpu.SP -= 2;
        _m.Write(Cpu.SP, (byte)v);
        _m.Write((ushort)(Cpu.SP + 1), (byte)(v >> 8));
    }
}
