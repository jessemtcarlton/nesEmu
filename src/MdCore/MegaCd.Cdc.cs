using NesCore.Media;

namespace MdCore;

// The CD-ROM decoder (an LC8951 as the Mega-CD Hardware Manual describes it): the drive's sectors go into a 16 KB buffer (from
// the header on, at the write address WA, the pointer PT left at the header, WA moved on by 2352), the decoder
// interrupt (DECI, sub-CPU level 5 when DECIEN) marks each one; the host transfer (DTTRG) moves DBC + 1 bytes from the data
// address DAC to the destination in FF8004h's DD bits: the main CPU's or the sub CPU's host data register (read a word at a
// time, DSR set while one is ready), the PCM wave RAM, program RAM or Word RAM by DMA (to the address of FF800Ah); EDT is set at
// the end with the transfer-end interrupt (DTEI). The register file: FF8005h's low nibble selects a register, FF8007h reads or
// writes it and moves the selection on. Docs/cleanroom/SEGACD.md has the register list and what is assumed.
public sealed partial class MegaCd
{
    const int CdcBufferSize = 0x4000;

    readonly byte[] _cdcBuffer = new byte[CdcBufferSize];
    int _cdcAddr;
    ushort _dmaAddr;
    byte _ifctrl, _ctrl0, _ctrl1, _sbout, _ifstat = 0xFF;
    ushort _dbc, _dac, _wa, _pt;
    readonly byte[] _head = new byte[4], _stat = new byte[4];
    int _dd;
    bool _edt, _dsr;
    /// <summary>A host transfer to a host data register is running (DBC counts down).</summary>
    bool _hostXfer;

    // IFSTAT bits (active low)
    const byte IfDtei = 0x40, IfDeci = 0x20, IfDtbsy = 0x08, IfDten = 0x02;

    void ResetCdc()
    {
        Array.Clear(_cdcBuffer);
        _cdcAddr = 0; _dmaAddr = 0;
        _dd = 0; _edt = _dsr = false;
        ResetCdcRegisters();
    }

    /// <summary>The LC8951's own registers to their reset state (the gate array's FF8004h-FF800Ah and the buffer RAM keep
    /// theirs).</summary>
    void ResetCdcRegisters()
    {
        _ifctrl = _ctrl0 = _ctrl1 = _sbout = 0;
        _ifstat = 0xFF;
        _dbc = _dac = _wa = _pt = 0;
        Array.Clear(_head); Array.Clear(_stat);
        _hostXfer = false;
    }

    /// <summary>FF8004h / A12004h's high byte: EDT, DSR, the destination.</summary>
    ushort CdcModeWord() => (ushort)((_edt ? 0x8000 : 0) | (_dsr ? 0x4000 : 0) | _dd << 8);

    void WriteCdcMode(int v)
    {
        _dd = v & 7;
        _edt = _dsr = false;
        _hostXfer = false;
    }

    ushort ReadCdcRegister()
    {
        int r = _cdcAddr;
        byte v = r switch
        {
            0 => 0, // COMIN
            1 => _ifstat,
            2 => (byte)_dbc,
            3 => (byte)(_dbc >> 8 & 0x0F),
            4 => _head[0],
            5 => _head[1],
            6 => _head[2],
            7 => _head[3],
            8 => (byte)_pt,
            9 => (byte)(_pt >> 8),
            10 => (byte)_wa,
            11 => (byte)(_wa >> 8),
            12 => _stat[0],
            13 => _stat[1],
            14 => _stat[2],
            _ => _stat[3],
        };
        if (r == 15)
        {
            // reading STAT3 ends the decoder interrupt
            _ifstat |= IfDeci;
            UpdateCdcIrq();
        }
        _cdcAddr = (r + 1) & 0x0F;
        return v;
    }

    void WriteCdcRegister(byte v)
    {
        int r = _cdcAddr;
        switch (r)
        {
            case 0: _sbout = v; break;
            case 1:
                _ifctrl = v;
                if ((v & 0x02) == 0) { _hostXfer = false; _ifstat |= IfDtbsy | IfDten; }
                UpdateCdcIrq();
                break;
            case 2: _dbc = (ushort)(_dbc & 0xF00 | v); break;
            case 3: _dbc = (ushort)(_dbc & 0x0FF | (v & 0x0F) << 8); break;
            case 4: _dac = (ushort)(_dac & 0xFF00 | v); break;
            case 5: _dac = (ushort)(_dac & 0x00FF | v << 8); break;
            case 6: StartTransfer(); break;
            case 7: _ifstat |= IfDtei; UpdateCdcIrq(); break; // DTACK
            case 8: _wa = (ushort)(_wa & 0xFF00 | v); break;
            case 9: _wa = (ushort)(_wa & 0x00FF | v << 8); break;
            case 10: _ctrl0 = v; break;
            case 11: _ctrl1 = v; break;
            case 12: _pt = (ushort)(_pt & 0xFF00 | v); break;
            case 13: _pt = (ushort)(_pt & 0x00FF | v << 8); break;
            case 14: break; // CTRL2
            case 15: // RESET
                _ifctrl = _ctrl0 = _ctrl1 = 0;
                _ifstat = 0xFF;
                _hostXfer = false;
                Array.Clear(_stat);
                UpdateCdcIrq();
                break;
        }
        _cdcAddr = (r + 1) & 0x0F;
    }

    void UpdateCdcIrq()
    {
        bool deci = (_ifctrl & 0x20) != 0 && (_ifstat & IfDeci) == 0;
        bool dtei = (_ifctrl & 0x40) != 0 && (_ifstat & IfDtei) == 0;
        if (deci || dtei) Raise(5);
    }

    /// <summary>DTTRG: starts the host transfer of DBC + 1 bytes from DAC to the destination of the DD bits.</summary>
    void StartTransfer()
    {
        if ((_ifctrl & 0x02) == 0) return; // DOUTEN off
        _ifstat &= unchecked((byte)~(IfDtbsy | IfDten));
        _edt = false;
        int count = (_dbc & 0xFFF) + 1;
        switch (_dd)
        {
            case 2:
            case 3:
                _hostXfer = true;
                _dsr = true;
                return;
            case 4: // PCM wave RAM: the DMA address counts the window's odd bytes
                {
                    int o = (_dmaAddr << 2) & 0xFFF;
                    int bank = Pcm.Bank << 12;
                    for (int i = 0; i < count; i++) Pcm.Wave[bank | ((o + i) & 0xFFF)] = _cdcBuffer[(_dac + i) & (CdcBufferSize - 1)];
                    break;
                }
            case 5: // program RAM
                {
                    int o = _dmaAddr << 3;
                    for (int i = 0; i < count; i++)
                    {
                        int d = (o + i) & 0x7FFFF;
                        if (d >= _wp << 9) _prg[d] = _cdcBuffer[(_dac + i) & (CdcBufferSize - 1)];
                    }
                    break;
                }
            case 7: // Word RAM: 2M mode, or the sub CPU's bank in 1M mode
                {
                    int o = _dmaAddr << 3;
                    for (int i = 0; i < count; i++)
                    {
                        byte b = _cdcBuffer[(_dac + i) & (CdcBufferSize - 1)];
                        if (_mode1M) _wram[BankOffset(SubBank, (o + i) & 0x1FFFF)] = b;
                        else _wram[(o + i) & 0x3FFFF] = b;
                    }
                    break;
                }
            default:
                return;
        }
        _dac = (ushort)(_dac + count);
        _dbc = 0xFFF;
        EndTransfer();
    }

    void EndTransfer()
    {
        _hostXfer = false;
        _dsr = false;
        _edt = true;
        _ifstat |= IfDtbsy | IfDten;
        _ifstat &= unchecked((byte)~IfDtei);
        UpdateCdcIrq();
    }

    /// <summary>A word from the host data register (A12008h for the main CPU when DD = 2, FF8008h for the sub CPU when DD = 3).</summary>
    ushort HostData(bool main)
    {
        if (!_hostXfer || _dd != (main ? 2 : 3)) return 0;
        ushort v = (ushort)(_cdcBuffer[_dac & (CdcBufferSize - 1)] << 8 | _cdcBuffer[(_dac + 1) & (CdcBufferSize - 1)]);
        _dac += 2;
        int left = (_dbc & 0xFFF) - 2;
        if (left < 0) { _dbc = 0xFFF; EndTransfer(); }
        else _dbc = (ushort)left;
        return v;
    }

    /// <summary>The drive delivers a data sector: with the decoder on (DECEN) its header goes to HEAD0-3 and, with WRRQ, the
    /// sector into the buffer; the decoder interrupt follows.</summary>
    void CdcDecode(ReadOnlySpan<byte> raw)
    {
        if ((_ctrl0 & 0x80) == 0) return;
        raw.Slice(12, 4).CopyTo(_head);
        _stat[0] = 0x80; // CRCOK
        _stat[1] = 0;
        _stat[2] = (byte)((_ctrl1 & 0x04) != 0 ? 0x20 : 0); // the mode / form flags as set
        _stat[3] = 0; // VALST active: the header and status are valid
        if ((_ctrl0 & 0x04) != 0)
        {
            // the block from its header on (the 12 sync bytes are not kept) at WA, PT at the header: with WA set to 0, Sega's BIOS
            // on the reference core read PTs that were multiples of 2352 (docs/cleanroom/SEGACD.md)
            int at = _wa;
            for (int i = 12; i < CdImage.RawSectorSize; i++) _cdcBuffer[(at + i - 12) & (CdcBufferSize - 1)] = raw[i];
            _pt = (ushort)at;
            _wa = (ushort)(at + CdImage.RawSectorSize); // WA and PT count to FFFFh; the 16 KB RAM sees their low 14 bits
        }
        _ifstat &= unchecked((byte)~IfDeci);
        UpdateCdcIrq();
    }

    bool CdcConsistent() => _cdcBuffer.Length == CdcBufferSize && _head.Length == 4 && _stat.Length == 4 && _cdcAddr is >= 0 and < 16
        && _dd is >= 0 and < 8;
}
