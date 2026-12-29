using CommodoreCore;

// cbmtest: the compat sweep's READY. check reads what the video chip shows, and the harness types RUN only while BASIC is idle.
static partial class CbmTest
{
    /// <summary>Fixture states of a machine at READY. (built-in firmware, or the originals' <paramref name="c64"/> / <paramref name="vic"/>):
    /// each change of what the video chip shows (mode bits, video matrix, character set, VIC bank, colours, a sprite) hides the
    /// READY. that stays in the KERNAL's screen memory, and each sign of a loader at work is seen; then sweep runs of small programs.</summary>
    static void HarnessScreen(CbmRoms? c64 = null, CbmRoms? vic = null)
    {
        string tag = c64 != null ? "(original ROMs) " : "";
        var m = (C64)Empty(CbmKind.C64, originals: c64);
        Frames(m, c64 != null ? 400 : 200);
        bool Ready(CbmMachine x) => CompatTest.ReadyLast(CompatTest.Shown(x).Text ?? "");
        byte[] bare = [0, 0, .. m.Ram.AsSpan(0x0300, 0x34)];
        Check(Ready(m) && CompatTest.ReadyLast(Screen(m)), $"{tag}screen: C64: READY. is shown at power-on ({CompatTest.Shown(m).Why})");
        var watch = new CompatTest.CpuWatch();
        var hook = m.BeforeInstruction;
        watch.Attach(m);
        Frames(m, 60);
        m.BeforeInstruction = hook;
        string? busy = CompatTest.LoaderAtWork(m, bare, watch);
        Check(busy == null, $"{tag}screen: C64: BASIC idle at READY. is no loader at work ({busy})");

        // one change of a VIC-II register at a time, put back after; READY. stays in screen memory (Screen) throughout
        void Vic(string what, int reg, Func<byte, byte> change, bool shown)
        {
            byte was = m.Vic.Peek(reg);
            m.Vic.Write(reg, change(was));
            string why = CompatTest.Shown(m).Why;
            Check(Ready(m) == shown && CompatTest.ReadyLast(Screen(m)), $"{tag}screen: C64: {what}: READY. {(shown ? "shown" : "not shown")} ({(why.Length > 0 ? why : "text")})");
            m.Vic.Write(reg, was);
        }
        Vic("bitmap mode (D011h bit 5)", 0x11, v => (byte)(v | 0x20), false);
        Vic("display off (D011h bit 4)", 0x11, v => (byte)(v & ~0x10), false);
        Vic("extended colour mode (D011h bit 6)", 0x11, v => (byte)(v | 0x40), false);
        Vic("multicolour mode (D016h bit 4)", 0x16, v => (byte)(v | 0x10), false);
        Vic("characters from RAM at 2000h (D018h)", 0x18, v => (byte)(v & 0xF0 | 0x08), false);
        Vic("the video matrix at 3C00h (D018h)", 0x18, v => (byte)(0xF0 | v & 0x0F), false);
        Vic("the lower-case set (D018h, 1800h)", 0x18, v => (byte)(v & 0xF0 | 0x06), true);
        Vic("the background colour (D021h) changed", 0x21, v => (byte)(v + 1 & 15), true);
        // a program's copy of the character ROM at 2000h shows READY. as the ROM does (read by its glyphs); with the R's glyph
        // changed it does not
        byte[] ram2000 = m.Ram.AsSpan(0x2000, 0x800).ToArray();
        m.CharacterRom[..0x800].CopyTo(m.Ram.AsSpan(0x2000));
        Vic("a copy of the character ROM at 2000h (D018h)", 0x18, v => (byte)(v & 0xF0 | 0x08), true);
        m.Ram[0x2000 + 18 * 8 + 3] ^= 0x18;
        Vic("a character set at 2000h with its own R (D018h)", 0x18, v => (byte)(v & 0xF0 | 0x08), false);
        ram2000.CopyTo(m.Ram.AsSpan(0x2000));

        // the VIC bank (CIA 2 port A bits 0-1, inverted): bank 1 has no character ROM, bank 2's matrix is at 8400h
        foreach (var (bank, bits) in new[] { (1, 2), (2, 1) })
        {
            byte pra = m.Cia2.Pra;
            m.Cia2.Pra = (byte)(pra & ~3 | bits);
            Check(!Ready(m) && CompatTest.ReadyLast(Screen(m)), $"{tag}screen: C64: VIC bank {bank} (DD00h): READY. not shown ({CompatTest.Shown(m).Why})");
            m.Cia2.Pra = pra;
        }

        // the colour RAM of READY.'s line in the background colour: the text is there, but nothing shows it
        int row = Screen(m).Split('\n').ToList().FindLastIndex(l => l.Trim() == "READY.");
        byte[] colours = m.ColorRam.AsSpan(row * 40, 40).ToArray();
        m.ColorRam.AsSpan(row * 40, 40).Fill((byte)(m.Vic.Peek(0x21) & 15));
        Check(!Ready(m), $"{tag}screen: C64: READY. in the background colour is not shown");
        colours.CopyTo(m.ColorRam, row * 40);

        // sprite 0, every pixel set (data at 0340h, block 13), over READY.: hidden in front of the text, shown behind it
        byte[] saved = m.Ram.AsSpan(0x0340, 64).ToArray();
        byte ptr = m.Ram[0x07F8];
        m.Ram.AsSpan(0x0340, 63).Fill(0xFF);
        m.Ram[0x07F8] = 13;
        m.Vic.Write(0x00, 24); m.Vic.Write(0x01, (byte)(51 + row * 8)); m.Vic.Write(0x10, 0);
        m.Vic.Write(0x15, 1);
        Check(!Ready(m), $"{tag}screen: C64: a sprite in front of READY. hides it");
        m.Vic.Write(0x1B, 1);
        Check(Ready(m), $"{tag}screen: C64: a sprite behind the text (D01Bh) leaves READY. shown");
        m.Vic.Write(0x1B, 0);
        m.Ram.AsSpan(0x0340, 63).Clear();
        Check(Ready(m), $"{tag}screen: C64: a sprite with no pixels set leaves READY. shown");
        m.Vic.Write(0x15, 0);
        saved.CopyTo(m.Ram, 0x0340);
        m.Ram[0x07F8] = ptr;

        // the signs of a loader at work, one at a time
        // the datasette's motor runs at READY. whenever PLAY is down (the KERNAL's interrupt turns it on), so it is no sign
        m.Tape.Loaded = m.Tape.Motor = true;
        busy = CompatTest.LoaderAtWork(m, bare, null);
        Check(busy == null, $"{tag}screen: C64: the datasette's motor on alone is no loader at work ({busy})");
        m.Tape.Loaded = m.Tape.Motor = false;
        byte mask = m.Cia1.Mask;
        m.Cia1.Mask |= Cia6526.IcrFlag;
        busy = CompatTest.LoaderAtWork(m, bare, null);
        Check(busy?.Contains("FLAG", StringComparison.Ordinal) == true, $"{tag}screen: C64: CIA 1's FLAG interrupt (the cassette read line) on is a loader at work ({busy})");
        m.Cia1.Mask = mask;
        (byte lo, byte hi) = (m.Ram[0x0314], m.Ram[0x0315]);
        m.Ram[0x0314] = 0x00; m.Ram[0x0315] = 0xC0;
        busy = CompatTest.LoaderAtWork(m, bare, null);
        Check(busy?.Contains("IRQ vector", StringComparison.Ordinal) == true, $"{tag}screen: C64: the IRQ vector moved to C000h is a loader at work ({busy})");
        (m.Ram[0x0314], m.Ram[0x0315]) = (lo, hi);
        busy = CompatTest.LoaderAtWork(m, bare, new CompatTest.CpuWatch { LastOutside = m.Frames - 10 });
        Check(busy?.Contains("outside the ROMs", StringComparison.Ordinal) == true, $"{tag}screen: C64: code run outside the ROMs 10 frames ago is a loader at work ({busy})");
        busy = CompatTest.LoaderAtWork(m, bare, new CompatTest.CpuWatch { LastOutside = m.Frames - 200 });
        Check(busy == null, $"{tag}screen: C64: code run outside the ROMs 200 frames ago is not ({busy})");

        // the VIC-20: the matrix moved (register 5), double-height characters (register 3 bit 0), characters from RAM (register 5)
        var v20 = (Vic20)Empty(CbmKind.Vic20, originals: vic);
        Frames(v20, vic != null ? 400 : 200);
        Check(Ready(v20), $"{tag}screen: VIC-20: READY. is shown at power-on ({CompatTest.Shown(v20).Why})");
        byte[] vbare = [0, 0, .. v20.Ram.AsSpan(0x0300, 0x34)];
        busy = CompatTest.LoaderAtWork(v20, vbare, null);
        Check(busy == null, $"{tag}screen: VIC-20: BASIC idle at READY. is no loader at work ({busy})");
        byte ier = v20.Via2.Ier;
        v20.Via2.Ier |= Via6522.IfrCA1;
        busy = CompatTest.LoaderAtWork(v20, vbare, null);
        Check(busy?.Contains("CA1", StringComparison.Ordinal) == true, $"{tag}screen: VIC-20: VIA 2's CA1 interrupt (the cassette read line) on is a loader at work ({busy})");
        v20.Via2.Ier = ier;
        void Reg(string what, int reg, Func<byte, byte> change, bool shown)
        {
            byte was = v20.Vic.Regs[reg];
            v20.Vic.Regs[reg] = change(was);
            Check(Ready(v20) == shown && CompatTest.ReadyLast(Screen(v20)), $"{tag}screen: VIC-20: {what}: READY. {(shown ? "shown" : "not shown")} ({CompatTest.Shown(v20).Why})");
            v20.Vic.Regs[reg] = was;
        }
        Reg("the matrix moved (register 5)", 5, r => (byte)(r ^ 0x10), false);
        Reg("double-height characters (register 3 bit 0)", 3, r => (byte)(r | 1), false);
        Reg("characters from RAM (register 5, 1C00h)", 5, r => (byte)(r & 0xF0 | 0x0F), false);
        Reg("the lower-case set (register 5)", 5, r => (byte)(r & 0xF0 | 0x02), true);
        // the first 64 characters of the ROM copied to 1C00h, below the screen: READY. read by its glyphs; then a changed R
        byte[] ram1c00 = v20.Ram.AsSpan(0x1C00, 0x200).ToArray();
        v20.CharacterRom[..0x200].CopyTo(v20.Ram.AsSpan(0x1C00));
        Reg("a copy of the character ROM at 1C00h (register 5)", 5, r => (byte)(r & 0xF0 | 0x0F), true);
        v20.Ram[0x1C00 + 18 * 8 + 3] ^= 0x18;
        Reg("a character set at 1C00h with its own R (register 5)", 5, r => (byte)(r & 0xF0 | 0x0F), false);
        ram1c00.CopyTo(v20.Ram.AsSpan(0x1C00));
        int vrow = Screen(v20).Split('\n').ToList().FindLastIndex(l => l.Trim() == "READY.");
        int vm = (v20.Vic.Regs[5] >> 4) << 10 | (v20.Vic.Regs[2] & 0x80) << 2;
        int cols = v20.Vic.Regs[2] & 0x7F;
        var vcol = new byte[cols];
        for (int i = 0; i < cols; i++) { vcol[i] = v20.ColorRam[vm + vrow * cols + i & 0x3FF]; v20.ColorRam[vm + vrow * cols + i & 0x3FF] = (byte)(v20.Vic.Regs[15] >> 4 & 7); }
        Check(!Ready(v20), $"{tag}screen: VIC-20: READY. in the background colour is not shown");
        for (int i = 0; i < cols; i++) v20.ColorRam[vm + vrow * cols + i & 0x3FF] = vcol[i];

        if (c64 != null) return;
        // sweep runs (the built-in firmware) of programs started by SYS 2061 from a one-line BASIC program at 0801h
        byte[] Sys(params byte[] code) => [.. BasicPrg(0x0801, (10, [0x9E, .. "2061"u8])), .. code];
        // an IRQ routine in RAM (INC D020h, JMP EA31h, the IRQ main) put on the IRQ vector, then back to BASIC: READY. with an
        // interrupt-driven loader at work, so no RUN is typed and it is not basic-ready
        var r = Judge(CbmKind.C64, Sys(0x78, 0xA9, 0x1A, 0x8D, 0x14, 0x03, 0xA9, 0x08, 0x8D, 0x15, 0x03, 0x58, 0x60, 0xEE, 0x20, 0xD0, 0x4C, 0x31, 0xEA),
            "irqload.prg", "IRQ Loader (Test).prg", 20);
        Check(r.Status == "loading" && CompatJson.Map(r.Status) == "flagged" && r.Detail.Contains("IRQ vector", StringComparison.Ordinal), $"screen: C64: READY. while a loader runs on the interrupt is loading (flagged), not basic-ready, and no RUN is typed ({r.Status}: {r.Detail})");
        // READY. written by the program on the last line (with its colour), then a loop in RAM that changes the border: no READY. of BASIC's
        var r2 = Judge(CbmKind.C64, Sys(0xA2, 0x00, 0xBD, 0x25, 0x08, 0x9D, 0xC0, 0x07, 0xA9, 0x01, 0x9D, 0xC0, 0xDB, 0xE8, 0xE0, 0x06, 0xD0, 0xF0,
            0xEE, 0x20, 0xD0, 0x4C, 0x1F, 0x08, 0x12, 0x05, 0x01, 0x04, 0x19, 0x2E), "fakeready.prg", "Fake Ready (Test).prg", 20);
        Check(r2.Status == "loading" && r2.Detail.Contains("outside the ROMs", StringComparison.Ordinal), $"screen: C64: a READY. the program wrote while it loops in RAM is loading, not basic-ready ({r2.Status}: {r2.Detail})");
        // bitmap mode on (D011h = 3Bh), then back to BASIC: BASIC's READY. is in screen memory only
        var r3 = Judge(CbmKind.C64, Sys(0xA9, 0x3B, 0x8D, 0x11, 0xD0, 0x60), "bitmap.prg", "Bitmap (Test).prg", 20);
        Check(r3.Status != "basic-ready", $"screen: C64: READY. under a bitmap picture is not basic-ready ({r3.Status}: {r3.Detail})");
        // the video matrix moved to 3C00h (D018h = F4h), then back to BASIC
        var r4 = Judge(CbmKind.C64, Sys(0xA9, 0xF4, 0x8D, 0x18, 0xD0, 0x60), "matrix.prg", "Matrix (Test).prg", 20);
        Check(r4.Status != "basic-ready", $"screen: C64: READY. in a video matrix the VIC-II does not show is not basic-ready ({r4.Status}: {r4.Detail})");
        // a program that resets the machine (JMP (FFFCh), as a loader's error exit does): basic-ready at the power-on screen, said so, no RUN typed
        var r6 = Judge(CbmKind.C64, Sys(0x6C, 0xFC, 0xFF), "reset.prg", "Reset (Test).prg", 20);
        Check(r6.Status == "basic-ready" && r6.Detail.Contains("reset at frame", StringComparison.Ordinal), $"screen: C64: a program that resets the machine is basic-ready, and the reset is named ({r6.Status}: {r6.Detail})");
        // and a program that only returns to BASIC is still basic-ready
        var r5 = Judge(CbmKind.C64, Sys(0x60), "rts.prg", "Rts (Test).prg", 20);
        Check(r5.Status == "basic-ready", $"screen: C64: a program that returns to BASIC at once is basic-ready ({r5.Status}: {r5.Detail})");
    }
}
