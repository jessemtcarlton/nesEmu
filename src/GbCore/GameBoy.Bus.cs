namespace GbCore;

/// <summary>The CPU's view of the address space (Pan Docs "Memory Map", "Hardware Registers"). Unmapped registers and unused
/// register bits read as 1 (GBCTR 3.1: the internal bus is precharged high).</summary>
public sealed partial class GameBoy
{
    /// <summary>A CPU read (no cycle: <see cref="CpuRead"/> runs the cycle first).</summary>
    byte Read(ushort a)
    {
        if (a < 0x8000)
        {
            if (_bootMapped && (a < 0x100 || (_bootRom!.Length == 0x900 && a >= 0x200 && a < 0x900))) return _bootRom![a];
            if (OamDmaActive && DmaConflict(a)) return _dmaByte;
            return _cheatPatches is { } cp ? cp.Apply(a, Cart!.ReadRom(a)) : Cart!.ReadRom(a);
        }
        if (a < 0xA000)
        {
            if (OamDmaActive && DmaConflict(a)) return _dmaByte;
            return Ppu.VramReadable ? Ppu.Vram[VramBankOffset + (a - 0x8000)] : (byte)0xFF;
        }
        if (a < 0xC000)
        {
            if (OamDmaActive && DmaConflict(a)) return _dmaByte;
            return Cart!.ReadRam(a);
        }
        if (a < 0xFE00)
        {
            if (OamDmaActive && DmaConflict(a)) return _dmaByte;
            return _wram[WramOffset(a)];
        }
        if (a < 0xFF00) return ReadOam(a);
        if (a < 0xFF80) return ReadIo(a);
        if (a < 0xFFFF) return _hram[a - 0xFF80];
        return IE;
    }

    void Write(ushort a, byte v)
    {
        if (a < 0x8000)
        {
            if (OamDmaActive && DmaConflict(a)) return;
            Cart!.WriteRom(a, v);
            return;
        }
        if (a < 0xA000)
        {
            if (OamDmaActive && DmaConflict(a)) return;
            if (Ppu.VramWritable) Ppu.Vram[VramBankOffset + (a - 0x8000)] = v;
            return;
        }
        if (a < 0xC000)
        {
            if (OamDmaActive && DmaConflict(a)) return;
            Cart!.WriteRam(a, v);
            return;
        }
        if (a < 0xFE00)
        {
            if (OamDmaActive && DmaConflict(a)) return;
            _wram[WramOffset(a)] = v;
            return;
        }
        if (a < 0xFF00) { WriteOam(a, v); return; }
        if (a < 0xFF80) { WriteIo(a, v); return; }
        if (a < 0xFFFF) { _hram[a - 0xFF80] = v; return; }
        IE = v;
    }

    int VramBankOffset => CgbMode && (Ppu.Vbk & 1) != 0 ? 0x2000 : 0;

    /// <summary>Offset in <see cref="_wram"/> of 0xC000-0xFDFF (0xE000-0xFDFF echoes 0xC000-0xDDFF).</summary>
    int WramOffset(int a)
    {
        a &= 0x1FFF;
        return a < 0x1000 ? a : (CgbMode ? _wramBank : 1) * 0x1000 + (a - 0x1000);
    }

    byte ReadOam(ushort a)
    {
        if (OamDmaActive) return 0xFF;
        if (!Ppu.OamReadable)
        {
            if (!_cgbHardware && Ppu.OamBugRowActive) Ppu.OamBugRead();
            return 0xFF;
        }
        if (a < 0xFEA0) return Ppu.Oam[a - 0xFE00];
        // the unused area: 0 on DMG; on CGB (revision E behaviour) the high nibble of the low address byte, twice (Pan Docs "FEA0–FEFF range")
        return _cgbHardware ? (byte)((a & 0xF0) | (a >> 4 & 0x0F)) : (byte)0;
    }

    void WriteOam(ushort a, byte v)
    {
        if (OamDmaActive) return;
        if (!Ppu.OamWritable)
        {
            if (!_cgbHardware && Ppu.OamBugRowActive) Ppu.OamBugWrite();
            return;
        }
        if (a < 0xFEA0) Ppu.Oam[a - 0xFE00] = v;
    }

    byte ReadIo(ushort a)
    {
        switch (a)
        {
            case 0xFF00: return (byte)(0xC0 | _joypadSelect | JoypadLines());
            case 0xFF01: return Serial.Sb;
            case 0xFF02: return Serial.ReadSc();
            case 0xFF04: return Timer.Div;
            case 0xFF05: return Timer.Tima;
            case 0xFF06: return Timer.Tma;
            case 0xFF07: return Timer.Tac;
            case 0xFF0F: return (byte)(IF | 0xE0);
            case >= 0xFF10 and <= 0xFF3F: return Apu.ReadRegister(a);
            case 0xFF40: return Ppu.Lcdc;
            case 0xFF41: return Ppu.ReadStat();
            case 0xFF42: return Ppu.Scy;
            case 0xFF43: return Ppu.Scx;
            case 0xFF44: return Ppu.Ly;
            case 0xFF45: return Ppu.Lyc;
            case 0xFF46: return _dmaRegister;
            case 0xFF47: return Ppu.Bgp;
            case 0xFF48: return Ppu.Obp0;
            case 0xFF49: return Ppu.Obp1;
            case 0xFF4A: return Ppu.Wy;
            case 0xFF4B: return Ppu.Wx;
            case 0xFF4D: return CgbMode ? (byte)(0x7E | (_doubleSpeed ? 0x80 : 0) | (_speedArmed ? 1 : 0)) : (byte)0xFF;
            case 0xFF4F: return _cgbHardware ? (byte)(0xFE | Ppu.Vbk) : (byte)0xFF; // readable in compatibility mode too (Mooneye boot_hwio-C)
            case 0xFF55: return CgbMode ? ReadHdma5() : (byte)0xFF;
            case 0xFF56: return CgbMode ? (byte)(0x3C | (_rp & 0xC1) | 2) : (byte)0xFF; // bit 1 = 1: no infrared light received
            case 0xFF68: return _cgbHardware ? (byte)(Ppu.Bcps | 0x40) : (byte)0xFF;
            case 0xFF69: return CgbMode ? Ppu.ReadBgpd() : (byte)0xFF;
            case 0xFF6A: return _cgbHardware ? (byte)(Ppu.Ocps | 0x40) : (byte)0xFF;
            case 0xFF6B: return CgbMode ? Ppu.ReadObpd() : (byte)0xFF;
            case 0xFF6C: return CgbMode ? (byte)(0xFE | Ppu.Opri) : (byte)0xFF;
            case 0xFF70: return CgbMode ? (byte)(0xF8 | _wramBank) : (byte)0xFF;
            case 0xFF72: return _cgbHardware ? _ff72 : (byte)0xFF;
            case 0xFF73: return _cgbHardware ? _ff73 : (byte)0xFF;
            case 0xFF74: return CgbMode ? _ff74 : (byte)0xFF;
            case 0xFF75: return _cgbHardware ? (byte)(_ff75 | 0x8F) : (byte)0xFF;
            case 0xFF76: return _cgbHardware ? Apu.Pcm12 : (byte)0xFF;
            case 0xFF77: return _cgbHardware ? Apu.Pcm34 : (byte)0xFF;
            default: return 0xFF;
        }
    }

    void WriteIo(ushort a, byte v)
    {
        switch (a)
        {
            case 0xFF00: _joypadSelect = (byte)(v & 0x30); UpdateJoypad(); break;
            case 0xFF01: Serial.Sb = v; break;
            case 0xFF02: Serial.WriteSc(v); break;
            case 0xFF04: Timer.WriteDiv(); break;
            case 0xFF05: Timer.WriteTima(v); break;
            case 0xFF06: Timer.WriteTma(v); break;
            case 0xFF07: Timer.WriteTac(v); break;
            case 0xFF0F: IF = (byte)(v | 0xE0); break;
            case >= 0xFF10 and <= 0xFF3F: Apu.WriteRegister(a, v); break;
            case 0xFF40: Ppu.WriteLcdc(v); break;
            case 0xFF41: Ppu.WriteStat(v); break;
            case 0xFF42: Ppu.Scy = v; break;
            case 0xFF43: Ppu.Scx = v; break;
            case 0xFF45: Ppu.WriteLyc(v); break;
            case 0xFF46: StartOamDma(v); break;
            case 0xFF47: Ppu.WriteBgp(v); break;
            case 0xFF48: Ppu.WriteObp0(v); break;
            case 0xFF49: Ppu.WriteObp1(v); break;
            case 0xFF4A: Ppu.Wy = v; break;
            case 0xFF4B: Ppu.Wx = v; break;
            case 0xFF4C:
                if (_bootMapped && _cgbHardware) _key0 = v; // locked once the boot ROM is unmapped (Pan Docs "FF4C — SYS")
                break;
            case 0xFF4D: if (CgbMode) _speedArmed = (v & 1) != 0; break;
            case 0xFF4F: if (CgbMode) Ppu.Vbk = (byte)(v & 1); break;
            case 0xFF50:
                if ((v & 1) != 0 && _bootMapped) BootRomFinished();
                break;
            case 0xFF51: if (CgbMode) _hdmaSrc = (ushort)((_hdmaSrc & 0x00FF) | v << 8); break;
            case 0xFF52: if (CgbMode) _hdmaSrc = (ushort)((_hdmaSrc & 0xFF00) | (v & 0xF0)); break;
            case 0xFF53: if (CgbMode) _hdmaDst = (ushort)((_hdmaDst & 0x00FF) | (v & 0x1F) << 8); break;
            case 0xFF54: if (CgbMode) _hdmaDst = (ushort)((_hdmaDst & 0xFF00) | (v & 0xF0)); break;
            case 0xFF55: if (CgbMode) WriteHdma5(v); break;
            case 0xFF56: if (CgbMode) _rp = (byte)(v & 0xC1); break;
            case 0xFF68: if (CgbMode) Ppu.Bcps = (byte)(v & 0xBF); break;
            case 0xFF69: if (CgbMode) Ppu.WriteBgpd(v); break;
            case 0xFF6A: if (CgbMode) Ppu.Ocps = (byte)(v & 0xBF); break;
            case 0xFF6B: if (CgbMode) Ppu.WriteObpd(v); break;
            case 0xFF6C: if (_bootMapped && _cgbHardware) Ppu.Opri = (byte)(v & 1); break;
            case 0xFF70: if (CgbMode) { _wramBank = (byte)(v & 7); if (_wramBank == 0) _wramBank = 1; } break;
            case 0xFF72: if (_cgbHardware) _ff72 = v; break;
            case 0xFF73: if (_cgbHardware) _ff73 = v; break;
            case 0xFF74: if (CgbMode) _ff74 = v; break;
            case 0xFF75: if (_cgbHardware) _ff75 = (byte)(v & 0x70); break;
        }
    }

    /// <summary>The boot ROM wrote 0xFF50: it is unmapped for good; on CGB, DMG compatibility mode (KEY0 bit 2) takes effect.</summary>
    void BootRomFinished()
    {
        _bootMapped = false;
        if (_cgbHardware && (_key0 & 0x04) != 0) { _dmgCompat = true; Ppu.Vbk = 0; _wramBank = 1; }
    }
}
