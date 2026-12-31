using NesCore;

namespace MdCore;

// The cartridge as the 68000 sees it: ROM from 000000h, the battery RAM over its range (always mapped when the ROM ends below
// it; on bigger cartridges only while bit 0 of A130F1h is set, bit 1 protecting it from writes), the serial EEPROM on its wiring,
// and the Super Street Fighter II mapper (A130F3h-A130FFh: the 512 KB bank shown in each of the slots 1-7 of the 4 MB space).
// Sources: Sega's Genesis software manual (save RAM), plutiedev.com "Saving: SRAM" and "SSF2 mapper" (docs/cleanroom/MDCORE.md).
public sealed partial class Md
{
    byte[] _sram = [];
    bool _sramUsed;
    bool _sramEnabled, _sramWriteProtect;
    readonly byte[] _bank = new byte[8];
    readonly MdEeprom _eeprom = new();
    bool _eeScl = true, _eeSda = true;
    [NonState] MdEepromWiring _ee;
    [NonState] MdSaveKind _saveKind;
    [NonState] uint _saveStart, _saveEnd;
    [NonState] bool _sramAlwaysMapped;

    void SetupSave()
    {
        var c = Cart!;
        _saveKind = c.Save;
        _saveStart = c.SaveStart;
        _saveEnd = c.SaveEnd;
        _sram = c.Save is MdSaveKind.None or MdSaveKind.Eeprom ? [] : new byte[c.SaveSize];
        Array.Fill(_sram, (byte)0xFF);
        _ee = c.EepromWiring;
        if (c.Save == MdSaveKind.Eeprom) _eeprom.Configure(_ee.Size, _ee.Mode);
        else _eeprom.Clear();
        _sramUsed = false;
        _sramAlwaysMapped = _rom.Length <= _saveStart;
    }

    void ResetMapper()
    {
        for (int i = 0; i < 8; i++) _bank[i] = (byte)i;
        Cpu.InvalidateCode(0, 0x3FFFFF);
        _sramEnabled = false;
        _sramWriteProtect = false;
        _eeprom.Reset();
        _eeScl = _eeSda = true;
    }

    // an EEPROM answers whatever the ROM's size (NBA Jam Tournament Edition's 3 MB of ROM span its addresses)
    bool SramMapped => _sramAlwaysMapped || _sramEnabled || _saveKind == MdSaveKind.Eeprom;

    int RomOffset(uint a) => Cart!.Ssf2Mapper ? _bank[a >> 19] << 19 | (int)(a & 0x7FFFF) : (int)a;

    ushort ReadCart16(uint a)
    {
        ushort w = ReadCartWord(a);
        return _cheatPatches is { } cp ? cp.ApplyBig16((int)(a & ~1u), w) : w;
    }

    ushort ReadCartWord(uint a)
    {
        if (_saveKind != MdSaveKind.None && a >= (_saveStart & ~1u) && a <= _saveEnd && SramMapped) return ReadSave16(a);
        int o = RomOffset(a & ~1u);
        return o + 1 < _rom.Length ? (ushort)(_rom[o] << 8 | _rom[o + 1]) : (ushort)0;
    }

    byte ReadCart8(uint a)
    {
        byte b = ReadCartByte(a);
        return _cheatPatches is { } cp ? cp.Apply((int)a, b) : b;
    }

    byte ReadCartByte(uint a)
    {
        if (_saveKind != MdSaveKind.None && a >= (_saveStart & ~1u) && a <= _saveEnd && SramMapped)
        {
            ushort w = ReadSave16(a & ~1u);
            return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w;
        }
        int o = RomOffset(a);
        return o < _rom.Length ? _rom[o] : (byte)0;
    }

    ushort ReadSave16(uint a)
    {
        switch (_saveKind)
        {
            case MdSaveKind.Eeprom:
                {
                    // SDA as the chip drives it, on its data line of its byte; the other lines read 0
                    int v = _eeprom.Read() << _ee.SdaOutBit;
                    return (_ee.SdaOut & 1) == 0 ? (ushort)(v << 8) : (ushort)v;
                }
            case MdSaveKind.Word:
                {
                    int i = (int)(a - _saveStart) & ~1;
                    return i + 1 < _sram.Length ? (ushort)(_sram[i] << 8 | _sram[i + 1]) : (ushort)0xFFFF;
                }
            default:
                {
                    int i = (int)((a - _saveStart) >> 1);
                    byte v = i < _sram.Length ? _sram[i] : (byte)0xFF;
                    return _saveKind == MdSaveKind.OddBytes ? (ushort)(0xFF00 | v) : (ushort)(v << 8 | 0xFF);
                }
        }
    }

    void WriteCart16(uint a, ushort v)
    {
        if (_saveKind == MdSaveKind.None || a < (_saveStart & ~1u) || a > _saveEnd || !SramMapped) return;
        if (_saveKind is MdSaveKind.Word or MdSaveKind.Eeprom) { WriteSave(a & ~1u, (byte)(v >> 8)); WriteSave(a | 1, (byte)v); }
        else WriteSave(_saveKind == MdSaveKind.EvenBytes ? a & ~1u : a | 1, _saveKind == MdSaveKind.EvenBytes ? (byte)(v >> 8) : (byte)v);
    }

    void WriteCart8(uint a, byte v)
    {
        if (_saveKind == MdSaveKind.None || a < (_saveStart & ~1u) || a > _saveEnd || !SramMapped) return;
        WriteSave(a, v);
    }

    void WriteSave(uint a, byte v)
    {
        switch (_saveKind)
        {
            case MdSaveKind.Eeprom:
                if (a == _ee.Scl) _eeScl = (v >> _ee.SclBit & 1) != 0;
                if (a == _ee.SdaIn) _eeSda = (v >> _ee.SdaInBit & 1) != 0;
                if (a == _ee.Scl || a == _ee.SdaIn) { _eeprom.Write(_eeScl, _eeSda); _sramUsed = true; }
                return;
            case MdSaveKind.Word:
                {
                    if (_sramWriteProtect) return;
                    int i = (int)(a - _saveStart);
                    if (i < _sram.Length) { _sram[i] = v; _sramUsed = true; }
                    return;
                }
            default:
                {
                    if (_sramWriteProtect) return;
                    bool odd = (a & 1) != 0;
                    if (odd != (_saveKind == MdSaveKind.OddBytes)) return;
                    int i = (int)((a - _saveStart) >> 1);
                    if (i < _sram.Length) { _sram[i] = v; _sramUsed = true; }
                    return;
                }
        }
    }

    /// <summary>A130F1h (battery RAM on / write protect) and A130F3h-A130FFh (the Super Street Fighter II banks).</summary>
    void WriteMapper(uint a, byte v)
    {
        int r = (int)(a & 0xFF);
        if (r == 0xF1) { _sramEnabled = (v & 1) != 0; _sramWriteProtect = (v & 2) != 0; return; }
        if (r >= 0xF3 && Cart!.Ssf2Mapper)
        {
            int slot = (r - 0xF1) >> 1;
            if (slot is >= 1 and <= 7 && _bank[slot] != (byte)(v & 0x3F))
            {
                _bank[slot] = (byte)(v & 0x3F);
                Cpu.InvalidateCode((uint)slot << 19, ((uint)slot << 19) + 0x7FFFF); // the slot's code pages (Md.Code.cs)
            }
        }
    }
}
