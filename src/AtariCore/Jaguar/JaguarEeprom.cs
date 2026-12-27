namespace AtariCore;

/// <summary>
/// The cartridge's serial EEPROM, a 93C46 (64 words of 16 bits; the 93Cxx data sheets' READ, WRITE, ERASE, EWEN, EWDS, ERAL,
/// WRAL), on Jerry's GPIO decodes. The wiring is BeamRacer's reading of how games drive it, learnt black-box
/// (docs/cleanroom/JAGUAR.md): a write in GPIO1 (F15000h-F15FFFh) selects the chip, a read of GPIO1 deselects it; a write in GPIO0
/// (F14800h-F14FFFh) clocks one bit in from data bit 0; JOYSTICK bit 0 reads the data output.
/// </summary>
public sealed class JaguarEeprom
{
    /// <summary>The 128 bytes, big-endian words (the .sav file).</summary>
    public readonly byte[] Data = new byte[128];
    public bool Selected, WriteEnabled, Out = true;
    public int Shift, Bits, Command, Address, OutWord, OutBits;
    /// <summary>The EEPROM's contents changed since the host last saved them.</summary>
    [NesCore.NonState] public bool Dirty;

    public JaguarEeprom() => Array.Fill(Data, (byte)0xFF);

    public void PowerOn()
    {
        Selected = WriteEnabled = false;
        Out = true;
        Shift = Bits = Command = Address = OutWord = OutBits = 0;
    }

    /// <summary>An access in the GPIO range (offset from F10000h).</summary>
    public ushort Access(uint off, bool write, ushort v)
    {
        if (off < 0x5000)
        {
            if (write) Clock((v & 1) != 0);
            return 0xFFFF;
        }
        if (write) { Selected = true; Bits = 0; Shift = 0; OutBits = 0; }
        else { Selected = false; Bits = 0; Shift = 0; OutBits = 0; Out = true; }
        return 0xFFFF;
    }

    void Clock(bool di)
    {
        if (!Selected) return;
        if (OutBits > 0)
        {
            OutBits--;
            Out = (OutWord >> OutBits & 1) != 0;
            return;
        }
        if (Bits == 0 && !di) return; // waiting for the start bit
        Shift = Shift << 1 | (di ? 1 : 0);
        Bits++;
        const int head = 9; // start bit, two opcode bits, six address bits
        if (Bits == head)
        {
            int op = Shift >> 6 & 3;
            Address = Shift & 63;
            switch (op)
            {
                case 2: // READ: a dummy 0, then the word MSB first
                    OutWord = Data[Address * 2] << 8 | Data[Address * 2 + 1];
                    OutBits = 16;
                    Out = false;
                    Bits = 0; Shift = 0;
                    return;
                case 3: // ERASE
                    if (WriteEnabled) { Data[Address * 2] = 0xFF; Data[Address * 2 + 1] = 0xFF; Dirty = true; }
                    Bits = 0; Shift = 0; Out = true;
                    return;
                case 0:
                    int sub = Address >> 4 & 3;
                    if (sub == 3) WriteEnabled = true;
                    else if (sub == 0) WriteEnabled = false;
                    else if (sub == 2 && WriteEnabled) { Array.Fill(Data, (byte)0xFF); Dirty = true; }
                    if (sub != 1) { Bits = 0; Shift = 0; return; }
                    Command = 4; // WRAL: a data word follows
                    return;
                default:
                    Command = 1; // WRITE: a data word follows
                    return;
            }
        }
        if (Bits == head + 16)
        {
            int word = Shift & 0xFFFF;
            if (WriteEnabled)
            {
                if (Command == 4) for (int w = 0; w < 64; w++) { Data[w * 2] = (byte)(word >> 8); Data[w * 2 + 1] = (byte)word; }
                else { Data[Address * 2] = (byte)(word >> 8); Data[Address * 2 + 1] = (byte)word; }
                Dirty = true;
            }
            Bits = 0; Shift = 0; Command = 0; Out = true;
        }
    }
}
