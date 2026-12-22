using NesCore;
using NesCore.Display;

/// <summary>
/// Red / blue 3-D pictures (NesCore.Display.Anaglyph): the split into the two eyes, the pixel classes, the one-picture test and
/// the Auto detector's hold. "anaglyphprobe &lt;nes rom&gt; [--out dir] [--select f,f,...]" plays a NES game headless (Start
/// presses through the menus, A held, Select on the given frames to switch a game's 3-D mode) and prints what the detector
/// sees every second, with a picture every 10 seconds: how the games that draw their own red / blue 3-D were tested.
/// </summary>
static partial class FrontendTest
{
    static void AnaglyphTests()
    {
        uint red = 0xFFD82800, blue = 0xFF2038EC, cyan = 0xFF00E8D8, green = 0xFF00A800, white = 0xFFFCFCFC, black = 0xFF000000,
            purple = 0xFFB040C0, yellow = 0xFFF8D800, orange = 0xFFF87858, grey = 0xFF7C7C7C;
        Eq("anaglyph: red is red", Anaglyph.Classify(red), Anaglyph.Hue.Red);
        Eq("anaglyph: blue is blue", Anaglyph.Classify(blue), Anaglyph.Hue.Blue);
        Eq("anaglyph: cyan is blue (red / cyan glasses)", Anaglyph.Classify(cyan), Anaglyph.Hue.Blue);
        Eq("anaglyph: green is another colour", Anaglyph.Classify(green), Anaglyph.Hue.Other);
        Eq("anaglyph: yellow is another colour", Anaglyph.Classify(yellow), Anaglyph.Hue.Other);
        Eq("anaglyph: orange is another colour", Anaglyph.Classify(orange), Anaglyph.Hue.Other);
        Eq("anaglyph: purple is seen by both eyes", Anaglyph.Classify(purple), Anaglyph.Hue.Neutral);
        Eq("anaglyph: white, grey, black are neutral", (Anaglyph.Classify(white), Anaglyph.Classify(grey), Anaglyph.Classify(black)),
            (Anaglyph.Hue.Neutral, Anaglyph.Hue.Neutral, Anaglyph.Hue.Neutral));

        uint[] src = [red, blue, white, black];
        var l = new uint[4];
        var r = new uint[4];
        Anaglyph.Split(src, l, r);
        Eq("anaglyph split: red reaches the left eye", l[0], 0xFFD8D8D8u);
        Eq("anaglyph split: red is dark to the right eye", r[0], 0xFF282828u);
        Eq("anaglyph split: blue reaches the right eye", r[1], 0xFFECECECu);
        Eq("anaglyph split: blue is dark to the left eye", l[1], 0xFF202020u);
        Eq("anaglyph split: white reaches both", (l[2], r[2]), (0xFFFCFCFCu, 0xFFFCFCFCu));

        // pictures: a red / blue one (black ground, red and blue shapes, some white), and an ordinary one (green and yellow)
        const int w = 64, h = 64;
        uint[] Pic(Func<int, int, uint> f) { var p = new uint[w * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) p[y * w + x] = f(x, y); return p; }
        var ana = Pic((x, y) => y < 16 ? black : x < 20 ? red : x < 40 ? blue : x < 44 ? white : black);
        var normal = Pic((x, y) => y < 20 ? blue : y < 40 ? green : x < 10 ? red : yellow);
        var flat = Pic((x, y) => (x + y) % 3 == 0 ? grey : black);
        Check("anaglyph: a red / blue picture looks like one", Anaglyph.Looks(ana, w, h));
        Check("anaglyph: an ordinary picture (sky, grass, red) does not", !Anaglyph.Looks(normal, w, h));
        Check("anaglyph: a grey picture does not", !Anaglyph.Looks(flat, w, h));

        var d = new AnaglyphDetector();
        d.Feed(ana, w, h);
        Check("anaglyph detector: one frame does not switch it on", !d.Active);
        int n = 1;
        while (!d.Active && n < 100) { d.Feed(ana, w, h); n++; }
        Check("anaglyph detector: on within 12 frames of a steady red / blue picture", d.Active && n <= 12, $"{n} frames");
        d.Feed(normal, w, h);
        Check("anaglyph detector: one ordinary frame does not switch it off", d.Active);
        n = 1;
        while (d.Active && n < 200) { d.Feed(normal, w, h); n++; }
        Check("anaglyph detector: off within 45 ordinary frames", !d.Active && n <= 45, $"{n} frames");
        d.Reset();
        for (int i = 0; i < 60; i++) d.Feed(i % 2 == 0 ? ana : normal, w, h);
        Check("anaglyph detector: on when every other frame is red / blue (Rad Racer)", d.Active);
        d.Reset();
        for (int i = 0; i < 120; i++) d.Feed(i % 10 == 0 ? ana : normal, w, h);
        Check("anaglyph detector: off when one frame in ten is", !d.Active);
    }

    /// <summary>anaglyphprobe: see the class summary.</summary>
    public static int AnaglyphProbe(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("usage: anaglyphprobe <nes rom> [--out dir] [--select f,f,...] [--frames N] [--trace from,to]"); return 2; }
        string rom = a[1];
        int oi = Array.IndexOf(a, "--out"), si = Array.IndexOf(a, "--select"), fi = Array.IndexOf(a, "--frames");
        string? outDir = oi >= 0 && oi + 1 < a.Length ? a[oi + 1] : null;
        var selects = si >= 0 && si + 1 < a.Length ? a[si + 1].Split(',').Select(int.Parse).ToHashSet() : [];
        int frames = fi >= 0 && fi + 1 < a.Length ? int.Parse(a[fi + 1], System.Globalization.CultureInfo.InvariantCulture) : 60 * 90;
        // --trace a,b: every frame from a to b printed (and saved with --out), to see a game's 3-D mode frame by frame
        int ti = Array.IndexOf(a, "--trace");
        var trace = ti >= 0 && ti + 1 < a.Length ? a[ti + 1].Split(',').Select(int.Parse).ToArray() : [-1, -1];
        if (outDir != null) Directory.CreateDirectory(outDir);
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        var det = new AnaglyphDetector();
        int looked = 0, active = 0;
        for (int f = 0; f < frames; f++)
        {
            byte b = 0;
            if (f < 1800 && f % 90 is >= 0 and < 6) b |= Controller.Start; // through the title and the menus
            if (f >= 1200) b |= Controller.A;                              // accelerate / go
            foreach (int s in selects) if (f >= s && f < s + 6) b |= Controller.Select;
            nes.Pads[0].Buttons = b;
            nes.RunFrame();
            var px = nes.Ppu.FrameBuffer;
            bool looks = Anaglyph.Looks(px, 256, 240);
            bool on = det.Feed(px, 256, 240);
            if (looks) looked++;
            if (on) active++;
            bool traced = f + 1 >= trace[0] && f + 1 <= trace[1];
            if (traced && outDir != null) PngWriter.Save(Path.Combine(outDir, $"t{f + 1:D5}.png"), px, 256, 240);
            if (f % 60 == 59 || traced)
            {
                var (rd, bl, ot, tot) = Anaglyph.Census(px, 256, 240);
                Console.WriteLine($"frame {f + 1,5}: red {rd * 100.0 / tot,5:0.0}%  blue {bl * 100.0 / tot,5:0.0}%  other {ot * 100.0 / tot,5:0.0}%  looks {(looks ? "yes" : "no ")}  auto {(on ? "ON" : "off")}");
            }
            if (outDir != null && f % 600 == 599) PngWriter.Save(Path.Combine(outDir, $"f{f + 1:D5}.png"), px, 256, 240);
        }
        Console.WriteLine($"anaglyphprobe: {frames} frames, looks red / blue in {looked}, Auto on for {active}");
        return 0;
    }
}
