using System.Buffers.Binary;
using System.Text;
using CommodoreCore;

// cbmtest's checks of the utility and freezer cartridge boards (.crt types 1, 3, 9, 12, 13, 16): each board's register switches
// its banks and lines as the board is publicly described. In its own file (the same class, partial).
static partial class CbmTest
{
    /// <summary>A .crt of <paramref name="banks"/> chips, each of <paramref name="size"/> bytes at 8000h filled with its bank number
    /// (the last two pages of each 8 KB carry 0xE0 + bank and 0xF0 + bank, the pages I/O 1 / I/O 2 show).</summary>
    static CrtFile CrtBanks(int hardware, int banks, int size, bool exrom = true, bool game = false)
    {
        var f = new List<byte>();
        var head = new byte[0x40];
        "C64 CARTRIDGE   "u8.CopyTo(head);
        head[0x13] = 0x40; head[0x14] = 1;
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(0x16), (ushort)hardware);
        head[0x18] = (byte)(exrom ? 0 : 1); head[0x19] = (byte)(game ? 0 : 1);
        Encoding.ASCII.GetBytes("BOARD").CopyTo(head, 0x20);
        f.AddRange(head);
        for (int b = 0; b < banks; b++)
        {
            var chip = new byte[16 + size];
            "CHIP"u8.CopyTo(chip);
            BinaryPrimitives.WriteUInt32BigEndian(chip.AsSpan(4), (uint)chip.Length);
            BinaryPrimitives.WriteUInt16BigEndian(chip.AsSpan(10), (ushort)b);
            BinaryPrimitives.WriteUInt16BigEndian(chip.AsSpan(12), 0x8000);
            BinaryPrimitives.WriteUInt16BigEndian(chip.AsSpan(14), (ushort)size);
            for (int i = 0; i < size; i++) chip[16 + i] = (byte)b;
            for (int half = 0; half < size; half += 0x2000)
                for (int i = 0; i < 0x100; i++) { chip[16 + half + 0x1E00 + i] = (byte)(0xE0 + b); chip[16 + half + 0x1F00 + i] = (byte)(0xF0 + b); }
            if (size > 0x2000) chip[16 + 0x2000] = (byte)(0x80 + b); // ROMH's first byte
            f.AddRange(chip);
        }
        return new CrtFile(f.ToArray());
    }

    static void UtilityCartridges()
    {
        // Action Replay (type 1): 4 banks of 8 KB, register at DE00h
        var ar = new C64Cartridge(CrtBanks(1, 4, 0x2000));
        Check(C64Cartridge.Emulates(1) && ar.Exrom && !ar.Game, "Action Replay: emulated, 8K mode at reset");
        ar.WriteIo1(0xDE00, 0x10);
        Check(ar.ReadRomL(0x8000, 0xFF) == 2 && ar.Exrom && !ar.Game, $"Action Replay: DE00h bits 3-4 pick the bank (bank {ar.ReadRomL(0x8000, 0xFF)})");
        Check(ar.ReadIo2(0xDF00, 0xFF) == 0xF2, "Action Replay: I/O 2 shows the bank's last page");
        ar.WriteIo1(0xDE00, 0x23);
        Check(ar.Ultimax && ar.ReadRomH(0xE000, 0xFF) == 0, "Action Replay: GAME set / EXROM bit set is Ultimax, its ROM at E000h");
        ar.WriteIo1(0xDE00, 0x20);
        ar.WriteRomL(0x8123, 0x5A); ar.WriteIo2(0xDF07, 0xA5);
        Check(ar.ReadRomL(0x8123, 0xFF) == 0x5A && ar.ReadIo2(0xDF07, 0xFF) == 0xA5 && ar.ReadRomL(0x9F07, 0xFF) == 0xA5,
            "Action Replay: bit 5 puts its RAM at 8000h and DF00h (one RAM)");
        ar.WriteIo1(0xDE00, 0x04);
        ar.WriteIo1(0xDE00, 0x00);
        Check(!ar.Exrom && !ar.Game, "Action Replay: bit 2 switches it off until reset, the register ignores writes after");
        ar.Reset();
        Check(ar.Exrom && !ar.Game && ar.ReadRomL(0x8000, 0xFF) == 0, "Action Replay: reset brings it back in 8K mode, bank 0");

        // the RAM through the C64's own bus
        var m = NewC64();
        m.Cart = new C64Cartridge(CrtBanks(1, 4, 0x2000));
        m.Write(0xDE00, 0x20);
        m.Write(0x8040, 0x3C);
        Check(m.Read(0x8040) == 0x3C, "Action Replay: the CPU's write at 8000h reaches the cartridge's RAM");

        // Atomic / Nordic Power (type 9): the Action Replay register; 22h is 16K mode with its RAM at A000h
        var ap = new C64Cartridge(CrtBanks(9, 4, 0x2000));
        ap.WriteIo1(0xDE00, 0x22);
        ap.WriteRomH(0xA010, 0x77);
        Check(ap.Exrom && ap.Game && ap.ReadRomL(0x8000, 0xFF) == 0 && ap.ReadRomH(0xA010, 0xFF) == 0x77,
            "Atomic Power: 22h puts the board in 16K mode, ROM at 8000h, its RAM at A000h");

        // Final Cartridge III (type 3): 4 banks of 16 KB, register at DFFFh
        var fc3 = new C64Cartridge(CrtBanks(3, 4, 0x4000, game: true));
        Check(fc3.Exrom && fc3.Game, "Final Cartridge III: 16K mode at reset");
        fc3.WriteIo2(0xDFFF, 0x02);
        Check(fc3.ReadRomL(0x8000, 0xFF) == 2 && fc3.ReadRomH(0xA000, 0xFF) == 0x82 && fc3.ReadIo1(0xDE00, 0xFF) == 0xE2,
            "Final Cartridge III: DFFFh bits 0-1 pick the 16 KB bank; I/O 1 shows ROML's page 1Eh");
        fc3.WriteIo2(0xDFFE, 0x00);
        Check(fc3.ReadRomL(0x8000, 0xFF) == 2, "Final Cartridge III: only DFFFh is the register");
        fc3.WriteIo2(0xDFFF, 0x10);
        Check(!fc3.Exrom && fc3.Game, "Final Cartridge III: bit 4 high lets EXROM go (Ultimax with GAME low)");
        fc3.WriteIo2(0xDFFF, 0xB0);
        fc3.WriteIo2(0xDFFF, 0x00);
        Check(!fc3.Exrom && !fc3.Game, "Final Cartridge III: bit 7 hides the register until reset");

        // Final Cartridge (type 13): I/O 1 switches it off, I/O 2 on
        var fc = new C64Cartridge(CrtBanks(13, 1, 0x4000, game: true));
        fc.ReadIo1(0xDE00, 0xFF);
        Check(!fc.Exrom && !fc.Game, "Final Cartridge: an access to I/O 1 switches it off");
        Check(fc.ReadIo2(0xDF00, 0xFF) == 0xF0 && fc.Exrom && fc.Game, "Final Cartridge: an access to I/O 2 switches it on, showing its ROM");

        // Warp Speed (type 16): a write to I/O 1 switches it on, to I/O 2 off; both show its ROM
        var ws = new C64Cartridge(CrtBanks(16, 1, 0x4000, game: true));
        ws.WriteIo2(0xDF00, 0);
        Check(!ws.Exrom && !ws.Game, "Warp Speed: a write to I/O 2 switches it off");
        ws.WriteIo1(0xDE00, 0);
        Check(ws.Exrom && ws.Game && ws.ReadIo1(0xDE01, 0xFF) == 0xE0, "Warp Speed: a write to I/O 1 switches it on; I/O 1 shows its ROM");

        // Rex Utility (type 12): reading DFC0h-DFFFh switches it on, the rest of I/O 2 off
        var rex = new C64Cartridge(CrtBanks(12, 1, 0x2000));
        rex.ReadIo2(0xDF00, 0xFF);
        Check(!rex.Exrom, "Rex Utility: reading below DFC0h switches it off");
        rex.ReadIo2(0xDFC0, 0xFF);
        Check(rex.Exrom, "Rex Utility: reading DFC0h-DFFFh switches it on");
    }
}
