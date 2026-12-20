namespace GbCore.Mbcs;

/// <summary>
/// MBC7 (type 0x22; Kirby Tilt 'n' Tumble, Command Master): ROM banking, a two-axis accelerometer and a 93LC56 serial EEPROM
/// of 128 16-bit words in place of RAM (Pan Docs "MBC7"; Microchip 93LC46/56/66 data sheet DS21712C).
/// <list type="bullet">
/// <item>0x0000-0x1FFF: 0x0A, and 0x4000-0x5FFF: 0x40, both needed to reach the registers at 0xA000-0xAFFF (else they read 0xFF
/// and ignore writes). 0x2000-0x3FFF: ROM bank at 0x4000. 0xB000-0xBFFF reads 0xFF.</item>
/// <item>Registers by address bits 4-7: Ax0x write 0x55 erases the latched reading (both axes to 0x8000) and Ax1x write 0xAA then
/// latches the accelerometer, once per erase; Ax2x/Ax3x X low/high, Ax4x/Ax5x Y low/high (0x8000 before the first latch);
/// Ax6x 0x00, Ax7x 0xFF; Ax8x the EEPROM's pins (bit 7 CS, bit 6 CLK, bit 1 DI written; bit 0 DO read); the rest 0xFF.</item>
/// <item>Accelerometer: level reads 0x81D0 on both axes and one g moves a reading by about 0x70: X goes down as the cartridge
/// tilts to the right, Y goes down as it tilts towards the bottom.</item>
/// </list>
/// The EEPROM is <see cref="Mbc.Ram"/> (256 bytes, word n at bytes 2n (bits 15-8) and 2n+1 (bits 7-0)), so it is the battery
/// save. Erase and write cycles finish at once: DO reads ready (1) as soon as CS rises after one.
/// </summary>
public sealed class Mbc7 : Mbc
{
    /// <summary>Accelerometer reading when level, and the change for one g (Pan Docs).</summary>
    public const int Centre = 0x81D0, CountsPerG = 0x70;
    /// <summary>EEPROM size in bytes.</summary>
    public const int EepromSize = 256;

    byte _romBank = 1;
    bool _enable1, _enable2;
    /// <summary>Latched readings and whether the latch was erased (a new latch needs an erase first).</summary>
    ushort _x = 0x8000, _y = 0x8000;
    bool _latchErased;
    /// <summary>What the accelerometer feels now (input, 1/4096 g per count, see <c>NesCore.Sensors.TiltReading</c>).</summary>
    short _tiltX, _tiltY;

    // ---- 93LC56
    enum Ee : byte { Standby, Command, Reading, DataIn, Done }
    /// <summary>Pins as last written: CS (0x80), CLK (0x40), DI (0x02).</summary>
    byte _pins;
    Ee _ee;
    int _eeShift, _eeBits;
    /// <summary>The instruction waiting for CS to fall (WRITE, ERASE, ERAL, WRAL: opcode bits and address), and its data.</summary>
    int _eeOp = -1, _eeData;
    int _eeAddr;
    bool _eeWriteEnabled, _eeDo = true;

    public Mbc7(byte[] rom, bool battery) : base(rom, EepromSize, battery)
    {
        BankXOffset = (1 & RomBankMask) * 0x4000;
    }

    /// <summary>Sets what the accelerometer feels (input frame counts: 1/4096 g, X right, Y down).</summary>
    public void SetTilt(short x, short y) { _tiltX = x; _tiltY = y; }

    /// <summary>Accelerometer registers for a tilt in 1/4096 g.</summary>
    public static (ushort X, ushort Y) Reading(short tiltX, short tiltY) =>
        ((ushort)Math.Clamp(Centre - (tiltX * CountsPerG + 2048 >> 12), 0, 0xFFFF), (ushort)Math.Clamp(Centre - (tiltY * CountsPerG + 2048 >> 12), 0, 0xFFFF));

    public override void PowerOn()
    {
        base.PowerOn();
        _romBank = 1; _enable1 = _enable2 = false;
        _x = _y = 0x8000; _latchErased = false;
        _pins = 0; _ee = Ee.Standby; _eeShift = _eeBits = 0; _eeOp = -1; _eeData = 0; _eeAddr = 0;
        _eeWriteEnabled = false; _eeDo = true;
    }

    public override void WriteRom(ushort addr, byte value)
    {
        switch (addr >> 13)
        {
            case 0: _enable1 = value == 0x0A; break;
            case 1:
                _romBank = (byte)(value & 0x7F);
                BankXOffset = (_romBank & RomBankMask) * 0x4000;
                break;
            case 2: _enable2 = value == 0x40; break;
            default: break;
        }
    }

    public override byte ReadRam(ushort addr)
    {
        if (!_enable1 || !_enable2 || addr >= 0xB000) return 0xFF;
        return (addr >> 4 & 0xF) switch
        {
            2 => (byte)_x,
            3 => (byte)(_x >> 8),
            4 => (byte)_y,
            5 => (byte)(_y >> 8),
            6 => 0x00,
            8 => (byte)((_pins & 0xC2) | (_eeDo ? 1 : 0)),
            _ => 0xFF,
        };
    }

    public override void WriteRam(ushort addr, byte value)
    {
        if (!_enable1 || !_enable2 || addr >= 0xB000) return;
        switch (addr >> 4 & 0xF)
        {
            case 0:
                if (value == 0x55) { _x = _y = 0x8000; _latchErased = true; }
                break;
            case 1:
                if (value == 0xAA && _latchErased) { (_x, _y) = Reading(_tiltX, _tiltY); _latchErased = false; }
                break;
            case 8: EepromPins(value); break;
            default: break;
        }
    }

    void EepromPins(byte value)
    {
        bool cs = (value & 0x80) != 0, clk = (value & 0x40) != 0, di = (value & 0x02) != 0;
        bool wasCs = (_pins & 0x80) != 0, wasClk = (_pins & 0x40) != 0;
        _pins = (byte)(value & 0xC2);
        if (wasCs && !cs)
        {
            // CS falling starts a complete erase / write instruction (self-timed; here it is done at once)
            if (_ee == Ee.Done && _eeOp >= 0) Program();
            _ee = Ee.Standby; _eeOp = -1;
            _eeDo = true; // high impedance: reads as 1
            return;
        }
        if (!cs || !clk || wasClk) return; // instructions are clocked in on CLK rising edges while CS is high
        switch (_ee)
        {
            case Ee.Standby:
                if (di) { _ee = Ee.Command; _eeShift = 0; _eeBits = 0; } // the start bit
                break;
            case Ee.Command:
                _eeShift = _eeShift << 1 | (di ? 1 : 0);
                if (++_eeBits == 10) Decode();
                break;
            case Ee.Reading:
                _eeDo = (_eeData & 0x8000) != 0;
                _eeData = (_eeData << 1) & 0xFFFF;
                if (++_eeBits == 16)
                {
                    _eeAddr = (_eeAddr + 1) & 0x7F; // sequential read while CS stays high
                    _eeData = Word(_eeAddr); // the next word follows without a dummy bit
                    _eeBits = 0;
                }
                break;
            case Ee.DataIn:
                _eeData = (_eeData << 1 | (di ? 1 : 0)) & 0xFFFF;
                if (++_eeBits == 16) _ee = Ee.Done;
                break;
            default: break; // CLK and DI are don't-care until CS falls
        }
    }

    /// <summary>The ten bits after the start bit: two opcode bits and eight address bits (the first ignored: 128 words).</summary>
    void Decode()
    {
        int op = _eeShift >> 8 & 3, addr = _eeShift & 0x7F;
        _eeBits = 0; _eeData = 0;
        switch (op)
        {
            case 2: // READ: a dummy 0, then the word, most significant bit first
                _eeAddr = addr;
                _eeData = Word(addr);
                _eeDo = false;
                _ee = Ee.Reading;
                break;
            case 1: _eeOp = 1; _eeAddr = addr; _ee = Ee.DataIn; break; // WRITE
            case 3: _eeOp = 3; _eeAddr = addr; _ee = Ee.Done; break;   // ERASE
            default:
                switch (_eeShift >> 6 & 3)
                {
                    case 3: _eeWriteEnabled = true; _ee = Ee.Done; break;  // EWEN
                    case 0: _eeWriteEnabled = false; _ee = Ee.Done; break; // EWDS
                    case 2: _eeOp = 4; _ee = Ee.Done; break;               // ERAL
                    default: _eeOp = 5; _ee = Ee.DataIn; break;            // WRAL
                }
                break;
        }
    }

    void Program()
    {
        if (!_eeWriteEnabled) return;
        switch (_eeOp)
        {
            case 1: SetWord(_eeAddr, _eeData); break;
            case 3: SetWord(_eeAddr, 0xFFFF); break;
            case 4: Array.Fill(Ram, (byte)0xFF); break;
            case 5: for (int a = 0; a < EepromSize / 2; a++) SetWord(a, _eeData); break;
            default: break;
        }
    }

    int Word(int a) => Ram[a * 2] << 8 | Ram[a * 2 + 1];
    void SetWord(int a, int v) { Ram[a * 2] = (byte)(v >> 8); Ram[a * 2 + 1] = (byte)v; }

    public override bool StateIsConsistent() =>
        _romBank <= 0x7F && Ram.Length == EepromSize && _eeAddr is >= 0 and < 128 && _eeBits is >= 0 and <= 16
        && Enum.IsDefined(_ee) && base.StateIsConsistent();
}
