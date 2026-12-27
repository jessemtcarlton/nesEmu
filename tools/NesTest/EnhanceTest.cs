using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using NesCore;
using NesCore.Display;
using NesCore.Systems;

/// <summary>
/// The other consoles' enhancements (NesCore.Systems.Enhancements: sprite limit, overclock, colour correction).
///   NesTest enhancetest [--sets dir] [--frames N] [rom...]
///     Settings text and wire forms, the movie "enhance" block, the host rule (EnhancementGate), the colour tables; the sessions
///     (EnhanceTest.Sessions.cs): the host rule's three cases, a movie recorded in hardcore stores no overclock, a movie recorded
///     with the overclock replays to the same state hashes (and not with it forced off), and a netplay joiner with its own set
///     off runs the host's sprite limit and overclock and stays equal to a reference run; the sprite limit on each video chip
///     (EnhanceTest.Scenes.cs: SMS mode 4, TMS9918, Mega Drive with and without a collision case, PC Engine, Game Boy, Super NES,
///     Game Boy Advance, MSX2): with the option the sprites past the chip's line limit are drawn, and the state hash and the
///     chip's flags equal the option-off run's on every frame; then for a
///     game of every system found in the ROM sets (skipped when missing): "Remove sprite limit" leaves the emulated state equal
///     to the real console's on every frame (the flags and timing are the chip's; only the picture differs), the overclock
///     blocked (hardcore) equals off, the overclock on gives extra time and is deterministic (two runs and a state round trip
///     agree).
///   NesTest enhancetest sweep &lt;dir|rom&gt;... [--frames N] [--shots dir] [--oc PERCENT] [--jobs N] [--csv file] [--sample N]
///     Every game with the option off and on: the frames whose picture differs with the sprite limit removed (and whether the
///     state stayed equal), and with the overclock how the game ends (blank, frozen, stuck) against the real console's run and
///     its lag frames (frames in which the game did not read its controller: the slowdown) against the real console's.
///     With --shots, the frame where the sprite pictures differ most, off and on side by side, for checking by eye (the source
///     of NesCore.Systems.SpriteLimitExceptions).
///   NesTest enhancetest lines &lt;md rom&gt; --out dir [--frames N] [--start-at F] [--hold-right-from F] [--jump-every N] [--dump F] [--every N] [--poke F:ADDR=VAL] [--oc PERCENT]
///     A Mega Drive game played by holding right (jumping now and then) from frame F, after Start at the title, once on the real
///     console and once without the sprite limit: per frame the sprites in the sprite list, the most sprites one line asks for,
///     the lines over the limit and the pixels that differ (lines.csv), and off/on picture pairs of the frames that differ most.
///     It tells the two kinds of missing sprites apart: a sprite the game leaves out of its list (the game's own blinking, the
///     same with the option) and a sprite the chip drops from a full line (gone only on the real console).
/// </summary>
static partial class EnhanceTest
{
    static int _fail;

    /// <summary>Per game: how many frames' pictures differ with the sprite limit removed (printed at the end of a run).</summary>
    static readonly List<string> NoLimitRows = [];

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) _fail++;
    }

    /// <summary>A game of each system for the state checks: busy sprite scenes in the first minute where possible.</summary>
    static readonly (string Folder, string Name)[] Games =
    [
        ("Sega - Mega Drive - Genesis", "Gunstar Heroes (USA).zip"),
        ("Sega - Mega Drive - Genesis", "Sonic The Hedgehog 2 (World) (Rev B).zip"),
        ("Sega - 32X", "Space Harrier (Japan, USA) (En).zip"),
        ("Sega - Master System - Mark III", "Sonic The Hedgehog (USA, Europe, Brazil) (En).zip"),
        ("Sega - Game Gear", "Sonic The Hedgehog 2 (World).zip"),
        ("Sega - SG-1000", "Zaxxon (Japan).zip"),
        ("NEC - PC Engine - TurboGrafx-16", "R-Type (USA).zip"),
        ("Nintendo - Game Boy", "Tetris (World) (Rev 1).zip"),
        ("Nintendo - Game Boy Color", "Pokemon - Gold Version (USA, Europe) (SGB Enhanced) (GB Compatible).zip"),
        ("Nintendo - Super Nintendo Entertainment System", "Gradius III (USA).zip"),
        ("Nintendo - Game Boy Advance", "Metroid Fusion (USA).zip"),
    ];

    public static int Run(string[] a)
    {
        if (a.Length > 1 && a[1] == "sweep") return Sweep(a);
        if (a.Length > 2 && a[1] == "lines") return Lines(a);
        string sets = Environment.GetEnvironmentVariable("NES_ROMSETS") ?? @"X:\Emulators\Roms";
        int frames = 1500;
        var extra = new List<string>(); // more games by path (the MSX sets are zips of zips: give an extracted game)
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--sets") sets = a[++i];
            else if (a[i] == "--frames") frames = int.Parse(a[++i], CultureInfo.InvariantCulture);
            else extra.Add(a[i]);
        }
        _fail = 0;
        NoLimitRows.Clear();
        Console.WriteLine("enhancetest: settings and file forms");
        Forms();
        SessionChecks();
        SpriteScenes();
        OverclockStarts();
        MsxOverclock();
        Console.WriteLine("enhancetest: games");
        foreach (var (folder, name) in Games)
        {
            string path = Path.Combine(sets, folder, name);
            if (!File.Exists(path)) { Console.WriteLine($"  skip {name} (not found)"); continue; }
            Game(path, frames);
        }
        foreach (var path in extra) Game(path, frames);
        Console.WriteLine($"enhancetest: frames whose picture differs with no sprite limit ({frames} frames a game)");
        foreach (var row in NoLimitRows) Console.WriteLine("  " + row);
        Console.WriteLine(_fail == 0 ? "enhancetest: all passed" : $"enhancetest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- forms

    static void Forms()
    {
        var e = new Enhancements(true, 50, true);
        Check(Enhancements.Parse(e.ToText()) == e && e.ToText() == "sprites oc=50 colour", "settings text round trip: " + e.ToText());
        Check(Enhancements.Parse("") == Enhancements.Off && Enhancements.Off.ToText().Length == 0, "off is the empty text");
        Check(Enhancements.Parse("oc=37 junk").Overclock == 25 && Enhancements.Parse("oc=999").Overclock == 100 && Enhancements.Parse("oc=-5 oc=x").Overclock == 0,
            "overclock text is moved to an offered step");
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) e.Write(w);
        ms.Position = 0;
        using (var r = new BinaryReader(ms)) Check(Enhancements.Read(r) == e.Shared && ms.Length == 2, "wire form carries the sprite limit and overclock, not the colours");
        Check(Enhancements.Read(new BinaryReader(new MemoryStream([1, 77]))).Overclock == 50, "a peer's overclock is moved to an offered step");

        var m = new Movie { System = ConsoleSystem.MegaDrive, RomCrc = 1, Enhancements = new Enhancements(true, 100, false) };
        m.Frames.Add(default);
        var back = Movie.FromBytes(m.ToBytes());
        Check(back.Enhancements == m.Enhancements, "movie: the enhance block round trips");
        var plain = new Movie { RomCrc = 1 };
        plain.Frames.Add(default);
        var bytes = plain.ToBytes();
        Check(BitConverter.ToUInt16(bytes, 4) == 1 && Movie.FromBytes(bytes).Enhancements.IsOff, "movie: none on = no block (a plain NES recording stays a version 1 file)");
        var colourOnly = new Movie { RomCrc = 1, Enhancements = new Enhancements(false, 0, true) };
        colourOnly.Frames.Add(default);
        Check(BitConverter.ToUInt16(colourOnly.ToBytes(), 4) == 1, "movie: colour correction alone is not recorded");

        var set = EnhancementSet.Empty.With(EnhancementFamily.MegaDrive, new Enhancements(true, 25, false));
        Check(set.For(ConsoleSystem.SegaCd).NoSpriteLimit && set.For(ConsoleSystem.Sega32X).Overclock == 25 && set.For(ConsoleSystem.MasterSystem).IsOff,
            "families: the 32X and the Sega CD use the Mega Drive's settings");
        Check(EnhancementSet.FamilyOf(ConsoleSystem.GameBoyColor) == EnhancementFamily.GameBoy && EnhancementSet.FamilyOf(ConsoleSystem.Nes) == EnhancementFamily.None,
            "families: the NES keeps its own options");

        Check(LcdColours.Widened[0x7FFF] == 0xFFFFFFFF && LcdColours.Widened[0] == 0xFF000000 && LcdColours.Widened[0x1F] == 0xFFFF0000, "colours: the plain table widens 5 bits to 8");
        bool same = true;
        for (int c = 0; c < 0x8000; c++) same &= LcdColours.Widened[c] == LcdColours.Raw(c);
        Check(same, "colours: the plain table matches the cores' former arithmetic for all 32768 values");
        Check(LcdColours.Gbc[0x7FFF] == 0xFFF0F0F0 && LcdColours.Gbc[0] == 0xFF000000, "colours: Game Boy Color white is the screen's (F0F0F0), black stays black");
        uint gbaGrey = LcdColours.Gba[16 | 16 << 5 | 16 << 10] & 0xFF, rawGrey = LcdColours.Widened[16 | 16 << 5 | 16 << 10] & 0xFF;
        Check(gbaGrey < rawGrey && LcdColours.Gba[0x7FFF] == 0xFFFFFFFF, $"colours: GBA mid grey darker ({gbaGrey} < {rawGrey}), white stays white");

        Check(EnhancementSet.FamilyOf(ConsoleSystem.Atari8Bit) == EnhancementFamily.Atari8 && EnhancementSet.OfferedBy(EnhancementFamily.Atari8) == EnhancementKinds.Overclock,
            "families: the Atari computers have the overclock only");
        // the Atari computers' held time while BeamRacer's OS waits in a firmware routine (hello8 reads K: a key at a time):
        // the hold ends, the program's VBI routine still counts every frame, and the time given is the same each run
        (long Given, byte Frames, uint Hash) A8(int percent)
        {
            var m = new AtariCore.Atari8(AtariCore.Atari8Model.Xl) { SampleRate = 48000 };
            m.Load("hello8.xex", CoreTest.Hello8());
            m.Enhancements = new Enhancements(true, percent, true);
            for (int f = 0; f < 400; f++) ((IConsoleCore)m).RunFrame();
            return (m.OverclockCycles, m.Ram[0x601], ((IConsoleCore)m).StateHash());
        }
        var a8Off = A8(0);
        var a8Oc = A8(100);
        Check(a8Off.Given == 0 && a8Oc.Given > 0 && a8Oc.Frames == a8Off.Frames && A8(100) == a8Oc,
            $"Atari computers: +100% gives time while the OS waits for a key ({a8Oc.Given} cycles), the VBI counts the same frames ({a8Oc.Frames}), deterministic");
    }

    // ---------------------------------------------------------------- one game

    /// <summary>Opens a game of any system with enhancements (as the apps would).</summary>
    internal static IConsoleCore? Open(string path, out string why)
    {
        why = "";
        ConsoleSystem sys;
        try { sys = RomFiles.Detect(path); }
        catch (IOException ex) { why = ex.Message; return null; }
        try
        {
            switch (sys)
            {
                case ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear:
                {
                    var (data, name) = SmsTest.ReadRom(path, sys);
                    var sms = new SmsCore.Sms { SampleRate = 48000 };
                    sms.Load(data, SmsTest.ModelOf(sys), name);
                    return sms;
                }
                case ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X:
                    return MdTest.Boot(path, discard: false);
                case ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx:
                    return PceTest.Boot(path, discard: false);
                case ConsoleSystem.Msx or ConsoleSystem.Msx2:
                    return MsxTest.Boot(path);
                case ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor:
                {
                    var file = GbCore.GbRomFile.Read(File.ReadAllBytes(path), path);
                    var gb = new GbCore.GameBoy { RequestedModel = GbCore.GbModel.Auto };
                    gb.Load(file.Image, null);
                    ((IConsoleCore)gb).SampleRate = 48000;
                    return gb;
                }
                case ConsoleSystem.SuperNes:
                {
                    var img = RomImage.Read(File.ReadAllBytes(path), path, RomFiles.Extensions(sys), stripCopierHeader: true);
                    var s = new SnesCore.Snes();
                    ((IConsoleCore)s).SampleRate = 48000;
                    s.Load(img.Image);
                    return s;
                }
                case ConsoleSystem.GameBoyAdvance:
                {
                    var img = RomImage.Read(File.ReadAllBytes(path), path, RomFiles.Extensions(sys));
                    var g = new GbaCore.Gba { RtcStartTime = 0 };
                    ((IConsoleCore)g).SampleRate = 48000;
                    g.Load(img.Image);
                    return g;
                }
                case ConsoleSystem.Atari8Bit:
                    return CompatTest.BootA8(path);
                case var _ when Platforms.Find(sys) is { Platform: not null } entry: // a plugin platform, loaded as the compat sweep does
                {
                    var pc = new PluginConsoleCore(entry) { SampleRate = 48000 };
                    byte[] data = File.ReadAllBytes(path);
                    string name = Path.GetFileName(path);
                    if (RomFiles.IsZip(data)) (data, name, _, _) = RomFiles.ExtractRom(data, name, entry.Extensions);
                    pc.Load(data, name, PluginSettings.Defaults(entry), null, 48000);
                    return pc;
                }
                default:
                    why = "no enhancements for " + sys;
                    return null;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or GbaCore.GbaUnsupportedCartException)
        {
            why = ex.GetType().Name + ": " + ex.Message;
            return null;
        }
    }

    /// <summary>The compat sweeps' kind of input on any layout: Start taps, the first action button now and then, then walking
    /// right, by button name on port 1.</summary>
    internal static uint Script(IConsoleCore core, int f)
    {
        var buttons = core.Input.Ports[0].Buttons;
        uint Bit(params ReadOnlySpan<string> names) // a span: no allocation per call (consolebench counts the bytes a frame)
        {
            foreach (var n in names)
                for (int i = 0; i < buttons.Count; i++)
                    if (string.Equals(buttons[i], n, StringComparison.OrdinalIgnoreCase)) return 1u << i;
            return 0;
        }
        uint b = 0;
        int t = f % 600;
        if (f >= 240 && t is >= 0 and < 8) b |= Bit("Start", "Run", "Pause");
        if (f >= 240 && t is >= 300 and < 308) b |= Bit("A", "1", "I", "B");
        if (f >= 900 && t is >= 100 and < 260) b |= Bit("Right");
        return b;
    }

    static readonly float[] Drain = new float[65536];

    /// <summary>Runs <paramref name="frames"/> frames with <paramref name="enh"/>: the state hash after every frame, the frame
    /// pictures' hashes, and the core.</summary>
    static (uint[] States, uint[] Pictures, IConsoleCore Core) Play(string path, int frames, Enhancements enh, bool blocked = false, int saveAt = -1)
    {
        var core = Open(path, out _)!;
        var ec = (IEnhancedCore)core;
        ec.Enhancements = enh;
        ec.OverclockBlocked = blocked;
        var states = new uint[frames];
        var pics = new uint[frames];
        for (int f = 0; f < frames; f++)
        {
            if (f == saveAt)
            {
                var ms = new MemoryStream();
                core.SaveStateRaw(ms);
                var snap = ms.ToArray();
                // run on a while, then go back: the frames from here must come out the same again
                for (int k = 0; k < 30; k++) { core.SetPortButtons(0, Script(core, f + k)); core.RunFrame(); }
                core.LoadStateRaw(snap);
            }
            core.SetPortButtons(0, Script(core, f));
            core.RunFrame();
            while (core.ReadSamples(Drain) > 0) { }
            states[f] = core.StateHash();
            pics[f] = PictureHash(core);
        }
        return (states, pics, core);
    }

    static uint PictureHash(IConsoleCore core)
    {
        uint h = 2166136261;
        var fb = core.FrameBuffer;
        int n = core.FrameWidth * core.FrameHeight;
        for (int i = 0; i < n; i++) h = (h ^ fb[i]) * 16777619;
        return h;
    }

    static int FirstDiff(uint[] a, uint[] b)
    {
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return i;
        return -1;
    }

    static void Game(string path, int frames)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        var probe = Open(path, out string why);
        if (probe == null) { Console.WriteLine($"  skip {name}: {why}"); return; }
        var offered = ((IEnhancedCore)probe).Offered;
        Console.WriteLine($"  {probe.SystemName()}: {name} ({frames} frames, offers {offered})");
        var off = Play(path, frames, Enhancements.Off);
        var again = Play(path, frames, Enhancements.Off);
        Check(FirstDiff(off.States, again.States) < 0, "    off: two runs agree (the check itself is sound)");
        if ((offered & EnhancementKinds.NoSpriteLimit) != 0)
        {
            var spr = Play(path, frames, new Enhancements(true, 0, false));
            int d = FirstDiff(off.States, spr.States);
            int pics = 0;
            for (int f = 0; f < frames; f++) if (off.Pictures[f] != spr.Pictures[f]) pics++;
            Check(d < 0, $"    no sprite limit: the emulated state equals the real console's on every frame{(d >= 0 ? $" (differs from frame {d})" : "")}; {pics} frames look different");
            NoLimitRows.Add($"{probe.SystemName()}: {name}: {pics} of {frames} frames differ");
        }
        var blocked = Play(path, frames, new Enhancements(false, 100, false), blocked: true);
        int bd = FirstDiff(off.States, blocked.States);
        Check(bd < 0, $"    overclock blocked (hardcore): equals off{(bd >= 0 ? $" (differs from frame {bd})" : "")}");
        var oc = Play(path, frames, new Enhancements(false, 100, false));
        long given = GivenBy(oc.Core);
        if ((offered & EnhancementKinds.Overclock) == 0)
        {
            Check(given == 0 && FirstDiff(off.States, oc.States) < 0, "    overclock not offered here: the setting changes nothing");
            return;
        }
        Check(given > 0, $"    overclock +100%: extra time given ({given} cycles)");
        var oc2 = Play(path, frames, new Enhancements(false, 100, false), saveAt: frames / 2);
        int od = FirstDiff(oc.States, oc2.States);
        Check(od < 0, $"    overclock: deterministic across runs and a state round trip{(od >= 0 ? $" (differs from frame {od})" : "")}");
    }

    // ---------------------------------------------------------------- lines (Mega Drive)

    static int Lines(string[] a)
    {
        string rom = a[2], outDir = "lines";
        int frames = 3600, rightFrom = 900, jumpEvery = 0, dump = -1, startAt = 700, every = 0;
        var pokes = new List<(int Frame, int Addr, byte Value)>();
        int oc = 0;
        for (int i = 3; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--out": outDir = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--hold-right-from": rightFrom = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--jump-every": jumpEvery = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--poke": // --poke F:ADDR=VALUE (68000 RAM offset, hex; a byte), e.g. a ring count for a test of scattered rings
                {
                    var m = System.Text.RegularExpressions.Regex.Match(a[++i], "^(\\d+):([0-9A-Fa-f]+)=([0-9A-Fa-f]+)$");
                    pokes.Add((int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                        byte.Parse(m.Groups[3].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
                    break;
                }
                case "--every": every = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--oc": oc = Enhancements.ClampOverclock(int.Parse(a[++i], CultureInfo.InvariantCulture)); break;
                case "--start-at": startAt = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--dump": dump = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
            }
        }
        Directory.CreateDirectory(outDir);
        var off = (MdCore.Md)Open(rom, out _)!;
        var on = (MdCore.Md)Open(rom, out _)!;
        // "off" is the real console (or, with --oc, the console with only the overclock); "on" adds the sprite option
        off.Enhancements = new Enhancements(false, oc, false);
        on.Enhancements = new Enhancements(true, oc, false);
        var csv = new StringBuilder("frame,sprites_in_list,most_on_a_line,lines_over_limit,pixels_differ\n");
        var best = new List<(int Px, int Frame, uint[] Off, uint[] On, int W, int H)>();
        for (int f = 0; f < frames; f++)
        {
            ushort b = 0;
            if (f >= startAt && f < startAt + 10) b |= MdCore.Md.ButtonStart;
            if (f >= rightFrom) b |= MdCore.Md.ButtonRight;
            if (jumpEvery > 0 && f >= rightFrom && (f - rightFrom) % jumpEvery < 12) b |= MdCore.Md.ButtonC;
            foreach (var (pf, pa, pv) in pokes)
                if (pf == f) foreach (var core in new[] { off, on }) core.Memory.First(m => m.Name == "ram").Poke(pa & 0xFFFF, pv);
            off.SetButtons(0, b); on.SetButtons(0, b);
            off.RunFrame(); on.RunFrame();
            while (off.ReadSamples(Drain) > 0) { }
            while (on.ReadSamples(Drain) > 0) { }
            var (inList, most, over) = SpriteLines(off.Vdp);
            if (f == dump) DumpSprites(off.Vdp);
            if (every > 0 && f % every == 0)
                PngWriter.Save(Path.Combine(outDir, $"f{f:D5}.png"), off.FrameBuffer.AsSpan(0, off.FrameWidth * off.FrameHeight), off.FrameWidth, off.FrameHeight);
            int n = off.FrameWidth * off.FrameHeight, px = 0;
            for (int i = 0; i < n; i++) if (off.FrameBuffer[i] != on.FrameBuffer[i]) px++;
            csv.Append(CultureInfo.InvariantCulture, $"{f},{inList},{most},{over},{px}\n");
            if (px > 0 && (best.Count < 6 || px > best.Min(x => x.Px)))
            {
                // keep the 6 most different frames at least 30 frames apart
                int near = best.FindIndex(x => Math.Abs(x.Frame - f) < 30);
                if (near >= 0 && best[near].Px >= px) continue;
                if (near >= 0) best.RemoveAt(near);
                else if (best.Count == 6) best.Remove(best.MinBy(x => x.Px));
                best.Add((px, f, off.FrameBuffer.AsSpan(0, n).ToArray(), on.FrameBuffer.AsSpan(0, n).ToArray(), off.FrameWidth, off.FrameHeight));
            }
        }
        File.WriteAllText(Path.Combine(outDir, "lines.csv"), csv.ToString());
        foreach (var x in best.OrderBy(x => x.Frame))
        {
            var pair = new uint[x.W * 2 * x.H];
            for (int y = 0; y < x.H; y++)
            {
                Array.Copy(x.Off, y * x.W, pair, y * x.W * 2, x.W);
                Array.Copy(x.On, y * x.W, pair, y * x.W * 2 + x.W, x.W);
            }
            string file = Path.Combine(outDir, $"f{x.Frame:D5} off-left on-right {x.Px}px.png");
            PngWriter.Save(file, pair, x.W * 2, x.H);
            Console.WriteLine($"  {Path.GetFullPath(file)}");
        }
        Console.WriteLine($"enhancetest lines: {Path.GetFileNameWithoutExtension(rom)}: {frames} frames; csv in {Path.GetFullPath(outDir)}");
        return 0;
    }

    static void DumpSprites(MdCore.MdVdp vdp)
    {
        int max = vdp.H40 ? 80 : 64, idx = 0, sat = vdp.SpriteTable;
        for (int n = 0; n < max; n++)
        {
            int c = idx * 4, v = sat + idx * 8;
            int sy = ((vdp.SatCache[c] << 8 | vdp.SatCache[c + 1]) & 0x1FF) - 128;
            int size = vdp.SatCache[c + 2];
            int x = ((vdp.Vram[v + 6] << 8 | vdp.Vram[v + 7]) & 0x1FF) - 128;
            int attr = vdp.Vram[v + 4] << 8 | vdp.Vram[v + 5];
            Console.WriteLine($"    #{idx,2}: y {sy,4} x {x,4} {(size >> 2 & 3) + 1}x{(size & 3) + 1} tile {attr & 0x7FF:X3} pri {attr >> 15}");
            idx = vdp.SatCache[c + 3] & 0x7F;
            if (idx == 0 || idx >= max) break;
        }
    }

    /// <summary>The Mega Drive's sprite list as the chip walks it (link order from sprite 0): how many sprites, the most one line
    /// of the picture asks for, and how many lines ask for more sprites or dots than the chip draws.</summary>
    static (int InList, int Most, int Over) SpriteLines(MdCore.MdVdp vdp)
    {
        int max = vdp.H40 ? 80 : 64, perLine = vdp.H40 ? 20 : 16, dotLimit = vdp.H40 ? 320 : 256, lines = vdp.PictureLines;
        Span<int> per = stackalloc int[512];
        Span<int> dots = stackalloc int[512];
        per.Clear();
        dots.Clear();
        int idx = 0, inList = 0;
        for (int n = 0; n < max; n++)
        {
            int c = idx * 4;
            int sy = ((vdp.SatCache[c] << 8 | vdp.SatCache[c + 1]) & 0x1FF) - 128;
            int h = ((vdp.SatCache[c + 2] & 3) + 1) * 8;
            inList++;
            int w = ((vdp.SatCache[c + 2] >> 2 & 3) + 1) * 8;
            for (int y = Math.Max(0, sy); y < Math.Min(lines, sy + h); y++) { per[y]++; dots[y] += w; }
            idx = vdp.SatCache[c + 3] & 0x7F;
            if (idx == 0 || idx >= max) break;
        }
        int most = 0, over = 0;
        for (int y = 0; y < lines; y++) { most = Math.Max(most, per[y]); if (per[y] > perLine || dots[y] > dotLimit) over++; }
        return (inList, most, over);
    }

    // ---------------------------------------------------------------- sweep

    sealed record Row(string Rom, string System, string Status, int SpriteFrames, int MaxDiffPixels, int MaxDiffFrame, bool StateEqual,
        string OffEnd, string OcEnd, long OcGiven, int OffLag, int OcLag, double Secs);

    static int Sweep(string[] a)
    {
        int frames = 1800, oc = 100, jobs = 2, sample = 0;
        string? shots = null, csv = null;
        var inputs = new List<string>();
        for (int i = 2; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--shots": shots = a[++i]; break;
                case "--oc": oc = Enhancements.ClampOverclock(int.Parse(a[++i], CultureInfo.InvariantCulture)); break;
                case "--jobs": jobs = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--csv": csv = a[++i]; break;
                case "--sample": sample = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                default:
                    if (a[i].StartsWith('@')) inputs.AddRange(File.ReadAllLines(a[i][1..]).Where(l => l.Length > 0));
                    else inputs.Add(a[i]);
                    break;
            }
        }
        var roms = new List<string>();
        foreach (var p in inputs)
        {
            if (File.Exists(p)) roms.Add(p);
            else if (Directory.Exists(p)) roms.AddRange(Directory.EnumerateFiles(p, "*.zip").Order(StringComparer.OrdinalIgnoreCase));
        }
        if (sample > 0 && roms.Count > sample)
        {
            // every k-th game, spread over the whole set
            double step = roms.Count / (double)sample;
            roms = [.. Enumerable.Range(0, sample).Select(i => roms[(int)(i * step)])];
        }
        if (shots != null) Directory.CreateDirectory(shots);
        Console.WriteLine($"enhancetest sweep: {roms.Count} games, {frames} frames, overclock +{oc}%, {Limits.Jobs(jobs)} workers");
        var rows = new ConcurrentBag<Row>();
        int done = 0;
        Limits.ForEach(roms, jobs, rom =>
        {
            var r = SweepOne(rom, frames, oc, shots);
            rows.Add(r);
            int n = Interlocked.Increment(ref done);
            if (r.SpriteFrames > 0 || r.Status != "ok" || r.OffEnd != r.OcEnd || n % 50 == 0)
                lock (rows) Console.WriteLine($"[{n}/{roms.Count}] {r.Status,-9} {Path.GetFileNameWithoutExtension(rom)}: sprites {r.SpriteFrames} frames (max {r.MaxDiffPixels} px at {r.MaxDiffFrame}){(r.StateEqual ? "" : " STATE DIFFERS")}; end off {r.OffEnd} / oc {r.OcEnd}; lag frames {r.OffLag} / {r.OcLag}");
        });
        var list = rows.OrderBy(r => r.Rom, StringComparer.OrdinalIgnoreCase).ToList();
        if (csv != null)
        {
            var sb = new StringBuilder("rom,system,status,sprite_frames,max_diff_pixels,max_diff_frame,state_equal,off_end,oc_end,oc_given,off_lag,oc_lag,secs\n");
            foreach (var r in list)
                sb.Append(CultureInfo.InvariantCulture, $"\"{Path.GetFileNameWithoutExtension(r.Rom).Replace("\"", "\"\"")}\",{r.System},{r.Status},{r.SpriteFrames},{r.MaxDiffPixels},{r.MaxDiffFrame},{r.StateEqual},{r.OffEnd},{r.OcEnd},{r.OcGiven},{r.OffLag},{r.OcLag},{r.Secs:F1}\n");
            File.WriteAllText(csv, sb.ToString());
        }
        int stateBad = list.Count(r => !r.StateEqual && r.Status == "ok");
        Console.WriteLine($"enhancetest sweep: {list.Count} games; {list.Count(r => r.SpriteFrames > 0)} look different without the sprite limit; " +
            $"{stateBad} changed state with it (must be 0); {list.Count(r => r.OffEnd != r.OcEnd)} end differently with the overclock; " +
            $"lag frames {list.Sum(r => r.OffLag)} off, {list.Sum(r => r.OcLag)} with the overclock");
        return stateBad == 0 ? 0 : 1;
    }

    /// <summary>How a run ended: "blank" (one colour at the end), "frozen" (no picture change in the last 10 s), "ok".</summary>
    static string EndOf(uint[] pics, uint[] fb, int len)
    {
        bool one = true;
        for (int i = 1; i < len && one; i++) one = fb[i] == fb[0];
        if (one) return "blank";
        int last = pics.Length - 1;
        int lastChange = 0;
        for (int i = 1; i < pics.Length; i++) if (pics[i] != pics[i - 1]) lastChange = i;
        return last - lastChange >= 600 ? "frozen" : "ok";
    }

    static Row SweepOne(string rom, int frames, int ocPercent, string? shots)
    {
        var sw = Stopwatch.StartNew();
        var off = Open(rom, out string why);
        if (off == null) return new Row(rom, "?", why.StartsWith("no enhancements", StringComparison.Ordinal) ? "skip" : "loadfail", 0, 0, -1, true, "", "", 0, 0, 0, sw.Elapsed.TotalSeconds);
        var spr = Open(rom, out _)!;
        var oc = Open(rom, out _)!;
        ((IEnhancedCore)spr).Enhancements = new Enhancements(true, 0, false);
        ((IEnhancedCore)oc).Enhancements = new Enhancements(false, ocPercent, false);
        bool sprites = (((IEnhancedCore)off).Offered & EnhancementKinds.NoSpriteLimit) != 0;
        var offPics = new uint[frames];
        var ocPics = new uint[frames];
        int spriteFrames = 0, maxDiff = 0, maxFrame = -1, offLag = 0, ocLag = 0;
        bool stateEqual = true;
        uint[]? bestOff = null, bestOn = null;
        int bw = 0, bh = 0;
        string status = "ok";
        try
        {
            for (int f = 0; f < frames; f++)
            {
                uint b = Script(off, f);
                off.SetPortButtons(0, b); off.RunFrame(); while (off.ReadSamples(Drain) > 0) { }
                oc.SetPortButtons(0, b); oc.RunFrame(); while (oc.ReadSamples(Drain) > 0) { }
                offPics[f] = PictureHash(off);
                ocPics[f] = PictureHash(oc);
                if (f >= 300) { if (off.LagFrame) offLag++; if (oc.LagFrame) ocLag++; } // past the boot
                if (!sprites) continue;
                spr.SetPortButtons(0, b); spr.RunFrame(); while (spr.ReadSamples(Drain) > 0) { }
                if (stateEqual && spr.StateHash() != off.StateHash()) stateEqual = false;
                if (PictureHash(spr) == offPics[f]) continue;
                spriteFrames++;
                int n = Math.Min(off.FrameWidth * off.FrameHeight, spr.FrameWidth * spr.FrameHeight), px = 0;
                for (int i = 0; i < n; i++) if (off.FrameBuffer[i] != spr.FrameBuffer[i]) px++;
                if (px > maxDiff)
                {
                    maxDiff = px; maxFrame = f;
                    if (shots != null && off.FrameWidth == spr.FrameWidth && off.FrameHeight == spr.FrameHeight)
                    {
                        bw = off.FrameWidth; bh = off.FrameHeight;
                        bestOff = off.FrameBuffer.AsSpan(0, bw * bh).ToArray();
                        bestOn = spr.FrameBuffer.AsSpan(0, bw * bh).ToArray();
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            status = "exception";
            Console.WriteLine($"  {Path.GetFileName(rom)}: {ex.GetType().Name}: {ex.Message}");
        }
        string offEnd = status == "ok" ? EndOf(offPics, off.FrameBuffer, off.FrameWidth * off.FrameHeight) : "";
        string ocEnd = status == "ok" ? EndOf(ocPics, oc.FrameBuffer, oc.FrameWidth * oc.FrameHeight) : "";
        if (shots != null && bestOff != null && bestOn != null)
        {
            var pair = new uint[bw * 2 * bh];
            for (int y = 0; y < bh; y++)
            {
                Array.Copy(bestOff, y * bw, pair, y * bw * 2, bw);
                Array.Copy(bestOn, y * bw, pair, y * bw * 2 + bw, bw);
            }
            PngWriter.Save(Path.Combine(shots, Path.GetFileNameWithoutExtension(rom) + $" f{maxFrame}.png"), pair, bw * 2, bh);
        }
        if (shots != null && ocEnd != offEnd && status == "ok")
            PngWriter.Save(Path.Combine(shots, Path.GetFileNameWithoutExtension(rom) + " oc.png"), oc.FrameBuffer.AsSpan(0, oc.FrameWidth * oc.FrameHeight), oc.FrameWidth, oc.FrameHeight);
        long given = oc switch
        {
            SmsCore.Sms s => s.OverclockCycles, MdCore.Md m => m.OverclockCycles, PceCore.Pce p => p.OverclockCycles,
            GbCore.GameBoy g => g.OverclockCycles, SnesCore.Snes s => s.OverclockClocks, GbaCore.Gba g => g.OverclockCycles,
            MsxCore.Msx m => m.OverclockCycles, AtariCore.Atari8 m => m.OverclockCycles, _ => 0,
        };
        return new Row(rom, off.SystemName(), status, spriteFrames, maxDiff, maxFrame, stateEqual, offEnd, ocEnd, given, offLag, ocLag, sw.Elapsed.TotalSeconds);
    }
}
