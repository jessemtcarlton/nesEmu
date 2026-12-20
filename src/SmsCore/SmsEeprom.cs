namespace SmsCore;

/// <summary>
/// The 93C46 serial EEPROM of Sega's Game Gear baseball cartridges (The Majors Pro Baseball, World Series Baseball and '95,
/// Pro Yakyuu GG League and '94): 64 words of 16 bits, the standard three-wire interface of the 93C46 data sheet. With
/// bit 3 of the Sega mapper's FFFCh set (where other cartridges map their RAM) a write to 8000h drives the chip's lines (bit 0
/// DI, bit 1 CLK, bit 2 CS) and a read of 8000h-BFFFh gives DO in bit 0 and 1 in bit 1 (the games read bit 1 to tell this
/// chip from a two-wire one; the bits were read from what the games do, SMS Power!'s forum gives the address and enable bit).
/// <para>Commands, clocked in on CLK's rising edge after CS goes high: a start bit (1), two opcode bits and six address bits;
/// READ (10) shifts out a dummy 0 and the 16-bit word, WRITE (01) takes 16 bits, ERASE (11) sets a word to FFFFh, and the
/// 00 group: EWEN (11xxxx) / EWDS (00xxxx) allow and forbid writing, ERAL (10xxxx) erases and WRAL (01xxxx) writes every
/// word. Writing completes at once: DO reads 1 (ready) whenever no word is being shifted out.</para>
/// </summary>
public sealed class SmsEeprom
{
    /// <summary>The 128 bytes (64 little-endian words), erased to FFh; the battery save.</summary>
    public readonly byte[] Data = new byte[128];
    bool _cs, _clk, _writeEnabled, _do = true;
    int _bits, _count;     // bits taken in since the start bit, and how many
    int _phase;            // 0: waiting for the start bit, 1: opcode + address, 2: data in, 3: data out
    int _command, _address, _outBits;
    ushort _out;

    public SmsEeprom() => Array.Fill(Data, (byte)0xFF);

    public void Reset()
    {
        _cs = _clk = _writeEnabled = false; _do = true;
        _phase = _bits = _count = _command = _address = _outBits = 0; _out = 0;
    }

    /// <summary>The lines as the cartridge returns them: DO in bit 0, bit 1 set.</summary>
    public byte Read() => (byte)(0xFE | (_do ? 1 : 0));

    /// <summary>A write to 8000h: bit 0 DI, bit 1 CLK, bit 2 CS.</summary>
    public void Write(byte v)
    {
        bool di = (v & 1) != 0, clk = (v & 2) != 0, cs = (v & 4) != 0;
        if (!cs)
        {
            // deselected: the command ends; DO shows ready
            _phase = 0; _do = true;
        }
        else if (!_cs) { _phase = 0; _do = true; }
        else if (clk && !_clk) Clock(di);
        _cs = cs; _clk = clk;
    }

    void Clock(bool di)
    {
        switch (_phase)
        {
            case 0:
                if (di) { _phase = 1; _bits = 0; _count = 0; }
                break;
            case 1:
                _bits = _bits << 1 | (di ? 1 : 0);
                if (++_count == 8) Command(_bits >> 6, _bits & 0x3F);
                break;
            case 2:
                _bits = _bits << 1 | (di ? 1 : 0);
                if (++_count == 16)
                {
                    var w = (ushort)_bits;
                    if (_command == 1) Store(_address, w);
                    else for (int a = 0; a < 64; a++) Store(a, w); // WRAL
                    _phase = 0; _do = true;
                }
                break;
            case 3:
                // the next bit of the word, most significant first, after the dummy 0
                _do = (_out & 0x8000) != 0;
                _out <<= 1;
                if (--_outBits == 0) { _phase = 0; }
                break;
        }
    }

    void Command(int op, int address)
    {
        _command = op; _address = address;
        _phase = 0; _do = true;
        switch (op)
        {
            case 2: // READ: a dummy 0 now, the word on the next 16 rising edges
                _out = (ushort)(Data[address * 2] | Data[address * 2 + 1] << 8);
                _outBits = 16; _do = false; _phase = 3;
                break;
            case 1: // WRITE
                _phase = 2; _bits = 0; _count = 0;
                break;
            case 3: // ERASE
                Store(address, 0xFFFF);
                break;
            default:
                switch (address >> 4)
                {
                    case 0: _writeEnabled = false; break;             // EWDS
                    case 1: _phase = 2; _bits = 0; _count = 0; break; // WRAL
                    case 2: for (int a = 0; a < 64; a++) Store(a, 0xFFFF); break; // ERAL
                    case 3: _writeEnabled = true; break;              // EWEN
                }
                break;
        }
    }

    void Store(int address, ushort w)
    {
        if (!_writeEnabled) return;
        Data[address * 2] = (byte)w;
        Data[address * 2 + 1] = (byte)(w >> 8);
    }
}
