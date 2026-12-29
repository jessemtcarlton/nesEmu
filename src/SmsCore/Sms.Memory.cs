using NesCore;

namespace SmsCore;

// The cartridge side of the bus: the mappers of SMS Power's "Mappers" page. Reads go through a table of 1 KB pages
// (rebuilt from the registers after every bank write and state load).
public sealed partial class Sms
{
    SmsMapper _mapper;
    /// <summary>Bank registers: Sega FFFCh-FFFFh; Codemasters 0000h / 4000h / 8000h in 1-3; Korean A000h in 3; MSX / Nemesis
    /// 0000h-0003h in 0-3.</summary>
    readonly byte[] _bank = new byte[4];
    /// <summary>The game has not chosen between the Sega, Korean and MSX schemes yet (no header settles it): the first bank
    /// write decides.</summary>
    bool _mapperOpen;
    /// <summary>Cartridge RAM: up to 32 KB behind the Sega mapper (battery backed), 8 KB on Ernie Els Golf (Codemasters), the
    /// RAM some SG-1000 cartridges carry.</summary>
    readonly byte[] _cartRam = new byte[0x8000];
    bool _cartRamUsed;
    bool _cartRamHigh;
    /// <summary>The Game Gear baseball cartridges' EEPROM (<see cref="SmsCartridge.HasEeprom"/>), and whether FFFCh bit 3 has it
    /// switched in at 8000h-BFFFh.</summary>
    readonly SmsEeprom _eeprom = new();
    bool _eepromOn;

    /// <summary>For each 1 KB page of 0000h-BFFFh: the ROM offset, or -1.</summary>
    [NonState] readonly int[] _romPage = new int[48];
    /// <summary>For each 1 KB page: the cartridge RAM offset when RAM is mapped there, or -1.</summary>
    [NonState] readonly int[] _ramPage = new int[48];

    /// <summary>The mapper in use (for tests and the debugger).</summary>
    public SmsMapper Mapper => _mapper;

    void ResetMapper()
    {
        _mapper = Cart?.Mapper ?? SmsMapper.None;
        // banked games without the Sega header may use the Korean or MSX mappers instead: their first bank write decides
        _mapperOpen = _mapper == SmsMapper.Sega && Cart is { HasSegaHeader: false };
        switch (_mapper)
        {
            case SmsMapper.Codemasters: _bank[0] = 0; _bank[1] = 0; _bank[2] = 1; _bank[3] = 0; break;
            case SmsMapper.Msx or SmsMapper.Nemesis: Array.Clear(_bank); break;
            default: _bank[0] = 0; _bank[1] = 0; _bank[2] = 1; _bank[3] = 2; break;
        }
        _cartRamHigh = false;
        _eeprom.Reset();
        Remap();
    }

    int Banks16 => Math.Max(1, _rom.Length / 0x4000);
    int Banks8 => Math.Max(1, _rom.Length / 0x2000);

    void MapRom16(int slot, int bank)
    {
        int b = bank % Banks16;
        for (int k = 0; k < 16; k++) { _romPage[slot * 16 + k] = (b * 0x4000 + k * 0x400) % _rom.Length; _ramPage[slot * 16 + k] = -1; }
    }

    void MapRom8(int page8, int bank)
    {
        int b = bank % Banks8;
        for (int k = 0; k < 8; k++) { _romPage[page8 * 8 + k] = (b * 0x2000 + k * 0x400) % _rom.Length; _ramPage[page8 * 8 + k] = -1; }
    }

    void MapRam(int firstPage, int pages, int offset)
    {
        for (int k = 0; k < pages; k++) { _romPage[firstPage + k] = -1; _ramPage[firstPage + k] = (offset + k * 0x400) & 0x7FFF; }
    }

    /// <summary>Rebuilds the page tables from the registers.</summary>
    void Remap()
    {
        if (_rom.Length == 0) { Array.Fill(_romPage, -1); Array.Fill(_ramPage, -1); return; }
        switch (_mapper)
        {
            case SmsMapper.None:
                for (int k = 0; k < 48; k++) { _romPage[k] = k * 0x400 < _rom.Length ? k * 0x400 : -1; _ramPage[k] = -1; }
                if (Model == SmsModel.Sg1000)
                {
                    // SG-1000 cartridges with extra RAM: 8 KB at 2000h-3FFFh on small boards, at 8000h-9FFFh on 32 KB boards
                    // (the unused ROM space of each; games that do not have it never touch it)
                    if (_rom.Length <= 0x2000) MapRam(8, 8, 0);
                    else if (_rom.Length <= 0x8000) MapRam(32, 8, 0);
                }
                break;
            case SmsMapper.Sega:
                MapRom16(0, _bank[1]);
                MapRom16(1, _bank[2]);
                MapRom16(2, _bank[3]);
                // the first 1 KB always shows bank 0 (the interrupt vectors)
                _romPage[0] = 0;
                _eepromOn = Cart is { HasEeprom: true } && (_bank[0] & 0x08) != 0;
                if ((_bank[0] & 0x08) != 0 && !_eepromOn) MapRam(32, 16, (_bank[0] & 0x04) != 0 ? 0x4000 : 0);
                _cartRamHigh = (_bank[0] & 0x10) != 0;
                break;
            case SmsMapper.Codemasters:
                MapRom16(0, _bank[1]);
                MapRom16(1, _bank[2] & 0x7F);
                MapRom16(2, _bank[3]);
                if ((_bank[2] & 0x80) != 0) MapRam(40, 8, 0);
                break;
            case SmsMapper.Korean:
                MapRom16(0, 0);
                MapRom16(1, 1);
                MapRom16(2, _bank[3]);
                break;
            case SmsMapper.Msx:
            case SmsMapper.Nemesis:
                MapRom16(0, 0);
                if (_mapper == SmsMapper.Nemesis) MapRom8(0, Banks8 - 1);
                MapRom8(2, _bank[2]);
                MapRom8(3, _bank[3]);
                MapRom8(4, _bank[0]);
                MapRom8(5, _bank[1]);
                break;
        }
    }

    byte ReadCart(int a)
    {
        if (_eepromOn && a >= 0x8000) return _eeprom.Read();
        int page = a >> 10;
        int o = _romPage[page];
        if (o >= 0) return _rom[o | (a & 0x3FF)];
        o = _ramPage[page];
        return o >= 0 ? _cartRam[o | (a & 0x3FF)] : (byte)0xFF;
    }

    void WriteCart(int a, byte v)
    {
        if (_eepromOn && a >= 0x8000)
        {
            if (a == 0x8000) { _eeprom.Write(v); _cartRamUsed = true; }
            return;
        }
        int page = a >> 10;
        int ro = _ramPage[page];
        if (ro >= 0)
        {
            _cartRam[ro | (a & 0x3FF)] = v;
            _cartRamUsed = true;
            return;
        }
        switch (_mapper)
        {
            case SmsMapper.Codemasters:
                if ((a & 0x3FFF) == 0)
                {
                    _bank[1 + (a >> 14)] = v;
                    if (a == 0x4000 && (v & 0x80) != 0) _cartRamUsed = true;
                    Remap();
                }
                break;
            case SmsMapper.Korean:
                if (a == 0xA000) { _bank[3] = v; Remap(); }
                break;
            case SmsMapper.Msx:
            case SmsMapper.Nemesis:
                if (a <= 0x0003) { _bank[a] = v; Remap(); }
                break;
            case SmsMapper.Sega when _mapperOpen:
                // an unlabelled banked game writing to the ROM: the Korean (A000h) or MSX (0000h-0003h) schemes
                if (a == 0xA000) { _mapper = SmsMapper.Korean; _mapperOpen = false; _bank[3] = v; Remap(); }
                else if (a <= 0x0003) { _mapper = SmsMapper.Msx; _mapperOpen = false; Array.Clear(_bank); _bank[a] = v; Remap(); }
                break;
        }
    }

    void WriteSegaRegister(int a, byte v)
    {
        _mapperOpen = false;
        _bank[a - 0xFFFC] = v;
        if (a == 0xFFFC && (v & 0x18) != 0 && Cart is not { HasEeprom: true }) _cartRamUsed = true;
        Remap();
    }

    /// <summary>Reads a byte as the CPU would see it, without side effects (debugger, RAM search, achievements).</summary>
    public byte Peek(ushort a) => ReadPlain(a);
}
