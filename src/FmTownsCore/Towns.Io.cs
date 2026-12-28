using NesCore;
namespace FmTownsCore;

// The I/O ports (FM TOWNS Technical Databook chapter 3 and the port pages listed in docs/cleanroom/FMTOWNS.md). Ports are byte
// wide; word and doubleword accesses are split into bytes except where a register is a word (CRTC data, the VRAM mask).
public sealed partial class Towns
{
    /// <summary>Serial ROM state (0032h): the bit position and the last clock / reset levels.</summary>
    public int SerialRomBit;
    public bool SerialRomClk, SerialRomReset;
    [NonState] static readonly byte[] SerialRomData = BuildSerialRom();

    // "0" + "FUJITSU" + 38 x Fh + 0101h (the machine type) + a serial number (here 000000001) + 00000h, MSB first: 256 bits
    static byte[] BuildSerialRom()
    {
        var bits = new List<int>();
        void Nib(int n) { for (int i = 3; i >= 0; i--) bits.Add((n >> i) & 1); }
        Nib(0);
        foreach (char ch in "FUJITSU") { Nib(ch >> 4); Nib(ch & 15); }
        for (int i = 0; i < 38; i++) Nib(15);
        Nib(0); Nib(1); Nib(0); Nib(1);
        for (int i = 0; i < 8; i++) Nib(0);
        Nib(1);
        while (bits.Count < 256) bits.Add(0);
        var r = new byte[256];
        for (int i = 0; i < 256; i++) r[i] = (byte)bits[i];
        return r;
    }

    /// <summary>Sees every byte port access (port, value, write): the investigation tools' trace; null normally.</summary>
    [NonState] public Action<ushort, byte, bool>? IoTrace;
    /// <summary>Replaces what a port read returns (the investigation tools' experiments; null normally).</summary>
    [NonState] public Func<ushort, byte, byte>? InFilter;

    public byte In8(ushort port)
    {
        byte v = InPort(port);
        if (InFilter != null) v = InFilter(port, v);
        IoTrace?.Invoke(port, v, false);
        return v;
    }

    byte InPort(ushort port)
    {
        CatchUp();
        switch (port)
        {
            case 0x00: return PicMaster.ReadCommand();
            case 0x02: return PicMaster.ReadData();
            case 0x10: return PicSlave.ReadCommand();
            case 0x12: return PicSlave.ReadData();
            case 0x20:
            {
                byte r = ResetReason;
                ResetReason &= 0xFC;
                return r;
            }
            case 0x26: return (byte)FreeRun;
            case 0x27: return (byte)(FreeRun >> 8);
            case 0x28: return NmiMask;
            case 0x68: { byte r = IntervalStatus; IntervalStatus &= 0x80; return r; }
            case 0x6C: return 0x00;
            case 0x30: return 0x01;  // 386DX, machine ID bits 7-3 = 0
            case 0x31: return 0x01;  // Model 1 / 2
            case 0x32: return (byte)((SerialRomReset ? 0x80 : 0) | (SerialRomClk ? 0x40 : 0) | SerialRomData[SerialRomBit & 255]);
            case 0x40: return Pit.ReadCounter(0);
            case 0x42: return Pit.ReadCounter(1);
            case 0x44: return Pit.ReadCounter(2);
            case 0x50: return Pit2.ReadCounter(0);
            case 0x52: return Pit2.ReadCounter(1);
            case 0x54: return Pit2.ReadCounter(2);
            case 0x60:
                return (byte)((SoundGate ? 0x10 : 0) | (Tm1Mask ? 8 : 0) | (Tm0Mask ? 4 : 0) | (Tmout1 ? 2 : 0) | (Tmout0 ? 1 : 0));
            case 0x70: return Rtc.ReadData();
            case >= 0xA0 and <= 0xAF: return Dma.Read(port - 0xA0);
            case 0x200: { byte s = Fdc.ReadStatus(); UpdateIrq(); return s; }
            case 0x202: return Fdc.TrackReg;
            case 0x204: return Fdc.SectorReg;
            case 0x206: return Fdc.ReadData();
            case 0x208: return Fdc.ReadDriveStatus();
            case 0x20E: return 0;
            case 0x400: return 0xFE;
            case 0x404: return (byte)(MainMemC0 ? 0x80 : 0);
            case 0x440: return CrtcIndex;
            case 0x442: return (byte)CrtcRead();
            case 0x443: return (byte)(CrtcRead() >> 8);
            case 0x448: return VocIndex;
            case 0x44C: return VocStatusRead();
            case 0x450: return SpriteIndex;
            case 0x452: return SpriteRegRead();
            case 0x458: return VramMaskIndex;
            case 0x45A: return (byte)(VramMask >> (VramMaskIndex == 1 ? 16 : 0));
            case 0x45B: return (byte)(VramMask >> (VramMaskIndex == 1 ? 24 : 8));
            case 0x480: return MemSwitch;
            case 0x484: return DicBank;
            case 0x48A: return 0x06; // no IC memory card
            case >= 0x4C0 and <= 0x4CD: return CdRead(port);
            case 0x4D0: return PadRead(0);
            case 0x4D2: return PadRead(1);
            case 0x4D5: return SoundMute;
            case 0x4D8: return Fm.ReadStatus();
            case >= 0x4E0 and <= 0x4E3: return Volume[port - 0x4E0];
            case 0x4E9: return SoundIrqCause();
            case 0x4EA: return PcmIrqMask;
            case 0x4EB: { byte f = PcmIrqFlags; PcmIrqFlags = 0; UpdateIrq(); return f; }
            case 0x4EC: return AudioReg;
            case 0x5C8: { byte f = (byte)(TextVramWritten ? 0x80 : 0); TextVramWritten = false; return f; }
            case 0x5E8: return (byte)(RamSize >> 20);
            case 0x5EC: return 0x80; // no speed control
            case 0x600: return KeyboardReadData();
            case 0x602: return KeyboardStatus();
            case 0x604: return (byte)(KeyboardIrqFlag ? 1 : 0);
            case 0x800: return 0x00;
            case 0xA02: return 0x85; // USART: transmitter empty and ready, DSR
            case >= 0x3000 and <= 0x3FFF: return (port & 1) == 0 ? Cmos[(port - 0x3000) >> 1] : (byte)0xFF;
            case 0xFD90: return PaletteIndex;
            case 0xFD92: return PaletteRead(0);
            case 0xFD94: return PaletteRead(1);
            case 0xFD96: return PaletteRead(2);
            case >= 0xFD98 and <= 0xFD9F: return FmrPalette[port - 0xFD98];
            case 0xFDA0: return SubStatus();
            case >= 0xFF80 and <= 0xFFDF: return MmioRead(0xCFF00u + (uint)(port & 0xFF)); // the FMR registers also as I/O ports
            default: return 0xFF;
        }
    }

    public ushort In16(ushort port)
    {
        if (port == 0x442) { CatchUp(); return CrtcRead(); }
        if (port == 0x45A) return (ushort)(VramMask >> (VramMaskIndex == 1 ? 16 : 0));
        if (port == 0x30) return 0x0101;
        if (port == 0x26) { CatchUp(); return (ushort)FreeRun; }
        return (ushort)(In8(port) | In8((ushort)(port + 1)) << 8);
    }

    public uint In32(ushort port) => (uint)(In16(port) | In16((ushort)(port + 2)) << 16);

    public void Out8(ushort port, byte v)
    {
        IoTrace?.Invoke(port, v, true);
        CatchUp();
        switch (port)
        {
            case 0x00: PicMaster.WriteCommand(v); break;
            case 0x02: PicMaster.WriteData(v); break;
            case 0x10: PicSlave.WriteCommand(v); break;
            case 0x12: PicSlave.WriteData(v); break;
            case 0x20:
                NmiVectorProtect = (v & 0x80) != 0;
                if ((v & 1) != 0)
                {
                    ResetReason |= 1;
                    Cpu.Reset();
                    MemSwitch = 0;
                    MapAll();
                }
                break;
            case 0x32:
            {
                bool reset = (v & 0x80) != 0, clk = (v & 0x40) != 0;
                if (SerialRomReset && !reset) SerialRomBit = 0;
                else if (!SerialRomClk && clk) SerialRomBit = (SerialRomBit + 1) & 255;
                SerialRomReset = reset;
                SerialRomClk = clk;
                break;
            }
            case 0x28: NmiMask = v; break;
            case 0x68: IntervalStatus = (byte)((IntervalStatus & 0x7F) | (v & 0x80)); break;
            case 0x6A: IntervalReload = (ushort)((IntervalReload & 0xFF00) | v); break;
            case 0x6B: IntervalReload = (ushort)((IntervalReload & 0x00FF) | v << 8); IntervalCount = IntervalReload == 0 ? 65536 : IntervalReload; break;
            case 0x6C: Cpu.Cycles += CpuClock / 1_000_000; break; // a 1 µs wait
            case 0x40: Pit.WriteCounter(0, v); break;
            case 0x42: Pit.WriteCounter(1, v); Tmout1 = false; break;
            case 0x44: Pit.WriteCounter(2, v); break;
            case 0x46: Pit.WriteControl(v); if ((v >> 6) == 1) Tmout1 = false; break;
            case 0x50: Pit2.WriteCounter(0, v); break;
            case 0x52: Pit2.WriteCounter(1, v); break;
            case 0x54: Pit2.WriteCounter(2, v); break;
            case 0x56: Pit2.WriteControl(v); break;
            case 0x60:
                if ((v & 0x80) != 0) Tmout0 = false;
                SoundGate = (v & 4) != 0;
                Tm1Mask = (v & 2) != 0;
                Tm0Mask = (v & 1) != 0;
                break;
            case 0x70: Rtc.WriteData(v); break;
            case 0x80: Rtc.WriteCommand(v); break;
            case >= 0xA0 and <= 0xAF: Dma.Write(port - 0xA0, v); CdDmaKick(); break;
            case 0x200: Fdc.WriteCommand(v); break;
            case 0x202: Fdc.TrackReg = v; break;
            case 0x204: Fdc.SectorReg = v; break;
            case 0x206: Fdc.WriteData(v); break;
            case 0x208: Fdc.DriveControl = v; break;
            case 0x20C: Fdc.WriteDriveSelect(v); break;
            case 0x404:
                if (MainMemC0 != ((v & 0x80) != 0)) { MainMemC0 = (v & 0x80) != 0; MapC0(); Cpu.FlushTlb(); }
                break;
            case 0x440: CrtcIndex = (byte)(v & 0x1F); break;
            case 0x442: CrtcWrite((ushort)((Crtc[CrtcIndex] & 0xFF00) | v)); break;
            case 0x443: CrtcWrite((ushort)((Crtc[CrtcIndex] & 0x00FF) | v << 8)); break;
            case 0x448: VocIndex = (byte)(v & 1); break;
            case 0x44A: Voc[VocIndex] = v; break;
            case 0x450: SpriteIndex = (byte)(v & 7); break;
            case 0x452: SpriteRegWrite(v); break;
            case 0x458: VramMaskIndex = (byte)(v & 1); break;
            case 0x45A: SetMaskByte(0, v); break;
            case 0x45B: SetMaskByte(1, v); break;
            case 0x480:
                MemSwitch = (byte)(v & 3);
                MapF8();
                MapD0();
                Cpu.FlushTlb();
                break;
            case 0x484:
                DicBank = (byte)(v & 15);
                MapD0();
                Cpu.FlushTlb();
                break;
            case >= 0x4C0 and <= 0x4CD: CdWrite(port, v); break;
            case 0x4D5: SoundMute = v; break;
            case 0x4D6: PadOutput(v); break;
            case 0x4D8: RunSound(); Fm.WriteAddress(0, v); break;
            case 0x4DA: RunSound(); Fm.WriteData(0, v); break;
            case 0x4DC: RunSound(); Fm.WriteAddress(1, v); break;
            case 0x4DE: RunSound(); Fm.WriteData(1, v); break;
            case >= 0x4E0 and <= 0x4E3: Volume[port - 0x4E0] = v; break;
            case 0x4EA: PcmIrqMask = v; break;
            case 0x4EC: AudioReg = v; break;
            case >= 0x4F0 and <= 0x4F8: RunSound(); PcmWrite(port - 0x4F0, v); break;
            case 0x5CA: VsyncIrq = false; break;
            case 0x600: KeyboardWriteData(v); break;
            case 0x602: KeyboardCommand(v); break;
            case 0x604: KeyboardIrqEnable = (v & 1) != 0; break;
            case >= 0x3000 and <= 0x3FFF:
                if ((port & 1) == 0) { Cmos[(port - 0x3000) >> 1] = v; CmosUsed = true; }
                break;
            case 0xFD90: PaletteIndex = v; break;
            case 0xFD92: PaletteWrite(0, v); break;
            case 0xFD94: PaletteWrite(1, v); break;
            case 0xFD96: PaletteWrite(2, v); break;
            case >= 0xFD98 and <= 0xFD9F: FmrPalette[port - 0xFD98] = (byte)(v & 15); FmrPaletteWritten = true; break;
            case 0xFDA0: CrtOutput = v; break;
            case >= 0xFF80 and <= 0xFFDF: MmioWrite(0xCFF00u + (uint)(port & 0xFF), v); break;
        }
        UpdateIrq();
    }

    public void Out16(ushort port, ushort v)
    {
        if (port == 0x442) { CatchUp(); CrtcWrite(v); UpdateIrq(); return; }
        if (port == 0x45A) { SetMaskByte(0, (byte)v); SetMaskByte(1, (byte)(v >> 8)); return; }
        Out8(port, (byte)v);
        Out8((ushort)(port + 1), (byte)(v >> 8));
    }

    public void Out32(ushort port, uint v)
    {
        Out16(port, (ushort)v);
        Out16((ushort)(port + 2), (ushort)(v >> 16));
    }

    /// <summary>0028h: the NMI mask (bit 0).</summary>
    public byte NmiMask;
    /// <summary>The free-running microsecond counter at 0026h (later models; the boot ROMs time their waits with it).</summary>
    public ushort FreeRun;
    /// <summary>Interval timer II (006Ah reload, counting microseconds; 0068h status: bit 7 disabled, bit 6 fired, bit 5 fired twice).</summary>
    public ushort IntervalReload;
    public int IntervalCount = 65536;
    public byte IntervalStatus = 0x80;

    /// <summary>The CMOS has been written since the machine powered on (the apps then keep it as the save file).</summary>
    public bool CmosUsed;

    // ------------------------------------------------------------------ memory-mapped I/O at CFF80h-CFFDFh

    byte MmioRead(uint a)
    {
        switch (a)
        {
            case 0xCFF80: return 0x08;
            case 0xCFF81: return FmrUpdateMode;
            case 0xCFF83: return FmrPageSelect;
            case 0xCFF84: return 0;
            case 0xCFF86:
                CatchUp();
                return (byte)(0x10 | (InHsync ? 0x80 : 0) | (InVsync ? 4 : 0));
            case 0xCFF94: return 0x80;
            case 0xCFF96: return KanjiRead(false);
            case 0xCFF97: return KanjiRead(true);
            case 0xCFF98: Buzzer = true; return 0;
            default: return 0;
        }
    }

    /// <summary>Sees writes to the memory-mapped registers (the investigation tools' trace; not state).</summary>
    [NonState] public Action<uint, byte>? MmioLog;

    void MmioWrite(uint a, byte v)
    {
        MmioLog?.Invoke(a, v);
        switch (a)
        {
            case 0xCFF81: FmrUpdateMode = v; break;
            case 0xCFF82: FmrDisplayMode = v; break;
            case 0xCFF83: FmrPageSelect = v; break;
            case 0xCFF94: KanjiCode = (ushort)((KanjiCode & 0xFF) | v << 8); break;
            case 0xCFF95: KanjiCode = (ushort)((KanjiCode & 0xFF00) | v); KanjiRow = 0; break;
            case 0xCFF98: Buzzer = false; break;
            case 0xCFF99:
                if (AnkCg != ((v & 1) != 0)) { AnkCg = (v & 1) != 0; MapC0(); Cpu.FlushTlb(); }
                break;
        }
    }

    // ------------------------------------------------------------------ kanji font access (CFF94h-CFF97h)

    public ushort KanjiCode;
    public int KanjiRow;
    public bool AnkCg;

    /// <summary>The font ROM offset of a JIS code's 16 x 16 glyph (32 bytes, two bytes a row, left byte first). The ROM keeps
    /// the glyphs in lines of 32: a JIS row's columns 21h-40h, 41h-60h and 61h-7Eh are three blocks, and eight rows' blocks are
    /// stored together (block 0 of the eight rows, then block 1, then block 2): rows 21h-28h from glyph 0, the extension rows
    /// 29h-2Fh from glyph 768, the kanji rows from 30h at glyph 1024. Read off the font ROM's own layout.</summary>
    int KanjiOffset()
    {
        int hi = (KanjiCode >> 8) & 0x7F, lo = KanjiCode & 0x7F;
        if (hi < 0x21 || lo < 0x21) return 0;
        int block = (lo - 0x21) >> 5, pos = (lo - 0x21) & 31;
        int glyph;
        if (hi < 0x29) glyph = block * 256 + (hi - 0x21) * 32 + pos;
        else if (hi < 0x30) glyph = 768 + (hi - 0x29) * 32 + pos;
        else glyph = 1024 + ((hi - 0x30) >> 3) * 768 + block * 256 + ((hi - 0x30) & 7) * 32 + pos;
        return glyph * 32 % TownsRoms.FontSize;
    }

    byte KanjiRead(bool low)
    {
        int o = KanjiOffset() + KanjiRow * 2 + (low ? 1 : 0);
        byte b = _fontRom[o % TownsRoms.FontSize];
        if (low) KanjiRow = (KanjiRow + 1) & 15;
        return b;
    }
}
