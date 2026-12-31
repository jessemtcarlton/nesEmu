using NesCore;

namespace SnesCore;

/// <summary>
/// The Super NES picture processor (the PPU1 and PPU2 chips as one): VRAM, OAM and CGRAM with their access ports, the
/// $2100-$213F registers, the H/V counter latches, and a renderer that draws one scanline at a time (<see cref="RenderLine"/>,
/// in SnesPpu.Render.cs). Written from fullsnes ("SNES PPU ..." chapters) and the SNESdev wiki register pages.
/// </summary>
public sealed partial class SnesPpu
{
    /// <summary>64 KiB of video RAM, as 32K little-endian words.</summary>
    public readonly byte[] Vram = new byte[0x10000];
    /// <summary>544 bytes of object attribute memory: 128 four-byte entries, then the 32-byte high table.</summary>
    public readonly byte[] Oam = new byte[544];
    /// <summary>512 bytes of palette memory: 256 little-endian BGR555 colours.</summary>
    public readonly byte[] Cgram = new byte[512];

    [NonState] readonly Snes _snes;

    // ---------------------------------------------------------------- registers
    internal byte Inidisp = 0x80, Obsel, Bgmode, Mosaic, Setini;
    internal ushort OamAddrReg;
    internal bool OamPriority;
    internal ushort OamAddr; // internal byte address (10 bits)
    byte _oamLatch;
    internal readonly byte[] BgSc = new byte[4];
    internal byte Bg12Nba, Bg34Nba;
    /// <summary>BGnHOFS as written, all 16 bits (the picture uses the low 10; see the write to 210Dh-2114h); BGnVOFS, 10 bits.</summary>
    internal readonly ushort[] Hofs = new ushort[4], Vofs = new ushort[4];
    byte _scrollPrev, _m7Prev;
    internal byte Vmain;
    internal ushort VmAddr;
    ushort _vramBuffer;
    internal byte M7Sel;
    internal short M7A, M7B, M7C, M7D, M7X, M7Y, M7Hofs, M7Vofs;
    internal byte CgAddr;
    bool _cgHigh;
    byte _cgLatch;
    internal byte W12Sel, W34Sel, WObjSel, Wh0, Wh1, Wh2, Wh3, WbgLog, WobjLog, Tm, Ts, Tmw, Tsw, CgWSel, CgAdSub;
    internal byte FixedR, FixedG, FixedB;
    internal bool TimeOver, RangeOver;
    // counters
    internal ushort LatchedH, LatchedV;
    bool _hLatchHigh, _vLatchHigh, _counterLatched;
    byte _ppu1OpenBus, _ppu2OpenBus;

    public SnesPpu(Snes snes)
    {
        _snes = snes;
        InitLuts();
    }

    /// <summary>Forced blank (INIDISP bit 7).</summary>
    internal bool ForcedBlank => (Inidisp & 0x80) != 0;

    /// <summary>Overscan (SETINI bit 2): 239 visible lines instead of 224.</summary>
    internal bool Overscan => (Setini & 0x04) != 0;

    internal bool Interlace => (Setini & 0x01) != 0;

    /// <summary>Power on: registers to their documented reset values; memory is left as it is (it has no defined content).</summary>
    public void Reset()
    {
        Inidisp = 0x80; Obsel = Bgmode = Mosaic = Setini = 0;
        OamAddrReg = OamAddr = 0; OamPriority = false;
        Array.Clear(BgSc); Bg12Nba = Bg34Nba = 0;
        Array.Clear(Hofs); Array.Clear(Vofs);
        Vmain = 0x80; VmAddr = 0; M7Sel = 0;
        W12Sel = W34Sel = WObjSel = Wh0 = Wh1 = Wh2 = Wh3 = WbgLog = WobjLog = Tm = Ts = Tmw = Tsw = CgWSel = CgAdSub = 0;
        FixedR = FixedG = FixedB = 0;
        _oamLatch = 0; _scrollPrev = _m7Prev = 0; _vramBuffer = 0; _cgHigh = false; _cgLatch = 0; CgAddr = 0;
        M7A = M7B = M7C = M7D = M7X = M7Y = M7Hofs = M7Vofs = 0;
        TimeOver = RangeOver = false; LatchedH = LatchedV = 0; _hLatchHigh = _vLatchHigh = _counterLatched = false;
        _ppu1OpenBus = _ppu2OpenBus = 0;
    }

    /// <summary>Start of vertical blank: the OAM address is reloaded from OAMADD (unless in forced blank).</summary>
    internal void StartVblank()
    {
        if (!ForcedBlank) OamAddr = (ushort)(OamAddrReg << 1 & 0x3FF);
        HdTiles?.EndFrame(); // SnesPpu.Hd.cs
    }

    internal void StartFrame()
    {
        TimeOver = RangeOver = false;
        HdTiles?.BeginFrame(256, Overscan ? 239 : 224);
        HiResStartFrame(); // SnesPpu.HiRes.cs
    }

    /// <summary>The H/V counters are copied into OPHCT/OPVCT (a read of SLHV, or WRIO bit 7 going low).</summary>
    internal void LatchCounters()
    {
        LatchedH = (ushort)_snes.HCounter;
        LatchedV = (ushort)_snes.VCounter;
        _counterLatched = true;
    }

    bool VramWritable => ForcedBlank || _snes.InVblank;

    int VramTranslated()
    {
        int a = VmAddr;
        return (Vmain >> 2 & 3) switch
        {
            1 => (a & 0xFF00) | (a & 0x1F) << 3 | (a >> 5 & 7),
            2 => (a & 0xFE00) | (a & 0x3F) << 3 | (a >> 6 & 7),
            3 => (a & 0xFC00) | (a & 0x7F) << 3 | (a >> 7 & 7),
            _ => a,
        } & 0x7FFF;
    }

    void VramIncrement() => VmAddr += (Vmain & 3) switch { 0 => 1, 1 => 32, _ => 128 };

    void VramPrefetch()
    {
        int w = VramTranslated();
        _vramBuffer = (ushort)(Vram[w * 2] | Vram[w * 2 + 1] << 8);
    }

    /// <summary>A write to $2100-$213F.</summary>
    internal void Write(int reg, byte v)
    {
        switch (reg)
        {
            case 0x00:
                if ((Inidisp & 0x80) != 0 && (v & 0x80) == 0 && _snes.VCounter == _snes.VblankStartLine) OamAddr = (ushort)(OamAddrReg << 1 & 0x3FF);
                Inidisp = v;
                break;
            case 0x01: Obsel = v; break;
            case 0x02: OamAddrReg = (ushort)((OamAddrReg & 0x100) | v); OamAddr = (ushort)(OamAddrReg << 1 & 0x3FF); break;
            case 0x03:
                OamAddrReg = (ushort)((OamAddrReg & 0xFF) | (v & 1) << 8);
                OamPriority = (v & 0x80) != 0;
                OamAddr = (ushort)(OamAddrReg << 1 & 0x3FF);
                break;
            case 0x04: WriteOam(v); break;
            case 0x05: Bgmode = v; break;
            case 0x06: Mosaic = v; break;
            case >= 0x07 and <= 0x0A: BgSc[reg - 0x07] = v; break;
            case 0x0B: Bg12Nba = v; break;
            case 0x0C: Bg34Nba = v; break;
            case >= 0x0D and <= 0x14:
            {
                int bg = (reg - 0x0D) >> 1;
                if (bg == 0)
                {
                    short m = (short)(v << 8 | _m7Prev);
                    if ((reg & 1) == 1) M7Hofs = m; else M7Vofs = m;
                    _m7Prev = v;
                }
                // fullsnes "BGnHOFS = (Current<<8) | (Prev&~7) | ((Reg>>8)&7)": the second write takes the low three bits from
                // bits 8-10 of what the first write left, so the register is kept whole here and cut to 10 bits where it is drawn
                if ((reg & 1) == 1)
                    Hofs[bg] = (ushort)(v << 8 | (_scrollPrev & ~7) | (Hofs[bg] >> 8 & 7));
                else
                    Vofs[bg] = (ushort)((v << 8 | _scrollPrev) & 0x3FF);
                _scrollPrev = v;
                break;
            }
            case 0x15: Vmain = v; break;
            case 0x16: VmAddr = (ushort)((VmAddr & 0xFF00) | v); VramPrefetch(); break;
            case 0x17: VmAddr = (ushort)((VmAddr & 0x00FF) | v << 8); VramPrefetch(); break;
            case 0x18:
                if (VramWritable) Vram[VramTranslated() * 2] = v;
                if ((Vmain & 0x80) == 0) VramIncrement();
                break;
            case 0x19:
                if (VramWritable) Vram[VramTranslated() * 2 + 1] = v;
                if ((Vmain & 0x80) != 0) VramIncrement();
                break;
            case 0x1A: M7Sel = v; break;
            case >= 0x1B and <= 0x20:
            {
                short m = (short)(v << 8 | _m7Prev);
                _m7Prev = v;
                switch (reg)
                {
                    case 0x1B: M7A = m; break;
                    case 0x1C: M7B = m; break;
                    case 0x1D: M7C = m; break;
                    case 0x1E: M7D = m; break;
                    case 0x1F: M7X = m; break;
                    default: M7Y = m; break;
                }
                break;
            }
            case 0x21: CgAddr = v; _cgHigh = false; break;
            case 0x22:
                if (!_cgHigh) _cgLatch = v;
                else
                {
                    Cgram[CgAddr * 2] = _cgLatch;
                    Cgram[CgAddr * 2 + 1] = (byte)(v & 0x7F);
                    CgAddr++;
                }
                _cgHigh = !_cgHigh;
                break;
            case 0x23: W12Sel = v; break;
            case 0x24: W34Sel = v; break;
            case 0x25: WObjSel = v; break;
            case 0x26: Wh0 = v; break;
            case 0x27: Wh1 = v; break;
            case 0x28: Wh2 = v; break;
            case 0x29: Wh3 = v; break;
            case 0x2A: WbgLog = v; break;
            case 0x2B: WobjLog = v; break;
            case 0x2C: Tm = v; break;
            case 0x2D: Ts = v; break;
            case 0x2E: Tmw = v; break;
            case 0x2F: Tsw = v; break;
            case 0x30: CgWSel = v; break;
            case 0x31: CgAdSub = v; break;
            case 0x32:
                if ((v & 0x20) != 0) FixedR = (byte)(v & 0x1F);
                if ((v & 0x40) != 0) FixedG = (byte)(v & 0x1F);
                if ((v & 0x80) != 0) FixedB = (byte)(v & 0x1F);
                break;
            case 0x33: Setini = v; break;
        }
    }

    void WriteOam(byte v)
    {
        int a = OamAddr;
        if (a < 0x200)
        {
            if ((a & 1) == 0) _oamLatch = v;
            else
            {
                Oam[a - 1] = _oamLatch;
                Oam[a] = v;
            }
        }
        else Oam[0x200 | (a & 0x1F)] = v;
        OamAddr = (ushort)((a + 1) & 0x3FF);
    }

    /// <summary>A read of $2134-$213F; other PPU addresses return the PPU1 open bus (the caller handles the CPU's open bus).</summary>
    internal byte Read(int reg, byte cpuOpenBus)
    {
        switch (reg)
        {
            case 0x34: case 0x35: case 0x36:
            {
                int p = M7A * (sbyte)(M7B >> 8);
                return _ppu1OpenBus = (byte)(p >> ((reg - 0x34) * 8));
            }
            case 0x37:
                if ((_snes.Wrio & 0x80) != 0) LatchCounters();
                return cpuOpenBus;
            case 0x38:
            {
                int a = OamAddr;
                byte v = a < 0x200 ? Oam[a] : Oam[0x200 | (a & 0x1F)];
                OamAddr = (ushort)((a + 1) & 0x3FF);
                return _ppu1OpenBus = v;
            }
            case 0x39:
            {
                byte v = (byte)_vramBuffer;
                if ((Vmain & 0x80) == 0) { VramPrefetch(); VramIncrement(); }
                return _ppu1OpenBus = v;
            }
            case 0x3A:
            {
                byte v = (byte)(_vramBuffer >> 8);
                if ((Vmain & 0x80) != 0) { VramPrefetch(); VramIncrement(); }
                return _ppu1OpenBus = v;
            }
            case 0x3B:
            {
                byte v;
                if (!_cgHigh) v = Cgram[CgAddr * 2];
                else
                {
                    v = (byte)((Cgram[CgAddr * 2 + 1] & 0x7F) | (_ppu2OpenBus & 0x80));
                    CgAddr++;
                }
                _cgHigh = !_cgHigh;
                return _ppu2OpenBus = v;
            }
            case 0x3C:
            {
                byte v = _hLatchHigh ? (byte)((LatchedH >> 8 & 1) | (_ppu2OpenBus & 0xFE)) : (byte)LatchedH;
                _hLatchHigh = !_hLatchHigh;
                return _ppu2OpenBus = v;
            }
            case 0x3D:
            {
                byte v = _vLatchHigh ? (byte)((LatchedV >> 8 & 1) | (_ppu2OpenBus & 0xFE)) : (byte)LatchedV;
                _vLatchHigh = !_vLatchHigh;
                return _ppu2OpenBus = v;
            }
            case 0x3E:
                return _ppu1OpenBus = (byte)((TimeOver ? 0x80 : 0) | (RangeOver ? 0x40 : 0) | (_ppu1OpenBus & 0x10) | 0x01);
            case 0x3F:
            {
                byte v = (byte)((_snes.Field ? 0x80 : 0) | (_counterLatched ? 0x40 : 0) | (_ppu2OpenBus & 0x20) | (_snes.Pal ? 0x10 : 0) | 0x03);
                if ((_snes.Wrio & 0x80) != 0) _counterLatched = false;
                _hLatchHigh = _vLatchHigh = false;
                return _ppu2OpenBus = v;
            }
            default:
                // $2104-$2106, $2108-$210A, $2114-$2116, $2118-$211A, $2124-$2126, $2128-$212A: PPU1 open bus
                if (reg is 0x04 or 0x05 or 0x06 or 0x08 or 0x09 or 0x0A or 0x14 or 0x15 or 0x16 or 0x18 or 0x19 or 0x1A
                    or 0x24 or 0x25 or 0x26 or 0x28 or 0x29 or 0x2A) return _ppu1OpenBus;
                return cpuOpenBus;
        }
    }

    internal bool StateIsConsistent() => OamAddr < 0x400;
}
