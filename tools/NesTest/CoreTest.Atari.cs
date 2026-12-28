using AtariCore;
using BeamRacer.Sdk;
using NesCore.Systems;

/// <summary>
/// coretest on the Atari consoles, through the platform registry like the apps: the 2600 runs bars2600 (a test program of ours,
/// tools/NesTest/fixtures/atari/bars2600.s, assembled here): picture, frame shape and rate, the joystick, the console switches,
/// sound, collisions, bank switching schemes on made-up images, states, and the shared checks (determinism, rewind, run-ahead,
/// rollback netplay, movies).
/// </summary>
static partial class CoreTest
{
    /// <summary>The Atari platforms, registered once (the registry is process-wide).</summary>
    internal static PlatformEntry AtariEntry(string id)
    {
        if (Platforms.Find(id) is { } e) return e;
        foreach (var p in new AtariPlugin().Initialize(null!)) Platforms.Register(p, new AtariPlugin().Info, null);
        return Platforms.Find(id) ?? throw new InvalidOperationException("no platform " + id);
    }

    internal static byte[] Bars2600() => new Asm6502().Assemble(Path.Combine("tools", "NesTest", "fixtures", "atari", "bars2600.s"), 0xF000, 0x1000);

    static PluginConsoleCore Make2600(byte[] rom, string name = "bars2600.a26", ISettingsView? settings = null)
    {
        var entry = AtariEntry(Atari2600Platform.Id);
        var c = new PluginConsoleCore(entry) { SampleRate = 48000 };
        c.Load(rom, name, settings ?? PluginSettings.Defaults(entry), null, 48000);
        return c;
    }

    public static int RunAtari(string[] args)
    {
        if (args.Contains("--lines"))
        {
            var c = Make2600(Bars2600());
            var t = (Atari2600)c.Inner!;
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < 300; k++) { c.ApplyInput(GbScript(k)); c.RunFrame(); sb.Append(t.Tia.LastFrameLines).Append(k % 30 == 29 ? '\n' : ' '); }
            Console.WriteLine(sb);
            return 0;
        }
        // the assembled test programs are kept beside their sources for the app's selftest (BeamRacer.exe has no assembler)
        string fx = Path.Combine("tools", "NesTest", "fixtures", "atari");
        foreach (var (file, image) in new[] { ("bars2600.a26", Bars2600()), ("box7800.a78", Box7800()), ("box_lynx.lnx", BoxLynx()), ("box5200.a52", Box5200()), ("hello8.xex", Hello8()) })
        {
            string path = Path.Combine(fx, file);
            if (args.Contains("--write-fixtures")) File.WriteAllBytes(path, image);
            Check(File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(image), $"{file} matches its source (ataritest --write-fixtures)");
        }
        Atari2600Core();
        Atari7800Core();
        LynxCore();
        Atari5200Core();
        Atari8Core();
        Atari8Firmware();
        Atari8LargeDisk();
        Atari8Flux();
        Console.WriteLine(_fail == 0 ? "ataritest: all passed" : $"ataritest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void Atari2600Core()
    {
        const string sys = "2600";
        byte[] rom = Bars2600();
        var entry = AtariEntry(Atari2600Platform.Id);
        Check(RomFiles.Detect(rom, "bars2600.a26") == entry.System && entry.LibraryFolders.Contains("Atari - 2600"),
            $"{sys}: .a26 files are the 2600's, library folder \"Atari - 2600\"");

        var c = Make2600(rom);
        var a2600 = (Atari2600)c.Inner!;
        var audio = new float[16384];
        for (int k = 0; k < 120; k++) { c.ApplyInput(default); c.RunFrame(); c.ReadSamples(audio); }
        Check(c.FrameWidth == 320 && c.FrameHeight == 228 && a2600.Tia.LastFrameLines == 261 && Math.Abs(c.FrameRate - 3579545.0 / 228 / 261) < 1e-9,
            $"{sys}: 320x{c.FrameHeight} (160 pixels sent twice), {c.FrameRate:F3} fps from the program's 261-line frame");
        int colours = c.FrameBuffer.Take(c.FrameWidth * c.FrameHeight).Distinct().Count();
        Check(colours >= 8, $"{sys}: the colour bars show ({colours} colours)");

        var ram = c.FindMemory(MemoryKind.Achievements)!;
        int x0 = ram.Peek(1);
        var right = new InputFrame(); right[0] = 8; // Right
        for (int k = 0; k < 20; k++) { c.ApplyInput(right); c.RunFrame(); }
        int x1 = ram.Peek(1);
        Check(x0 == 76 && x1 == 96, $"{sys}: the joystick moves the box (x {x0} -> {x1})");
        var reset = new InputFrame(); reset[0] = 0x80; // the console's Reset switch
        c.ApplyInput(reset); c.RunFrame();
        Check(ram.Peek(1) == 76, $"{sys}: the Reset switch is read by the program");

        var fire = new InputFrame(); fire[0] = 16;
        c.ReadSamples(audio);
        float peak = 0; int n = 0;
        for (int k = 0; k < 30; k++)
        {
            c.ApplyInput(fire); c.RunFrame();
            int got;
            while ((got = c.ReadSamples(audio)) > 0) { n += got; for (int i = 0; i < got; i++) peak = Math.Max(peak, Math.Abs(audio[i])); }
        }
        Check(peak > 0.05f && n > 30 * 48000 / 60 * 9 / 10, $"{sys}: Fire sounds the tone ({n} samples, peak {peak:F2})");
        // collisions: the box (player 0) moved onto the ball's column sets CXP0FB bit 6, which the program keeps in $84
        var down = new InputFrame(); down[0] = 2;
        for (int k = 0; k < 40; k++) { c.ApplyInput(down); c.RunFrame(); }
        Console.WriteLine("      info: "+$"{sys}: collision latch $84 = {ram.Peek(4):X2}");

        // states
        var st = c.SaveState();
        uint h = c.StateHash();
        for (int k = 0; k < 30; k++) { c.ApplyInput(GbScript(k)); c.RunFrame(); }
        c.LoadState(st);
        Check(c.StateHash() == h, $"{sys}: state file round trip");
        var bad = (byte[])st.Clone(); bad[^7] ^= 0x5A;
        bool refused = false;
        try { c.LoadState(bad); } catch (InvalidDataException) { refused = true; }
        Check(c.StateHash() == h, $"{sys}: a damaged state {(refused ? "is refused" : "loads values in range")} and the console still matches");

        Bankswitching();
        Palettes();

        Func<IConsoleCore?> make = () => Make2600(rom);
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        // the 2600's frame rate follows the lines the game makes (261 here): both peers' consoles have seen a few frames before
        // the session starts, as in the app, where netplay starts on a running game
        GbNetplay(() => { var c = Make2600(rom); for (int k = 0; k < 12; k++) c.RunFrame(); return c; }, sys);
        GbMovies(make, sys);
    }

    /// <summary>Made-up cartridge images whose banks each hold their own number at every byte but the reset vector: the
    /// detection picks the scheme and the hot spots switch.</summary>
    static void Bankswitching()
    {
        foreach (var (size, hot, name) in new[] { (0x2000, 0x1FF8, "F8"), (0x4000, 0x1FF6, "F6"), (0x8000, 0x1FF4, "F4") })
        {
            int banks = size / 0x1000;
            var img = new byte[size];
            for (int b = 0; b < banks; b++)
            {
                img.AsSpan(b * 0x1000, 0x1000).Fill((byte)(0xA0 + b));
                // every bank: a reset vector to $F000 and an LDA $1FFx hot spot pattern
                img[b * 0x1000 + 0xFFC] = 0x00; img[b * 0x1000 + 0xFFD] = 0xF0;
            }
            var (scheme, sc) = Detect2600.Detect(img);
            var cart = Cart2600.Create(img, scheme, sc);
            cart.PowerOn();
            bool ok = cart.Scheme.ToString() == name;
            for (int b = 0; b < banks && ok; b++)
            {
                cart.Read(hot + b, 0);
                ok = cart.Read(0x1200, 0) == 0xA0 + b && cart.Read(0x1800, 0) == 0xA0 + b; // (above the Superchip RAM a constant fill suggests)
            }
            Check(ok, $"2600 cartridge: {name} detected from {size / 1024} KB and its {banks} banks switch");
        }
        // E0: four 1K slices, the last fixed to the image's last 1K
        var e0 = new byte[0x2000];
        for (int s = 0; s < 8; s++) e0.AsSpan(s * 0x400, 0x400).Fill((byte)s);
        var c0 = Cart2600.Create(e0, Scheme2600.E0, false);
        c0.PowerOn();
        c0.Read(0x1FE5, 0); c0.Read(0x1FEA, 0); c0.Read(0x1FF3, 0);
        Check(c0.Read(0x1000, 0) == 5 && c0.Read(0x1400, 0) == 2 && c0.Read(0x1800, 0) == 3 && c0.Read(0x1C00, 0) == 7, "2600 cartridge: E0 slices");
        // 3F: a write to $3F selects the lower 2K, the upper 2K is the last bank
        var t3f = new byte[0x2000];
        for (int s = 0; s < 4; s++) t3f.AsSpan(s * 0x800, 0x800).Fill((byte)(0x10 + s));
        var c3 = Cart2600.Create(t3f, Scheme2600.F3F, false);
        c3.PowerOn();
        c3.Access(0x3F, 2, true);
        Check(c3.Read(0x1000, 0) == 0x12 && c3.Read(0x1800, 0) == 0x13, "2600 cartridge: 3F (Tigervision) banks");
    }

    static void Palettes()
    {
        static double Luma(uint c) => 0.299 * (c >> 16 & 255) + 0.587 * (c >> 8 & 255) + 0.114 * (c & 255);
        bool ntsc = true;
        for (int hue = 0; hue < 16; hue++)
            for (int l = 2; l < 16; l += 2)
                ntsc &= Luma(AtariPalettes.Ntsc[hue * 16 + l]) > Luma(AtariPalettes.Ntsc[hue * 16 + l - 2]) - 3;
        Check(ntsc && AtariPalettes.Ntsc[0] == 0xFF000000 && AtariPalettes.Ntsc[14] == 0xFFFFFFFF && AtariPalettes.Ntsc[15] == 0xFFFFFFFF,
            "2600 palettes: NTSC grey ramp black to white, brightness rising with luminance in every hue");
        Check(AtariPalettes.Secam.Distinct().Count() == 8, "2600 palettes: SECAM has its 8 colours");
    }

    /// <summary>box7800 with an .a78 header (A78 version 3, 16 KB, no bank switching, joysticks, NTSC).</summary>
    internal static byte[] Box7800()
    {
        var rom = new Asm6502().Assemble(Path.Combine("tools", "NesTest", "fixtures", "atari", "box7800.s"), 0xC000, 0x4000);
        var img = new byte[128 + rom.Length];
        img[0] = 3;
        "ATARI7800"u8.CopyTo(img.AsSpan(1));
        "box7800 test"u8.CopyTo(img.AsSpan(17));
        img[49] = 0; img[50] = 0; img[51] = 0x40; img[52] = 0;
        img[55] = 1; img[56] = 1;
        "ACTUAL CART DATA STARTS HERE"u8.CopyTo(img.AsSpan(100));
        rom.CopyTo(img, 128);
        return img;
    }

    internal static byte[] Box5200() => new Asm6502().Assemble(Path.Combine("tools", "NesTest", "fixtures", "atari", "box5200.s"), 0xA000, 0x2000);

    static PluginConsoleCore Make5200(byte[] rom, string name = "box5200.a52")
    {
        var entry = AtariEntry(Atari5200Platform.Id);
        var c = new PluginConsoleCore(entry) { SampleRate = 48000 };
        c.Load(rom, name, PluginSettings.Defaults(entry), null, 48000);
        return c;
    }

    static void Atari5200Core()
    {
        const string sys = "5200";
        byte[] rom = Box5200();
        var entry = AtariEntry(Atari5200Platform.Id);
        Check(RomFiles.Detect(rom, "box5200.a52") == entry.System, $"{sys}: .a52 files are the 5200's");
        string hash = NesCore.Achievements.AchievementSession.GameHash(rom, entry.System);
        Check(hash.Length == 32, $"{sys}: RetroAchievements hash ({hash})");

        var c = Make5200(rom);
        var a = (Atari5200)c.Inner!;
        var audio = new float[16384];
        for (int k = 0; k < 60; k++) { c.ApplyInput(default); c.RunFrame(); c.ReadSamples(audio); }
        Check(c.FrameWidth == 320 && c.FrameHeight == 240 && Math.Abs(c.FrameRate - 59.92) < 0.02, $"{sys}: {c.FrameWidth}x{c.FrameHeight}, {c.FrameRate:F3} fps");
        var fb = c.FrameBuffer.Take(320 * 240).ToArray();
        uint box = AtariPalettes.Ntsc16[0x46], dliBg = AtariPalettes.Ntsc16[0x84], text = AtariPalettes.Ntsc16[0x1A];
        int boxPixels = fb.Count(p => p == box), dliPixels = fb.Count(p => p == dliBg), textPixels = fb.Count(p => p == text);
        Check(boxPixels == 16 * 8 * 2, $"{sys}: GTIA draws player 0 ({boxPixels} pixels)");
        Check(dliPixels > 320 * 100 && textPixels > 1000, $"{sys}: the DLI's background ({dliPixels} pixels) and the mode 7 title in the firmware's font ({textPixels} pixels)");
        Check(a.Ram[0x44] == 1, $"{sys}: one display list interrupt a frame ({a.Ram[0x44]})");
        Check(a.Ram[0x02] >= 59 && a.Ram[0x42] >= 59, $"{sys}: the firmware's VBI counts RTCLOK ({a.Ram[0x02]}) and runs the deferred VBI ({a.Ram[0x42]})");
        int x0 = a.Ram[0x40];
        var right = new InputFrame(); right[0] = 8;
        for (int k = 0; k < 10; k++) { c.ApplyInput(right); c.RunFrame(); }
        Check(x0 == 100 && a.Ram[0x40] is >= 108 and <= 110, $"{sys}: the analog stick moves the box ({x0} -> {a.Ram[0x40]})");
        var fire = new InputFrame(); fire[0] = 16;
        c.ReadSamples(audio);
        float peak = 0;
        for (int k = 0; k < 20; k++)
        {
            c.ApplyInput(fire); c.RunFrame();
            int got;
            while ((got = c.ReadSamples(audio)) > 0) for (int i = 0; i < got; i++) peak = Math.Max(peak, Math.Abs(audio[i]));
        }
        Check(peak > 0.03f, $"{sys}: the bottom button sounds POKEY (peak {peak:F2})");
        var one = new InputFrame(); one[1] = 2; // keypad 1
        for (int k = 0; k < 3; k++) { c.ApplyInput(one); c.RunFrame(); }
        Check(a.Ram[0x45] == 0x1E, $"{sys}: the keypad's 1 reaches the game's keyboard interrupt as KBCODE 1Eh ({a.Ram[0x45]:X2})");

        var st = c.SaveState();
        uint h = c.StateHash();
        for (int k = 0; k < 30; k++) { c.ApplyInput(GbScript(k)); c.RunFrame(); }
        c.LoadState(st);
        Check(c.StateHash() == h, $"{sys}: state file round trip");

        // cartridge layouts
        var two = new byte[0x4000];
        for (int i = 0; i < 0x4000; i += 16) { two[i] = 0x4C; int at = 0x6000 + i; two[i + 1] = (byte)at; two[i + 2] = (byte)(at >> 8); }
        two[0] = 0x11; two[0x2000] = 0x22;
        var cart = Cart5200.Create(two);
        Check(cart.Layout == Layout5200.TwoChip && cart.Read(0x4000) == 0x11 && cart.Read(0x6000) == 0x11 && cart.Read(0x8000) == 0x22 && cart.Read(0xA000) == 0x22,
            "5200 cartridge: a 16 KB image whose code runs at 6000h-9FFFh is two 8 KB chips");
        var one16 = new byte[0x4000];
        for (int i = 0; i < 0x4000; i += 16) { one16[i] = 0x4C; int at = 0x8000 + i; one16[i + 1] = (byte)at; one16[i + 2] = (byte)(at >> 8); }
        cart = Cart5200.Create(one16);
        Check(cart.Layout == Layout5200.Mirrored, "5200 cartridge: a 16 KB image whose code runs at 8000h-BFFFh is one chip");
        var bob = new byte[40 * 1024];
        for (int b = 0; b < 10; b++) bob.AsSpan(b * 0x1000, 0x1000).Fill((byte)b);
        cart = Cart5200.Create(bob);
        cart.Read(0x4FF8); cart.Read(0x5FF7);
        Check(cart.Layout == Layout5200.BountyBob && cart.Read(0x4000) == 4 && cart.Read(0x5000) == 7 && cart.Read(0xB000) == 1,
            "5200 cartridge: the 40 KB board's banks");
        var fw = Bios5200.Image;
        Check(fw.Length == 0x800 && fw[0x7FC] == (Bios5200.ColdStart & 0xFF) && fw[Bios5200.Exit - 0xF800] == 0x68,
            "5200 firmware: the built-in image's reset vector and exit routine");

        Func<IConsoleCore?> make = () => Make5200(rom);
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
    }

    static PluginConsoleCore Make7800(byte[] rom, string name = "box7800.a78")
    {
        var entry = AtariEntry(Atari7800Platform.Id);
        var c = new PluginConsoleCore(entry) { SampleRate = 48000 };
        c.Load(rom, name, PluginSettings.Defaults(entry), null, 48000);
        return c;
    }

    static void Atari7800Core()
    {
        const string sys = "7800";
        byte[] rom = Box7800();
        var entry = AtariEntry(Atari7800Platform.Id);
        Check(RomFiles.Detect(rom, "box7800.a78") == entry.System && RomFiles.Detect(rom, "renamed.rom") == entry.System,
            $"{sys}: .a78 files are the 7800's, also by the header under another name");
        Check(NesCore.NetplayContent.GameContent.PrefixLength(rom, entry.System) == 128 && NesCore.NetplayContent.GameContent.PrefixLength(rom.AsSpan(128).ToArray(), entry.System) == 0,
            $"{sys}: the .a78 header is left out of the content hash only when the file has one");
        string full = NesCore.Achievements.AchievementSession.GameHash(rom, entry.System), bare = NesCore.Achievements.AchievementSession.GameHash(rom[128..], entry.System);
        Check(full == bare && full.Length == 32, $"{sys}: the RetroAchievements hash skips the header ({full})");

        var c = Make7800(rom);
        var a = (Atari7800)c.Inner!;
        var audio = new float[16384];
        for (int k = 0; k < 60; k++) { c.ApplyInput(default); c.RunFrame(); c.ReadSamples(audio); }
        Check(c.FrameWidth == 320 && c.FrameHeight == 240 && Math.Abs(c.FrameRate - 59.96) < 0.02, $"{sys}: 320x{c.FrameHeight}, {c.FrameRate:F3} fps");
        var fb = c.FrameBuffer;
        int colours = fb.Take(320 * 240).Distinct().Count();
        uint box = AtariPalettes.Ntsc16[0x46], dliBg = AtariPalettes.Ntsc16[0x84];
        int boxPixels = fb.Take(320 * 240).Count(p => p == box), dliPixels = fb.Take(320 * 240).Count(p => p == dliBg);
        Check(boxPixels == 32 * 16 && dliPixels > 320 * 100, $"{sys}: MARIA draws the box ({boxPixels} pixels) and the DLI's background ({dliPixels} pixels, {colours} colours)");
        Check(a.Peek(0x44) == 1, $"{sys}: one display list interrupt a frame ({a.Peek(0x44)})");
        int x0 = a.Peek(0x40);
        var right = new InputFrame(); right[0] = 8;
        for (int k = 0; k < 10; k++) { c.ApplyInput(right); c.RunFrame(); }
        Check(x0 == 76 && a.Peek(0x40) == 86, $"{sys}: the joystick moves the box ({x0} -> {a.Peek(0x40)})");
        var fire = new InputFrame(); fire[0] = 16;
        c.ReadSamples(audio);
        float peak = 0;
        for (int k = 0; k < 20; k++)
        {
            c.ApplyInput(fire); c.RunFrame();
            int got;
            while ((got = c.ReadSamples(audio)) > 0) for (int i = 0; i < got; i++) peak = Math.Max(peak, Math.Abs(audio[i]));
        }
        Check(peak > 0.03f, $"{sys}: the button sounds the TIA (peak {peak:F2})");

        var st = c.SaveState();
        uint h = c.StateHash();
        for (int k = 0; k < 30; k++) { c.ApplyInput(GbScript(k)); c.RunFrame(); }
        c.LoadState(st);
        Check(c.StateHash() == h, $"{sys}: state file round trip");

        // bank switching: SuperGame 128 KB with each 16 KB bank filled with its number
        var sg = new byte[128 + 0x20000];
        sg[0] = 3; "ATARI7800"u8.CopyTo(sg.AsSpan(1)); sg[51] = 0x02; sg[54] = 0x02;
        for (int b = 0; b < 8; b++) sg.AsSpan(128 + b * 0x4000, 0x4000).Fill((byte)(0x50 + b));
        var cart = Cart7800.Create(sg);
        cart.PowerOn();
        cart.Write(0x8000, 3);
        Check(cart.Scheme == Scheme7800.SuperGame && cart.Read(0x8000, 0) == 0x53 && cart.Read(0xC000, 0) == 0x57, "7800 cartridge: SuperGame banks");

        Func<IConsoleCore?> make = () => Make7800(rom);
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
    }

    /// <summary>The Lynx test cartridge: a .lnx with 512-byte pages, a stand-in for the encrypted loader (one block, zeros: it
    /// is never run, since the built-in start-up reads the directory itself), the directory entry 256 bytes after it, and the
    /// program on page 1, loaded to 0200h.</summary>
    internal static byte[] BoxLynx()
    {
        var prog = new Asm6502().Assemble(Path.Combine("tools", "NesTest", "fixtures", "atari", "box_lynx.s"), 0x0200, 0x0400);
        var cart = new byte[256 * 512];
        cart[0] = 0xFF; // one 51-byte block; the directory's second entry is left empty, so the start-up runs the first file
        int entry = 1 + 51 + 256;
        cart[entry] = 1; cart[entry + 1] = 0; cart[entry + 2] = 0; cart[entry + 3] = 0;
        cart[entry + 4] = 0x00; cart[entry + 5] = 0x02; cart[entry + 6] = (byte)prog.Length; cart[entry + 7] = (byte)(prog.Length >> 8);
        prog.CopyTo(cart, 512);
        var img = new byte[LynxCart.HeaderSize + cart.Length];
        "LYNX"u8.CopyTo(img);
        img[4] = 0x00; img[5] = 0x02; // bank 0: 512-byte pages
        img[8] = 1;                   // version
        "box_lynx test"u8.CopyTo(img.AsSpan(10));
        "BeamRacer"u8.CopyTo(img.AsSpan(42));
        cart.CopyTo(img, LynxCart.HeaderSize);
        return img;
    }

    static PluginConsoleCore MakeLynx(byte[] rom, string name = "box_lynx.lnx")
    {
        var entry = AtariEntry(LynxPlatform.Id);
        var c = new PluginConsoleCore(entry) { SampleRate = 48000 };
        c.Load(rom, name, PluginSettings.Defaults(entry), null, 48000);
        return c;
    }

    static void LynxCore()
    {
        const string sys = "Lynx";
        byte[] rom = BoxLynx();
        var entry = AtariEntry(LynxPlatform.Id);
        byte[] bareImage = rom[LynxCart.HeaderSize..];
        Check(RomFiles.Detect(rom, "box_lynx.lnx") == entry.System, $"{sys}: .lnx files are the Lynx's");
        Check(RomFiles.Detect(rom, "renamed.rom") == entry.System, $"{sys}: a .lnx is the Lynx's by its header under another name");
        Check(RomFiles.Detect(bareImage, "game.lyx") == entry.System, $"{sys}: .lyx files (no header) are the Lynx's");
        Check(NesCore.NetplayContent.GameContent.PrefixLength(rom, entry.System) == 64 && NesCore.NetplayContent.GameContent.PrefixLength(bareImage, entry.System) == 0,
            $"{sys}: the .lnx header is left out of the content hash only when the file has one");
        string full = NesCore.Achievements.AchievementSession.GameHash(rom, entry.System), bare = NesCore.Achievements.AchievementSession.GameHash(bareImage, entry.System);
        Check(full == bare && full.Length == 32, $"{sys}: the RetroAchievements hash skips the header ({full})");

        var c = MakeLynx(rom);
        var l = (Lynx)c.Inner!;
        var audio = new float[16384];
        for (int k = 0; k < 30; k++) { c.ApplyInput(default); c.RunFrame(); c.ReadSamples(audio); }
        Check(c.FrameWidth == 160 && c.FrameHeight == 102 && Math.Abs(c.FrameRate - 59.9) < 0.1, $"{sys}: 160x102, {c.FrameRate:F2} fps");
        Check(l.Ram[0x20] == 0x00 && l.Ram[0x21] == 0x06 && l.Ram[0x22] == 0x1D && l.Ram[0x23] == 0x78,
            $"{sys}: Suzy multiplies $1234 x $0056 = $00061D78: ${l.Ram[0x20]:X2}{l.Ram[0x21]:X2}{l.Ram[0x22]:X2}{l.Ram[0x23]:X2}");
        var fb = c.FrameBuffer;
        uint pen3 = l.Mikey.Colour(3), pen1 = l.Mikey.Colour(1);
        int box = fb.Take(160 * 102).Count(p => p == pen3), back = fb.Take(160 * 102).Count(p => p == pen1);
        int firstBox = Array.FindIndex(fb, p => p == pen3);
        Check(box == 64 && back == 160 * 102 - 64 && firstBox == 30 * 160 + 40, $"{sys}: Suzy draws the 8 x 8 sprite at (40, 30) ({box} pixels, first at {firstBox}; {back} background)");
        Check(l.FrameCount == 30 && l.Ram[0x11] >= 28, $"{sys}: the program sees the frames ({l.Ram[0x11]})");
        var right = new InputFrame(); right[0] = 8;
        for (int k = 0; k < 10; k++) { c.ApplyInput(right); c.RunFrame(); }
        Check(l.Ram[0x10] == 50, $"{sys}: the pad moves the box ({l.Ram[0x10]})");
        var b = new InputFrame(); b[0] = 32;
        c.ReadSamples(audio);
        float peak = 0;
        for (int k = 0; k < 20; k++)
        {
            c.ApplyInput(b); c.RunFrame();
            int got;
            while ((got = c.ReadSamples(audio)) > 0) for (int i = 0; i < got; i++) peak = Math.Max(peak, Math.Abs(audio[i]));
        }
        Check(peak > 0.02f && l.Ram[0x24] >= 19, $"{sys}: B sounds audio channel 0 (peak {peak:F2}, {l.Ram[0x24]} frames)");

        var st = c.SaveState();
        uint h = c.StateHash();
        for (int k = 0; k < 30; k++) { c.ApplyInput(GbScript(k)); c.RunFrame(); }
        c.LoadState(st);
        Check(c.StateHash() == h, $"{sys}: state file round trip");

        // the built-in start-up finds the first file of every layout seen: 3 or 5 encrypted blocks
        var probe = new byte[0x20000];
        probe[0] = 0xFB;
        int e5 = 1 + 51 * 5 + 256;
        probe[e5] = 2; probe[e5 + 1] = 0x10; probe[e5 + 4] = 0x00; probe[e5 + 5] = 0x24; probe[e5 + 6] = 0x00; probe[e5 + 7] = 0x01;
        var lc = LynxCart.Create(probe, "test.lyx");
        Check(LynxBoot.Plan(lc) is { } plan5 && plan5.Files.Length == 1 && plan5.Files[0] == (2 * 512 + 0x10, 0x2400, 0x100) && plan5.Start == 0x2400,
            $"{sys}: the start-up reads the directory entry after a 5-block loader and, with no second entry, starts the first file");
        var p3 = new byte[0x20000];
        p3[0] = 0xFD;
        int e3 = 1 + 51 * 3 + 256;
        p3[e3] = 1; p3[e3 + 4] = 0x00; p3[e3 + 5] = 0x80; p3[e3 + 6] = 0x00; p3[e3 + 7] = 0x02;     // the title picture
        p3[e3 + 8] = 3; p3[e3 + 12] = 0x20; p3[e3 + 13] = 0xC0; p3[e3 + 14] = 0x77; p3[e3 + 15] = 0x02; // the program
        Check(LynxBoot.Plan(LynxCart.Create(p3, "test.lyx")) is { } plan3 && plan3.Files.Length == 2 && plan3.Start == 0xC020,
            $"{sys}: after a 3-block loader the start-up loads the title picture and the program, and starts the program");
        // rotation: a game held on its side gets a turned picture
        var rot = (byte[])rom.Clone(); rot[58] = 1;
        var cr = MakeLynx(rot, "turned.lnx");
        for (int k = 0; k < 5; k++) { cr.ApplyInput(default); cr.RunFrame(); }
        Check(cr.FrameWidth == 102 && cr.FrameHeight == 160, $"{sys}: the header's rotation turns the picture ({cr.FrameWidth}x{cr.FrameHeight})");

        Func<IConsoleCore?> make = () => MakeLynx(rom);
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
    }
}
