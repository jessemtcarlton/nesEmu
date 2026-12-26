using SnesCore;

// snestest --part state, the picture after a save state: BG4 enabled in TM draws in mode 0 and nothing in modes 1 and 7, and
// BG2 nothing in mode 7 without EXTBG, whatever an earlier line drew (SnesPpu.Render.cs); a state taken in mode 1 gives a
// second console the same picture; a 256-dot frame after a 512-dot one leaves nothing past its end (Snes.ComposeFrame).
// Yoshi's Island does both: the picture showed the last line BG4 had drawn and the buffer kept the tail of an earlier frame,
// neither of which a state carries, so its state check failed. The cartridge is built here, no game bytes.
static partial class SnesTest
{
    static int RunLayerChecks()
    {
        int failed = 0;
        void Check(string name, bool ok, string detail)
        {
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {name}{(ok ? "" : "  " + detail)}");
            if (!ok) failed++;
        }
        byte[] rom = LayerCart();
        var a = new Snes();
        a.Apu.DiscardOutput = true;
        a.Load(rom);
        for (int f = 0; f < 3; f++) a.RunFrame();
        int lit = LitPixels(a);
        Check("mode 0 with BG4 in TM draws BG4 (white rows)", lit == a.FrameWidth * a.FrameHeight, $"{lit} lit pixels");
        a.PokeBus(0x10, 1); // the program copies work RAM 0010h into BGMODE: mode 1, which has no BG4
        for (int f = 0; f < 2; f++) a.RunFrame();
        lit = LitPixels(a);
        Check("mode 1 with BG4 still in TM draws only the backdrop (the mode has no BG4)", lit == 0, $"{lit} lit pixels");
        var b = new Snes();
        b.Apu.DiscardOutput = true;
        b.Load(rom);
        b.LoadState(a.SaveState());
        a.RunFrame();
        b.RunFrame();
        Check("a state saved in mode 1 gives a second console the same picture", a.FrameBuffer.AsSpan().SequenceEqual(b.FrameBuffer) && a.StateHash() == b.StateHash(),
            $"{LitPixels(a)} and {LitPixels(b)} lit pixels");

        // mode 7 has BG1 and (with EXTBG, SETINI bit 6) BG2 only: BG4 in TM, whose row buffer still holds mode 0's white, draws
        // nothing, and neither does BG2 in TM without EXTBG
        a.PokeBus(0x10, 7);
        for (int f = 0; f < 2; f++) a.RunFrame();
        lit = LitPixels(a);
        Check("mode 7 with BG4 in TM draws only the backdrop (the mode has no BG4)", lit == 0, $"{lit} lit pixels");
        var g = new Snes();
        g.Apu.DiscardOutput = true;
        g.Load(rom);
        g.RunFrame(); // past the program's set-up of 0010h-0013h
        g.PokeBus(0x13, 0x02); // TM: BG2
        for (int f = 0; f < 2; f++) g.RunFrame();
        lit = LitPixels(g);
        Check("mode 0 with BG2 in TM draws BG2 (white rows)", lit == g.FrameWidth * g.FrameHeight, $"{lit} lit pixels");
        g.PokeBus(0x10, 7);
        for (int f = 0; f < 2; f++) g.RunFrame();
        lit = LitPixels(g);
        Check("mode 7 with BG2 in TM and EXTBG off draws only the backdrop", lit == 0, $"{lit} lit pixels");

        // the sub screen too: pseudo hi-res (SETINI bit 3) shows it in the even dots; TS = BG4 in mode 1 is the backdrop there
        var e = new Snes();
        e.Apu.DiscardOutput = true;
        e.Load(rom);
        e.RunFrame(); // past the program's set-up of 0010h-0013h
        e.PokeBus(0x11, 0x08); // TS: BG4
        e.PokeBus(0x12, 0x08); // SETINI: pseudo hi-res
        for (int f = 0; f < 3; f++) e.RunFrame();
        lit = LitPixels(e);
        Check("pseudo hi-res in mode 0: BG4 on the main and the sub screen lights every dot", e.FrameWidth == 512 && lit == e.FrameWidth * e.FrameHeight, $"width {e.FrameWidth}, {lit} lit pixels");
        e.PokeBus(0x10, 1);
        for (int f = 0; f < 2; f++) e.RunFrame();
        lit = LitPixels(e);
        Check("pseudo hi-res in mode 1: the sub screen's BG4 draws nothing either", lit == 0, $"{lit} lit pixels");

        // a 512-dot frame (mode 5) and then a 256-dot one: the buffer past the smaller picture is cleared, so it is the same in a
        // console loaded from a state, which never drew the larger frame (sneschips --statecheck compares the whole buffer)
        var c = new Snes();
        c.Apu.DiscardOutput = true;
        c.Load(rom);
        c.RunFrame();
        c.PokeBus(0x10, 5);
        c.RunFrame();
        c.RunFrame();
        int wide = c.FrameWidth;
        c.PokeBus(0x10, 1);
        c.RunFrame();
        c.RunFrame();
        int used = c.FrameWidth * c.FrameHeight;
        Check("after a 512-dot frame, a 256-dot frame leaves nothing past its picture", wide == 512 && c.FrameWidth == 256 && !c.FrameBuffer.AsSpan(used).ContainsAnyExcept(0u),
            $"widths {wide} then {c.FrameWidth}, {c.FrameBuffer.AsSpan(used).Length - c.FrameBuffer.AsSpan(used).Count(0u)} pixels left past the picture");
        var d = new Snes();
        d.Apu.DiscardOutput = true;
        d.Load(rom);
        d.LoadState(c.SaveState());
        c.RunFrame();
        d.RunFrame();
        Check("and a console loaded from its state has the same whole buffer", c.FrameBuffer.AsSpan().SequenceEqual(d.FrameBuffer), "");
        return failed;
    }

    static int LitPixels(Snes s)
    {
        int n = 0;
        for (int i = 0, end = s.FrameWidth * s.FrameHeight; i < end; i++)
            if ((s.FrameBuffer[i] & 0xFFFFFF) != 0) n++;
        return n;
    }

    /// <summary>A 32 KB LoROM cartridge: BG4 in mode 0 is tile 0 everywhere (every row of colour 1, white), TM = BG4, and the
    /// program then copies work RAM 0010h-0013h (0, 0, 0 and 08h first) into BGMODE, TS, SETINI and TM forever. BG2 has the same
    /// map and characters (white in mode 0 too).</summary>
    static byte[] LayerCart()
    {
        var rom = new byte[0x8000];
        byte[] code =
        [
            0x78, 0x18, 0xFB, 0xE2, 0x30,       // SEI; CLC; XCE; SEP #$30
            0x64, 0x10, 0x64, 0x11, 0x64, 0x12, // STZ $10; STZ $11; STZ $12
            0xA9, 0x08, 0x85, 0x13,             // LDA #$08; STA $13 (TM: BG4)
            0xA9, 0x80, 0x8D, 0x00, 0x21,       // INIDISP: forced blank
            0xA9, 0x61, 0x8D, 0x21, 0x21,       // CGADD 97: BG4's colour 1 in mode 0 (palette base 96)
            0xA9, 0xFF, 0x8D, 0x22, 0x21,       // white, 7FFFh
            0xA9, 0x7F, 0x8D, 0x22, 0x21,
            0xA9, 0x21, 0x8D, 0x21, 0x21,       // CGADD 33: BG2's colour 1 in mode 0 (palette base 32), white too
            0xA9, 0xFF, 0x8D, 0x22, 0x21,
            0xA9, 0x7F, 0x8D, 0x22, 0x21,
            0xA9, 0x80, 0x8D, 0x15, 0x21,       // VMAIN: step after the high byte
            0x9C, 0x16, 0x21, 0x9C, 0x17, 0x21, // VMADD 0
            0xA2, 0x08,                         // LDX #8: tile 0's eight rows, plane 0 FFh, plane 1 00h
            0xA9, 0xFF, 0x8D, 0x18, 0x21,       // loop: LDA #$FF; STA $2118
            0x9C, 0x19, 0x21,                   // STZ $2119
            0xCA, 0xD0, 0xF5,                   // DEX; BNE loop
            0xA9, 0x04, 0x8D, 0x0A, 0x21,       // BG4SC: the map at word 0400h (zero: tile 0)
            0x9C, 0x0C, 0x21,                   // BG34NBA: characters at 0
            0xA9, 0x04, 0x8D, 0x08, 0x21,       // BG2SC: the same map
            0x9C, 0x0B, 0x21,                   // BG12NBA: characters at 0
            0xA9, 0x08, 0x8D, 0x2C, 0x21,       // TM: BG4
            0x9C, 0x05, 0x21,                   // BGMODE 0
            0xA9, 0x0F, 0x8D, 0x00, 0x21,       // INIDISP: full brightness
            0xAD, 0x10, 0x00, 0x8D, 0x05, 0x21, // main: LDA $0010; STA $2105 (BGMODE)
            0xAD, 0x11, 0x00, 0x8D, 0x2D, 0x21, // LDA $0011; STA $212D (TS)
            0xAD, 0x12, 0x00, 0x8D, 0x33, 0x21, // LDA $0012; STA $2133 (SETINI)
            0xAD, 0x13, 0x00, 0x8D, 0x2C, 0x21, // LDA $0013; STA $212C (TM)
            0x80, 0xE6,                         // BRA main
        ];
        code.CopyTo(rom, 0);
        System.Text.Encoding.ASCII.GetBytes("LAYER TEST           ").CopyTo(rom, 0x7FC0);
        rom[0x7FD5] = 0x20;  // LoROM, slow
        rom[0x7FD7] = 0x08;
        rom[0x7FD9] = 0x01;
        rom[0x7FDE] = 0xFF; rom[0x7FDF] = 0xFF; // checksum FFFFh, complement 0000h
        rom[0x7FFC] = 0x00; rom[0x7FFD] = 0x80; // reset 8000
        return rom;
    }
}
