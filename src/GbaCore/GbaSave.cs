namespace GbaCore;

/// <summary>
/// The cartridge's backup memory (GBATEK "GBA Cart Backup SRAM/FRAM", "EEPROM", "Flash ROM"): 32 KiB SRAM; 64 / 128 KiB flash
/// with the command protocol (ID mode, byte program, 4 KiB sector and chip erase, 64 KiB bank switch; Panasonic 64K and Sanyo
/// 128K IDs); or the 512 B / 8 KiB serial EEPROM driven bit by bit through DMA 3. Writes and erases finish at once. When the
/// ROM has no ID string the kind is learnt from the first access: the flash command sequence or a plain write in the backup
/// area, or a DMA to the EEPROM's address.
/// </summary>
public sealed class GbaSave
{
    public GbaSaveKind Kind;
    /// <summary>The kind is not known yet and is set by the first access.</summary>
    public bool Detecting;
    /// <summary>The battery-backed content (the .sav file).</summary>
    public byte[] Data = [];
    /// <summary>Set whenever the content changes (the host clears it after writing the .sav).</summary>
    public bool Dirty;

    // flash
    int _flashStage;
    bool _flashId, _flashErase, _flashProgram, _flashBank;
    int _bank;

    // EEPROM
    readonly byte[] _bits = new byte[96];
    int _bitCount;
    int _readPos = 68;
    int _readAddr;

    public static int SizeOf(GbaSaveKind k) => k switch
    {
        GbaSaveKind.Sram => 0x8000,
        GbaSaveKind.Flash64 => 0x10000,
        GbaSaveKind.Flash128 => 0x20000,
        GbaSaveKind.Eeprom512 => 0x200,
        GbaSaveKind.Eeprom or GbaSaveKind.Eeprom8K => 0x2000,
        _ => 0,
    };

    /// <summary>Sets up for a cartridge (content erased to FFh).</summary>
    public void Configure(GbaSaveKind kind, bool detecting)
    {
        Kind = kind;
        Detecting = detecting;
        Data = new byte[SizeOf(kind)];
        Array.Fill(Data, (byte)0xFF);
        Dirty = false;
        Reset();
    }

    /// <summary>Power on: command state cleared, content kept.</summary>
    public void Reset()
    {
        _flashStage = 0; _flashId = _flashErase = _flashProgram = _flashBank = false; _bank = 0;
        Array.Clear(_bits); _bitCount = 0; _readPos = 68; _readAddr = 0;
    }

    /// <summary>Loads a .sav file; its size picks the kind when it is not known yet (512 bytes: a small EEPROM).</summary>
    public void LoadBattery(ReadOnlySpan<byte> file)
    {
        if (Detecting || Kind == GbaSaveKind.Eeprom)
        {
            var k = file.Length switch
            {
                0x200 => GbaSaveKind.Eeprom512,
                0x2000 when Kind == GbaSaveKind.Eeprom || Detecting => GbaSaveKind.Eeprom8K,
                0x8000 => GbaSaveKind.Sram,
                0x10000 => GbaSaveKind.Flash64,
                0x20000 => GbaSaveKind.Flash128,
                _ => Kind,
            };
            if (Kind == GbaSaveKind.Eeprom && k is not (GbaSaveKind.Eeprom512 or GbaSaveKind.Eeprom8K)) k = Kind;
            if (k != Kind) { Kind = k; Detecting = false; Data = new byte[SizeOf(k)]; Array.Fill(Data, (byte)0xFF); }
        }
        file[..Math.Min(file.Length, Data.Length)].CopyTo(Data);
    }

    void Become(GbaSaveKind k)
    {
        Kind = k;
        Detecting = false;
        if (Data.Length != SizeOf(k))
        {
            var d = new byte[SizeOf(k)];
            Array.Fill(d, (byte)0xFF);
            Data.AsSpan(0, Math.Min(Data.Length, d.Length)).CopyTo(d);
            Data = d;
        }
    }

    // ---------------------------------------------------------------- SRAM / flash (0x0E000000)

    public byte Read(uint off, long now)
    {
        _ = now;
        switch (Kind)
        {
            case GbaSaveKind.Sram: return Data[off & 0x7FFF];
            case GbaSaveKind.Flash64:
            case GbaSaveKind.Flash128:
                if (_flashId && (off & 0xFFFF) < 2)
                {
                    bool big = Kind == GbaSaveKind.Flash128;
                    // manufacturer, device: Panasonic 1B32h (64K), Sanyo 1362h (128K)
                    return (off & 1) == 0 ? (big ? (byte)0x62 : (byte)0x32) : (big ? (byte)0x13 : (byte)0x1B);
                }
                return Data[(_bank << 16 | (int)(off & 0xFFFF)) % Data.Length];
            default: return 0xFF;
        }
    }

    public void Write(uint off, byte v, long now)
    {
        _ = now;
        off &= 0xFFFF;
        if (Detecting)
        {
            if (off == 0x5555 && v == 0xAA) Become(GbaSaveKind.Flash64);
            else Become(GbaSaveKind.Sram);
        }
        switch (Kind)
        {
            case GbaSaveKind.Sram:
                Data[off & 0x7FFF] = v;
                Dirty = true;
                return;
            case GbaSaveKind.Flash64:
            case GbaSaveKind.Flash128:
                FlashWrite(off, v);
                return;
        }
    }

    void FlashWrite(uint off, byte v)
    {
        if (_flashProgram)
        {
            int a = (_bank << 16 | (int)off) % Data.Length;
            Data[a] &= v;
            Dirty = true;
            _flashProgram = false;
            return;
        }
        if (_flashBank && off == 0)
        {
            if (Kind == GbaSaveKind.Flash128) _bank = v & 1;
            _flashBank = false;
            return;
        }
        if (off == 0x5555 && v == 0xF0 && _flashStage != 2) { _flashStage = 0; _flashId = false; return; }
        switch (_flashStage)
        {
            case 0:
                if (off == 0x5555 && v == 0xAA) _flashStage = 1;
                return;
            case 1:
                _flashStage = off == 0x2AAA && v == 0x55 ? 2 : 0;
                return;
        }
        _flashStage = 0;
        if (_flashErase)
        {
            _flashErase = false;
            if (off == 0x5555 && v == 0x10) { Array.Fill(Data, (byte)0xFF); Dirty = true; }
            else if (v == 0x30)
            {
                int sector = (_bank << 16 | (int)(off & 0xF000)) % Data.Length;
                Array.Fill(Data, (byte)0xFF, sector, 0x1000);
                Dirty = true;
            }
            return;
        }
        if (off != 0x5555) return;
        switch (v)
        {
            case 0x90: _flashId = true; break;
            case 0xF0: _flashId = false; break;
            case 0x80: _flashErase = true; break;
            case 0xA0: _flashProgram = true; break;
            case 0xB0: _flashBank = true; break;
        }
    }

    public byte Peek(uint off) => Kind switch
    {
        GbaSaveKind.Sram => Data[off & 0x7FFF],
        GbaSaveKind.Flash64 or GbaSaveKind.Flash128 => Data[(_bank << 16 | (int)(off & 0xFFFF)) % Data.Length],
        _ => 0xFF,
    };

    public void Poke(uint off, byte v)
    {
        if (Data.Length == 0 || Kind is GbaSaveKind.Eeprom or GbaSaveKind.Eeprom512 or GbaSaveKind.Eeprom8K) return;
        Data[Kind == GbaSaveKind.Sram ? (int)(off & 0x7FFF) : (_bank << 16 | (int)(off & 0xFFFF)) % Data.Length] = v;
    }

    // ---------------------------------------------------------------- EEPROM (bit serial)

    public bool IsEeprom => Kind is GbaSaveKind.Eeprom or GbaSaveKind.Eeprom512 or GbaSaveKind.Eeprom8K;

    /// <summary>A DMA of <paramref name="units"/> halfwords is about to be sent: 9 / 73 bits mean 6 address bits (512 bytes),
    /// 17 / 81 bits mean 14 (8 KiB).</summary>
    public void DmaLength(int units)
    {
        if (Kind != GbaSaveKind.Eeprom && !Detecting) return;
        if (units is 9 or 73) Become(GbaSaveKind.Eeprom512);
        else if (units is 17 or 81) Become(GbaSaveKind.Eeprom8K);
    }

    int AddressBits => Kind == GbaSaveKind.Eeprom512 ? 6 : 14;

    public ushort ReadBit()
    {
        if (!IsEeprom) return 1;
        if (_readPos >= 68) return 1; // ready
        int p = _readPos++;
        if (p < 4) return 0;
        int bit = p - 4;
        int a = (_readAddr * 8 + (bit >> 3)) % Data.Length;
        return (ushort)(Data[a] >> (7 - (bit & 7)) & 1);
    }

    public void WriteBit(ushort v, long now)
    {
        _ = now;
        if (Detecting) Become(GbaSaveKind.Eeprom);
        if (!IsEeprom) return;
        if (_bitCount < _bits.Length) _bits[_bitCount++] = (byte)(v & 1);
        if (_bitCount < 2) return;
        int ab = AddressBits;
        bool read = _bits[0] == 1 && _bits[1] == 1;
        bool write = _bits[0] == 1 && _bits[1] == 0;
        if (!read && !write) { _bitCount = 0; return; }
        int need = read ? 2 + ab + 1 : 2 + ab + 64 + 1;
        if (_bitCount < need) return;
        int addr = 0;
        for (int i = 0; i < ab; i++) addr = addr << 1 | _bits[2 + i];
        addr &= 0x3FF;
        int blocks = Data.Length / 8;
        if (blocks == 0) { _bitCount = 0; return; }
        addr %= blocks;
        if (read)
        {
            _readAddr = addr;
            _readPos = 0;
        }
        else
        {
            for (int i = 0; i < 64; i++)
            {
                int bit = _bits[2 + ab + i];
                int a = addr * 8 + (i >> 3);
                int m = 1 << (7 - (i & 7));
                Data[a] = (byte)(bit != 0 ? Data[a] | m : Data[a] & ~m);
            }
            Dirty = true;
            _readPos = 68;
        }
        _bitCount = 0;
    }

    internal bool StateIsConsistent() =>
        Data.Length == SizeOf(Kind) && _bitCount is >= 0 and <= 96 && _readPos is >= 0 and <= 68 && _bank is 0 or 1 && _bits.Length == 96
        && _readAddr >= 0 && _readAddr * 8 < Math.Max(8, Data.Length);
}
