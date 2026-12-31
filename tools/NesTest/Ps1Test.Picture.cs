using Ps1Core;

// ps1test: the picture enhancements beyond precise geometry (Ps1Core Gpu.Hd.cs): the internal resolution, render to texture,
// true colour, widescreen and texture filtering. Every result here is worked by hand.
static partial class Ps1Test
{
    /// <summary>A GPU machine (drawing area the whole VRAM, no offset) with <paramref name="o"/>.</summary>
    static Psx PictureMachine(PictureOptions o)
    {
        var m = GpuMachine();
        m.SetEnhancements(o);
        return m;
    }

    /// <summary>The 15-bit word of enhanced pixel (<paramref name="hx"/>, <paramref name="hy"/>).</summary>
    static ushort Hw(Psx m, int hx, int hy) => m.Gpu.EnhancedWord(hx, hy);

    /// <summary>The 24-bit colour (0xRRGGBB) of enhanced pixel (<paramref name="hx"/>, <paramref name="hy"/>).</summary>
    static uint Hc(Psx m, int hx, int hy) => m.Gpu.EnhancedVram![hy * Gpu.VramWidth * m.Gpu.Scale + hx] & 0xFFFFFF;

    static int CountH(Psx m, int x0, int y0, int w, int h)
    {
        int n = 0;
        for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) if (Hw(m, x, y) != 0) n++;
        return n;
    }

    /// <summary>Whether every pixel of the enhanced VRAM (at 1x) is the real VRAM's.</summary>
    static bool EnhancedIsReal(Psx m)
    {
        for (int y = 0; y < Gpu.VramHeight; y++)
            for (int x = 0; x < Gpu.VramWidth; x++)
                if (Hw(m, x, y) != Px(m, x, y)) return false;
        return true;
    }

    /// <summary>The CPU-visible state: RAM, the real VRAM, the CPU's and the GTE's registers.</summary>
    static ulong VisibleHash(Psx m)
    {
        ulong h = 14695981039346656037;
        foreach (byte b in m.Ram) h = (h ^ b) * 1099511628211;
        foreach (ushort v in m.Gpu.Vram) h = (h ^ v) * 1099511628211;
        foreach (uint r in m.Cpu.R) h = (h ^ r) * 1099511628211;
        foreach (uint r in m.Cpu.Gte.D) h = (h ^ r) * 1099511628211;
        foreach (uint r in m.Cpu.Gte.C) h = (h ^ r) * 1099511628211;
        return h;
    }

    static void PictureChecks()
    {
        ScaleChecks();
        RenderToTexture();
        TrueColourChecks();
        WidescreenChecks();
        FilterChecks();
        SharedRowsCheck();
    }

    /// <summary>At 4x, large primitives (a shaded, textured, semi-transparent triangle, a filtered one and a sprite) draw the same
    /// enhanced VRAM with their rows shared among helper threads as on one thread.</summary>
    static void SharedRowsCheck()
    {
        uint[] Draw(bool share)
        {
            Gpu.ShareRows = share;
            try
            {
                var m = PictureMachine(new PictureOptions { Scale = 4, TrueColour = true, TextureFilter = true, Sharp2D = false });
                var g = m.Gpu;
                g.WriteGp0(0xA0000000); g.WriteGp0(512); g.WriteGp0(64u << 16 | 64);
                for (uint i = 0; i < 64 * 64 / 2; i++) g.WriteGp0((i * 2654435761u) | 0x80000000); // every other texel semi-transparent
                uint page = 8 | 2u << 7 | 1u << 5; // 15-bit at (512, 0), semi-transparency mode 1
                g.WriteGp0(0x36FF8040); g.WriteGp0(0); g.WriteGp0(0); g.WriteGp0(0x40FF20u); g.WriteGp0(10u << 16 | 200);
                g.WriteGp0(63 | page << 16); g.WriteGp0(0x2080FFu); g.WriteGp0(200u << 16 | 20); g.WriteGp0(63u << 8);
                g.WriteGp0(0x2C808080); g.WriteGp0(220u << 16 | 300); g.WriteGp0(0); g.WriteGp0(230u << 16 | 480); g.WriteGp0(63 | page << 16);
                g.WriteGp0(400u << 16 | 310); g.WriteGp0(63u << 8); g.WriteGp0(420u << 16 | 470); g.WriteGp0(63 | 63u << 8);
                g.WriteGp0(0x64808080); g.WriteGp0(300u << 16); g.WriteGp0(0); g.WriteGp0(64u << 16 | 64);
                return [.. m.Gpu.EnhancedVram!];
            }
            finally
            {
                Gpu.ShareRows = true;
            }
        }
        var shared = Draw(true);
        var alone = Draw(false);
        int drawn = shared.Count(p => (p & 0xFFFFFF) != 0);
        Check(drawn > 100000 && shared.AsSpan().SequenceEqual(alone),
            $"Picture: 4x: large primitives draw the same enhanced VRAM with their rows shared among threads as on one ({drawn} pixels drawn)");
    }

    /// <summary>A flat triangle (10,10) (20,10) (10,20): the console covers x &gt;= 10, y &gt;= 10, x + y &lt; 30 (55 pixels). At 2x
    /// an enhanced pixel is covered when its point (x / 2, y / 2) is: x &gt;= 20, y &gt;= 20, x + y &lt; 60, rows 20-39 of 20 .. 1
    /// pixels (210); at 4x x, y &gt;= 40, x + y &lt; 120 (820). A half-pixel edge (the GTE's (10.5, 10.5) (30.5, 10.5) (10.5, 30.5),
    /// subpixel) at 2x: x &gt;= 21, y &gt;= 21, x + y &lt; 82 (40 .. 1: 820). A 1:1 texture at 2x shows each texel as a 2 x 2 block.</summary>
    static void ScaleChecks()
    {
        foreach (int n in new[] { 2, 4 })
        {
            var m = PictureMachine(new PictureOptions { Scale = n });
            m.Gpu.WriteGp0(0x200000FF); m.Gpu.WriteGp0(10u << 16 | 10); m.Gpu.WriteGp0(10u << 16 | 20); m.Gpu.WriteGp0(20u << 16 | 10);
            int count = CountH(m, 0, 0, 32 * n, 32 * n), want = n == 2 ? 210 : 820;
            // covered: x >= 10n, y >= 10n, x + y < 30n on the enhanced grid
            bool edges = Hw(m, 10 * n, 10 * n) == 0x1F && Hw(m, 10 * n - 1, 10 * n) == 0 && Hw(m, 10 * n, 10 * n - 1) == 0
                && Hw(m, 20 * n - 1, 10 * n) != 0 && Hw(m, 20 * n, 10 * n) == 0 && Hw(m, 10 * n, 20 * n - 1) != 0 && Hw(m, 10 * n + 1, 20 * n - 1) == 0;
            Check(m.Gpu.Scale == n && count == want && edges && Count(m, 0, 0, 32, 32) == 55,
                $"Picture: {n}x: a triangle covers {count} enhanced pixels ({want} by hand), its edges on the {n}x grid; the console's VRAM {Count(m, 0, 0, 32, 32)} (55)");
        }

        // the half-pixel edge, from the GTE's precise vertices (the program of EnhanceChecks) at 2x
        var code = PreciseProgram(false);
        var p = Machine(code);
        p.Gpu.WriteGp1(0);
        p.Gpu.WriteGp0(0xE3000000); p.Gpu.WriteGp0(0xE4000000 | 511u << 10 | 1023); p.Gpu.WriteGp0(0xE5000000);
        p.SetEnhancements(new PictureOptions { PreciseGeometry = true, SubpixelRaster = true, Scale = 2 });
        RunTo(p, 0xBFC00000 + (uint)(code.Length - 1) * 4, 5000);
        int half = CountH(p, 0, 0, 128, 128);
        bool halfEdges = Hw(p, 20, 30) == 0 && Hw(p, 21, 30) != 0 && Hw(p, 30, 20) == 0 && Hw(p, 30, 21) != 0 && Hw(p, 60, 21) != 0 && Hw(p, 61, 21) == 0;
        Check(half == 820 && halfEdges && Count(p, 0, 0, 64, 64) == 210,
            $"Picture: 2x: an edge at x = 10.5 falls between enhanced pixels 20 and 21 ({half} pixels, 820 by hand; (20,30) {Hw(p, 20, 30):X4} (21,30) {Hw(p, 21, 30):X4}); the console's 210");

        // texels at 2x: a raw-textured quad (0,100)-(8,101) with u = 0..8 on texels u + 1: enhanced (2k, 200) and (2k + 1, 201)
        // are texel k (the colours are sampled at (x + 1/2) / 2 - 1/2: k -/+ 1/4, rounded to k)
        var t = PictureMachine(new PictureOptions { Scale = 2 });
        var g = t.Gpu;
        g.WriteGp0(0xA0000000); g.WriteGp0(512); g.WriteGp0(1u << 16 | 16);
        for (uint i = 0; i < 8; i++) g.WriteGp0((2 * i + 1) | (2 * i + 2) << 16);
        uint page = 8 | 2u << 7;
        g.WriteGp0(0x2D000000); g.WriteGp0(100u << 16); g.WriteGp0(0); g.WriteGp0(100u << 16 | 8); g.WriteGp0(8 | page << 16);
        g.WriteGp0(101u << 16); g.WriteGp0(0); g.WriteGp0(101u << 16 | 8); g.WriteGp0(8);
        bool blocks = true;
        for (int k = 0; k < 8; k++)
            blocks &= Hw(t, 2 * k, 200) == k + 1 && Hw(t, 2 * k + 1, 200) == k + 1 && Hw(t, 2 * k, 201) == k + 1 && Hw(t, 2 * k + 1, 201) == k + 1;
        Check(blocks && Px(t, 3, 100) == 4, $"Picture: 2x: each texel of a 1:1 texture is a 2 x 2 block ((2,200) {Hw(t, 2, 200)}, (3,200) {Hw(t, 3, 200)}: texel 1 is 2)");
    }

    /// <summary>Render to texture at 2x: a green triangle (512,0) (528,0) (512,16) drawn into VRAM, then used as a 15-bit texture by
    /// a 16 x 16 sprite at (0, 256) over blue. Console pixel (7, 8) of the triangle (x + y = 15 &lt; 16) is green; at 2x its block
    /// (14-15, 16-17) is green but for (15, 17) (x + y = 32, on the long edge). The sprite's block of that texel, (14-15, 528-529),
    /// takes each sub-texel: (15, 529) is the texture's 0000h there, transparent, so the blue stays.</summary>
    static void RenderToTexture()
    {
        var m = PictureMachine(new PictureOptions { Scale = 2 });
        var g = m.Gpu;
        g.WriteGp0(0x2000FF00); g.WriteGp0(512); g.WriteGp0(528); g.WriteGp0(16u << 16 | 512);
        g.WriteGp0(0x02FF0000); g.WriteGp0(256u << 16); g.WriteGp0(16u << 16 | 16); // blue under the sprite
        g.WriteGp0(0xE1000000 | 8 | 2u << 7);
        g.WriteGp0(0x65000000); g.WriteGp0(256u << 16); g.WriteGp0(0); g.WriteGp0(16u << 16 | 16);
        bool source = Hw(m, 1038, 16) == 0x3E0 && Hw(m, 1039, 16) == 0x3E0 && Hw(m, 1038, 17) == 0x3E0 && Hw(m, 1039, 17) == 0;
        bool copied = Hw(m, 14, 528) == 0x3E0 && Hw(m, 15, 528) == 0x3E0 && Hw(m, 14, 529) == 0x3E0 && Hw(m, 15, 529) == 0x7C00;
        Check(source && copied && Px(m, 7, 264) == 0x3E0,
            $"Picture: render to texture at 2x: a sprite samples the drawn texture's sub-texels ((14,528) {Hw(m, 14, 528):X4}, (15,529) {Hw(m, 15, 529):X4}: blue 7C00 shows through; the console's (7,264) {Px(m, 7, 264):X4})");
    }

    /// <summary>A Gouraud quad (0,0)-(255,4) whose red goes 0 to 255 across (1 a pixel), dithered. The console: (104, 0) has the
    /// offset -4, 100 &gt;&gt; 3 = 12; (104, 1) +2, 106 &gt;&gt; 3 = 13. True colour: red 104 in both, no dither; the 15-bit look (true colour
    /// off) is the console's pixel for pixel.</summary>
    static void TrueColourChecks()
    {
        static void Gradient(Psx m)
        {
            var g = m.Gpu;
            g.WriteGp0(0xE1000200);
            g.WriteGp0(0x38000000); g.WriteGp0(0); g.WriteGp0(0xFF); g.WriteGp0(255);
            g.WriteGp0(0); g.WriteGp0(4u << 16); g.WriteGp0(0xFF); g.WriteGp0(4u << 16 | 255);
        }
        var m = PictureMachine(new PictureOptions { TrueColour = true });
        Gradient(m);
        bool console = Px(m, 104, 0) == 12 && Px(m, 104, 1) == 13;
        bool smooth = Hc(m, 104, 0) == 104u << 16 && Hc(m, 104, 1) == 104u << 16 && Hc(m, 105, 2) == 105u << 16 && Hc(m, 200, 3) == 200u << 16;
        Check(console && smooth, $"Picture: true colour keeps red 104 at (104,0) and (104,1) ({Hc(m, 104, 0):X6} {Hc(m, 104, 1):X6}); the console dithers them to 12 and 13 ({Px(m, 104, 0)} {Px(m, 104, 1)})");
        var look = PictureMachine(new PictureOptions { TextureFilter = true });
        Gradient(look);
        Check(EnhancedIsReal(look), "Picture: without true colour the enhanced picture keeps the console's 15-bit look (dither and all)");
        var two = PictureMachine(new PictureOptions { TrueColour = true, Scale = 2 });
        Gradient(two);
        Check(Hc(two, 208, 0) == 104u << 16 && Hc(two, 209, 1) == 104u << 16 && Hc(two, 210, 0) == 105u << 16,
            $"Picture: true colour at 2x: (208,0) {Hc(two, 208, 0):X6}, (210,0) {Hc(two, 210, 0):X6} (red 104 and 105 by hand)");
    }

    /// <summary>Widescreen from precise vertices: the GTE (OFX 160, H 1000, depth 2000) projects (80,100) (160,100) (80,180) to (200,
    /// 50) (240,50) (200,90); narrowed by 3/4 about x = 160: (190,50) (220,50) (190,90). The console's VRAM, RAM and the CPU's and
    /// GTE's registers are the same as with widescreen off, here and when the CPU itself runs the GTE and sends the polygon.</summary>
    static void WidescreenChecks()
    {
        Psx Draw(bool wide)
        {
            var m = PictureMachine(new PictureOptions { PreciseGeometry = true, SubpixelRaster = true, Widescreen = wide });
            var gte = m.Cpu.Gte;
            gte.WriteControl(0, 0x1000); gte.WriteControl(1, 0); gte.WriteControl(2, 0x1000); gte.WriteControl(3, 0); gte.WriteControl(4, 0x1000);
            for (int r = 5; r <= 7; r++) gte.WriteControl(r, 0);
            gte.WriteControl(24, 160 << 16); gte.WriteControl(25, 0); gte.WriteControl(26, 1000);
            m.Gpu.WriteGp0(0x200000FF);
            foreach (var (x, y) in new[] { (80, 100), (160, 100), (80, 180) })
            {
                gte.WriteData(0, (uint)x | (uint)y << 16); gte.WriteData(1, 2000);
                gte.Command(0x4A080001);
                m.Pgxp!.Incoming = m.Pgxp.SxyTag[2];
                m.Gpu.WriteGp0(gte.ReadData(14));
            }
            m.Pgxp!.Incoming = 0;
            m.Gpu.WriteGp0(0x6000FF00); m.Gpu.WriteGp0(10u << 16 | 300); m.Gpu.WriteGp0(1u << 16 | 4); // a 2D rectangle: not narrowed
            return m;
        }
        var on = Draw(true);
        var off = Draw(false);
        bool narrowed = Hw(on, 190, 60) != 0 && Hw(on, 189, 60) == 0 && Hw(on, 219, 50) != 0 && Hw(on, 220, 50) == 0 && Hw(on, 200, 89) == 0;
        bool plain = Hw(off, 200, 60) != 0 && Hw(off, 199, 60) == 0 && Hw(off, 239, 50) != 0;
        bool rect = Hw(on, 300, 10) == 0x3E0 && Hw(on, 303, 10) == 0x3E0;
        Check(on.Gpu.WidescreenOn && narrowed && plain && rect && Px(on, 200, 60) != 0 && Px(on, 199, 60) == 0,
            $"Picture: widescreen narrows 3D about the projection's centre ((190,60) {Hw(on, 190, 60):X4}, (189,60) {Hw(on, 189, 60):X4}, (219,50) {Hw(on, 219, 50):X4}); 2D stays; the console's VRAM keeps x >= 200");
        Check(VisibleHash(on) == VisibleHash(off), "Picture: widescreen is picture only: RAM, the real VRAM and the CPU's and GTE's registers are the same as without it");

        // the CPU runs the GTE and sends the polygon itself (PreciseProgram): every enhancement on against all off
        var code = PreciseProgram(false);
        ulong Run(PictureOptions o)
        {
            var m = Machine(code);
            m.Gpu.WriteGp1(0);
            m.Gpu.WriteGp0(0xE3000000); m.Gpu.WriteGp0(0xE4000000 | 511u << 10 | 1023); m.Gpu.WriteGp0(0xE5000000);
            m.SetEnhancements(o);
            RunTo(m, 0xBFC00000 + (uint)(code.Length - 1) * 4, 5000);
            return VisibleHash(m);
        }
        var all = new PictureOptions
        {
            PreciseGeometry = true, PerspectiveCorrect = true, SubpixelRaster = true, Scale = 4, TrueColour = true, Widescreen = true,
            TextureFilter = true, Sharp2D = false,
        };
        Check(Run(all) == Run(new PictureOptions()), "Picture: a program's GTE maths, RAM, VRAM and registers are the same with every enhancement on (4x, widescreen) as off");
    }

    /// <summary>Bilinear filtering of a known texel pair: texels red (31,0,0) and blue (0,0,31), magnified on a raw-textured quad
    /// 16 pixels across for u 0 to 2 (u = x / 8), true colour. At x = 4, u = 0.5: half and half, (255 + 1) / 2 = 128 red and blue;
    /// at x = 2, u = 0.25: 3/4 red, 191 (191.75 cut) and 64 (64.25). Without filtering x = 4 rounds to texel 1, blue. A 1:1
    /// sprite at 2x (texels 0 and 1; texel 2 beside them is green) with "keep 2D sharp" shows texel 1 at enhanced x 2; without it u = (2 + 1/2) / 2 - 1/2 = 0.75 and v = -0.25: the
    /// row above (v -1, transparent) is left out, red weighs 64 x 192, blue 192 x 192 of 49152: 64 (64.25) and 191 (191.75).</summary>
    static void FilterChecks()
    {
        Psx Draw(bool filter, bool sharp, int scale)
        {
            var m = PictureMachine(new PictureOptions { TrueColour = true, TextureFilter = filter, Sharp2D = sharp, Scale = scale });
            var g = m.Gpu;
            g.WriteGp0(0xA0000000); g.WriteGp0(512); g.WriteGp0(1u << 16 | 4);
            g.WriteGp0(0x001Fu | 0x7C00u << 16); g.WriteGp0(0x03E0u | 0x7C00u << 16); // red, blue, then green, blue
            uint page = 8 | 2u << 7;
            g.WriteGp0(0x2D000000); g.WriteGp0(0); g.WriteGp0(0); g.WriteGp0(16); g.WriteGp0(2 | page << 16);
            g.WriteGp0(1u << 16); g.WriteGp0(0); g.WriteGp0(1u << 16 | 16); g.WriteGp0(2);
            g.WriteGp0(0x65000000); g.WriteGp0(20u << 16); g.WriteGp0(0); g.WriteGp0(1u << 16 | 2); // a 1:1 sprite of the pair at (0, 20)
            return m;
        }
        var f = Draw(true, true, 1);
        Check(Hc(f, 4, 0) == 0x800080 && Hc(f, 2, 0) == 0xBF0040 && Hc(f, 0, 0) == 0xFF0000,
            $"Picture: bilinear filtering of a red / blue texel pair ((4,0) {Hc(f, 4, 0):X6}, 800080 by hand; (2,0) {Hc(f, 2, 0):X6}, BF0040 by hand)");
        var near = Draw(false, true, 1);
        Check(Hc(near, 4, 0) == 0x0000FF && Hc(near, 2, 0) == 0xFF0000, $"Picture: without filtering the texels stay whole ((4,0) {Hc(near, 4, 0):X6}, (2,0) {Hc(near, 2, 0):X6})");
        var sharp = Draw(true, true, 2);
        var soft = Draw(true, false, 2);
        Check(Hc(sharp, 2, 40) == 0x0000FF && Hc(sharp, 1, 40) == 0xFF0000 && Hc(soft, 2, 40) == 0x4000BF,
            $"Picture: keep 2D sharp leaves a 1:1 sprite unfiltered at 2x ((2,40) {Hc(sharp, 2, 40):X6}); without it {Hc(soft, 2, 40):X6} (4000BF by hand)");
        // the sprite's last enhanced column samples u = (3 + 1/2) / 2 - 1/2 = 1.25, past its last texel: filtering stays within
        // the sprite's texels, so it is texel 1 (blue) and the green texel 2 beside it in VRAM does not bleed in
        Check(Hc(soft, 3, 40) == 0x0000FF && Hc(soft, 3, 41) == 0x0000FF,
            $"Picture: filtering blends no texel outside the primitive's texture coordinates ((3,40) {Hc(soft, 3, 40):X6}, 0000FF by hand)");

        // a red texel beside a transparent one (0000h), magnified 16 times: at u = 1/4 the opaque red has 3/4 of the weight and
        // is drawn alone (pure red); at u = 3/4 it has 1/4, under half, and the pixel is left out (the sprite's edge stays clean)
        var edge = PictureMachine(new PictureOptions { TrueColour = true, TextureFilter = true });
        var e = edge.Gpu;
        e.WriteGp0(0xA0000000); e.WriteGp0(1u << 16 | 512); e.WriteGp0(1u << 16 | 2); e.WriteGp0(0x001Fu);
        uint p = 8 | 2u << 7;
        e.WriteGp0(0x2D000000); e.WriteGp0(10u << 16); e.WriteGp0(1u << 8); e.WriteGp0(10u << 16 | 16); e.WriteGp0(1 | 1u << 8 | p << 16);
        e.WriteGp0(11u << 16); e.WriteGp0(1u << 8); e.WriteGp0(11u << 16 | 16); e.WriteGp0(1 | 1u << 8);
        Check(Hc(edge, 4, 10) == 0xFF0000 && Hc(edge, 12, 10) == 0 && Hw(edge, 12, 10) == 0,
            $"Picture: filtering leaves transparent texels out ((4,10) {Hc(edge, 4, 10):X6}, FF0000 by hand) and a pixel mostly over them undrawn ((12,10) {Hc(edge, 12, 10):X6})");
    }
}
