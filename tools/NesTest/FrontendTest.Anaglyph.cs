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

        // the false positives found on the library (Sqoon, Goal!, World Games): mostly blue, a few red sprites. Sampled every 4th
        // pixel, so 80 x 80 gives exact shares: column 0 red (5%), column 4 black (5%), the rest blue (90%).
        const int sw = 80;
        uint[] Sq(Func<int, int, uint> f) { var p = new uint[sw * sw]; for (int y = 0; y < sw; y++) for (int x = 0; x < sw; x++) p[y * sw + x] = f(x, y); return p; }
        var sqoon = Sq((x, y) => x == 0 ? red : x == 4 ? black : blue);
        Check("anaglyph: a mostly blue picture with 5% red (Sqoon-like) does not look red / blue", !Anaglyph.Looks(sqoon, sw, sw));
        var goal = Sq((x, y) => x < 16 ? black : x < 32 ? blue : x < 40 ? red : blue);
        Check("anaglyph: 10% red over a blue field (blue 70%) does not look red / blue", !Anaglyph.Looks(goal, sw, sw));
        var rr = Sq((x, y) => x < 20 ? red : x < 28 ? blue : black);
        Check("anaglyph: Rad Racer's 3-D mode (red 25%, blue 10%) looks red / blue", Anaglyph.Looks(rr, sw, sw));
        var pinball = Sq((x, y) => x < 32 ? red : x < 72 ? blue : black); // a red ground and a blue table: no dark ground (Pinball Quest)
        Check("anaglyph: red 40%, blue 50% on a lit picture (Pinball Quest-like, 10% dark) does not look red / blue", !Anaglyph.Looks(pinball, sw, sw));
        var thin = Sq((x, y) => x < 4 ? blue : black);
        Check("anaglyph: a blue picture with no red does not", !Anaglyph.Looks(thin, sw, sw));
        var blueOnly = Sq((x, y) => x < 40 ? blue : black); // blue half the picture, dark the rest, no red at all
        Check("anaglyph: half blue on black, no red, does not look red / blue", !Anaglyph.Looks(blueOnly, sw, sw));

        // the Auto list (NesCore.Display.AnaglyphGames): only a listed game's picture can be split by Auto
        Check("anaglyph list: the US Rad Racer dump is a Detect game", AnaglyphGames.Find(0x8B9D3E9C) is { Mode: AnaglyphGameMode.Detect });
        Check("anaglyph list: The 3-D Battles of WorldRunner is a Split game", AnaglyphGames.Find(0xE6A477B2) is { Mode: AnaglyphGameMode.Split });
        Check("anaglyph list: any other CRC is not on it", AnaglyphGames.Find(0x00000000) == null && AnaglyphGames.Find(0x12345678) == null);
        Check("anaglyph auto: a game off the list is never split, even when the picture looks red / blue",
            !AnaglyphGames.AutoSplits(null, true) && !AnaglyphGames.AutoSplits(null, false));
        Check("anaglyph auto: a Detect game follows its detector",
            AnaglyphGames.AutoSplits(new AnaglyphGame("t", 1, AnaglyphGameMode.Detect), true)
            && !AnaglyphGames.AutoSplits(new AnaglyphGame("t", 1, AnaglyphGameMode.Detect), false));
        Check("anaglyph auto: a Split game is always split", AnaglyphGames.AutoSplits(new AnaglyphGame("t", 1, AnaglyphGameMode.Split), false));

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
        // a new game starts over: the last game's red / blue picture does not carry into the next one (EmulatorHost.Stereo.cs, S4)
        for (int i = 0; i < 60; i++) d.Feed(ana, w, h);
        Check("anaglyph detector: on for a red / blue game before the reset", d.Active);
        d.Reset();
        Check("anaglyph detector: a reset detector is off, and one ordinary frame keeps it off", !d.Active && !d.Feed(normal, w, h));

        // the running game's state the Android host calls (NesCore.Display.AnaglyphGameState): a game's load starts the detector
        // over, and a game off the list (or a disc) has no Auto entry, so its button and hint stay hidden
        var st = new AnaglyphGameState();
        st.Loaded(0x8B9D3E9C);
        Check("anaglyph state: the US Rad Racer is a listed Detect game", st.Game is { Mode: AnaglyphGameMode.Detect } && st.Detecting(AnaglyphMode.Auto));
        int switchedOn = 0;
        for (int i = 0; i < 60; i++) if (st.Feed(true, true)) switchedOn++;
        Check("anaglyph state: the detector is on, the picture seen and the Cardboard view splits it", st.Active && st.Seen(AnaglyphMode.Auto) && st.Shown(AnaglyphMode.Auto));
        Check("anaglyph state: over 60 red / blue pictures Feed reports the switch-on once", switchedOn == 1, $"{switchedOn} times");
        st.Loaded(0x12345678);
        Check("anaglyph state: a new game's load clears the detector that was on", !st.Active && st.Game == null);
        Check("anaglyph state: an unlisted game shows no 3-D picture, button or hint under Auto",
            !st.Seen(AnaglyphMode.Auto) && !st.Shown(AnaglyphMode.Auto) && !st.Detecting(AnaglyphMode.Auto));
        for (int i = 0; i < 60; i++) st.Feed(false, true); // the host does not detect an unlisted game: the picture is not measured
        Check("anaglyph state: an unlisted game's picture never turns the detector on, nor shows once pictures came",
            !st.Active && !st.Seen(AnaglyphMode.Auto) && !st.Shown(AnaglyphMode.Auto));
        Check("anaglyph state: On splits any game, listed or not", st.Shown(AnaglyphMode.On) && !st.Seen(AnaglyphMode.On));
        st.Loaded(0x8B9D3E9C);
        Check("anaglyph state: the start over holds a listed game's first picture back (not seen before one is fed)", !st.Seen(AnaglyphMode.Auto));
        st.Loaded(0x654F4E90);
        Check("anaglyph state: the European Rad Racer is a listed Detect game", st.Game is { Mode: AnaglyphGameMode.Detect });
        st.Loaded(0xE6A477B2);
        Check("anaglyph state: a listed Split game is not shown by Auto before its first picture is fed (the start over)", !st.Shown(AnaglyphMode.Auto));
        st.Feed(false, false);
        Check("anaglyph state: a listed Split game is shown by Auto without a detector", st.Shown(AnaglyphMode.Auto) && !st.Seen(AnaglyphMode.Auto));
        st.Loaded(null); // a disc, an NSF: no entry
        st.Feed(false, false);
        Check("anaglyph state: a disc or an NSF has no entry, so Auto never splits it", st.Game == null && !st.Shown(AnaglyphMode.Auto));
    }

    /// <summary>anaglyphprobe: see the class summary.</summary>
    public static int AnaglyphProbe(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("usage: anaglyphprobe <nes rom> [--out dir] [--select f,f,...] [--frames N] [--trace from,to] [--every N [--phase P]]"); return 2; }
        string rom = a[1];
        int oi = Array.IndexOf(a, "--out"), si = Array.IndexOf(a, "--select"), fi = Array.IndexOf(a, "--frames");
        string? outDir = oi >= 0 && oi + 1 < a.Length ? a[oi + 1] : null;
        var selects = si >= 0 && si + 1 < a.Length ? a[si + 1].Split(',').Select(int.Parse).ToHashSet() : [];
        int frames = fi >= 0 && fi + 1 < a.Length ? int.Parse(a[fi + 1], System.Globalization.CultureInfo.InvariantCulture) : 60 * 90;
        // --every N --phase P: the detector is fed only every Nth frame (frames f with f % N == P), as the Android host does
        // when it presents fewer frames than it emulates (frame skip, speeds above 100%)
        int ei = Array.IndexOf(a, "--every"), pi = Array.IndexOf(a, "--phase");
        int every = ei >= 0 && ei + 1 < a.Length ? int.Parse(a[ei + 1], System.Globalization.CultureInfo.InvariantCulture) : 1;
        int phase = pi >= 0 && pi + 1 < a.Length ? int.Parse(a[pi + 1], System.Globalization.CultureInfo.InvariantCulture) : 0;
        if (every < 1 || phase < 0 || phase >= every) { Console.WriteLine("anaglyphprobe: --every N needs N >= 1 and 0 <= --phase < N"); return 2; }
        // --trace a,b: every frame from a to b printed (and saved with --out), to see a game's 3-D mode frame by frame
        int ti = Array.IndexOf(a, "--trace");
        var trace = ti >= 0 && ti + 1 < a.Length ? a[ti + 1].Split(',').Select(int.Parse).ToArray() : [-1, -1];
        if (outDir != null) Directory.CreateDirectory(outDir);
        var nes = new Nes();
        var cart = Cartridge.Load(nes, rom);
        nes.LoadCartridge(cart);
        var game = AnaglyphGames.Find(cart.Crc); // the Auto list: only these games' pictures are split by Auto
        Console.WriteLine($"{Path.GetFileName(rom)}: crc {cart.Crc:X8}, Auto list: {(game == null ? "not listed" : game.Title + " (" + game.Mode + ")")}");
        Console.WriteLine($"every {every}, phase {phase}");
        var det = new AnaglyphDetector();
        int looked = 0, active = 0, split = 0;
        for (int f = 0; f < frames; f++)
        {
            nes.Pads[0].Buttons = Inputs(f, selects);
            nes.RunFrame();
            var px = nes.Ppu.FrameBuffer;
            bool looks = Anaglyph.Looks(px, 256, 240);
            bool fed = f % every == phase;
            bool on = fed ? det.Feed(looks) : det.Active;
            bool auto = AnaglyphGames.AutoSplits(game, on);
            if (looks) looked++;
            if (on) active++;
            if (auto) split++;
            bool traced = f + 1 >= trace[0] && f + 1 <= trace[1];
            if (traced && outDir != null) PngWriter.Save(Path.Combine(outDir, $"t{f + 1:D5}.png"), px, 256, 240);
            if (f % 60 == 59 || traced)
            {
                var (rd, bl, ot, tot) = Anaglyph.Census(px, 256, 240);
                Console.WriteLine($"frame {f + 1,5}: red {rd * 100.0 / tot,5:0.0}%  blue {bl * 100.0 / tot,5:0.0}%  other {ot * 100.0 / tot,5:0.0}%  looks {(looks ? "yes" : "no ")}  fed {(fed ? "yes" : "no ")}  detector {(on ? "ON" : "off")}  auto {(auto ? "SPLIT" : "off")}");
            }
            if (outDir != null && f % 600 == 599) PngWriter.Save(Path.Combine(outDir, $"f{f + 1:D5}.png"), px, 256, 240);
        }
        Console.WriteLine($"anaglyphprobe: {frames} frames, looks red / blue in {looked}, detector on for {active}, Auto splits {split}");
        return 0;
    }

    /// <summary>The pad's buttons for a frame of the probe and the sweep: Start presses through the title and menus (until frame
    /// 1800), A held from frame 1200 (accelerate / go), Select held for 6 frames from each <paramref name="selects"/> frame.</summary>
    static byte Inputs(int f, IReadOnlySet<int> selects)
    {
        byte b = 0;
        if (f < 1800 && f % 90 is >= 0 and < 6) b |= Controller.Start;
        if (f >= 1200) b |= Controller.A;
        foreach (int s in selects) if (f >= s && f < s + 6) b |= Controller.Select;
        return b;
    }
}
