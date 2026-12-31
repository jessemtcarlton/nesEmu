using System.IO.Compression;
using System.Text;
using MdCore;
using NesCore;
using NesCore.Media;
using SnesCore;

// statecompat                  : the save-state format across builds, on a small generated ROM: states written by earlier
//                                builds (fixtures/States, made with the cores of those commits; fixtures/States/cbm: C64 and
//                                VIC-20 states, see CbmStatePrg), changed layouts, damaged files.
// statecompat --makerom <file> : writes that ROM (to make fixtures with another build).
// statecompat --makesnesroms <dir> : writes the Super NES chip games of the fixtures in fixtures/States/snes/chips (one
//                                .sfc per chip, the MSU-1 game's files beside it), to make those fixtures with another build.
// statecompat --makegwrom <file> : writes the Game & Watch fixtures' program (fixtures/States/gameandwatch: a state of it at
//                                frame 100, made by an earlier build's GwCore).
// statecompat --makegbrom <file> : writes the Game Boy fixtures' program (fixtures/States/gb: states of it at frame 100 on a DMG
//                                and a Color, made by an earlier build's GbCore).
// statecompat --earlier <dir> [--build <name>] [--write <dir>] [--ps1disc <cue>] [--only <scenario>] : the PC Engine (HuCard,
//                                SuperGrafx, CD), C64 (program, disk, tape, cartridge) and, with PS1_BIOS and a disc, PlayStation
//                                states of the earlier build whose cores are in <dir> load here and run on the same frames as that
//                                build (StateCompatTest.Cores.cs); --write keeps the shareable ones as fixtures/States/cores.
// statecompat --check <dir> <rom>... : states made by earlier builds from real ROMs: <dir>/<build>/rom<n>.ss at frame 600, with
//                                the RAM (.ram) and picture (.fb) that build had 60 frames later.
static partial class StateCompatTest
{
    static int _fail, _pass;
    static void Check(string name, bool ok, string info = "")
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name} {info}");
    }

    /// <summary>NROM: every NMI counts frames in $10/$11, scrolls by the count, fills a page of RAM from it and plays a tone.</summary>
    public static byte[] MakeRom()
    {
        var rom = new byte[16 + 0x4000 + 0x2000];
        new byte[] { 0x4E, 0x45, 0x53, 0x1A, 1, 1, 1, 0 }.CopyTo(rom, 0);
        byte[] reset =
        [
            0x78, 0xD8, 0xA2, 0xFF, 0x9A,                   // SEI, CLD, LDX #$FF, TXS
            0x2C, 0x02, 0x20, 0x10, 0xFB, 0x2C, 0x02, 0x20, 0x10, 0xFB, // two vblanks
            0xA9, 0x3F, 0x8D, 0x06, 0x20, 0xA9, 0x00, 0x8D, 0x06, 0x20, // palette address
            0xA2, 0x00, 0x8A, 0x8D, 0x07, 0x20, 0xE8, 0xE0, 0x20, 0xD0, 0xF7, // 32 colours 0..31
            0xA9, 0x20, 0x8D, 0x06, 0x20, 0xA9, 0x00, 0x8D, 0x06, 0x20, // name table
            0xA2, 0x00, 0x8A, 0x8D, 0x07, 0x20, 0x8D, 0x07, 0x20, 0x8D, 0x07, 0x20, 0x8D, 0x07, 0x20, 0xE8, 0xD0, 0xF0,
            0xA9, 0x0F, 0x8D, 0x15, 0x40, 0xA9, 0xBF, 0x8D, 0x00, 0x40, 0xA9, 0x08, 0x8D, 0x03, 0x40, // pulse 1 on
            0xA9, 0x1E, 0x8D, 0x01, 0x20, 0xA9, 0x80, 0x8D, 0x00, 0x20, // rendering + NMI on
        ];
        reset.CopyTo(rom, 16);
        int p = 16 + reset.Length;
        ushort loop = (ushort)(0xC000 + reset.Length);
        new byte[] { 0x4C, (byte)loop, (byte)(loop >> 8) }.CopyTo(rom, p);
        byte[] nmi =
        [
            0xE6, 0x10, 0xD0, 0x02, 0xE6, 0x11,             // INC $10 / $11
            0xA5, 0x10, 0x8D, 0x05, 0x20, 0x8D, 0x05, 0x20, // scroll
            0x8D, 0x02, 0x40,                               // tone
            0xA6, 0x10, 0x9D, 0x00, 0x03, 0x9D, 0x00, 0x02, // LDX $10, STA $0300,X, STA $0200,X
            0xA9, 0x00, 0x8D, 0x03, 0x20, 0xA9, 0x02, 0x8D, 0x14, 0x40, // sprites
            0x40,
        ];
        nmi.CopyTo(rom, 16 + 0x100);
        new byte[] { 0x00, 0xC1, 0x00, 0xC0, 0x00, 0xC0 }.CopyTo(rom, 16 + 0x3FFA);
        for (int i = 0; i < 0x2000; i++) rom[16 + 0x4000 + i] = (byte)(i * 37 ^ i >> 4);
        return rom;
    }

    static Nes New(int frames = 0)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, MakeRom(), "statecompat.nes"));
        for (int i = 0; i < frames; i++) nes.RunFrame();
        return nes;
    }

    static int Count(Nes n) => n.Ram[0x10] | n.Ram[0x11] << 8;
    static bool SamePicture(Nes a, Nes b) => a.Ppu.FrameBuffer.AsSpan().SequenceEqual(b.Ppu.FrameBuffer);
    static string? Error(Action a) { try { a(); return null; } catch (InvalidDataException e) { return e.Message; } }

    /// <summary>Unpacks a version 2 state, changes its body and packs it again.</summary>
    static byte[] Edit(byte[] state, Func<byte[], byte[]> change)
    {
        var z = new MemoryStream();
        using (var b = new BrotliStream(new MemoryStream(state, 20, state.Length - 20), CompressionMode.Decompress)) b.CopyTo(z);
        var body = change(z.ToArray());
        var o = new MemoryStream();
        o.Write(state, 0, 16); o.Write(BitConverter.GetBytes(body.Length));
        using (var b = new BrotliStream(o, CompressionLevel.Fastest, true)) b.Write(body);
        return o.ToArray();
    }

    /// <summary>Replaces a string in the layout table (same length, so nothing moves).</summary>
    static byte[] Rename(byte[] body, string from, string to)
    {
        byte[] f = [(byte)from.Length, .. Encoding.UTF8.GetBytes(from)], t = [(byte)to.Length, .. Encoding.UTF8.GetBytes(to)];
        if (f.Length != t.Length) throw new ArgumentException("length");
        int at = body.AsSpan().IndexOf(f);
        if (at < 0) throw new InvalidOperationException("layout table has no " + from);
        body = (byte[])body.Clone(); t.CopyTo(body, at);
        return body;
    }

    public static int Run(string[] a)
    {
        if (a.Length > 2 && a[1] == "--makerom") { File.WriteAllBytes(a[2], MakeRom()); return 0; }
        if (a.Length > 2 && a[1] == "--makegwrom") { File.WriteAllBytes(a[2], MakeGwRom()); return 0; }
        if (a.Length > 2 && a[1] == "--makegbrom") { File.WriteAllBytes(a[2], MakeGbRom()); return 0; }
        if (a.Length > 2 && a[1] == "--makesnesroms") return MakeSnesRoms(a[2]);
        if (a.Length > 3 && a[1] == "--check") return CheckReal(a[2], a[3..]);
        if (a.Length > 2 && a[1] == "--earlier") return CheckEarlier(a);
        _fail = _pass = 0;

        // round trip
        var n = New(600);
        var st = n.SaveState();
        var m = New(5);
        m.LoadState(st);
        Check("same build: save again gives the same state", m.SaveState().AsSpan().SequenceEqual(st), $"({st.Length} bytes)");
        for (int i = 0; i < 60; i++) { n.RunFrame(); m.RunFrame(); }
        Check("same build: runs on identically", SamePicture(n, m) && n.Ram.AsSpan().SequenceEqual(m.Ram) && n.CycleCount == m.CycleCount);

        // states of earlier builds: same counter as the state, and once running, the same picture as here
        string dir = FixtureDir();
        var files = Directory.GetFiles(dir, "*.ss");
        Check("fixtures found", files.Length > 0, dir);
        foreach (var f in files)
        {
            var x = New(37);
            // an old state has no rewind-history section: the host's split hands the whole file to the core (NesCore.StateHistoryChunk)
            var whole = File.ReadAllBytes(f);
            StateHistoryChunk.Split(whole, out var split, out var hist, out int ver);
            Check("state of build " + Path.GetFileNameWithoutExtension(f) + ": no history section", ReferenceEquals(split, whole) && hist == null && ver == 0);
            string? err = Error(() => x.LoadState(split));
            if (err != null) { Check("state of build " + Path.GetFileNameWithoutExtension(f), false, err); continue; }
            int c = Count(x);
            for (int i = 0; i < 60; i++) x.RunFrame();
            var y = New(0);
            while (Count(y) != Count(x)) y.RunFrame();
            Check("state of build " + Path.GetFileNameWithoutExtension(f), c > 500 && Count(x) == c + 60 && SamePicture(x, y) && x.Ram.AsSpan(0, 0x100).SequenceEqual(y.Ram.AsSpan(0, 0x100)),
                $"(frame counter {c} -> {Count(x)})");
        }

        // C64 and VIC-20 states of earlier builds (fixtures/States/cbm/<build>-c64.ss / -vic20.ss, written by those builds'
        // CommodoreCore with the built-in firmware: CbmStatePrg put in memory and RUN, saved at frame 300): they load into a machine
        // with the same program, and the BASIC loop runs on through this build's firmware (the stub addresses in the state's RAM
        // vectors and stack still lead to the same routines): the jiffy clock goes on, the loop copies it and prints
        var cbm = Path.Combine(dir, "cbm");
        var cbmFiles = Directory.Exists(cbm) ? Directory.GetFiles(cbm, "*.ss") : [];
        Check("C64 / VIC-20 fixtures found", cbmFiles.Length >= 2, cbm);
        foreach (var f in cbmFiles)
        {
            bool c64 = f.EndsWith("-c64.ss", StringComparison.Ordinal);
            CommodoreCore.CbmMachine cm = c64 ? new CommodoreCore.C64(false) : new CommodoreCore.Vic20(false);
            cm.SampleRate = 44100;
            cm.FirmwareChoice = CommodoreCore.CbmFirmwareChoice.BuiltIn;
            cm.Load("statecompat.prg", CbmStatePrg(c64 ? 0x0801 : 0x1001));
            string? err = Error(() => cm.LoadState(File.ReadAllBytes(f)));
            if (err != null) { Check("state of build " + Path.GetFileNameWithoutExtension(f), false, err); continue; }
            int j0 = cm.Ram[162];
            var buf = new float[8192];
            for (int i = 0; i < 60; i++) { cm.RunFrame(); while (cm.ReadSamples(buf) > 0) { } }
            int j1 = cm.Ram[162], ran = (j1 - j0 + 256) % 256, behind = (j1 - cm.Ram[830] + 256) % 256;
            Check("state of build " + Path.GetFileNameWithoutExtension(f), !cm.Cpu.Jammed && ran is >= 55 and <= 65 && behind <= 3 && CbmTest.Screen(cm).Contains("XXXX", StringComparison.Ordinal),
                $"(jiffy {j0} -> {j1}, 830 = {cm.Ram[830]}, PC ${cm.Cpu.PC:X4})");
        }

        // another layout: a field this build does not know, and one the state does not have
        st = New(600).SaveState();
        var pw = New(0);
        var renamed = Edit(st, b => Rename(b, "PpuOffset", "Unknown_1"));
        m = New(5); m.PpuOffset = 3; int cyc = (int)m.CycleCount;
        m.LoadState(renamed);
        Check("unknown field skipped, the rest loads", Count(m) == Count(New(600)) && m.CycleCount != cyc);
        var gone = Edit(st, b => Rename(b, "_oamDmaPage", "_oamDmaPagX"));
        m = New(300);
        Check("missing field: loads", Error(() => m.LoadState(gone)) == null);
        for (int i = 0; i < 30; i++) m.RunFrame();
        var want = New(630);
        Check("missing field: runs on", Count(m) == Count(want) && SamePicture(m, want));
        // number types: $0010 read as a double array would not fit, so use a same-size change (int -> uint)
        int lag = New(600).LagCount;
        m = New(5);
        m.LoadState(Edit(st, b => ChangeKind(b, "LagCount", "p9", "p10")));
        Check("changed number type is converted", m.LagCount == lag, $"({m.LagCount})");

        // refused states leave the game alone
        m = New(50);
        var before = m.SaveState();
        void Refuse(string what, byte[] bad, string msg)
        {
            string? e = Error(() => m.LoadState(bad));
            Check("refused, game unchanged: " + what, e != null && e.Contains(msg) && m.SaveState().AsSpan().SequenceEqual(before), $"({e ?? "loaded"})");
        }
        Refuse("truncated", st[..(st.Length / 2)], "truncated or corrupt");
        Refuse("shortened body", Edit(st, b => b[..^100]), "truncated or corrupt");
        Refuse("extra data", Edit(st, b => [.. b, 1, 2, 3]), "truncated or corrupt");
        Refuse("class no longer fits", Edit(st, b => Rename(b, "NesCore.Apu", "NesCore.Xyz")), "does not fit");
        var newer = (byte[])st.Clone(); newer[4] = 3;
        Refuse("newer version", newer, "newer version");
        var other = (byte[])st.Clone(); other[8] ^= 1;
        Refuse("another ROM", other, "different ROM");
        var old = File.ReadAllBytes(files[0]); old[12] ^= 1;
        Refuse("unknown version 1 build", old, "incompatible");
        var rnd = new Random(1); int odd = 0, loaded = 0;
        for (int i = 0; i < 300; i++)
        {
            var bad = Edit(st, b => { b = (byte[])b.Clone(); for (int k = 0; k < 4; k++) b[rnd.Next(i < 150 ? 20000 : b.Length) % b.Length] ^= (byte)(1 << rnd.Next(8)); return b; });
            try { m.LoadState(bad); loaded++; m.LoadState(before); }
            catch (InvalidDataException) { if (!m.SaveState().AsSpan().SequenceEqual(before)) odd++; }
            catch (Exception e) { odd++; if (odd < 4) Console.WriteLine("      " + e.GetType().Name + ": " + e.Message); }
        }
        Check("300 damaged states: refused cleanly or loaded", odd == 0, $"({loaded} loaded, {300 - loaded - odd} refused, {odd} wrong)");

        SegaCdStates(FixtureDir());
        SnesStates(FixtureDir());
        SnesNamedStates(FixtureDir());
        GwStates(FixtureDir());
        GbStates(FixtureDir()); // StateCompatTest.Gb.cs
        CoreFixtures(FixtureDir());
        CoreNamedStates();

        Console.WriteLine($"statecompat: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>The C64 / VIC-20 fixtures' program at its start of BASIC: 10 POKE 830,PEEK(162):PRINT "X";:GOTO 10.</summary>
    internal static byte[] CbmStatePrg(int start)
    {
        byte[] code = [0x97, 0x20, .. "830"u8, 0x2C, 0xC2, 0x28, .. "162"u8, 0x29, 0x3A, 0x99, 0x20, 0x22, 0x58, 0x22, 0x3B, 0x3A, 0x89, 0x20, .. "10"u8];
        int next = start + 4 + code.Length + 1;
        return [(byte)start, (byte)(start >> 8), (byte)next, (byte)(next >> 8), 10, 0, .. code, 0, 0, 0];
    }

    /// <summary>A Sega CD state from the build before the drive, decoder and 1M-mode swap changes (fixtures/States/segacd, made
    /// mid-read, with the test disc, by that build's NesTest) is refused with a message and the console is left as it was; a
    /// state of this build loads and runs on the same frames.</summary>
    static void SegaCdStates(string fixtures)
    {
        string dir = Path.Combine(fixtures, "segacd");
        if (!Directory.Exists(dir))
        {
            Check("Sega CD fixtures found", false, dir);
            return;
        }
        var files = Directory.GetFiles(dir, "*.ss");
        Check("Sega CD fixtures found", files.Length > 0, dir);
        string work = Path.Combine(Path.GetTempPath(), "brstatecompat-" + Environment.ProcessId);
        Directory.CreateDirectory(work);
        try
        {
            SegaCdTestDisc.WriteDisc(work);
            string cue = Path.Combine(work, "BRTEST.cue");
            foreach (var f in files)
            {
                using var disc = CdImage.Open(cue);
                var md = new Md { DiscardOutput = true, SampleRate = 48000, McdBiosOverride = McdBios.BuiltIn };
                md.LoadDisc(disc, cue);
                for (int i = 0; i < 200; i++) md.RunFrame();
                var before = md.SaveState();
                string? err = Error(() => md.LoadState(File.ReadAllBytes(f)));
                Check("Sega CD state of an earlier build is refused, game unchanged: " + Path.GetFileNameWithoutExtension(f),
                    err != null && err.Contains("earlier build") && md.SaveState().AsSpan().SequenceEqual(before), $"({err ?? "loaded"})");
                md.CloseDiscs();
            }
            using (var disc = CdImage.Open(cue))
            {
                var a = new Md { DiscardOutput = true, SampleRate = 48000, McdBiosOverride = McdBios.BuiltIn };
                a.LoadDisc(disc, cue);
                for (int i = 0; i < 200; i++) a.RunFrame();
                var st = a.SaveState();
                var b = new Md { DiscardOutput = true, SampleRate = 48000, McdBiosOverride = McdBios.BuiltIn };
                b.LoadDisc(CdImage.Open(cue), cue);
                b.LoadState(st);
                for (int i = 0; i < 30; i++) { a.RunFrame(); b.RunFrame(); }
                Check("Sega CD: a state of this build runs on the same frames", a.StateHash() == b.StateHash());
                a.CloseDiscs(); b.CloseDiscs();
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Super NES states of earlier builds (fixtures/States/snes: rom.sfc, the state at frame 600 as <c>&lt;build&gt;.ss</c>,
    /// and the StateHash that build had 60 frames after it in <c>&lt;build&gt;.txt</c>): caff61c's (version 1, before the MSU-1 chip)
    /// and one of the named format; in v1, one of each layout the core reads version 1 states with. Each loads and runs on the same frames; into a game with MSU-1 files it loads too, with the
    /// chip at its power-on state (the states have no chip section). Where this build runs the ROM differently from the build
    /// that made the state (the auto-joypad, port and NMI timing fixes after Aero the Acro-Bat's hang changed caff61c's frames 600
    /// to 660; the same ROM run from power on differs as much), <c>&lt;build&gt;.loaded.txt</c> holds the StateHash that build had right after
    /// loading the state, and that is compared instead, with the 60 frames run on.</summary>
    static void SnesStates(string fixtures)
    {
        string dir = Path.Combine(fixtures, "snes");
        if (!Directory.Exists(dir))
        {
            Check("Super NES fixtures found", false, dir);
            return;
        }
        byte[] rom = File.ReadAllBytes(Path.Combine(dir, "rom.sfc"));
        // the top folder's fixtures, and v1: a state of each layout of src/SnesCore/Resources/state-layouts.txt.gz, made by the
        // build that layout is named by (scripts/snes-state-layouts.sh)
        string v1 = Path.Combine(dir, "v1");
        var files = Directory.GetFiles(dir, "*.ss").Concat(Directory.Exists(v1) ? Directory.GetFiles(v1, "*.ss") : []).ToArray();
        Check("Super NES fixtures found", files.Length > 0, dir);
        foreach (var f in files)
        {
            string name = Path.GetFileNameWithoutExtension(f), at = Path.GetDirectoryName(f)!;
            string want = File.ReadAllText(Path.Combine(at, name + ".txt")).Trim();
            string loadedFile = Path.Combine(at, name + ".loaded.txt");
            string? atLoad = File.Exists(loadedFile) ? File.ReadAllText(loadedFile).Trim() : null;
            var x = new Snes();
            x.Load(rom);
            string? err = Error(() => x.LoadState(File.ReadAllBytes(f)));
            string loaded = "0x" + x.StateHash().ToString("X8");
            for (int i = 0; i < 60; i++) x.RunFrame();
            string hash = "0x" + x.StateHash().ToString("X8");
            if (atLoad == null)
                Check("Super NES state of build " + name + " loads and runs on the same frames", err == null && x.Msu == null && hash == want, $"({err ?? hash}, build had {want})");
            else
                Check("Super NES state of build " + name + " loads with the values that build had, and runs on", err == null && x.Msu == null && loaded == atLoad,
                    $"({err ?? loaded}, build had {atLoad}; 60 frames on {hash}, that build {want})");

            string work = Path.Combine(Path.GetTempPath(), "brsnesfix-" + Environment.ProcessId);
            Directory.CreateDirectory(work);
            try
            {
                File.WriteAllBytes(Path.Combine(work, "fix.sfc"), rom);
                File.WriteAllBytes(Path.Combine(work, "fix.msu"), new byte[16]);
                var track = new byte[8 + 2000 * 4]; // a track of 2000 silent frames: it plays before the load
                "MSU1"u8.CopyTo(track);
                File.WriteAllBytes(Path.Combine(work, "fix-1.pcm"), track);
                var y = new Snes { MsuMedia = SnesMsuMedia.ForFile(Path.Combine(work, "fix.sfc")) };
                y.Load(rom);
                y.Msu!.Write(4, 1); y.Msu.Write(5, 0);
                for (int i = 0; i < 4; i++) y.RunFrame();
                y.Msu.Write(7, 0x01);
                bool playing = y.Msu.PlayBit && y.Msu.TrackOpen && y.Msu.SelectedTrack == 1;
                Check("Super NES state of build " + name + ": track 1 plays before the load (the state must reset it)", playing);
                string? err2 = Error(() => y.LoadState(File.ReadAllBytes(f)));
                Check("Super NES state of build " + name + " loads into a game with MSU-1 files (the chip reset: no play, track 0)",
                    err2 == null && y.Msu != null && !y.Msu.PlayBit && y.Msu.SelectedTrack == 0, $"({err2 ?? "loaded"})");
                y.CloseMsu();
            }
            finally
            {
                try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>A small SM510 program: lights every segment of both display files, then counts in Acc forever (Sharp's SM510
    /// encodings along the page counter's steps; no LB, whose reading changed).</summary>
    public static byte[] MakeGwRom()
    {
        var rom = new byte[GwCore.Gw.Sm510RomSize];
        const int page = (3 * 16) + 7;
        int pl = 0;
        void B(params int[] bytes) { foreach (int v in bytes) { rom[(page * 64) + pl] = (byte)v; pl = GwCore.GwCpu.NextStep(pl); } }
        foreach (int file in new[] { 0x60, 0x70 })
        {
            B(0x5F, file);
            int fill = pl;
            B(0x2F, 0x14, 0x80 | fill);   // LAX F, EXCI (skips at F), T back
        }
        int loop = pl;
        B(0x31, 0x80 | loop, 0x80 | loop);   // ADX 1, T back (and once more after the carry's skip)
        return rom;
    }

    /// <summary>Game &amp; Watch states made by earlier builds (fixtures/States/gameandwatch/&lt;commit&gt;.ss, the program above at
    /// frame 100) load, and run on as this build's own run from power on.</summary>
    static void GwStates(string fixtures)
    {
        string dir = Path.Combine(fixtures, "gameandwatch");
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.ss") : [];
        Check("Game & Watch fixtures found", files.Length > 0, dir);
        var rom = MakeGwRom();
        var own = new GwCore.Gw { DiscardAudio = true };
        own.Load(rom);
        for (int i = 0; i < 130; i++) own.RunFrame();
        foreach (var f in files)
        {
            var gw = new GwCore.Gw { DiscardAudio = true };
            gw.Load(rom);
            string? err = Error(() => gw.LoadState(File.ReadAllBytes(f)));
            for (int i = 0; err == null && i < 30; i++) gw.RunFrame();
            Check("Game & Watch state of an earlier build loads and runs on as here: " + Path.GetFileNameWithoutExtension(f),
                err == null && gw.StateHash() == own.StateHash(), $"({err ?? "loaded"})");
        }
    }

    /// <summary>Changes the type of one field in the layout table (and the length of the string, so the table is rebuilt around it).</summary>
    static byte[] ChangeKind(byte[] body, string field, string from, string to)
    {
        byte[] f = [(byte)field.Length, .. Encoding.UTF8.GetBytes(field), (byte)from.Length, .. Encoding.UTF8.GetBytes(from)];
        byte[] t = [(byte)field.Length, .. Encoding.UTF8.GetBytes(field), (byte)to.Length, .. Encoding.UTF8.GetBytes(to)];
        int at = body.AsSpan().IndexOf(f);
        if (at < 0) throw new InvalidOperationException("layout table has no " + field + " " + from);
        return [.. body[..at], .. t, .. body[(at + f.Length)..]];
    }

    static string FixtureDir()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            {
                var p = Path.Combine(d.FullName, "tools", "NesTest", "fixtures", "States");
                if (Directory.Exists(p)) return p;
            }
        throw new DirectoryNotFoundException("tools/NesTest/fixtures/States");
    }

    static int CheckReal(string dir, string[] roms)
    {
        int bad = 0, total = 0, sameRam = 0, samePic = 0;
        foreach (var build in Directory.GetDirectories(dir).OrderBy(Directory.GetLastWriteTimeUtc))
        {
            var line = new StringBuilder();
            for (int i = 0; i < roms.Length; i++)
            {
                string f = Path.Combine(build, $"rom{i}.ss");
                if (!File.Exists(f)) { line.Append("  -"); continue; }
                total++;
                var nes = new Nes();
                nes.LoadCartridge(Cartridge.Load(nes, roms[i]));
                for (int k = 0; k < 20; k++) nes.RunFrame();
                try { nes.LoadState(File.ReadAllBytes(f)); }
                catch (Exception e) { bad++; line.Append($"  rom{i}: {e.Message}"); continue; }
                for (int k = 600; k < 660; k++) { nes.Pads[0].Buttons = (byte)(k % 97 < 5 ? 0x08 : 0); nes.RunFrame(); }
                var ram = File.ReadAllBytes(Path.ChangeExtension(f, ".ram")); var fb = File.ReadAllBytes(Path.ChangeExtension(f, ".fb"));
                int dr = 0, dp = 0;
                for (int k = 0; k < ram.Length; k++) if (ram[k] != nes.Ram[k]) dr++;
                var px = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(fb);
                for (int k = 0; k < px.Length; k++) if (px[k] != nes.Ppu.FrameBuffer[k]) dp++;
                if (dr == 0) sameRam++;
                if (dp == 0) samePic++;
                line.Append(dr == 0 && dp == 0 ? "  =" : $"  [{dr} ram, {dp} px]");
            }
            Console.WriteLine($"{Path.GetFileName(build)}{line}");
        }
        Console.WriteLine($"statecompat: {total} states, {bad} refused; 60 frames later {sameRam} with the old build's RAM, {samePic} with its picture");
        return bad == 0 ? 0 : 1;
    }
}
