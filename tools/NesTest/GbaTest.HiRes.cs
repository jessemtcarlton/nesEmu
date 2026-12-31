using GbaCore;
using NesCore.Systems;

/// <summary>
/// gbatest --part hw, high-resolution rotation (GbaPpu.HiRes.cs) with the registers and memory written here (no game bytes):
/// a mode 2 BG2 whose texel (tx, ty) has colour index (tx &amp; 15) | (ty &amp; 15) &lt;&lt; 4, colour k = k, so each output
/// pixel says which texel it shows. Hand-worked samples: PA = PD = 2.0 at 2x shows texel (X, Y) at output pixel (X, Y); PA = 1.5
/// at 3x texel column X / 2; a 16 x 16 affine sprite at (100, 40) with its matrix 2.0 at 2x shows its texel (X - 208, Y - 88);
/// with BG2Y rewritten every line the sub-line under line L follows the change from line L - 1.
/// Sub-pixel (0, 0) is the console's pixel; a mosaic BG2 repeats the console's pixels; with the switch on the console's picture
/// and the state hash are those of the switch off, and a state saved with it on runs on the same with it off.
/// </summary>
static partial class GbaTest
{
    static void RunHiResHw(byte[]? bios)
    {
        var lcd = NesCore.Display.LcdColours.Widened;
        var index = new Dictionary<uint, int>();
        for (int k = 0; k < 256; k++) index[lcd[k]] = k;
        int Index(uint argb) => index.TryGetValue(argb, out int k) ? k : -1;

        {
            var g = AffineGba(bios, 0x200, 0x200, 2);
            var hi = g.HiResFrame;
            HwCheck(hi != null && g.HiResWidth == 480 && g.HiResHeight == 320, $"high-resolution rotation 2x: a 480 x 320 picture ({g.HiResWidth} x {g.HiResHeight})");
            if (hi != null)
            {
                int bad = Bad(480, 320, (x, y) => Index(hi[y * 480 + x]) != ((x & 15) | (y & 15) << 4));
                HwCheck(bad == 0, $"2x, PA = PD = 2.0: output pixel (X, Y) shows texel (X, Y) ({bad} differ)");
                HwCheck(SubZero(g, hi, 2) == 0, $"2x: sub-pixel (0, 0) is the console's pixel ({SubZero(g, hi, 2)} differ)");
            }
        }
        {
            var g = AffineGba(bios, 0x180, 0x100, 3);
            var hi = g.HiResFrame;
            if (hi == null) HwCheck(false, "3x: a picture");
            else
            {
                int w = g.HiResWidth;
                HwCheck((Index(hi[3]) & 15) == 1 && (Index(hi[4]) & 15) == 2 && (Index(hi[5]) & 15) == 2,
                    $"3x, PA = 1.5: pixel 1's sub-pixels show texels 1, 2, 2 ({Index(hi[3]) & 15}, {Index(hi[4]) & 15}, {Index(hi[5]) & 15})");
                int bad = Bad(w, g.HiResHeight, (x, y) => (Index(hi[y * w + x]) & 15) != ((x >> 1) & 15));
                HwCheck(bad == 0, $"3x, PA = 1.5: output column X shows texel column X / 2 ({bad} differ)");
                HwCheck(SubZero(g, hi, 3) == 0, $"3x: sub-pixel (0, 0) is the console's pixel ({SubZero(g, hi, 3)} differ)");
            }
        }
        {
            // a 16 x 16 affine sprite at (100, 40), matrix 2.0: sub-pixel (i, j) of screen pixel (x, y) shows texel
            // (2 (x - 108) + i + 8, 2 (y - 48) + j + 8), so output pixel (X, Y) shows texel (X - 208, Y - 88)
            var g = AffineGba(bios, 0x200, 0x200, 2, sprite: true);
            var hi = g.HiResFrame;
            if (hi == null) HwCheck(false, "2x affine sprite: a picture");
            else
            {
                int bad = 0;
                for (int y = 80; y < 112; y++)
                    for (int x = 200; x < 232; x++)
                    {
                        int tx = x - 208, ty = y - 88;
                        int want = (uint)tx < 16 && (uint)ty < 16 ? 0x100 | tx | ty << 4 : 0;
                        int got = Index(hi[y * 480 + x]);
                        if (want != 0 && got == -1) got = 0x100 | ObjIndex(hi[y * 480 + x], lcd);
                        if ((want & 0xFF) == 0) want = 0; // texel (0, 0) is transparent: the backdrop
                        if (got != want) bad++;
                    }
                HwCheck(bad == 0, $"2x affine sprite, matrix 2.0: output pixel (X, Y) shows its texel (X - 208, Y - 88) ({bad} differ)");
                HwCheck(SubZero(g, hi, 2) == 0, $"2x affine sprite: sub-pixel (0, 0) is the console's pixel ({SubZero(g, hi, 2)} differ)");
            }
        }
        {
            // a floor written line by line: BG2Y = Y(L) = 64 L² + 256 L at each line's start, PD = 0; the sub-line under line L
            // follows the reference point's change from line L - 1: texel row (3 Y(L) - Y(L - 1)) / 512 at 2x
            static long Y(int l) => 64L * l * l + 256L * l;
            var g = AffineGba(bios, 0x100, 0, 2, lineY: Y);
            var hi = g.HiResFrame;
            if (hi == null) HwCheck(false, "2x, a floor written line by line: a picture");
            else
            {
                int bad = 0, moved = 0;
                for (int l = 10; l <= 150; l++)
                {
                    int top = Index(hi[2 * l * 480]) >> 4, under = Index(hi[(2 * l + 1) * 480]) >> 4;
                    if (top != (int)(Y(l) >> 8 & 15) || under != (int)((3 * Y(l) - Y(l - 1)) >> 9 & 15)) bad++;
                    if (under != top) moved++;
                }
                HwCheck(bad == 0 && moved > 20, $"2x, BG2Y rewritten every line: the sub-line under line L shows texel row (3 Y(L) - Y(L - 1)) / 512 ({bad} of 141 lines differ, {moved} sub-lines move)");
            }
        }
        {
            var g = AffineGba(bios, 0x200, 0x200, 2, mosaic: true);
            var hi = g.HiResFrame;
            HwCheck(hi != null && Repeats(g, hi, 2), "2x with a mosaic BG2: the console's pixels repeated");
            var off = AffineGba(bios, 0x200, 0x200, 0);
            HwCheck(off.HiResFrame == null, "high-resolution rotation off: no picture");
        }
        {
            // the switch changes the picture only
            var off = AffineGba(bios, 0x180, 0x140, 0, sprite: true);
            var on = AffineGba(bios, 0x180, 0x140, 4, sprite: true);
            int bad = 0;
            for (int f = 0; f < 60; f++)
            {
                foreach (var g in new[] { off, on }) { g.Write16(0x04000028, (ushort)(f * 97), false); g.Write16(0x0700000E, (ushort)(0x100 + f), false); }
                off.RunFrame(); on.RunFrame();
                if (off.StateHash() != on.StateHash() || !off.FrameBuffer.AsSpan().SequenceEqual(on.FrameBuffer)) bad++;
            }
            HwCheck(bad == 0 && on.HiResFrame != null, $"4x, 60 frames: the console's picture and state hash are those of the switch off ({bad} differ)");
            var back = NewBiosGba(bios);
            back.LoadState(on.SaveState());
            bad = 0;
            for (int f = 0; f < 30; f++)
            {
                on.RunFrame(); back.RunFrame();
                if (back.StateHash() != on.StateHash() || !back.FrameBuffer.AsSpan().SequenceEqual(on.FrameBuffer)) bad++;
            }
            HwCheck(bad == 0, $"a state saved with 4x on runs on the same with the switch off ({bad} differ)");
        }
    }

    /// <summary>The OBJ palette's colour k = 7C00h | k as an index (the sprite's colours have blue, BG2's none).</summary>
    static int ObjIndex(uint argb, uint[] lcd)
    {
        for (int k = 0; k < 256; k++) if (lcd[0x7C00 | k] == argb) return k;
        return -1;
    }

    /// <summary>A GBA running "b ." in mode 2: BG2 (wrapping 128 x 128, map at 4000h, characters at 0) with PA, PD as given,
    /// the high-resolution scale <paramref name="scale"/>; with <paramref name="sprite"/> BG2 is off and sprite 0 is the 16 x 16
    /// 256-colour affine sprite at (100, 40) using matrix 0 (2.0), its texel (tx, ty) colour index tx | ty &lt;&lt; 4 of OBJ colours
    /// 7C00h | k.</summary>
    static Gba AffineGba(byte[]? bios, int pa, int pd, int scale, bool sprite = false, bool mosaic = false, Func<int, long>? lineY = null)
    {
        var g = NewBiosGba(bios);
        g.Write32(0x03007000, 0xEAFFFFFE, false); // b .
        var c = g.Cpu;
        c.T = false; c.I = true;
        c.Jump(0x03007000);
        for (int k = 0; k < 256; k++) { g.Write16(0x05000000 + (uint)k * 2, (ushort)k, false); g.Write16(0x05000200 + (uint)k * 2, (ushort)(0x7C00 | k), false); }
        // BG2's characters: tile t's pixel (r, c) = ((t & 1) 8 + c) | ((t >> 1 & 1) 8 + r) << 4; the 16 x 16 map by texel parity
        for (int t = 0; t < 4; t++)
            for (int i = 0; i < 64; i += 2)
            {
                int Px(int n) => (((t & 1) * 8 + (n & 7)) & 15) | ((((t >> 1) & 1) * 8 + (n >> 3)) & 15) << 4;
                g.Write16(0x06000000 + (uint)(t * 64 + i), (ushort)(Px(i) | Px(i + 1) << 8), false);
            }
        for (int ty = 0; ty < 16; ty++)
            for (int tx = 0; tx < 16; tx += 2)
                g.Write16(0x06004000 + (uint)(ty * 16 + tx), (ushort)(((ty & 1) << 1) | (((ty & 1) << 1) | 1) << 8), false);
        // the sprite's 16 x 16 256-colour tiles (1-D): texel (tx, ty) at tile (ty / 8) 4 + (tx / 8) 2
        for (int ty = 0; ty < 16; ty++)
            for (int tx = 0; tx < 16; tx += 2)
            {
                uint a = (uint)((((ty >> 3) * 4 + (tx >> 3) * 2) * 32) + (ty & 7) * 8 + (tx & 7));
                g.Write16(0x06010000 + a, (ushort)((tx | ty << 4) | ((tx + 1) | ty << 4) << 8), false);
            }
        for (int n = 1; n < 128; n++) g.Write16(0x07000000 + (uint)n * 8, 0x0200, false); // the other sprites off
        g.Write16(0x07000000, (ushort)(40 | 0x100 | 0x2000), false); // y 40, affine, 256 colours, square
        g.Write16(0x07000002, (ushort)(100 | 0x4000), false); // x 100, matrix 0, 16 x 16
        g.Write16(0x07000004, 0, false);
        g.Write16(0x07000006, 0x200, false); g.Write16(0x0700000E, 0, false); g.Write16(0x07000016, 0, false); g.Write16(0x0700001E, 0x200, false);
        g.Write16(0x0400000C, (ushort)(0x2800 | (mosaic ? 0x40 : 0)), false); // BG2CNT: wrap, map block 8, characters 0
        g.Write16(0x0400004C, 0x0033, false); // MOSAIC: 4 x 4 backgrounds
        g.Write16(0x04000020, (ushort)pa, false); g.Write16(0x04000022, 0, false); g.Write16(0x04000024, 0, false); g.Write16(0x04000026, (ushort)pd, false);
        g.Write32(0x04000028, 0, false); g.Write32(0x0400002C, 0, false);
        g.Write16(0x04000000, (ushort)(sprite ? 0x1042 : 0x0402), false); // mode 2, BG2 or OBJ (1-D)
        ((IEnhancedCore)g).Enhancements = new Enhancements(false, 0, false, scale);
        if (lineY != null)
        {
            // BG2Y rewritten at the start of every line (as an H-blank DMA would, before the line is drawn)
            int last = -1;
            g.StepHook = () =>
            {
                int v = g.Ppu.VCount;
                if (v == last) return;
                last = v;
                if (v < 160) g.Write32(0x0400002C, (uint)lineY(v), false);
            };
        }
        for (int f = 0; f < 3; f++) g.RunFrame();
        g.StepHook = null;
        return g;
    }

    static int Bad(int w, int h, Func<int, int, bool> wrong)
    {
        int bad = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (wrong(x, y)) bad++;
        return bad;
    }

    static int SubZero(Gba g, uint[] hi, int s) =>
        Bad(240, 160, (x, y) => hi[y * s * 240 * s + x * s] != g.FrameBuffer[y * 240 + x]);

    static bool Repeats(Gba g, uint[] hi, int s) =>
        Bad(240 * s, 160 * s, (x, y) => hi[y * 240 * s + x] != g.FrameBuffer[y / s * 240 + x / s]) == 0;
}
