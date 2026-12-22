namespace AtariCore;

// The Arcadia / Starpath Supercharger (Kevin Horton's bank-switching notes and the public Supercharger technical notes): 6 KB of
// RAM in three 2 KB banks and a 2 KB ROM, two of them in 1000h-17FFh and 1800h-1FFFh as the control byte says. The RAM is written
// by reads: an access to 1000h-10FFh latches its low address byte; the fifth address change after it, if it falls in RAM and
// writing is on, stores the latched byte there. A latched byte followed by an access to 1FF8h becomes the control byte (bit 0:
// ROM off, bit 1: write enable, bits 2-4: the bank pair).
//
// The games come on tape; a dump holds each load as 8 KB of data (32 pages of 256 bytes) and a 256-byte header: the start
// address, the control byte, the number of pages, the load's number in a multi-load game, and a table placing each page (bits
// 0-1 the RAM bank, bits 2-4 the page in it). The Supercharger's ROM reads the tape; BeamRacer does not use it. Its own stand-in
// ROM is empty but for the vectors, which point at F800h: when the CPU fetches F800h with the ROM in, the cartridge loads the
// wanted load (at power-on the first; later the one whose number the game left in RAM at 80h) as the ROM would have, sets the
// control byte from the header and feeds the CPU a JMP to the start address.
public sealed partial class Cart2600
{
    public const int ArLoadSize = 8448;

    /// <summary>Control byte; the latched data byte and the address changes since it was latched (-1: none); the last address;
    /// the bytes of the JMP being fed to the CPU (0: none).</summary>
    public byte ArControl;
    public int ArData, ArCount = -1, ArLastAddress = -1, ArFeed, ArStart;
    public bool ArBooted;
    /// <summary>The RIOT's RAM byte 80h, where a multi-load game leaves the number of the load it wants.</summary>
    [NesCore.NonState] public Func<byte> ArWantedLoad = () => 0;

    public static bool IsArImage(long n) => n >= ArLoadSize && n % ArLoadSize == 0 && n <= ArLoadSize * 64;

    void PowerOnAr()
    {
        ArControl = 0; // bank 3 at 1000h, the ROM at 1800h
        ArData = 0; ArCount = -1; ArLastAddress = -1; ArFeed = 0; ArStart = 0;
        ArBooted = false;
    }

    /// <summary>The bank in 1000h-17FFh (0-2) and in 1800h-1FFFh (0-2, or 3 = the ROM).</summary>
    (int Low, int High) ArBanks() => (ArControl >> 2 & 7) switch
    {
        0 => (2, 3),
        1 => (0, 3),
        2 => (2, 0),
        3 => (0, 2),
        4 => (2, 3),
        5 => (1, 3),
        6 => (2, 1),
        _ => (1, 2),
    };

    byte ReadAr(int a)
    {
        if (ArFeed > 0)
        {
            // the JMP to the loaded program
            int step = ArFeed--;
            return step == 3 ? (byte)0x4C : step == 2 ? (byte)ArStart : (byte)(ArStart >> 8);
        }
        var (low, high) = ArBanks();
        int bank = a < 0x800 ? low : high;
        if (bank == 3 && (ArControl & 1) == 0)
        {
            int off = a & 0x7FF;
            if (off == 0) { LoadTape(); ArFeed = 2; return 0x4C; }
            // the vectors point at F800h; everything else is a NOP
            return off is 0x7FC or 0x7FE ? (byte)0x00 : off is 0x7FD or 0x7FF ? (byte)0xF8 : (byte)0xEA;
        }
        if (bank == 3) bank = 2;
        return Ram[bank * 0x800 + (a & 0x7FF)];
    }

    void AccessAr(int a, bool write)
    {
        a &= 0x1FFF;
        if (a == ArLastAddress) return;
        ArLastAddress = a;
        if (ArCount >= 0) ArCount++;
        if ((a & 0x1000) == 0) return;
        int off = a & 0xFFF;
        if (off == 0xFF8 && ArCount >= 0)
        {
            ArControl = (byte)ArData;
            ArCount = -1;
            return;
        }
        if (ArCount == 5)
        {
            ArCount = -1;
            if ((ArControl & 2) != 0)
            {
                var (low, high) = ArBanks();
                int bank = off < 0x800 ? low : high;
                if (bank < 3) Ram[bank * 0x800 + (off & 0x7FF)] = (byte)ArData;
            }
            return;
        }
        if (off < 0x100 && !write)
        {
            ArData = off;
            ArCount = 0;
        }
    }

    /// <summary>What the Supercharger's ROM does with the tape: finds the load, puts its pages in RAM, sets the control byte.</summary>
    void LoadTape()
    {
        int loads = Rom.Length / ArLoadSize;
        int pick = 0;
        if (ArBooted)
        {
            byte wanted = ArWantedLoad();
            for (int i = 0; i < loads; i++)
                if (Rom[i * ArLoadSize + 8192 + 5] == wanted) { pick = i; break; }
        }
        ArBooted = true;
        int b = pick * ArLoadSize, h = b + 8192;
        int pages = Math.Clamp((int)Rom[h + 3], 0, 32);
        for (int p = 0; p < pages; p++)
        {
            int place = Rom[h + 0x10 + p];
            int bank = place & 3, page = place >> 2 & 7;
            if (bank > 2) continue;
            Array.Copy(Rom, b + p * 256, Ram, bank * 0x800 + page * 256, 256);
        }
        ArStart = Rom[h] | Rom[h + 1] << 8;
        ArControl = Rom[h + 2];
        ArCount = -1;
    }

    bool ArConsistent() => Ram.Length == 6144 && ArFeed is >= 0 and <= 3 && ArCount >= -1;
}
