using NesCore;

/// <summary>Checks Ppu.RemoveSpriteLimit: extra sprites get drawn, hardware flags are unaffected. Usage: spritetest</summary>
static class SpriteLimitTest
{
    public static int Run(string[] a)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.WriteLine("FAIL: " + what); } }

        foreach (bool tall in new[] { false, true })
        foreach (bool flipV in new[] { false, true })
        {
            var off = Setup(false, tall, flipV);
            var on = Setup(true, tall, flipV);
            for (int i = 0; i < 12; i++)
            {
                Check(Drawn(off, i) == (i < 8), $"option off: sprite {i} drawn={Drawn(off, i)} (tall={tall})");
                Check(Drawn(on, i), $"option on: sprite {i} should be drawn (tall={tall} flipV={flipV})");
            }
            Check(off.Ppu.Status == on.Ppu.Status, $"status/overflow flag identical ({off.Ppu.Status:X2} vs {on.Ppu.Status:X2})");
            Check((off.Ppu.Status & 0x20) != 0, "overflow flag set by 12 sprites on a line");
            bool same = true;
            for (int y = 0; y < 240; y++) for (int x = 0; x < 88; x++)
                if (off.Ppu.FrameBuffer[y * 256 + x] != on.Ppu.FrameBuffer[y * 256 + x] && x < 80 + 8 && !IsExtraColumn(x)) same = false;
            Check(same, "first 8 sprites render identically");
        }
        Console.WriteLine(fail == 0 ? "spritetest: all checks passed" : $"spritetest: {fail} FAILURES");
        return fail == 0 ? 0 : 1;
    }

    // sprites 0..7 cover x 0..77; sprites 8-11 start at x=80
    static bool IsExtraColumn(int x) => x >= 80;

    static bool Drawn(Nes n, int i)
    {
        uint bg = n.Ppu.FrameBuffer[103 * 256 + 250];
        return n.Ppu.FrameBuffer[103 * 256 + i * 10 + 3] != bg;
    }

    static Nes Setup(bool removeLimit, bool tall, bool flipV)
    {
        var nes = new Nes();
        var cart = Cartridge.FromBytes(nes, CheatTest.SyntheticRom());
        for (int i = 0; i < cart.Chr.Length; i++) cart.Chr[i] = 0xFF; // every tile fully opaque (colour 3)
        nes.LoadCartridge(cart);
        nes.Ppu.RemoveSpriteLimit = removeLimit;
        nes.Ppu.PaletteRam[0] = 0x0F; nes.Ppu.PaletteRam[0x13] = 0x16;
        nes.Ppu.WriteRegister(0x2000, (byte)(tall ? 0x20 : 0));
        nes.Ppu.WriteRegister(0x2001, 0x1E);
        for (int i = 0; i < 64; i++) { nes.Ppu.Oam[i * 4] = 0xFF; nes.Ppu.Oam[i * 4 + 1] = 1; }
        for (int i = 0; i < 12; i++)
        {
            nes.Ppu.Oam[i * 4] = 99; nes.Ppu.Oam[i * 4 + 1] = 2;
            nes.Ppu.Oam[i * 4 + 2] = (byte)(flipV ? 0x80 : 0);
            nes.Ppu.Oam[i * 4 + 3] = (byte)(i * 10);
        }
        nes.RunFrame(); nes.RunFrame();
        return nes;
    }
}
