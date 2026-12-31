using GbaCore;

/// <summary>
/// gbatest's hardware part: rules that real games showed and that are checked here with small programs: the interrupt
/// synchronizer's delay, the BIOS's IntrWait registers and stack, the decompressors'
/// refusal of some sources, the green swap bit, vertical mosaic on a bitmap background, byte writes to registers kept apart from the I/O array, and the refusal of a cartridge that is not a GBA game;
/// and high-resolution rotation (GbaTest.HiRes.cs).
/// </summary>
static partial class GbaTest
{
    static int _hwFail;

    static void HwCheck(bool ok, string what)
    {
        Console.WriteLine($"   {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _hwFail++;
    }

    /// <summary>With <paramref name="bios"/> (the user's image) the same checks run on it, which shows the rules hold on the
    /// console's BIOS (black box: only results are looked at).</summary>
    static int RunHw(byte[]? bios = null)
    {
        _hwFail = 0;
        if (bios != null) Console.WriteLine("   on the user's BIOS:");

        // An IRQ is taken a few cycles after its request, so a VCOUNT poll that starts within them still reads 160 (James Pond -
        // Codename Robocod and Winter Sports wait for it with a VBlank handler that runs past the vertical blank)
        {
            var g = NewBiosGba(bios);
            // handler (ARM, IWRAM): spin until VCOUNT >= 170, acknowledge VBlank, return to the BIOS
            uint[] handler =
            [
                0xE3A00301, // mov r0, #04000000h
                0xE1D010B6, // ldrh r1, [r0, #6]
                0xE35100AA, // cmp r1, #170
                0x3AFFFFFC, // bcc (back to ldrh)
                0xE2800C02, // add r0, r0, #200h
                0xE3A01001, // mov r1, #1
                0xE1C010B2, // strh r1, [r0, #2] (IF)
                0xE12FFF1E, // bx lr
            ];
            for (int i = 0; i < handler.Length; i++) g.Write32(0x03006000 + (uint)i * 4, handler[i], false);
            g.Write32(0x03007FFC, 0x03006000, false);
            // main (ARM): poll VCOUNT until it reads 160, then count at 03006200 and stop
            uint[] main =
            [
                0xE3A00301, // mov r0, #04000000h
                0xE1D010B6, // ldrh r1, [r0, #6]
                0xE35100A0, // cmp r1, #160
                0x1AFFFFFC, // bne (back to ldrh)
                0xE3A02001, // mov r2, #1
                0xE59F3004, // ldr r3, =03006200h
                0xE5832000, // str r2, [r3]
                0xEAFFFFFE, // b .
                0x03006200,
            ];
            for (int i = 0; i < main.Length; i++) g.Write32(0x03007000 + (uint)i * 4, main[i], false);
            g.Write32(0x03006200, 0, false);
            g.Write16(0x04000004, 0x0008, false);
            g.Write16(0x04000200, 1, false);
            g.Write16(0x04000208, 1, false);
            var c = g.Cpu;
            c.T = false; c.I = false;
            c.Jump(0x03007000);
            int frames = 0;
            while (frames < 60 && g.Read32(0x03006200, false) == 0) { g.RunFrame(); frames++; }
            HwCheck(g.Read32(0x03006200, false) == 1, $"a VCOUNT = 160 poll gets past a VBlank IRQ whose handler outlasts the vertical blank ({(frames < 60 ? frames + " frames" : "never")})");
        }

        // The synchronizer's count is the ARM7TDMI TRM's minimum (Tsyncmin = 3: "Minimum interrupt latencies", Tsyncmin + Tfiq =
        // 5 cycles, Tfiq = 2): after a timer 0 overflow request, 1-cycle instructions from IWRAM keep running for 3 cycles
        // before the IRQ is taken. BeamRacer's model of the TRM figure; not measured on a console (unverified)
        {
            var g = NewBiosGba(bios);
            const uint code = 0x03007000;
            g.Write32(code, 0xE3A05000, false); // mov r5, #0
            for (uint i = 1; i <= 200; i++) g.Write32(code + i * 4, 0xE2855001, false); // add r5, r5, #1
            g.Write32(code + 201 * 4, 0xEAFFFFFE, false); // b .
            g.Write16(0x04000200, 8, false); // IE: timer 0
            g.Write16(0x04000208, 1, false);
            g.Write16(0x04000100, 0xFFC0, false); // overflow after 64 counts
            var c = g.Cpu;
            c.T = false; c.I = false;
            c.Jump(code);
            g.Write16(0x04000102, 0x00C0, false); // start, IRQ, prescaler 1
            int atRequest = -1, atEntry = -1;
            for (int i = 0; i < 1000 && atEntry < 0; i++)
            {
                g.StepInstruction();
                if (atRequest < 0 && (g.PeekByte(0x04000202) & 8) != 0) atRequest = (int)c.R[5];
                if (c.Mode == Arm7.ModeIrq) atEntry = (int)c.R[5];
            }
            int ran = atEntry - atRequest;
            HwCheck(atRequest >= 0 && ran == 3, $"after an IRQ request the 1-cycle instructions that start in the next 3 cycles still run ({(atRequest < 0 ? "no request" : ran.ToString())})");
        }

        // IntrWait: while it waits, r12 = 04000000h and r11 = 1Fh, and 16 bytes are kept below the caller's stack pointer
        // (Bubble Bobble - Old & New and Elevator Action - Old & New store through r12; Tennis no Ouji-sama 2004 reads a word
        // of that frame)
        {
            var g = NewBiosGba(bios);
            uint[] handler = [0xE3A00301, 0xE2800C02, 0xE3A01001, 0xE1C010B2, 0xE5101208, 0xE3811001, 0xE5001208, 0xE12FFF1E];
            // mov r0,#04000000h; add r0,#200h; mov r1,#1; strh r1,[r0,#2]; ldr r1,[r0,#-208h]; orr r1,#1; str r1,[r0,#-208h]; bx lr
            // (the last three set the BIOS's interrupt flags at 03FFFFF8h, the mirror of 03007FF8h)
            for (int i = 0; i < handler.Length; i++) g.Write32(0x03006000 + (uint)i * 4, handler[i], false);
            g.Write32(0x03007FFC, 0x03006000, false);
            g.Write16(0x04000004, 0x0008, false);
            g.Write16(0x04000200, 1, false);
            g.Write16(0x04000208, 1, false);
            g.Write32(0x03007000, 0xEF050000, false); // swi 5 (VBlankIntrWait)
            g.Write32(0x03007004, 0xEAFFFFFE, false);
            var c = g.Cpu;
            c.T = false; c.I = false;
            c.R[13] = 0x03007E00; c.R[14] = 0x08001234; c.R[4] = 0x44444444;
            c.Jump(0x03007000);
            bool seen = false;
            uint r11 = 0, r12 = 0, lr = 0, ret = 0, r4 = 0, sp = 0;
            int mode = 0;
            for (int i = 0; i < 2_000_000 && !(c.NextPc == 0x03007004 && c.Mode == Arm7.ModeSys); i++)
            {
                g.StepInstruction();
                if (!seen && c.Halted)
                {
                    seen = true;
                    r11 = c.R[11]; r12 = c.R[12]; sp = c.R[13]; mode = c.Mode;
                    lr = g.Read32(0x03007E00 - 4, false); ret = g.Read32(0x03007E00 - 12, false); r4 = g.Read32(0x03007E00 - 16, false);
                }
            }
            HwCheck(seen && r12 == 0x04000000 && r11 == 0x1F, $"IntrWait waits with r12 = 04000000h, r11 = 1Fh (r12 {r12:X8}, r11 {r11:X2})");
            HwCheck(lr == 0x08001234 && ret == 0x170 && r4 == 0x44444444, $"IntrWait keeps LR, 170h and r4 below the caller's stack pointer ({lr:X8} {ret:X} {r4:X8})");
            HwCheck(mode == Arm7.ModeSys && sp == 0x03007DF0,
                $"IntrWait waits in system mode with the stack pointer 16 bytes down (mode {mode:X2}, sp {sp:X8})");
            HwCheck(c.R[13] == 0x03007E00 && c.NextPc == 0x03007004, $"IntrWait returns with the caller's stack pointer (sp {c.R[13]:X8})");
        }

        // The decompressors refuse a source with address bits 25-27 clear, or whose end wraps past 0FFFFFFFh (Riviera - The
        // Promised Land calls LZ77 with FFFFFFFFh), seen by running the console's BIOS
        {
            var g = NewBiosGba(bios);
            for (uint k = 0; k < 0x100; k += 4) g.Write32(0x02020000 + k, 0xA5A5A5A5, false);
            bool untouched() { for (uint k = 0; k < 0x100; k += 4) if (g.Read32(0x02020000 + k, false) != 0xA5A5A5A5) return false; return true; }
            var r = CallSwi(g, 0x11, 0xFFFFFFFF, 0x02020000, 0, 0x33333333);
            HwCheck(untouched() && r.R0 == 3 && r.R3 == 0x33333333, $"LZ77 from FFFFFFFFh writes nothing (r0 {r.R0:X8}, r3 {r.R3:X8})");
            r = CallSwi(g, 0x14, 0x01000000, 0x02020000, 0, 0x33333333);
            HwCheck(untouched() && r.R0 == 0x01000004 && r.R3 == 0x170, $"RL from 01000000h writes nothing (r0 {r.R0:X8}, r3 {r.R3:X8})");
            r = CallSwi(g, 0x18, 0x10000000, 0x02020000, 0, 0x33333333);
            HwCheck(untouched() && r.R0 == 0x10000004 && r.R3 == 0xBA4, $"Diff16 from 10000000h writes nothing (r0 {r.R0:X8}, r3 {r.R3:X8})");
            g.Write32(0x02010100, 0x00040108, false); g.Write32(0x02010104, 0, false);
            r = CallSwi(g, 0x10, 0xFFFFFFFF, 0x02020000, 0x02010100, 0x33333333);
            HwCheck(untouched() && r.R0 == 0xFFFFFFFF && r.R3 == 0x33333333, $"BitUnPack from FFFFFFFFh writes nothing (r0 {r.R0:X8}, r3 {r.R3:X8})");
            // a source in work RAM still decodes
            WriteBytes(g, 0x02010000, Lz77Compress(new byte[64]));
            CallSwi(g, 0x11, 0x02010000, 0x02020000);
            HwCheck(!untouched(), "LZ77 from work RAM still decodes");
        }

        // Green swap (4000002h bit 0, GBATEK "Undocumented - Green Swap"): the final picture goes out with the green of each two
        // neighbouring pixels exchanged
        {
            var g = NewBiosGba(bios);
            g.Write32(0x03007000, 0xEAFFFFFE, false); // b .
            var c = g.Cpu;
            c.T = false; c.I = true;
            c.Jump(0x03007000);
            g.Write16(0x06000000, 0x03E0, false); // pixel 0 green
            g.Write16(0x06000002, 0x001F, false); // pixel 1 red
            g.Write16(0x06000004, 0x7C1F, false); // pixel 2 magenta
            g.Write16(0x06000006, 0x03E0, false); // pixel 3 green
            g.Write16(0x04000000, 0x0403, false); // mode 3, BG2
            g.RunFrame();
            var lcd = NesCore.Display.LcdColours.Widened;
            var fb = g.FrameBuffer;
            bool plain = fb[0] == lcd[0x03E0] && fb[1] == lcd[0x001F];
            g.Write16(0x04000002, 1, false);
            g.RunFrame();
            fb = g.FrameBuffer;
            HwCheck(plain && fb[0] == lcd[0] && fb[1] == lcd[0x03FF] && fb[2] == lcd[0x7FFF] && fb[3] == lcd[0],
                $"green swap exchanges the green of each pixel pair ({fb[0]:X6} {fb[1]:X6} {fb[2]:X6} {fb[3]:X6})");
        }

        // Vertical mosaic on a bitmap (rotation/scaling) background: each line of a block shows the block's first line (GBATEK
        // "Mosaic Function": a mosaic pixel has the colour of the upper-left pixel it covers)
        {
            var g = NewBiosGba(bios);
            g.Write32(0x03007000, 0xEAFFFFFE, false); // b .
            var c = g.Cpu;
            c.T = false; c.I = true;
            c.Jump(0x03007000);
            ushort[] rows = [0x001F, 0x03E0, 0x7C00, 0x7FFF, 0x03FF, 0x7C1F];
            for (int y = 0; y < rows.Length; y++) g.Write16(0x06000000 + (uint)(y * 480), rows[y], false);
            g.Write16(0x0400000C, 0x0040, false); // BG2CNT: mosaic
            g.Write16(0x0400004C, 0x0030, false); // BG mosaic V-size 4 lines
            g.Write16(0x04000000, 0x0403, false); // mode 3, BG2
            g.RunFrame();
            var lcd = NesCore.Display.LcdColours.Widened;
            var fb = g.FrameBuffer;
            bool ok = true;
            for (int y = 0; y < rows.Length; y++) ok &= fb[y * 240] == lcd[rows[y - y % 4]];
            HwCheck(ok, $"vertical mosaic repeats a bitmap background's first line of each block ({string.Join(" ", Enumerable.Range(0, rows.Length).Select(y => (fb[y * 240] & 0xFFFFFF).ToString("X6")))})");
        }

        // An 8-bit write to one byte of IE, WAITCNT, IME or KEYCNT leaves the other byte as it was (Konchuu Monster - Battle
        // Master / Battle Stadium set IE's upper byte with STRB after the title; clearing the lower byte took away VBlank and the
        // game waited for a V-blank count forever)
        {
            var g = NewBiosGba(bios);
            g.Write16(0x04000200, 0x0081, false);
            g.Write8(0x04000201, 0x21, false);
            uint ie = g.Read16(0x04000200, false);
            g.Write16(0x04000204, 0x4317, false);
            g.Write8(0x04000205, 0x40, false);
            uint wait = g.Read16(0x04000204, false);
            g.Write16(0x04000132, 0x0003, false);
            g.Write8(0x04000133, 0x40, false);
            uint keycnt = g.Read16(0x04000132, false);
            HwCheck(ie == 0x2181 && wait == 0x4017 && keycnt == 0x4003,
                $"a byte write to IE, WAITCNT or KEYCNT keeps the other byte (IE {ie:X4}, WAITCNT {wait:X4}, KEYCNT {keycnt:X4})");
        }

        // Daigassou! Band-Brothers - Request Selection is a DS expansion cartridge (game code ZBBJ): refused, not run
        {
            var rom = SyntheticRom();
            "ZBBJ"u8.CopyTo(rom.AsSpan(0xAC));
            bool refused = false;
            try { new Gba().Load(rom); } catch (GbaUnsupportedCartException) { refused = true; }
            HwCheck(refused, "the Band-Brothers DS expansion cartridge is refused as unsupported");
        }

        // A read of unused memory in the instruction after a DMA sees the DMA's last value; the one after that sees the prefetched
        // opcode again. Hello Kitty Collection - Miracle Fashion Maker walks a heap list through open bus until a read gives 0,
        // which a sound FIFO DMA of silence leaves on the bus (seen black-box: a load that waited for a DMA got 0)
        {
            var g = NewBiosGba(bios);
            const uint code = 0x03007000;
            g.Write32(code, 0xE1C010B0, false); // strh r1, [r0] (DMA3CNT_H: on, 32-bit, at once)
            g.Write32(code + 4, 0xE5954000, false); // ldr r4, [r5] (10000000h: nothing answers)
            g.Write32(code + 8, 0xE5956000, false); // ldr r6, [r5]
            g.Write32(code + 12, 0xEAFFFFFE, false); // b .
            g.Write32(code + 16, 0xE1A00000, false); // nop: the opcode prefetched while the second load runs
            g.Write32(0x03006100, 0x12345678, false);
            g.Write32(0x040000D4, 0x03006100, false); // DMA3SAD
            g.Write32(0x040000D8, 0x03006104, false); // DMA3DAD
            g.Write16(0x040000DC, 1, false); // one word
            var c = g.Cpu;
            c.R[0] = 0x040000DE; c.R[1] = 0x8400; c.R[5] = 0x10000000;
            c.T = false; c.I = true;
            c.Jump(code);
            for (int k = 0; k < 8; k++) g.StepInstruction();
            HwCheck(c.R[4] == 0x12345678 && c.R[6] == 0xE1A00000,
                $"open bus after a DMA: its value for one instruction, then the prefetched opcode ({c.R[4]:X8}, {c.R[6]:X8})");
        }

        RunHiResHw(bios); // high-resolution rotation (GbaTest.HiRes.cs)

        Console.WriteLine($"hardware rules{(bios != null ? " (user's BIOS)" : "")}: {(_hwFail == 0 ? "all passed" : _hwFail + " FAILED")}");
        return _hwFail;
    }
}
