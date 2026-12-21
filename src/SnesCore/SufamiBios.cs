namespace SnesCore;

/// <summary>
/// BeamRacer's replacement for the Sufami Turbo BIOS, written for this project from fullsnes "SNES Cart Sufami Turbo" (the
/// memory map, the game and SRAM headers and the BIOS function summary); the original BIOS was never read or disassembled,
/// only run as a black box to see the CPU state a game starts in. It is a 256 KiB LoROM image whose first bank holds 65C816
/// code; the work is done in C# behind WDM traps (<see cref="Snes"/> honours them only while this image is mapped):
/// <list type="bullet">
/// <item>Reset: forced blank, interrupts off, then straight into slot A's game at 20:[entry] in the CPU state the original
/// leaves (the original's five-second title screen and its cartridge-swap instructions are not shown).</item>
/// <item>NMI: the game's handler (20:[22h]) when WRAM[000000h] is nonzero, else the BIOS's own, which only returns; IRQ, COP,
/// BRK and ABORT go to the game's vectors.</item>
/// <item>The 15 functions at 80FF00h (the first 12 also at 80FF80h): SRAM pages, the cartridge types and sizes, files, and the
/// two character functions. The original's 4096-character font is Bandai's artwork and is not reproduced: the character
/// functions return a blank character, so text a game draws with them is missing (use the original BIOS for those games).
/// The two help functions (endless cartridge-swap instructions) return at once.</item>
/// </list>
/// </summary>
public static class SufamiBios
{
    /// <summary>Trap numbers (the WDM signature byte).</summary>
    const byte TrapBoot = 0x01, TrapNmi = 0x02, TrapIrq = 0x03, TrapCop = 0x04, TrapBrk = 0x05, TrapAbort = 0x06, TrapFunction = 0x10;

    /// <summary>The built-in image.</summary>
    public static readonly byte[] BuiltInImage = Build();

    static byte[] Build()
    {
        var img = new byte[SufamiTurboBoard.BiosSize];
        Array.Fill(img, (byte)0x6B, 0, 0x8000); // RTL: a call to an original entry point we do not have returns at once
        void Put(int cpuAddr, params byte[] bytes) => bytes.CopyTo(img, cpuAddr - 0x8000);
        "BANDAI SFC-ADX\0\0SFC-ADX BACKUP\0\0"u8.ToArray().CopyTo(img, 0); // the IDs the games' headers are compared with

        // reset (emulation mode)
        Put(0x8100,
            0x78,             // SEI
            0x18, 0xFB,       // CLC, XCE
            0xE2, 0x30,       // SEP #$30
            0xA9, 0x80,       // LDA #$80
            0x8D, 0x00, 0x21, // STA $2100   forced blank
            0x9C, 0x00, 0x42, // STZ $4200   NMI, IRQ and auto joypad off
            0x9C, 0x0C, 0x42, // STZ $420C   HDMA off
            0xAD, 0x40, 0x21, // LDA $2140   wait until the sound module's boot program is ready (AAh BBh on ports 0-1):
            0xC9, 0xAA,       // CMP #$AA    games talk to it at once, as they would after the original's title screen
            0xD0, 0xF9,       // BNE -7
            0xAD, 0x41, 0x21, // LDA $2141
            0xC9, 0xBB,       // CMP #$BB
            0xD0, 0xF2,       // BNE -14
            0x42, TrapBoot,   // WDM: start the game in slot A
            0xDB);            // STP         (no game)
        // interrupt handlers: the trap switches to the game's handler, else return
        Put(0x8180, 0x42, TrapNmi, 0x40);
        Put(0x8184, 0x42, TrapIrq, 0x40);
        Put(0x8188, 0x42, TrapCop, 0x40);
        Put(0x818C, 0x42, TrapBrk, 0x40);
        Put(0x8190, 0x42, TrapAbort, 0x40);
        // the function table: WDM n, RTL
        for (int k = 0; k < 15; k++)
        {
            Put(0xFF00 + k * 4, 0x42, (byte)(TrapFunction + k), 0x6B, 0xEA);
            if (k < 12) Put(0xFF80 + k * 4, 0x42, (byte)(TrapFunction + k), 0x6B, 0xEA);
        }
        // header: our own title, fast LoROM
        Array.Fill(img, (byte)0, 0x7FB0, 0x30);
        "BEAMRACER SUFAMI BIOS"u8.ToArray().CopyTo(img, 0x7FC0);
        img[0x7FD5] = 0x30;
        img[0x7FDC] = 0xFF; img[0x7FDD] = 0xFF; img[0x7FDE] = 0; img[0x7FDF] = 0;
        // vectors: native COP, BRK, ABORT, NMI, -, IRQ; emulation COP, -, ABORT, NMI, RESET, IRQ/BRK
        void Vec(int at, int target) { img[at - 0x8000] = (byte)target; img[at - 0x7FFF] = (byte)(target >> 8); }
        Vec(0xFFE4, 0x8188); Vec(0xFFE6, 0x818C); Vec(0xFFE8, 0x8190); Vec(0xFFEA, 0x8180); Vec(0xFFEC, 0x8180); Vec(0xFFEE, 0x8184);
        Vec(0xFFF4, 0x8188); Vec(0xFFF8, 0x8190); Vec(0xFFFA, 0x8180); Vec(0xFFFC, 0x8100); Vec(0xFFFE, 0x8184);
        return img;
    }

    static int Vector(byte[] rom, int at) => rom.Length < at + 2 ? 0 : rom[at] | rom[at + 1] << 8;

    /// <summary>Does trap <paramref name="n"/> for the running console.</summary>
    internal static void Trap(Snes snes, SufamiTurboBoard board, byte n)
    {
        var cpu = snes.Cpu;
        switch (n)
        {
            case TrapBoot:
            {
                if (board.RomA.Length == 0) return;
                int entry = Vector(board.RomA, 0x20);
                // the state the game starts in, as the original BIOS leaves it (run as a black box, every game of the set):
                // WRAM 000000h-000002h = 01h (the game's NMI handler is in use), native mode, 16-bit A holding the entry
                // address minus one, 8-bit index registers (X = 05h, Y = 80h), the stack at 1FF7h, direct page 0, data bank 80h
                snes.Wram[0] = 1; snes.Wram[1] = 1; snes.Wram[2] = 1;
                cpu.E = false;
                cpu.P = Cpu65816.FlagX | Cpu65816.FlagI;
                cpu.A = (ushort)(entry - 1); cpu.X = 0x05; cpu.Y = 0x80;
                cpu.S = 0x1FF7; cpu.D = 0; cpu.DBR = 0x80;
                cpu.PBR = 0x20; cpu.PC = (ushort)entry;
                return;
            }
            case TrapNmi:
                if (snes.Wram[0] != 0) Jump(cpu, Vector(board.RomA, 0x22));
                return;
            case TrapIrq: Jump(cpu, Vector(board.RomA, 0x24)); return;
            case TrapCop: Jump(cpu, Vector(board.RomA, 0x26)); return;
            case TrapBrk: Jump(cpu, Vector(board.RomA, 0x28)); return;
            case TrapAbort: Jump(cpu, Vector(board.RomA, 0x2A)); return;
        }
        if (n is >= TrapFunction and < TrapFunction + 15) Function(snes, board, n - TrapFunction);
    }

    static void Jump(Cpu65816 cpu, int vector)
    {
        if (vector == 0) return; // no handler: the BIOS's RTI (a vector below 8000h is in WRAM, mirrored into bank 20h: some games copy their handlers there)
        cpu.PBR = 0x20; cpu.PC = (ushort)vector;
    }

    static byte[] Sram(SufamiTurboBoard b, int slot) => slot == 0 ? b.SramA : b.SramB;
    static int Pages(SufamiTurboBoard b, int slot) => Math.Min(Sram(b, slot).Length / 0x800, 64);

    /// <summary>A byte of a slot's SRAM page (out of range: nothing there).</summary>
    static ref byte PageByte(SufamiTurboBoard b, int slot, int page, int offset)
    {
        var ram = Sram(b, slot);
        int at = page * 0x800 + offset;
        if (ram.Length == 0 || at < 0 || at >= ram.Length) return ref _dummy;
        return ref ram[at];
    }

    static byte _dummy;

    static bool PageUsed(SufamiTurboBoard b, int slot, int page)
    {
        if (page >= Pages(b, slot)) return false;
        for (int i = 0; i < 14; i++) if (PageByte(b, slot, page, i) != SufamiTurboBoard.SramId[i]) return false;
        return true;
    }

    /// <summary>The pages a file starting at <paramref name="page"/> occupies (its header's size at 24h, at least 1).</summary>
    static int FileSize(SufamiTurboBoard b, int slot, int page) => Math.Max(1, (int)PageByte(b, slot, page, 0x24));

    static void SetLong(Snes snes, int at, uint value)
    {
        snes.Wram[at] = (byte)value; snes.Wram[at + 1] = (byte)(value >> 8); snes.Wram[at + 2] = (byte)(value >> 16);
    }

    static uint GetLong(Snes snes, int at) => (uint)(snes.Wram[at] | snes.Wram[at + 1] << 8 | snes.Wram[at + 2] << 16);

    static void CopyPages(SufamiTurboBoard b, int fromSlot, int from, int toSlot, int to, int count)
    {
        for (int p = 0; p < count; p++)
            for (int i = 0; i < 0x800; i++) PageByte(b, toSlot, to + p, i) = PageByte(b, fromSlot, from + p, i);
    }

    /// <summary>The BIOS functions (fullsnes "Sufami Turbo BIOS Function Summary"); AL/AH, XL/XH, YL/YH are the halves of the
    /// 16-bit registers whatever the M and X flags say. Where the summary does not say which way a "direction" goes, 0 is taken
    /// as slot A / SRAM to the other side.</summary>
    static void Function(Snes snes, SufamiTurboBoard b, int k)
    {
        var cpu = snes.Cpu;
        int al = cpu.A & 0xFF, ah = cpu.A >> 8, xl = cpu.X & 0xFF, xh = cpu.X >> 8, yl = cpu.Y & 0xFF, yh = cpu.Y >> 8;
        switch (k)
        {
            case 0: // FillSramPages: AL pages of slot AH from page XL with the word at [09h]
            {
                int slot = ah & 1;
                byte lo = snes.Wram[9], hi = snes.Wram[10];
                for (int p = 0; p < al; p++)
                    for (int i = 0; i < 0x800; i += 2) { PageByte(b, slot, xl + p, i) = lo; PageByte(b, slot, xl + p, i + 1) = hi; }
                break;
            }
            case 1: // CopySramToSram: AL pages between slot A page X and slot B page Y
                if (ah == 0) CopyPages(b, 0, xl, 1, yl, al);
                else CopyPages(b, 1, yl, 0, xl, al);
                break;
            case 2: // CopySramToWram: AL pages of slot Y from page X to/from the address at [09h]
            {
                int slot = yl & 1;
                uint addr = GetLong(snes, 9);
                for (int i = 0; i < al * 0x800; i++)
                {
                    int page = xl + i / 0x800, off = i % 0x800;
                    uint at = (addr + (uint)i) & 0xFFFFFF;
                    if (ah == 0) snes.PokeBus((int)at, PageByte(b, slot, page, off));
                    else PageByte(b, slot, page, off) = snes.PeekBus((int)at);
                }
                break;
            }
            case 3: // GetChar2bpp: 64 bytes at [06h]
            case 4: // GetChar4bpp: 128 bytes at [06h]
            {
                uint addr = GetLong(snes, 6);
                int n = k == 3 ? 64 : 128;
                for (int i = 0; i < n; i++) snes.PokeBus((int)((addr + (uint)i) & 0xFFFFFF), 0);
                break;
            }
            case 5: // GetCartType: bit 0 ROM, bit 1 SRAM, for slot A (AL) and B (AH)
            {
                int ta = (b.RomA.Length > 0 ? 1 : 0) | (b.SramA.Length > 0 ? 2 : 0);
                int tb = (b.RomB.Length > 0 ? 1 : 0) | (b.SramB.Length > 0 ? 2 : 0);
                cpu.A = (ushort)(ta | tb << 8);
                break;
            }
            case 6: // GetSramSize: 0-4 = none, 2, 8, 32, 128 KiB
                cpu.A = (ushort)(SizeCode(b.SramA.Length) | SizeCode(b.SramB.Length) << 8);
                break;
            case 7: // FindFreeSram: slot AL; first free page, FFh when full
            {
                int slot = al & 1, p = 0, pages = Pages(b, slot);
                while (p < pages && PageUsed(b, slot, p)) p += FileSize(b, slot, p);
                cpu.A = (ushort)((cpu.A & 0xFF00) | (p < pages ? p : 0xFF));
                break;
            }
            case 8: SetLong(snes, 6, SufamiTurboBoard.PageAddress(al & 1, xl)); break; // GetSramAddrTo6
            case 9: SetLong(snes, 9, SufamiTurboBoard.PageAddress(al & 1, xl)); break; // GetSramAddrTo9
            case 10: case 11: break; // ShowHelpSwap / ShowHelpNoSwap: not shown
            case 12: // DeleteFile: the file at page AL of slot AH; later pages move down, the end is cleared
            {
                int slot = ah & 1, pages = Pages(b, slot);
                if (al >= pages) break;
                int size = Math.Min(FileSize(b, slot, al), pages - al);
                CopyPages(b, slot, al + size, slot, al, pages - al - size);
                for (int p = pages - size; p < pages; p++)
                    for (int i = 0; i < 0x800; i++) PageByte(b, slot, p, i) = 0;
                break;
            }
            case 13: // TestSramId: page AL of slot AH; carry clear = used, set = free
                cpu.P = (byte)(PageUsed(b, ah & 1, al) ? cpu.P & ~Cpu65816.FlagC : cpu.P | Cpu65816.FlagC);
                break;
            case 14: // SramToSramCopy: AL pages from slot XH page XL to slot YH page YL
                CopyPages(b, xh & 1, xl, yh & 1, yl, al);
                break;
        }
    }

    static int SizeCode(int bytes) => bytes switch { 0 => 0, <= 0x800 => 1, <= 0x2000 => 2, <= 0x8000 => 3, _ => 4 };
}
