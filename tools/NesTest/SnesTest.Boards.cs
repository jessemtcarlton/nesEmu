using System.Text;
using SnesCore;

// snestest --part boards: the 3 MiB SpecialLoROM map of the Data Pack slot cartridges, and the boot program's $FFC9 entry.
static partial class SnesTest
{
    static int RunBoardChecks()
    {
        int failed = 0;
        void Check(bool ok, string what, string detail)
        {
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " (" + detail + ")" : "")}");
            if (!ok) failed++;
        }

        // fullsnes "LoROM/SpecialLoROM Mapping Notes": 1st MiB in banks 00-1F, 2nd in 20-3F and A0-BF, 3rd in 80-9F, RAM in 70-71.
        // Each 32 KiB bank of the image starts with its own number, so a read shows which bank answered.
        var rom = new byte[0x300000];
        for (int b = 0; b < rom.Length / 0x8000; b++) { rom[b * 0x8000] = (byte)b; rom[b * 0x8000 + 1] = 0xA5; }
        Encoding.ASCII.GetBytes("SPECIAL LOROM TEST   ").CopyTo(rom, 0x7FC0);
        rom[0x7FB2] = (byte)'Z'; Encoding.ASCII.GetBytes("TST").CopyTo(rom, 0x7FB3); // game code "ZTST": a Data Pack slot
        rom[0x7FD5] = 0x30; rom[0x7FD6] = 0x02; rom[0x7FD7] = 0x0C; rom[0x7FD8] = 0x06; // LoROM fast, ROM + RAM + battery, 64 KiB RAM
        rom[0x7FDA] = 0x33; // extended header
        rom[0x7FFC] = 0x02; rom[0x7FFD] = 0x80;
        rom[2] = 0x80; rom[3] = 0xFE; // reset: BRA *
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(rom);
        Check(s.Cart!.SpecialLoRom, "a 3 MiB LoROM with a Data Pack game code is read as SpecialLoROM", "");
        (int addr, int bank)[] expect = [(0x008000, 0x00), (0x1F8000, 0x1F), (0x208000, 0x20), (0x3F8000, 0x3F), (0xA08000, 0x20), (0x808000, 0x40), (0x9F8000, 0x5F)];
        foreach (var (addr, bank) in expect)
            Check(s.PeekBus(addr) == bank && s.PeekBus(addr + 1) == 0xA5, $"SpecialLoROM {addr >> 16:X2}:{addr & 0xFFFF:X4} reads 32 KiB bank {bank:X2} of the image", $"read bank {s.PeekBus(addr):X2}");
        s.PokeBus(0x700010, 0x5A);
        s.PokeBus(0x710010, 0xC3);
        Check(s.PeekBus(0x700010) == 0x5A && s.PeekBus(0x710010) == 0xC3 && s.Cart.Sram[0x10] == 0x5A, "SpecialLoROM RAM at 70:0000 and 71:0000", "");
        rom[0x7FB2] = (byte)'A'; // the same image without the Data Pack game code is a plain 3 MiB LoROM
        var plain = new Snes();
        plain.Apu.DiscardOutput = true;
        plain.Load(rom);
        Check(!plain.Cart!.SpecialLoRom && plain.PeekBus(0x808000) == 0x00, "without the Data Pack game code, 80:8000 mirrors the plain LoROM's bank 00", $"read bank {plain.PeekBus(0x808000):X2}");

        // Sound drivers call the boot program's $FFC9 to hand control back without clearing RAM, and wait for $BBAA on ports 0/1
        // (Young Merlin, Champions World Class Soccer). The SPC700 is sent to $FFC9 with ports 0/1 cleared and other registers.
        var t = new Snes();
        t.Apu.DiscardOutput = true;
        t.Load(TimingRom([0x78, 0x18, 0xFB, 0x80, 0xFE]));
        t.RunFrame();
        var smp = t.Apu.Smp;
        smp.PC = 0xFFC9;
        smp.A = 0x12; smp.X = 0x34; smp.Y = 0x56; smp.SP = 0xF0;
        t.Apu.PortOut[0] = t.Apu.PortOut[1] = 0;
        t.RunFrame();
        Check(t.Apu.PortOut[0] == 0xAA && t.Apu.PortOut[1] == 0xBB && smp.PC is >= 0xFFC9 and < 0xFFE0,
            "the boot program entered at $FFC9 writes $AA/$BB to ports 0/1 and waits for the kick", $"ports {t.Apu.PortOut[0]:X2} {t.Apu.PortOut[1]:X2}, PC {smp.PC:X4}");
        return failed;
    }
}
