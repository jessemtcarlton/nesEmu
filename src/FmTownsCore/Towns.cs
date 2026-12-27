using NesCore;
using NesCore.Media;
using X86Core;

namespace FmTownsCore;

/// <summary>The FM Towns ROMs the machine runs (the user's own dumps, run as black boxes): the 256 KB system ROM with the boot
/// code, the 512 KB OS ROM (MS-DOS and the BIOS in ROM), the 256 KB kanji font and the optional 512 KB dictionary.</summary>
public sealed record TownsRoms(byte[] System, byte[] Dos, byte[] Font, byte[]? Dictionary = null)
{
    public const int SystemSize = 0x40000, DosSize = 0x80000, FontSize = 0x40000, DictionarySize = 0x80000;

    /// <summary>Identity of this set for states and netplay (CRC32 of the system ROM).</summary>
    public uint Id => Cartridge.Crc32Of(System);

    /// <summary>Reads the set from a folder of the usual file names (fmt_sys.rom, fmt_dos.rom, fmt_fnt.rom, fmt_dic.rom); null
    /// when the system, OS or font ROM is missing or the wrong size.</summary>
    public static TownsRoms? FromFolder(string folder) => Read(folder);

    /// <summary>Reads the set from a folder, a zip (entries by file name, in any folder of the zip) or one of the files (its
    /// folder); null when the system, OS or font ROM is missing or the wrong size. Never throws for a bad path.</summary>
    public static TownsRoms? Read(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            if (File.Exists(path) && Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) return FromZip(path);
            if (File.Exists(path)) path = Path.GetDirectoryName(path) ?? path;
            return FromDirectory(path);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The set found in the library folders (NesCore.Firmware.FirmwareIndex, catalog platform "fmtowns"); null without
    /// the system, OS and font ROMs.</summary>
    public static TownsRoms? FromLibrary()
    {
        var lib = NesCore.Firmware.FirmwareIndex.Current;
        var sys = lib.ReadPick("fmtowns", "sys");
        var dos = lib.ReadPick("fmtowns", "dos");
        var fnt = lib.ReadPick("fmtowns", "font");
        if (sys is not { Length: SystemSize } || dos is not { Length: DosSize } || fnt is not { Length: FontSize }) return null;
        return new TownsRoms(sys, dos, fnt, lib.ReadPick("fmtowns", "dic") is { Length: DictionarySize } d ? d : null);
    }

    static TownsRoms? FromZip(string path)
    {
        using var za = global::System.IO.Compression.ZipFile.OpenRead(path);
        byte[]? Read(string name, int size)
        {
            var e = za.Entries.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && x.Length == size);
            if (e == null) return null;
            using var s = e.Open();
            var b = new byte[size];
            s.ReadExactly(b);
            return b;
        }
        var sys = Read("fmt_sys.rom", SystemSize);
        var dos = Read("fmt_dos.rom", DosSize);
        var fnt = Read("fmt_fnt.rom", FontSize);
        if (sys == null || dos == null || fnt == null) return null;
        return new TownsRoms(sys, dos, fnt, Read("fmt_dic.rom", DictionarySize));
    }

    static TownsRoms? FromDirectory(string folder)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
        byte[]? Read(string name, int size)
        {
            string p = Path.Combine(folder, name);
            if (!File.Exists(p) || new FileInfo(p).Length != size) return null;
            return File.ReadAllBytes(p);
        }
        var sys = Read("fmt_sys.rom", SystemSize);
        var dos = Read("fmt_dos.rom", DosSize);
        var fnt = Read("fmt_fnt.rom", FontSize);
        if (sys == null || dos == null || fnt == null) return null;
        return new TownsRoms(sys, dos, fnt, Read("fmt_dic.rom", DictionarySize));
    }
}

/// <summary>
/// The FM Towns (original Model 1 / 2 class: 80386DX at 16 MHz with an 80387, 512 KB of VRAM, 128 KB of sprite RAM) as a
/// board: the memory map and I/O ports of the FM TOWNS Technical Databook (docs/cleanroom/FMTOWNS.md) wired around
/// <see cref="Cpu386"/>. Time runs in CPU clocks; devices that count in other units (the 307.2 kHz timers, microseconds for the
/// floppy, the sound chips' sample clocks) catch up from that count.
/// </summary>
public sealed partial class Towns : IX86Bus
{
    /// <summary>CPU clock.</summary>
    public const int CpuClock = 16_000_000;
    /// <summary>Main RAM (6 MB: the largest original configuration, which Towns OS and the larger games want).</summary>
    public const int RamSize = 6 << 20;
    public const int VramSize = 0x80000, SpriteRamSize = 0x20000, WaveRamSize = 0x10000, CmosSize = 0x800, LearnRamSize = 0x2000;

    public Cpu386 Cpu { get; }
    public readonly byte[] Ram = new byte[RamSize];
    public readonly byte[] Vram = new byte[VramSize];
    public readonly byte[] SpriteRam = new byte[SpriteRamSize];
    /// <summary>The FMR-compatible text area at C8000h-CEFFFh (text, attribute and kanji VRAM).</summary>
    public readonly byte[] Cvram = new byte[0x7000];
    public readonly byte[] Cmos = new byte[CmosSize];
    public readonly byte[] LearnRam = new byte[LearnRamSize];

    [NonState] TownsRoms? _roms;
    [NonState] byte[] _sysRom = new byte[TownsRoms.SystemSize];
    [NonState] byte[] _dosRom = new byte[TownsRoms.DosSize];
    [NonState] byte[] _fontRom = new byte[TownsRoms.FontSize];
    [NonState] byte[] _dicRom = new byte[TownsRoms.DictionarySize];

    public readonly Pic8259 PicMaster = new(), PicSlave = new();
    public readonly Pit8253 Pit = new(), Pit2 = new();
    public readonly Dmac71071 Dma = new();
    public readonly Rtc58321 Rtc = new();
    public readonly Fdc8877 Fdc = new();

    // memory control
    /// <summary>0404h bit 7: C0000h-CFFFFh is plain RAM (1) or the FMR-compatible VRAM / I/O windows (0).</summary>
    public bool MainMemC0;
    /// <summary>0480h: bit 1 F8000h-FFFFFh is RAM (else the boot ROM), bit 0 the dictionary window is mapped.</summary>
    public byte MemSwitch;
    /// <summary>0484h: dictionary ROM bank.</summary>
    public byte DicBank;
    /// <summary>0020h: why the machine last reset (bit 1 CPU shutdown, bit 0 software reset).</summary>
    public byte ResetReason;
    /// <summary>0020h bit 7: the NMI vector at 0008h-000Bh is write-protected.</summary>
    public bool NmiVectorProtect;

    // timer interrupt control (0060h)
    public bool Tmout0, Tmout1, Tm0Mask, Tm1Mask, SoundGate, Buzzer;
    /// <summary>Clock remainder for the 307.2 kHz timer clock (in CPU clocks x 307200).</summary>
    long _pitRem;
    /// <summary>CPU clock of the last device catch-up.</summary>
    long _devAt;
    long _usRem;

    /// <summary>Frames run since power on.</summary>
    public long FrameCount;

    public Towns()
    {
        Cpu = new Cpu386(this);
        PicMaster.CascadeLine = 7;
        Fdc.DmaToMemory = FdcDmaIn;
        Fdc.DmaFromMemory = FdcDmaOut;
        InitVideo();
    }

    /// <summary>Sets the ROMs (they are copied into the machine's own buffers) and maps them.</summary>
    public void SetRoms(TownsRoms roms)
    {
        ArgumentNullException.ThrowIfNull(roms);
        _roms = roms;
        roms.System.AsSpan(0, TownsRoms.SystemSize).CopyTo(_sysRom);
        roms.Dos.AsSpan(0, TownsRoms.DosSize).CopyTo(_dosRom);
        roms.Font.AsSpan(0, TownsRoms.FontSize).CopyTo(_fontRom);
        if (roms.Dictionary != null) roms.Dictionary.AsSpan(0, TownsRoms.DictionarySize).CopyTo(_dicRom);
        MapAll();
    }

    /// <summary>The ROM set in use, or null.</summary>
    public TownsRoms? Roms => _roms;

    /// <summary>Power on: memory cleared, every chip reset, the CPU at FFFFFFF0h.</summary>
    public void PowerOn()
    {
        Array.Clear(Ram);
        Array.Clear(Vram);
        Array.Clear(SpriteRam);
        Array.Clear(Cvram);
        ResetReason = 0;
        ResetBoard();
    }

    /// <summary>The reset button: RAM and CMOS kept.</summary>
    public void Reset()
    {
        ResetReason = 0;
        ResetBoard();
    }

    void ResetBoard()
    {
        Cpu.Reset();
        PicMaster.Reset();
        PicSlave.Reset();
        PicMaster.CascadeLine = 7;
        Pit.Reset();
        Pit2.Reset();
        Dma.Reset();
        Fdc.Reset();
        MainMemC0 = false;
        MemSwitch = 0;
        DicBank = 0;
        NmiVectorProtect = false;
        AnkCg = false;
        Tmout0 = Tmout1 = Tm0Mask = Tm1Mask = SoundGate = Buzzer = false;
        _pitRem = 0;
        _devAt = Cpu.Cycles;
        _usRem = 0;
        ResetVideo();
        ResetSound();
        ResetInput();
        ResetCd();
        MapAll();
        UpdateIrq();
    }

    /// <summary>Rebuilds what a state load does not restore: the memory map, the page tables' view, the palettes' colours and
    /// the video timing.</summary>
    public void AfterStateLoad()
    {
        MapAll();
        RefreshPalettes();
        UpdateTiming();
    }

    /// <summary>Puts a floppy image into drive <paramref name="drive"/> (null: empty); writes go to the image's overlay.</summary>
    public void InsertFloppy(int drive, MediaImage? image, bool writeProtect = false)
    {
        if ((uint)drive >= Fdc8877.Drives) return;
        Fdc.Images[drive] = image;
        Fdc.Disks[drive] = image == null ? null : FloppyDisk.Parse(image.Data, image.FileName);
        Fdc.Protect[drive] = writeProtect || image is { ReadOnly: true };
        Fdc.DiskChanged[drive] = true;
    }

    // ------------------------------------------------------------------ memory map

    /// <summary>Puts every directly mapped region into the CPU's page table (after a memory-switch write or a state load).</summary>
    void MapAll()
    {
        var c = Cpu;
        c.MapMemory(0, 0xC0000, Ram, 0, true);
        MapC0();
        MapD0();
        c.MapMemory(0xE0000, 0x18000, Ram, 0xE0000, true);
        MapF8();
        c.MapMemory(0x100000, RamSize - 0x100000, Ram, 0x100000, true);
        // VRAM: the single-layer view reads straight from the array; writes go through the packed-pixel mask
        c.UnmapMemory(0x80000000, 0x80000);
        c.MapMemory(0x80100000, VramSize, Vram, 0, false);
        c.MapMemory(0x81000000, SpriteRamSize, SpriteRam, 0, true);
        c.MapMemory(0xC2000000, TownsRoms.DosSize, _dosRom, 0, false);
        c.MapMemory(0xC2080000, TownsRoms.DictionarySize, _dicRom, 0, false);
        c.MapMemory(0xC2100000, TownsRoms.FontSize, _fontRom, 0, false);
        c.MapMemory(0xC2140000, LearnRamSize, LearnRam, 0, true);
        c.UnmapMemory(0xC2200000, 0x1000);
        c.MapMemory(0xFFFC0000, TownsRoms.SystemSize, _sysRom, 0, false);
        c.FlushTlb();
    }

    void MapC0()
    {
        if (MainMemC0) Cpu.MapMemory(0xC0000, 0x10000, Ram, 0xC0000, true);
        else
        {
            Cpu.UnmapMemory(0xC0000, 0x8000);
            // text VRAM reads come straight from the array; writes go through the bus (they set the "text VRAM written" flag)
            // the FMR text VRAM (C8000h) and kanji VRAM (CA000h) are 4 KB each of sprite RAM (at 0 and 2000h, where the BIOS's
            // text renderer reads them back); the rest of the window is plain memory
            Cpu.MapMemory(0xC8000, 0x7000, Cvram, 0, false);
            Cpu.MapMemory(0xC8000, 0x1000, SpriteRam, 0, false);
            Cpu.MapMemory(0xCA000, 0x1000, SpriteRam, 0x2000, false);
            // FF99h bit 0: CA000h-CBFFFh shows the font ROM's ANK patterns (8 x 8 at 3D000h, 8 x 16 at 3D800h) instead
            if (AnkCg) Cpu.MapMemory(0xCA000, 0x2000, _fontRom, 0x3D000, false);
            Cpu.UnmapMemory(0xCF000, 0x1000);
        }
    }

    void MapF8()
    {
        if ((MemSwitch & 2) != 0) Cpu.MapMemory(0xF8000, 0x8000, Ram, 0xF8000, true);
        else Cpu.MapMemory(0xF8000, 0x8000, _sysRom, TownsRoms.SystemSize - 0x8000, false);
    }

    void MapD0()
    {
        // 0480h bit 0: the dictionary ROM's selected 32 KB bank at D0000h and the learning RAM at D8000h (window addresses
        // unverified); otherwise RAM
        if ((MemSwitch & 1) != 0)
        {
            Cpu.MapMemory(0xD0000, 0x8000, _dicRom, (DicBank & 15) * 0x8000, false);
            Cpu.MapMemory(0xD8000, 0x2000, LearnRam, 0, true);
        }
        else Cpu.MapMemory(0xD0000, 0x10000, Ram, 0xD0000, true);
    }

    // ------------------------------------------------------------------ the bus (unmapped memory)

    /// <summary>Sees memory accesses that reach the bus (address, write): the investigation tools' trace; null normally.</summary>
    [NonState] public Action<uint, bool>? MemTrace;

    public byte Read8(uint a)
    {
        MemTrace?.Invoke(a, false);
        if (a - 0x80000000 < 0x80000) return Vram[TwoLayerOffset(a)];
        if (a - 0x81000000 < SpriteRamSize) return SpriteRam[a - 0x81000000];
        if (a - 0xC0000 < 0x8000) return FmrPlaneRead(a - 0xC0000);
        if (a - 0xCF000 < 0x1000) return a >= 0xCFF80 && a < 0xCFFE0 ? MmioRead(a) : CvramHigh[a - 0xCF000];
        if (a - 0xC8000 < 0x7000)
        {
            if (AnkCg && a - 0xCA000 < 0x2000) return _fontRom[0x3D000 + a - 0xCA000];
            if (a < 0xC9000) return SpriteRam[a - 0xC8000];
            if (a - 0xCA000 < 0x1000) return SpriteRam[0x2000 + a - 0xCA000];
            return Cvram[a - 0xC8000];
        }
        if (a - 0xC2100000 < TownsRoms.FontSize) return _fontRom[a - 0xC2100000];
        if (a - 0xC2200000 < 0x1000) return PcmWaveRead((int)(a - 0xC2200000));
        if (a < 0xC0000 || a - 0x100000 < RamSize - 0x100000) return Ram[a]; // RAM the investigation tools took off the map
        return 0xFF;
    }

    public ushort Read16(uint a) => (ushort)(Read8(a) | Read8(a + 1) << 8);
    public uint Read32(uint a) => (uint)(Read16(a) | Read16(a + 2) << 16);

    public void Write8(uint a, byte v)
    {
        MemTrace?.Invoke(a, true);
        if (a - 0x80000000 < 0x80000) { VramWrite8(TwoLayerOffset(a), v); return; }
        if (a - 0x81000000 < SpriteRamSize) { SpriteRam[a - 0x81000000] = v; return; }
        if (a - 0x80100000 < 0x80000) { VramWrite8((int)(a - 0x80100000), v); return; }
        if (a - 0xC0000 < 0x8000) { FmrPlaneWrite(a - 0xC0000, v); return; }
        if (a - 0xC8000 < 0x7000)
        {
            if (a < 0xC9000) SpriteRam[a - 0xC8000] = v;
            else if (a - 0xCA000 < 0x1000) SpriteRam[0x2000 + a - 0xCA000] = v;
            else Cvram[a - 0xC8000] = v;
            TextVramWritten = true;
            return;
        }
        if (a - 0xCF000 < 0x1000)
        {
            if (a >= 0xCFF80 && a < 0xCFFE0) MmioWrite(a, v);
            else CvramHigh[a - 0xCF000] = v;
            return;
        }
        if (a - 0xC2200000 < 0x1000) { PcmWaveWrite((int)(a - 0xC2200000), v); return; }
        if (a - 0xF8000 < 0x8000 || a >= 0xFFFC0000 || a - 0xC2000000 < 0x140000) return; // ROM
        if (a < 0xC0000 || a - 0x100000 < RamSize - 0x100000) Ram[a] = v; // RAM the investigation tools took off the map
    }

    public void Write16(uint a, ushort v)
    {
        Write8(a, (byte)v);
        Write8(a + 1, (byte)(v >> 8));
    }

    public void Write32(uint a, uint v)
    {
        Write16(a, (ushort)v);
        Write16(a + 2, (ushort)(v >> 16));
    }

    /// <summary>The rest of the C8000h-CFFFFh area above the text VRAM (CF000h-CFF7Fh, CFFE0h-CFFFFh).</summary>
    public readonly byte[] CvramHigh = new byte[0x1000];

    /// <summary>The 386 shut down (triple fault): the board resets the CPU and records why (0020h bit 1).</summary>
    public void Shutdown()
    {
        ResetReason |= 2;
        Cpu.Reset();
        MemSwitch = 0;
        MapAll();
    }

    // ------------------------------------------------------------------ interrupts

    /// <summary>Recomputes the interrupt lines into the PICs and the CPU's INTR.</summary>
    void UpdateIrq()
    {
        PicMaster.SetLine(0, (Tmout0 && Tm0Mask) || (Tmout1 && Tm1Mask));
        PicMaster.SetLine(1, KeyboardIrq);
        PicMaster.SetLine(6, Fdc.Irq);
        PicSlave.SetLine(1, CdIrq);
        PicSlave.SetLine(3, VsyncIrq);
        PicSlave.SetLine(5, SoundIrq);
        PicMaster.SetLine(7, PicSlave.Int);
        Cpu.Intr = PicMaster.Int;
    }

    /// <summary>Interrupts taken per IRQ since power on (the investigation tools' counters; not state).</summary>
    [NonState] public readonly long[] IrqTaken = new long[16];
    /// <summary>Sees each interrupt the CPU takes (the investigation tools'; null normally).</summary>
    [NonState] public Action<int>? IrqHook;

    public byte InterruptAck()
    {
        int irq = PicMaster.Acknowledge();
        byte vector;
        if (irq == 7 && (PicMaster.Icw3 & 0x80) != 0 && PicSlave.Int)
        {
            int s = PicSlave.Acknowledge();
            vector = PicSlave.Vector(s);
            IrqTaken[8 + s]++;
            IrqHook?.Invoke(8 + s);
        }
        else
        {
            vector = PicMaster.Vector(irq);
            IrqTaken[irq]++;
            IrqHook?.Invoke(irq);
        }
        UpdateIrq();
        return vector;
    }

    // ------------------------------------------------------------------ DMA for the floppy

    bool FdcDmaIn(byte b)
    {
        if (!Dma.Ready(0) || ((Dma.ModeReg[0] >> 2) & 3) != 1) return false;
        DmaWriteMem(Dma.Address(0), b);
        Dma.Step(0);
        return true;
    }

    int FdcDmaOut()
    {
        if (!Dma.Ready(0) || ((Dma.ModeReg[0] >> 2) & 3) != 2) return -1;
        byte b = DmaReadMem(Dma.Address(0));
        Dma.Step(0);
        return b;
    }

    /// <summary>A DMA write to physical memory (RAM, VRAM; nothing else takes DMA).</summary>
    void DmaWriteMem(uint a, byte v)
    {
        if (a < RamSize && !(a - 0xC0000 < 0x10000 && !MainMemC0)) Ram[a] = v;
        else if (a - 0x80000000 < 0x80000) Vram[TwoLayerOffset(a)] = v;
        else if (a - 0x80100000 < 0x80000) Vram[a - 0x80100000] = v;
        else if (a - 0x81000000 < SpriteRamSize) SpriteRam[a - 0x81000000] = v;
        else if (a < RamSize) Ram[a] = v;
    }

    byte DmaReadMem(uint a)
    {
        if (a < RamSize) return Ram[a];
        if (a - 0x80100000 < 0x80000) return Vram[a - 0x80100000];
        if (a - 0x80000000 < 0x80000) return Vram[TwoLayerOffset(a)];
        return 0xFF;
    }

    // ------------------------------------------------------------------ time

    /// <summary>Brings the timers, floppy, calendar and CD up to the CPU's clock.</summary>
    void CatchUp()
    {
        long now = Cpu.Cycles;
        long d = now - _devAt;
        if (d <= 0) return;
        _devAt = now;
        // the 307.2 kHz timer clock
        _pitRem += d * 307_200;
        int ticks = (int)(_pitRem / CpuClock);
        _pitRem -= (long)ticks * CpuClock;
        if (ticks > 0)
        {
            if (Pit.Advance(0, ticks) > 0) Tmout0 = true;
            bool before = Pit.Out[1];
            Pit.Advance(1, ticks);
            if (!before && Pit.Out[1]) Tmout1 = true;
            Pit.Advance(2, ticks);
        }
        _usRem += d;
        int us = (int)(_usRem / 16);
        _usRem -= us * 16L;
        if (us > 0)
        {
            FreeRun = (ushort)(FreeRun + us);
            IntervalCount -= us;
            while (IntervalCount <= 0)
            {
                IntervalCount += IntervalReload == 0 ? 65536 : IntervalReload;
                IntervalStatus |= (byte)((IntervalStatus & 0x40) != 0 ? 0x20 : 0x40);
            }
            Fdc.Tick(us);
            Rtc.Advance(us);
            CdTick(us);
            KeyboardTick(us);
        }
        UpdateIrq();
    }
}
