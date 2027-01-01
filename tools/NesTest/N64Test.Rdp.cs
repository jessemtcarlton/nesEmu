using N64Core;

// n64test's checks on the RDP's fast pixel path (Rdp.Fast.cs): random command lists (random modes, combiners, tiles, texture
// loads, triangles of every kind and rectangles) run through the fast path (on the worker thread, big triangles and rectangles
// split with its helpers) and the plain one (inline) must leave the same RDRAM, hidden bits, noise generator and pixel count.
static partial class N64Test
{
    const uint ZImage = 0x160000;

    static N64 PathMachine(bool fast)
    {
        var m = new N64();
        // the fast path on the worker thread, splitting triangles and rectangles of 64 pixels and more with three helpers
        m.Rdp.Threaded = fast;
        m.Rdp.SplitPixels = 64;
        m.Rdp.SplitThreads = 4;
        m.Rdp.Fast = fast;
        m.PowerOn();
        return m;
    }

    static void RdpFastChecks()
    {
        bool zOk = true;
        for (int z = -4; z <= 0x40004 && zOk; z++) zOk = Rdp.ZEncodeFast(z) == Rdp.ZEncode(z);
        Check(zOk, "RDP fast path: the Z encoder by leading ones gives the loop's code for every depth");

        var rng = new Random(6401);
        var fast = PathMachine(true);
        var plain = PathMachine(false);
        var tex = new byte[0x10000];
        rng.NextBytes(tex);
        tex.CopyTo(fast.Rdram, (int)Tex);
        tex.CopyTo(plain.Rdram, (int)Tex);
        const int Rounds = 2500;
        string? bad = null;
        var kinds = new int[64];
        var cmds = new List<ulong>();
        for (int round = 0; round < Rounds && bad == null; round++)
        {
            cmds.Clear();
            RandomState(rng, cmds);
            int prims = 1 + rng.Next(6);
            for (int p = 0; p < prims; p++)
            {
                // a mode or texture change between primitives now and then, so the decoded modes and tiles must follow
                if (rng.Next(3) == 0) RandomState(rng, cmds, partial: true);
                int op = RandomPrimitive(rng, cmds);
                kinds[op]++;
            }
            ulong[] list = [.. cmds];
            RunRdp(fast, list);
            RunRdp(plain, list);
            bad = PathDifference(fast, plain);
            if (bad != null) bad = $"round {round}: {bad}; commands {string.Join(" ", list.Select(c => c.ToString("X16", Inv)))}";
        }
        int triKinds = Enumerable.Range(0x08, 8).Count(k => kinds[k] > 50);
        Check(fast.Rdp.Splits > 100 && fast.Rdp.RectSplits > 20, $"RDP fast path: big triangles and rectangles are split between the worker and its helpers "
            + $"({fast.Rdp.Splits} triangles, {fast.Rdp.RectSplits} rectangles)");
        Check(bad == null, $"RDP fast path: {Rounds} random command lists ({Enumerable.Range(0x08, 8).Sum(k => kinds[k])} triangles of {triKinds} kinds, "
            + $"{kinds[0x24] + kinds[0x25]} texture and {kinds[0x36]} fill rectangles, {fast.Rdp.PixelCount} pixels, {fast.Rdp.Splits} triangles and {fast.Rdp.RectSplits} rectangles split between four threads) leave RDRAM, the hidden bits, "
            + $"the noise and the pixel count as the plain path does{(bad == null ? "" : ": " + bad)}");
    }

    static string? PathDifference(N64 a, N64 b)
    {
        var ra = a.Rdram.AsSpan((int)Image, (int)(Cbuf - Image));
        var rb = b.Rdram.AsSpan((int)Image, (int)(Cbuf - Image));
        if (!ra.SequenceEqual(rb))
        {
            int i = ra.CommonPrefixLength(rb);
            return $"RDRAM {Image + i:X6} {ra[i]:X2} / {rb[i]:X2}";
        }
        var ha = a.Rdp.Hidden.AsSpan((int)Image / 2, (int)(Cbuf - Image) / 2);
        var hb = b.Rdp.Hidden.AsSpan((int)Image / 2, (int)(Cbuf - Image) / 2);
        if (!ha.SequenceEqual(hb))
        {
            int i = ha.CommonPrefixLength(hb);
            return $"hidden bits at {Image + i * 2:X6} {ha[i]} / {hb[i]}";
        }
        if (a.Rdp.Noise != b.Rdp.Noise) return $"noise {a.Rdp.Noise:X8} / {b.Rdp.Noise:X8}";
        if (a.Rdp.PixelCount != b.Rdp.PixelCount) return $"pixels {a.Rdp.PixelCount} / {b.Rdp.PixelCount}";
        return null;
    }

    static ulong Bits(Random rng, int bits) => (ulong)rng.NextInt64() & ((1UL << bits) - 1);

    /// <summary>Random images, scissor, modes, combiner, colours, keys and textures (the partial form changes a few of them).</summary>
    static void RandomState(Random rng, List<ulong> c, bool partial = false)
    {
        if (!partial)
        {
            int size = rng.Next(8) switch { 0 => 1, < 5 => 2, _ => 3 };
            int width = 16 + rng.Next(113);
            c.Add(0x3FUL << 56 | (ulong)(uint)size << 51 | (ulong)(uint)(width - 1) << 32 | Image);
            // now and then the Z image inside the colour image's rows (a triangle whose Z and colour rows meet is not split)
            int bytes = size == 3 ? 4 : size == 2 ? 2 : 1;
            c.Add(0x3EUL << 56 | (rng.Next(8) == 0 ? Image + (uint)(width * bytes * rng.Next(48)) : ZImage));
            int x0 = rng.Next(40), y0 = rng.Next(40), x1 = x0 + rng.Next(width * 4), y1 = y0 + rng.Next(64 * 4);
            c.Add(0x2DUL << 56 | (ulong)(uint)x0 << 44 | (ulong)(uint)y0 << 32 | (rng.Next(6) == 0 ? (ulong)(2 + rng.Next(2)) << 24 : 0)
                | (ulong)(uint)Math.Min(x1, 0xFFF) << 12 | (ulong)(uint)Math.Min(y1, 0xFFF));
        }
        int n = partial ? 1 + rng.Next(3) : 12;
        for (int i = 0; i < n; i++)
        {
            int what = partial ? rng.Next(12) : i;
            switch (what)
            {
                case 0:
                    {
                        // the cycle type weighted to one and two cycles; every other bit random
                        ulong cycle = (ulong)(rng.Next(10) switch { < 4 => 0, < 8 => 1, 8 => 2, _ => 3 });
                        c.Add(0x2FUL << 56 | (Bits(rng, 56) & ~(3UL << 52)) | cycle << 52);
                        break;
                    }
                case 1: c.Add(0x3CUL << 56 | Bits(rng, 56)); break;
                case 2: c.Add(0x3AUL << 56 | Bits(rng, 13) << 32 | Bits(rng, 32)); break; // primitive colour, min level, LOD fraction
                case 3: c.Add(0x3BUL << 56 | Bits(rng, 32)); break;
                case 4: c.Add(0x39UL << 56 | Bits(rng, 32)); break;
                case 5: c.Add(0x38UL << 56 | Bits(rng, 32)); break;
                case 6: c.Add(0x37UL << 56 | Bits(rng, 32)); break;
                case 7: c.Add(0x2AUL << 56 | Bits(rng, 56)); c.Add(0x2BUL << 56 | Bits(rng, 28)); break;
                case 8: c.Add(0x2CUL << 56 | Bits(rng, 54)); break;
                case 9: c.Add(0x2EUL << 56 | Bits(rng, 32)); break;
                case 11 when partial:
                    // a tile descriptor changed on its own, with no load or tile size after it
                    c.Add(0x35UL << 56 | Bits(rng, 3) << 53 | Bits(rng, 2) << 51 | Bits(rng, 5) << 41 | Bits(rng, 9) << 32 | Bits(rng, 3) << 24 | Bits(rng, 24));
                    break;
                default: RandomTexture(rng, c); break;
            }
        }
    }

    static void RandomTexture(Random rng, List<ulong> c)
    {
        int fmt = rng.Next(5), size = rng.Next(4), width = 1 + rng.Next(64);
        c.Add(0x3DUL << 56 | (ulong)(uint)fmt << 53 | (ulong)(uint)size << 51 | (ulong)(uint)(width - 1) << 32 | (Tex + (uint)rng.Next(0x4000)));
        int tiles = 1 + rng.Next(3);
        for (int k = 0; k < tiles; k++)
        {
            ulong t = (ulong)(uint)rng.Next(8);
            // SET_TILE: format, size, line, TMEM address, palette, clamp / mirror / mask / shift for S and T, all random
            c.Add(0x35UL << 56 | Bits(rng, 3) << 53 | Bits(rng, 2) << 51 | Bits(rng, 5) << 41 | Bits(rng, 9) << 32 | t << 24 | Bits(rng, 24));
            int sl = rng.Next(64), tl = rng.Next(64), sh = sl + rng.Next(160), th = tl + rng.Next(160);
            int load = rng.Next(4);
            ulong ext = (ulong)(uint)sl << 44 | (ulong)(uint)tl << 32 | t << 24;
            switch (load)
            {
                case 0: c.Add(0x33UL << 56 | (ulong)(uint)(sl >> 2) << 44 | (ulong)(uint)(tl >> 2) << 32 | t << 24 | (ulong)(uint)rng.Next(256) << 12 | Bits(rng, 12)); break;
                case 1: c.Add(0x34UL << 56 | ext | (ulong)(uint)sh << 12 | (ulong)(uint)th); break;
                case 2: c.Add(0x30UL << 56 | ext | (ulong)(uint)(sl + rng.Next(64 * 4)) << 12 | (ulong)(uint)tl); break;
                default: break;
            }
            c.Add(0x32UL << 56 | ext | (ulong)(uint)sh << 12 | (ulong)(uint)th);
        }
    }

    /// <summary>A random triangle (any of the eight kinds), texture rectangle (either way round) or fill rectangle; returns its opcode.</summary>
    static int RandomPrimitive(Random rng, List<ulong> c)
    {
        int pick = rng.Next(10);
        if (pick < 7)
        {
            int op = 0x08 + rng.Next(8);
            bool shade = (op & 4) != 0, tex = (op & 2) != 0, z = (op & 1) != 0;
            int yh = rng.Next(-8, 64 * 4), ym = yh + rng.Next(64), yl = ym + rng.Next(64);
            ulong w0 = (ulong)(uint)op << 56 | (rng.Next(2) == 0 ? 1UL << 55 : 0) | Bits(rng, 3) << 51 | Bits(rng, 3) << 48
                | ((ulong)(uint)yl & 0x3FFF) << 32 | ((ulong)(uint)ym & 0x3FFF) << 16 | ((ulong)(uint)yh & 0x3FFF);
            c.Add(w0);
            for (int e = 0; e < 3; e++)
            {
                long x = ((long)rng.Next(-8, 136) << 16) + rng.Next(0x10000);
                long dx = rng.Next(-(6 << 16), 6 << 16);
                c.Add(((ulong)x & 0xFFFFFFF) << 32 | ((ulong)dx & 0x3FFFFFFF));
            }
            if (shade) AttributeBlock(rng, c, 4, () => ((long)rng.Next(-16, 272) << 16) + rng.Next(0x10000), 6 << 16);
            if (tex)
            {
                bool persp = rng.Next(2) == 0;
                AttributeBlock(rng, c, 3, () => ((long)rng.Next(-64, 64 * 32) << 16) + rng.Next(0x10000), 96 << 16,
                    w: () => persp ? rng.Next(4) == 0 ? rng.Next(-0x10000, 0x10000) : rng.Next(0x08000000, 0x7FFF0000) : rng.Next());
            }
            if (z)
            {
                long z0 = rng.NextInt64(0, 1L << 31), dzx = rng.Next(-(1 << 22), 1 << 22), dze = rng.Next(-(1 << 22), 1 << 22);
                c.Add((ulong)(uint)z0 << 32 | (uint)(int)dzx);
                c.Add((ulong)(uint)(int)dze << 32 | Bits(rng, 32));
            }
            return op;
        }
        int x0 = rng.Next(-4, 120 * 4), y0 = rng.Next(-4, 64 * 4);
        int x1 = x0 + rng.Next(48 * 4), y1 = y0 + rng.Next(24 * 4);
        ulong rect = (ulong)(uint)(x1 & 0xFFF) << 44 | (ulong)(uint)(y1 & 0xFFF) << 32 | (ulong)(uint)(Math.Max(0, x0) & 0xFFF) << 12 | (ulong)(uint)(Math.Max(0, y0) & 0xFFF);
        if (pick < 9)
        {
            int op = rng.Next(2) == 0 ? 0x24 : 0x25;
            c.Add((ulong)(uint)op << 56 | rect | Bits(rng, 3) << 24);
            c.Add(Bits(rng, 16) << 48 | Bits(rng, 16) << 32 | (ulong)(ushort)rng.Next(-0x1000, 0x1000) << 16 | (ushort)rng.Next(-0x1000, 0x1000));
            return op;
        }
        c.Add(0x36UL << 56 | rect);
        return 0x36;
    }

    /// <summary>A triangle's attribute block: the integer halves of the start, d/dx, d/de and d/dy words, then the fractions.</summary>
    static void AttributeBlock(Random rng, List<ulong> c, int lanes, Func<long> start, int slope, Func<long>? w = null)
    {
        var v = new long[4, 4]; // [word: start, dx, de, dy][lane]
        for (int k = 0; k < lanes; k++)
        {
            v[0, k] = k == 2 && w != null ? w() : start();
            for (int d = 1; d < 4; d++) v[d, k] = rng.Next(-slope, slope);
        }
        // the order of the eight words: start int, dx int, start frac, dx frac, de int, dy int, de frac, dy frac
        int[] word = [0, 1, 0, 1, 2, 3, 2, 3];
        bool[] frac = [false, false, true, true, false, false, true, true];
        for (int i = 0; i < 8; i++)
        {
            ulong x = 0;
            for (int k = 0; k < 4; k++)
            {
                long val = v[word[i], k];
                ulong half = frac[i] ? (ulong)val & 0xFFFF : ((ulong)val >> 16) & 0xFFFF;
                x |= half << (48 - 16 * k);
            }
            c.Add(x);
        }
    }
}
