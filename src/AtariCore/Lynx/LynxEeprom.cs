namespace AtariCore;

/// <summary>
/// The serial EEPROM some Lynx cartridges carry (93C46 / 93C56 / 93C66 / 93C76 / 93C86 by the .lnx header, 16-bit words), from
/// the 93Cxx data sheets' command set (READ, WRITE, ERASE, EWEN, EWDS, ERAL, WRAL) and the cartridge wiring the homebrew notes
/// give: chip select on AUDIN (IODAT bit 4 as an output), clock on the cartridge address strobe (SYSCTL1 bit 0), data in on
/// IODAT bit 1, data out read back on AUDIN. Its contents are the game's save (the .sav file).
/// </summary>
public sealed class LynxEeprom
{
    public byte[] Data = [];
    [NesCore.NonState] int _addrBits;

    public bool Select, Clock, WriteEnabled;
    public int Shift, Bits, Command, Address, OutWord, OutBits;
    public bool Out = true;

    public void Configure(int type)
    {
        // words: 64, 128, 256, 512, 1024; address bits 6, 8 (93C56 uses 8 with one unused), 8, 10, 10
        int words = type switch { 1 => 64, 2 => 128, 3 => 256, 4 => 512, 5 => 1024, _ => 0 };
        _addrBits = type switch { 1 => 6, 2 or 3 => 8, 4 or 5 => 10, _ => 0 };
        Data = new byte[words * 2];
        Array.Fill(Data, (byte)0xFF);
    }

    public void PowerOn()
    {
        Select = Clock = WriteEnabled = false;
        Shift = Bits = Command = Address = OutWord = OutBits = 0;
        Out = true;
    }

    /// <summary>Mikey's pins changed (IODIR, IODAT or SYSCTL1).</summary>
    public void Pins(Mikey m)
    {
        if (Data.Length == 0) return;
        bool cs = (m.IoDir & 0x10) != 0 && (m.IoDat & 0x10) != 0;
        bool clk = (m.SysCtl1 & 1) != 0;
        bool di = (m.IoDat & 2) != 0;
        if (!cs)
        {
            Select = false; Bits = 0; Shift = 0; OutBits = 0;
            Clock = clk;
            m.EepromOut = Out;
            return;
        }
        if (!Select) { Select = true; Bits = 0; Shift = 0; }
        if (clk && !Clock) Rise(di);
        Clock = clk;
        m.EepromOut = Out;
    }

    void Rise(bool di)
    {
        if (OutBits > 0)
        {
            OutBits--;
            Out = (OutWord >> OutBits & 1) != 0;
            return;
        }
        if (Bits == 0 && !di) return; // waiting for the start bit
        Shift = Shift << 1 | (di ? 1 : 0);
        Bits++;
        int head = 3 + _addrBits; // start bit, 2 opcode bits, address
        if (Bits == head)
        {
            int op = Shift >> _addrBits & 3;
            Address = Shift & ((1 << _addrBits) - 1);
            int words = Data.Length / 2;
            switch (op)
            {
                case 2: // READ: a dummy 0 then the word, MSB first
                    OutWord = Data[(Address % words) * 2] << 8 | Data[(Address % words) * 2 + 1];
                    OutBits = 16;
                    Out = false;
                    Bits = 0; Shift = 0;
                    return;
                case 3: // ERASE
                    if (WriteEnabled) { Data[(Address % words) * 2] = 0xFF; Data[(Address % words) * 2 + 1] = 0xFF; }
                    Bits = 0; Shift = 0; Out = true;
                    return;
                case 0:
                    int sub = Address >> (_addrBits - 2) & 3;
                    if (sub == 3) WriteEnabled = true;          // EWEN
                    else if (sub == 0) WriteEnabled = false;    // EWDS
                    else if (sub == 2 && WriteEnabled) Array.Fill(Data, (byte)0xFF); // ERAL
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
            int words = Data.Length / 2;
            if (WriteEnabled)
            {
                if (Command == 4) for (int w = 0; w < words; w++) { Data[w * 2] = (byte)(word >> 8); Data[w * 2 + 1] = (byte)word; }
                else { Data[(Address % words) * 2] = (byte)(word >> 8); Data[(Address % words) * 2 + 1] = (byte)word; }
            }
            Bits = 0; Shift = 0; Command = 0; Out = true;
        }
    }
}
