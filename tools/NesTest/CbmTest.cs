using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using CommodoreCore;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

/// <summary>
/// cbmtest: the VIC-20 and the C64 (CommodoreCore) with BeamRacer's own firmware: power-on to READY, typing (every key of the
/// matrix reaches the firmware, pasted text, shifted characters), BASIC (PRINT, a program, RUN, LIST, variables, strings, FOR /
/// NEXT, GOSUB, arrays), programs put in memory and RUN (.prg autostart), a cartridge's autostart, the tape and the disk LOAD,
/// determinism and save-state round trips. With --roms &lt;dir&gt;: the user's original ROM sets ([BIOS] zips), run black-box, reach
/// READY and take typed keys. Exit code 1 on any failure.
///   NesTest cbmtest [--roms X:\Emulators\Console] [--shots dir]
///   NesTest cbmshot &lt;file&gt; &lt;out.png&gt; [--frames N] [--original dir] [--type "text"]
/// </summary>
static partial class CbmTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + _fwTag + what); if (!ok) _fail++; }

    // the firmware the cartridge checks run on: the built-in (null), or the user's originals, where the same test cartridges give
    // the values the checks record as the originals' (cbmtest --roms). The originals' bytes are read through the CPU for a comparison
    // and never printed: the checks print counts and names, not values
    static CbmRoms? _fwC64, _fwVic;
    static string _fwTag = "";

    static C64 NewC64() { var m = new C64(); Use(m, _fwC64); return m; }
    static Vic20 NewVic20() { var m = new Vic20(); Use(m, _fwVic); return m; }
    static void Use(CbmMachine m, CbmRoms? roms)
    {
        m.SetOriginals(roms);
        m.FirmwareChoice = roms != null ? CbmFirmwareChoice.Original : CbmFirmwareChoice.BuiltIn;
    }

    public static int Run(string[] a)
    {
        string? roms = null, shots = null;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--roms") roms = a[++i];
            else if (a[i] == "--shots") shots = a[++i];
        }
        foreach (var kind in new[] { CbmKind.C64, CbmKind.Vic20 })
        {
            string n = kind == CbmKind.C64 ? "C64" : "VIC-20";
            Boot(kind, n, shots);
            Basic(kind, n);
            EveryKey(kind, n);
            Program(kind, n);
            States(kind, n);
        }
        Cartridge();
        UtilityCartridges();
        foreach (var kind in new[] { CbmKind.C64, CbmKind.Vic20 })
        {
            string n = kind == CbmKind.C64 ? "C64" : "VIC-20";
            BiosRefusals(kind, n);
            OpenRewind(kind, n);
            ChannelKept(kind, n);
            DiskChangeKept(kind, n);
            DriveSetting(kind, n);
            DriveMessages(kind, n);
            RewindMidLoad(kind, n, null);
            LargeDisks(kind, n + " (.d64)", 64, 174848, ".d64");
            LargeDisks(kind, n + " (.d81)", 16, 819200, ".d81");
            RomsFollowBios(kind, n);
            BrotliBomb(Empty(kind), n);
            foreach (bool trueDrive in new[] { false, true })
            {
                MediaSwap(kind, n, trueDrive);
                MediaSwapBack(kind, n, trueDrive);
                MediaSwapRefusals(kind, n, trueDrive);
            }
        }
        Harness();
        HarnessVectors();
        HarnessScreen();
        HeldReads();
        GuardUnitTests();
        // the output of the run with the original ROMs (the guard below) is captured as it is printed
        var printed = new StringBuilder();
        var stdout = Console.Out;
        var stderr = Console.Error;
        var romImages = roms != null ? OriginalImages(roms) : [];
        if (roms != null) Console.SetOut(new TeeWriter(stdout, printed));
        if (roms != null) Console.SetError(new TeeWriter(stderr, printed));
        if (roms != null)
        {
            Originals(roms, shots);
            HarnessOriginals(roms);
            KeysOnOriginals(roms);
            KeyTablesOnOriginals(roms);
            FirmwareOnOriginals(roms);
            VectorsOnOriginals(roms);
            _fwC64 = CbmRomFiles.Read(Path.Combine(roms, @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip"), CbmKind.C64, null);
            _fwVic = CbmRomFiles.Read(Path.Combine(roms, @"Commodore - VIC-20\[BIOS] Commodore VIC-20 (USA).zip"), CbmKind.Vic20, null);
            if (_fwC64 != null && _fwVic != null)
            {
                HarnessScreen(_fwC64, _fwVic);
                _fwTag = "(original ROMs) ";
                Cartridge();
                _fwTag = "";
                _fwC64 = _fwVic = null;
            }
            else Console.WriteLine("SKIP  the cartridge checks on the original ROMs: a ROM set is missing");
        }
        if (roms != null)
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            GuardPrintedRom(printed.ToString(), romImages);
        }
        Console.WriteLine(_fail == 0 ? "cbmtest: all passed" : $"cbmtest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The original ROM images (the C64 and VIC-20 kernal, BASIC and character ROMs) that printed output must not repeat.</summary>
    static List<byte[]> OriginalImages(string root)
    {
        var list = new List<byte[]>();
        foreach (var (zip, kind) in new[] { (@"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip", CbmKind.C64), (@"Commodore - VIC-20\[BIOS] Commodore VIC-20 (USA).zip", CbmKind.Vic20) })
        {
            var set = CbmRomFiles.Read(Path.Combine(root, zip), kind, null);
            if (set != null) list.AddRange([set.Kernal, set.Basic, set.Chargen]);
        }
        return list;
    }

    /// <summary>Whether the text holds no window of four bytes that a ROM image holds. The windows are slid over every hex run, spaced or
    /// contiguous and in either case, so a short run inside a longer one or a row is found. hits counts the windows found; first gives the
    /// image offset and length of the first, never the bytes. A run of one repeated byte is not counted.</summary>
    static bool RomClean(string text, List<byte[]> images, out int hits, out string first)
    {
        hits = 0; first = "";
        foreach (Match t in Regex.Matches(text, @"(?<![0-9A-Fa-f])(?:[0-9A-Fa-f]{2} ?)*[0-9A-Fa-f]{2}(?![0-9A-Fa-f])"))
        {
            string digits = t.Value.Replace(" ", "");
            if (digits.Length < 8) continue;
            byte[] run = Convert.FromHexString(digits);
            for (int i = 0; i + 4 <= run.Length; i++)
            {
                var window = run.AsSpan(i, 4).ToArray();
                if (window.Distinct().Count() == 1) continue;
                foreach (var img in images)
                {
                    int at = img.AsSpan().IndexOf(window);
                    if (at < 0) continue;
                    if (hits++ == 0) first = $"ROM image offset {at}, length 4";
                    break;
                }
            }
        }
        return hits == 0;
    }

    static void GuardPrintedRom(string text, List<byte[]> images) =>
        Check(RomClean(text, images, out int hits, out string first), $"the output printed with the original ROMs holds {hits} window(s) of four bytes from a ROM image{(hits > 0 ? " (first: " + first + "; bytes not shown)" : "")}");

    /// <summary>The guard on synthetic data: a seeded random image stands in for a ROM. A run inside a longer run, inside a row, in lowercase
    /// or contiguous must fail; a row of other bytes must pass.</summary>
    static void GuardUnitTests()
    {
        var rnd = new Random(7);
        var image = new byte[256];
        rnd.NextBytes(image);
        var images = new List<byte[]> { image };
        var row = new byte[32];
        rnd.NextBytes(row);
        Array.Copy(image, 40, row, 10, 4);
        string Spaced(byte[] b) => string.Join(" ", b.Select(x => x.ToString("X2")));
        string Lower(byte[] b) => string.Concat(b.Select(x => x.ToString("x2")));
        string Contig(byte[] b) => string.Concat(b.Select(x => x.ToString("X2")));
        var clean = new byte[32];
        new Random(99).NextBytes(clean);
        Check(!RomClean("  0100: " + Spaced(image[40..44]), images, out _, out _), "guard: a spaced four-byte run of an image fails");
        Check(!RomClean("  0100: " + Spaced(row), images, out _, out _), "guard: a four-byte run inside a 32-byte spaced row fails");
        Check(!RomClean("  0100: " + Lower(row), images, out _, out _), "guard: a four-byte run inside a lowercase row fails");
        Check(!RomClean("  0100: " + Contig(row), images, out _, out _), "guard: a four-byte run inside a 64-digit contiguous row fails");
        Check(RomClean("  0100: " + Spaced(clean), images, out _, out _), "guard: a row of other bytes passes");
    }

    /// <summary>Runs a machine the way the judge does, for a number of frames, and returns it (to read what the program left in RAM).</summary>
    static CbmMachine RunJudged(CbmKind kind, byte[] data, string file, int frames)
    {
        var content = CbmContent.Open(data, file, siblings: false);
        CbmMachine m = kind == CbmKind.C64 ? new C64(false) : new Vic20();
        m.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        content.LoadInto(m);
        Frames(m, frames);
        return m;
    }

    /// <summary>A machine with nothing loaded but its firmware: an empty program (BASIC's READY).</summary>
    internal static CbmMachine Empty(CbmKind kind, bool pal = false, CbmRoms? originals = null)
    {
        CbmMachine m = kind == CbmKind.C64 ? new C64(pal) : new Vic20(pal);
        m.SampleRate = 44100;
        if (originals != null) { m.SetOriginals(originals); m.FirmwareChoice = CbmFirmwareChoice.Original; }
        else m.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        m.Load("empty.prg", [0x01, kind == CbmKind.C64 ? (byte)0x08 : (byte)0x10, 0, 0]);
        return m;
    }

    /// <summary>Loads a file the way the apps do (zips, multi-file VIC-20 cartridges, disk sets).</summary>
    internal static CbmMachine Boot(string path, CbmFirmwareChoice fw = CbmFirmwareChoice.BuiltIn, CbmRoms? originals = null) => Boot(path, fw, originals, out _);

    /// <summary><see cref="Boot(string, CbmFirmwareChoice, CbmRoms?)"/>, with what the file opened as.</summary>
    internal static CbmMachine Boot(string path, CbmFirmwareChoice fw, CbmRoms? originals, out CbmContent content)
    {
        var sys = RomFiles.Detect(path);
        content = CbmContent.Open(File.ReadAllBytes(path), path);
        bool pal = CbmContent.IsPalName(path);
        CbmMachine m = sys == ConsoleSystem.Vic20 ? new Vic20(pal) : new C64(pal);
        m.SampleRate = 44100;
        m.FirmwareChoice = fw;
        m.SetOriginals(originals);
        content.LoadInto(m);
        return m;
    }

    static void Frames(CbmMachine m, int n, Func<int, InputFrame>? input = null)
    {
        var buf = new float[8192];
        for (int i = 0; i < n; i++)
        {
            m.ApplyInput(input?.Invoke(i) ?? default);
            m.RunFrame();
            while (m.ReadSamples(buf) > 0) { }
        }
    }

    /// <summary>The text on the screen (screen codes back to ASCII; reverse video as the plain character).</summary>
    internal static string Screen(CbmMachine m)
    {
        int cols = m.Kind == CbmKind.C64 ? 40 : 22, rows = m.Kind == CbmKind.C64 ? 25 : 23;
        int at = m.Ram[0x0288] << 8;
        var sb = new StringBuilder();
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int code = m.Ram[(at + r * cols + c) & 0xFFFF] & 0x7F;
                char ch = code switch { 0 => '@', < 27 => (char)('A' + code - 1), < 32 => "[£]^_"[code - 27], < 64 => (char)code, _ => '#' };
                sb.Append(ch);
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Types text through the emulated keyboard (the typer's plan: SHIFT for shifted characters, RETURN for "\n").</summary>
    static void Type(CbmMachine m, string text, int settle = 30)
    {
        var typer = new KeyboardTyper();
        typer.Type(text);
        var kb = m.Input.Keyboard!;
        int guard = 0;
        while (typer.Busy && guard++ < 20000)
        {
            var f = new InputFrame();
            typer.Step(kb, ref f);
            m.ApplyInput(f);
            m.RunFrame();
            var buf = new float[8192];
            while (m.ReadSamples(buf) > 0) { }
        }
        Frames(m, settle);
    }

    static void Shot(CbmMachine m, string? dir, string name)
    {
        if (dir == null) return;
        Directory.CreateDirectory(dir);
        CompatTest.Png.Save(m.FrameBuffer, Path.Combine(dir, name + ".png"), m.FrameWidth, m.FrameHeight);
    }

    // ------------------------------------------------------------------ checks

    static void Boot(CbmKind kind, string n, string? shots)
    {
        var m = Empty(kind);
        Frames(m, 150);
        string s = Screen(m);
        Check(s.Contains("READY.") && s.Contains("BYTES FREE"), $"{n}: built-in firmware boots to READY ({FirstLines(s)})");
        Check(m.FrameWidth > 0 && m.FrameHeight is > 0 and <= 240, $"{n}: picture {m.FrameWidth}x{m.FrameHeight}");
        Shot(m, shots, n + "-ready");
        // the documented power-on colours (Scott Adams' adventures print in black and blue on the VIC-20's white screen)
        bool colours = kind == CbmKind.C64
            ? (m.Peek(0xD020) & 15) == 14 && (m.Peek(0xD021) & 15) == 6 && m.Ram[0x0286] == 14
            : m.Peek(0x900F) == 0x1B && m.Ram[0x0286] == 6;
        Check(colours, $"{n}: the documented power-on colours (text colour {m.Ram[0x0286]})");
        // the key number in CBh is drive line * 8 + sense line on both machines (VIC-20: A = 11h with the original as a black box)
        var bkb = m.Input.Keyboard!;
        var a = bkb.Find("A")!;
        Frames(m, 3, _ => { var f = new InputFrame(); bkb.Set(ref f, a.Bit, true); return f; });
        Check(m.Ram[0xCB] == a.Bit && (kind == CbmKind.C64 ? a.Bit == 0x0A : a.Bit == 0x11), $"{n}: the key number of A in CBh ({m.Ram[0xCB]:X2}h)");
        Frames(m, 5);
        var pal = Empty(kind, pal: true);
        Frames(pal, 150);
        Check(Screen(pal).Contains("READY."), $"{n}: PAL model boots");
    }

    static int Count(string s, string what) { int n = 0; for (int i = s.IndexOf(what, StringComparison.Ordinal); i >= 0; i = s.IndexOf(what, i + 1, StringComparison.Ordinal)) n++; return n; }

    static string FirstLines(string s) => string.Join(" / ", s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(3));

    static void Basic(CbmKind kind, string n)
    {
        var m = Empty(kind);
        Frames(m, 120);
        Type(m, "PRINT 2+3*4\n");
        Check(Screen(m).Contains(" 14"), $"{n}: PRINT 2+3*4 shows 14");
        Type(m, "A$=\"HELLO\":B=7:PRINT A$;B*6\n");
        Check(Screen(m).Contains("HELLO 42"), $"{n}: strings and variables");
        Type(m, "10 FOR I=1 TO 3:PRINT I*I;:NEXT\n20 GOSUB 100:END\n100 DIM X(5):X(2)=9:PRINT \"SUB\";X(2):RETURN\nRUN\n", 90);
        string s = Screen(m);
        Check(s.Contains(" 1  4  9") && s.Contains("SUB 9"), $"{n}: program with FOR / GOSUB / DIM runs ({FirstLines(s[^Math.Min(s.Length, 200)..])})");
        Type(m, "LIST 20\n");
        Check(Count(Screen(m), "20 GOSUB 100:END") >= 2, $"{n}: LIST shows the tokenized line again");
        Type(m, "PRINT LEN(\"ABCD\");ASC(\"A\");MID$(\"BEAMRACER\",5,3);INT(-2.5)\n");
        Check(Screen(m).Contains(" 4  65 RAC-3"), $"{n}: functions");
        Type(m, "PRINT 1/0\n");
        Check(Screen(m).Replace("\n", "", StringComparison.Ordinal).Contains("?DIVISION BY ZERO  ERROR", StringComparison.Ordinal), $"{n}: errors");
        Type(m, "POKE 828,77:PRINT PEEK(828)\n");
        Check(Screen(m).Contains(" 77"), $"{n}: POKE / PEEK");
        // RUN/STOP breaks a running program
        Type(m, "NEW\n10 GOTO 10\nRUN\n", 30);
        var kb = m.Input.Keyboard!;
        Frames(m, 10, _ => { var f = new InputFrame(); kb.Set(ref f, kb.Find("RunStop")!.Bit, true); return f; });
        Frames(m, 30);
        Check(Screen(m).Contains("BREAK IN 10"), $"{n}: RUN/STOP breaks a program");
    }

    /// <summary>Every key of the matrix reaches the firmware: a BASIC loop GETs each key typed alone and counts it.</summary>
    static void EveryKey(CbmKind kind, string n)
    {
        var m = Empty(kind);
        Frames(m, 120);
        Type(m, "10 GET A$:IF A$=\"\"GOTO 10\n20 POKE 830,ASC(A$):POKE 831,PEEK(831)+1:GOTO 10\nPOKE 831,0:RUN\n", 20);
        var kb = m.Input.Keyboard!;
        int got = 0, tried = 0;
        var missing = new List<string>();
        foreach (var key in kb.Keys)
        {
            if (key.Role != KeyRole.None || key.Name is "Restore" or "RunStop" || key.Locking) continue;
            tried++;
            byte before = m.Ram[831];
            Frames(m, 3, _ => { var f = new InputFrame(); kb.Set(ref f, key.Bit, true); return f; });
            Frames(m, 8);
            if (m.Ram[831] != before) got++; else missing.Add(key.Name);
        }
        Check(got == tried && tried > 50, $"{n}: every key reaches the firmware ({got}/{tried}{(missing.Count > 0 ? ", missing " + string.Join(",", missing) : "")})");
    }

    static void Program(CbmKind kind, string n)
    {
        // a BASIC program file: 10 PRINT "PRG OK"
        int start = kind == CbmKind.C64 ? 0x0801 : 0x1001;
        var line = new List<byte> { 0, 0, 10, 0, 0x99, 0x20, 0x22 };
        line.AddRange("PRG OK"u8.ToArray());
        line.AddRange(new byte[] { 0x22, 0 });
        int next = start + line.Count;
        line[0] = (byte)next; line[1] = (byte)(next >> 8);
        line.AddRange(new byte[] { 0, 0 });
        var prg = new byte[] { (byte)start, (byte)(start >> 8) }.Concat(line).ToArray();
        CbmMachine m = kind == CbmKind.C64 ? new C64() : new Vic20();
        m.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        m.Load("test.prg", prg);
        Frames(m, 200);
        Check(Screen(m).Contains("PRG OK"), $"{n}: a .prg is put in memory and RUN");
        // a machine-code program loaded high starts with SYS: it writes a marker and returns
        int at = kind == CbmKind.C64 ? 0xC000 : 0x1400;
        var code = new byte[] { (byte)at, (byte)(at >> 8), 0xA9, 0x5A, 0x8D, 0x3C, 0x03, 0x60 };
        CbmMachine m2 = kind == CbmKind.C64 ? new C64() : new Vic20();
        m2.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        m2.Load("code.prg", code);
        Frames(m2, 200);
        Check(m2.Ram[0x033C] == 0x5A && Screen(m2).Contains("READY."), $"{n}: a machine-code .prg starts with SYS and returns to READY");
        // the tape: a .tap made from the program, LOADed and RUN
        var tap = TapWriter.Make(prg[0] | prg[1] << 8, prg[2..], "TAPETEST");
        CbmMachine m3 = kind == CbmKind.C64 ? new C64() : new Vic20();
        m3.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        m3.Load("test.tap", tap);
        Frames(m3, 400);
        Check(Screen(m3).Contains("PRG OK"), $"{n}: LOAD from a .tap and RUN ({FirstLines(Screen(m3))})");
        // the disk: a .d64 holding the program, LOAD"*",8,1 and RUN through drive 8 (the virtual drive with BeamRacer's firmware)
        var img = new MediaImage("test", "test.d64", CbmDisk.Blank("BEAMRACER", "BR"));
        new CbmDisk(img).WriteFile(CbmDisk.Petscii("PRGTEST"), CbmFileType.Prg, prg);
        CbmMachine m4 = kind == CbmKind.C64 ? new C64() : new Vic20();
        m4.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        m4.Load("test.d64", img.Data, [], new MediaSet([img]));
        Frames(m4, 400);
        Check(Screen(m4).Contains("PRG OK"), $"{n}: LOAD\"*\",8(,1) from a .d64 and RUN ({FirstLines(Screen(m4))})");
    }

    static void States(CbmKind kind, string n)
    {
        var a = Empty(kind);
        Frames(a, 60);
        Type(a, "10 PRINT RND(1):GOTO 10\nRUN\n", 5);
        Frames(a, 30);
        var st = a.SaveState();
        Frames(a, 60);
        uint h1 = a.StateHash();
        var fb1 = (uint[])a.FrameBuffer.Clone();
        a.LoadState(st);
        Frames(a, 60);
        Check(a.StateHash() == h1 && a.FrameBuffer.AsSpan(0, a.FrameWidth * a.FrameHeight).SequenceEqual(fb1.AsSpan(0, a.FrameWidth * a.FrameHeight)),
            $"{n}: state round trip resumes identically");
        var b = Empty(kind);
        Frames(b, 60);
        Type(b, "10 PRINT RND(1):GOTO 10\nRUN\n", 5);
        Frames(b, 90);
        Check(b.StateHash() == h1, $"{n}: deterministic (two runs, same input, same state)");
        // run-ahead's raw snapshot
        using var ms = new MemoryStream();
        b.SaveStateRaw(ms);
        Frames(b, 10);
        uint h2 = b.StateHash();
        b.LoadStateRaw(ms.ToArray());
        Frames(b, 10);
        Check(b.StateHash() == h2, $"{n}: raw snapshot (rewind / run-ahead) round trip");
    }

    /// <summary>NesTest cbmprobe &lt;file&gt; [frames] [--trace N] [--at hex] [--before hex N F] [--original dir]: runs a file the way the compat sweep does (the same
    /// pad script on both ports) and prints the CPU's PC, the raster, the IRQ lines and the VIC-II's control registers every few
    /// frames, to see what a picture that does not change is waiting for. --trace N prints the first N instructions from reset
    /// (PC, opcode bytes, registers, the processor port 00h / 01h and the cartridge's EXROM / GAME lines); --at hex dumps RAM
    /// 0000h-03FFh the first time the CPU reaches that address; --before hex N F prints the last N instructions before the CPU first
    /// reaches that address at or after frame F (what led to a reset or a jam); --original runs the user's original ROMs (the [BIOS] zips under
    /// dir) as a black box instead of the built-in firmware. The text on the screen at the end follows. With --original nothing of the ROMs is printed (the clean room): the
    /// trace leaves the bytes and A, X and Y out wherever they fall in a firmware ROM's address range (<see cref="FirmwareRange"/>), and the
    /// frame lines leave out the hardware IRQ vector. Last, the text the video chip shows (what the compat sweep's READY. check reads).</summary>
    public static int Probe(string[] a)
    {
        string path = a[1];
        int frames = 600, trace = 0, at = -1, before = -1, ring = 0, from = 0;
        string? original = null;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--trace") trace = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--original") original = a[++i];
            else if (a[i] == "--at") at = Convert.ToInt32(a[++i], 16);
            else if (a[i] == "--before") { before = Convert.ToInt32(a[++i], 16); ring = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); from = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); }
            else frames = int.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture);
        }
        CbmRoms? roms = null;
        if (original != null)
        {
            var kind = RomFiles.Detect(path) == ConsoleSystem.Vic20 ? CbmKind.Vic20 : CbmKind.C64;
            string zip = kind == CbmKind.C64 ? @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip" : @"Commodore - VIC-20\[BIOS] Commodore VIC-20 (USA).zip";
            roms = CbmRomFiles.Read(Path.Combine(original, zip), kind, null);
            if (roms == null) { Console.WriteLine("cbmprobe: the original ROM set was not found or not recognized"); return 2; }
        }
        var m = Boot(path, roms != null ? CbmFirmwareChoice.Original : CbmFirmwareChoice.BuiltIn, roms);
        if (before >= 0 && ring > 0) BeforeAddress(m, before, ring, from, roms != null, Console.Out);
        Probe(m, frames, trace, at, roms != null, Console.Out);
        // the text the sweep's READY. check reads: what the video chip shows (CompatTest.Shown)
        var (shown, why) = CompatTest.Shown(m);
        Console.WriteLine("shown by the video chip" + (shown == null ? $": no text screen ({why})" : ":"));
        if (shown != null) Console.Write(shown);
        return 0;
    }

    /// <summary>cbmprobe --before hex N F: keeps the last <paramref name="n"/> instructions and prints them the first time the CPU reaches
    /// <paramref name="address"/> at or after frame <paramref name="from"/> (what led to a reset or a jam), with the trace's rules for
    /// the original ROMs.</summary>
    static void BeforeAddress(CbmMachine m, int address, int n, int from, bool original, TextWriter o)
    {
        var last = new Queue<string>(n);
        m.BeforeInstruction = x =>
        {
            var c = x.Cpu;
            ushort pc = c.PC;
            if (pc == address && x.Frames >= from)
            {
                o.WriteLine($"the {last.Count} instructions before ${pc:X4} at frame {x.Frames}:");
                foreach (string l in last) o.WriteLine(l);
                x.BeforeInstruction = null;
                return;
            }
            if (x.Frames + 2 < from) return;
            bool blank = original && (FirmwareRange(x.Kind, pc) || FirmwareRange(x.Kind, (ushort)(pc + 2)));
            string bytes = blank ? "        " : $"{x.Peek(pc):X2} {x.Peek((ushort)(pc + 1)):X2} {x.Peek((ushort)(pc + 2)):X2}";
            string regs = blank ? "A -- X -- Y --" : $"A {c.A:X2} X {c.X:X2} Y {c.Y:X2}";
            if (last.Count == n) last.Dequeue();
            last.Enqueue($"{x.Frames,5} {c.Cycles,10} ${pc:X4}  {bytes}  {regs} S {c.S:X2} P {c.P:X2}");
        };
    }

    /// <summary>One row of the --at dump: 32 bytes of RAM, or with the original ROMs a note in place of the row (the original firmware's data is not printed).</summary>
    internal static string AtRow(bool original, byte[] ram, int r) =>
        original ? $"  {r:X4}: (not printed with the original ROMs)" : $"  {r:X4}: {Convert.ToHexString(ram, r, 32)}";

    /// <summary>The probe on a loaded machine, to <paramref name="o"/>; <paramref name="original"/>: it runs the original ROMs.</summary>
    internal static void Probe(CbmMachine m, int frames, int trace, int at, bool original, TextWriter o)
    {
        int traced = 0;
        if (trace > 0 || at >= 0)
        {
            m.BeforeInstruction = x =>
            {
                var c = x.Cpu;
                if (c.PC == at)
                {
                    // the first time the CPU reaches --at: RAM 0000h-03FFh as it is then (what the firmware has set up or overwritten)
                    at = -1;
                    o.WriteLine($"at ${c.PC:X4}: RAM 0000-03FF");
                    for (int r = 0; r < 0x400; r += 32)
                        o.WriteLine(AtRow(original, x.Ram, r));
                }
                if (traced++ >= trace) { if (at < 0) x.BeforeInstruction = null; return; }
                ushort pc = c.PC;
                string port = x is C64 k ? $" 00 ${k.PortDdr:X2} 01 ${k.PortData:X2} exrom {(k.Cart?.Exrom == true ? 1 : 0)} game {(k.Cart?.Game == true ? 1 : 0)}" : "";
                // with the original ROMs a line inside a firmware ROM shows neither its bytes nor A, X and Y: they are the ROM's own data
                bool blank = original && (FirmwareRange(x.Kind, pc) || FirmwareRange(x.Kind, (ushort)(pc + 2)));
                string bytes = blank ? "        " : $"{x.Peek(pc):X2} {x.Peek((ushort)(pc + 1)):X2} {x.Peek((ushort)(pc + 2)):X2}";
                string regs = blank ? "A -- X -- Y --" : $"A {c.A:X2} X {c.X:X2} Y {c.Y:X2}";
                o.WriteLine($"{c.Cycles,9} ${pc:X4}  {bytes}  " +
                    $"{regs} S {c.S:X2} P {c.P:X2}{port} irq {(c.IrqLine ? 1 : 0)}");
            };
        }
        var input = new InputFrame();
        for (int f = 0; f < frames; f++)
        {
            byte b = DiffTest.DefaultInput(f);
            input[0] = b; input[1] = b;
            m.ApplyInput(input);
            m.RunFrame();
            if (m is not C64 c || (f >= 20 && f % 60 != 0)) continue;
            o.WriteLine($"frame {f,5} PC ${m.Cpu.PC:X4} raster {c.Vic.Raster,3} vicIrq {c.Vic.Irq} ciaIrq {c.Cia1.Irq}/{c.Cia2.Irq} " +
                $"D011 ${c.Peek(0xD011):X2} D016 ${c.Peek(0xD016):X2} D018 ${c.Peek(0xD018):X2} D019 ${c.Peek(0xD019):X2} D01A ${c.Peek(0xD01A):X2} " +
                $"01 ${c.Peek(0x01):X2} {(original ? "" : $"IRQv ${c.Peek(0xFFFE) | c.Peek(0xFFFF) << 8:X4} ")}" +
                $"0314 ${c.Peek(0x0314) | c.Peek(0x0315) << 8:X4} DC0D ${c.Peek(0xDC0D):X2} DC0E ${c.Peek(0xDC0E):X2} " +
                $"cart {(c.Cart is null ? "none" : c.Cart.Hardware.ToString())} exrom {c.Cart?.Exrom} game {c.Cart?.Game}");
        }
        o.WriteLine("screen text at the end:");
        o.Write(Screen(m));
    }

    /// <summary>An address in a firmware ROM's range, whatever is mapped there now: the C64's BASIC (A000h-BFFFh), character ROM
    /// (D000h-DFFFh) and KERNAL (E000h-FFFFh); the VIC-20's character ROM (8000h-8FFFh), BASIC and KERNAL (C000h-FFFFh).</summary>
    internal static bool FirmwareRange(CbmKind kind, ushort a) => kind == CbmKind.C64 ? a >= 0xA000 && a < 0xC000 || a >= 0xD000 : a is >= 0x8000 and < 0x9000 || a >= 0xC000;

    /// <summary>Loads a file; a refusal is false (the check it feeds reports FAIL) instead of ending the run.</summary>
    static bool LoadOrFail(CbmMachine m, string name, byte[] data)
    {
        try { m.Load(name, data); return true; }
        catch (InvalidDataException ex) { Console.WriteLine($"      {name}: {ex.Message}"); return false; }
    }

    /// <summary>An 8 KB C64 cartridge image with the CBM80 signature that starts at 8009h with <paramref name="code"/>.</summary>
    static byte[] Autostart8K(byte[] code)
    {
        var rom = new byte[0x2000];
        rom[0] = 0x09; rom[1] = 0x80; rom[2] = 0x09; rom[3] = 0x80;
        rom[4] = 0xC3; rom[5] = 0xC2; rom[6] = 0xCD; rom[7] = 0x38; rom[8] = 0x30;
        code.CopyTo(rom, 9);
        return rom;
    }

    // what the originals give for the CHRIN sequence below (black box, cbmtest --roms): P after each call, then the characters
    const string ChrinOriginal = "307400420D00";

    // frames for a test cartridge to get going: the originals' RAMTAS tests the memory, which takes them several frames
    static int Settle(int n) => _fwC64 != null ? n + 150 : n;
    /// <summary>Stand-in original firmware (NOPs, another CRC: the real ROMs are never bundled). Booting it is harmless: it is only
    /// loaded and its identity read.</summary>
    static CbmRoms FakeOriginals(bool drive = false) => new(Enumerable.Repeat((byte)0xEA, 0x2000).ToArray(), Enumerable.Repeat((byte)0xEA, 0x2000).ToArray(), CbmFont.Rom, drive ? Enumerable.Repeat((byte)0xEA, 0x4000).ToArray() : null);

    /// <summary>A refused state that names the other firmware leaves the firmware in use alone (the switch is made only after the
    /// load has gone through): the machine on its originals stays on them, and a good state from the built-in firmware switches.</summary>
    static void BiosRefusals(CbmKind kind, string n)
    {
        var fromBuiltIn = Empty(kind);
        Frames(fromBuiltIn, 20);
        byte[] good = fromBuiltIn.SaveState();
        var on = Empty(kind, false, FakeOriginals());
        Frames(on, 20);
        uint? want = on.BiosId;
        string got;
        try { on.LoadState(good[..^16]); got = "loaded"; } // cut short in its body: refused after the switch would have been made
        catch (InvalidDataException) { got = "refused"; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        Check(got == "refused" && on.BiosId == want && want != BiosIds.BuiltIn,
            $"{n}: a refused state naming the built-in firmware leaves the originals in use ({got}, BiosId {on.BiosId:X8} before {want:X8})");
        try { on.LoadState(good); Check(on.BiosId == BiosIds.BuiltIn, $"{n}: a good state from the built-in firmware loads and switches to it"); }
        catch (Exception e) { Check(false, $"{n}: a good state from the built-in firmware loads ({e.GetType().Name}: {e.Message})"); }
    }

    /// <summary>The ROMs the bus reads follow the firmware a state switches to: a good state from the built-in firmware, loaded on the
    /// originals, reads the built-in KERNAL and character ROM (the CPU runs the built-in traps over the KERNAL it reads, so a stale
    /// KERNAL would run them over the original). The stand-in originals carry a character ROM the built-in one does not have.</summary>
    static void RomsFollowBios(CbmKind kind, string n)
    {
        var fromBuiltIn = Empty(kind);
        Frames(fromBuiltIn, 20);
        byte[] good = fromBuiltIn.SaveState();
        var originals = new CbmRoms(Enumerable.Repeat((byte)0xEA, 0x2000).ToArray(), Enumerable.Repeat((byte)0xEA, 0x2000).ToArray(), Enumerable.Repeat((byte)0x5A, 0x1000).ToArray());
        var on = Empty(kind, false, originals);
        Frames(on, 20);
        byte[] Rom(CbmMachine m, string field) => (byte[])m.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(m)!;
        bool startsOnOriginals = Rom(on, "_chargen").AsSpan().SequenceEqual(originals.Chargen);
        try
        {
            on.LoadState(good);
            bool sameRoms = Rom(on, "_chargen").AsSpan().SequenceEqual(Rom(fromBuiltIn, "_chargen"))
                && Rom(on, "_kernal").AsSpan().SequenceEqual(Rom(fromBuiltIn, "_kernal"))
                && Rom(on, "_basic").AsSpan().SequenceEqual(Rom(fromBuiltIn, "_basic"));
            Check(startsOnOriginals && sameRoms && on.BiosId == BiosIds.BuiltIn,
                $"{n}: after a good state from the built-in firmware, the bus reads the built-in ROMs (BiosId {on.BiosId:X8}, original character ROM before: {startsOnOriginals})");
        }
        catch (Exception e) { Check(false, $"{n}: a good state from the built-in firmware loads on the originals ({e.GetType().Name}: {e.Message})"); }
    }

    /// <summary>Every rewind or rollback across an OPEN: a state from before a channel was opened is loaded while the channel is open. The
    /// state empties the channel's buffer (it had none then), and the load goes through: the array field is nullable, and the
    /// console's channel is closed again afterwards. The channel is opened as a direct-access buffer (no disk needed).</summary>
    static void OpenRewind(CbmKind kind, string n)
    {
        var m = Empty(kind);
        Frames(m, 20);
        byte[] before = m.SaveState(); // channel 2 closed
        uint hash = m.StateHash();
        var drive = (VirtualDrive)m.GetType().GetField("Drive8")!.GetValue(m)!; // both machines have one, on their own types
        var data = (Array)typeof(VirtualDrive).GetField("_data", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(drive)!;
        data.SetValue(new byte[256], 2); // what OPEN 2,8,2 with "#" leaves
        SetItem(Channels(drive, "_mode"), 2, 3); // Buffer
        SetItem(Channels(drive, "_length"), 2, 256);
        string got;
        try { m.LoadState(before); got = "loaded"; }
        catch (InvalidDataException e) { got = "refused: " + e.Message; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        Check(got == "loaded" && data.GetValue(2) == null && Convert.ToInt32(Channels(drive, "_mode").GetValue(2)) == 0 && m.StateHash() == hash,
            $"{n}: a state from before an OPEN loads while the channel is open, and the channel is closed again ({got}, buffer {(data.GetValue(2) == null ? "empty" : "kept")}, same state {m.StateHash() == hash})");
    }

    static void SetItem(Array a, int i, object v) => a.SetValue(Convert.ChangeType(v, a.GetType().GetElementType()!), i);
    static object Private(object o, string name) => o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o)!;
    static Array Channels(object drive, string name) => (Array)Private(drive, name);

    /// <summary>A state saved with a channel open (a direct-access buffer with its data) loads it open: the disk the load puts in would close
    /// every channel, so a rewind would lose the file the program had open.</summary>
    static void ChannelKept(CbmKind kind, string n)
    {
        var m = Empty(kind);
        Frames(m, 20);
        var drive = m.GetType().GetField("Drive8")!.GetValue(m)!;
        var buffer = new byte[256];
        for (int i = 0; i < buffer.Length; i++) buffer[i] = (byte)(i * 7 + 1);
        Channels(drive, "_data").SetValue(buffer, 2);
        SetItem(Channels(drive, "_mode"), 2, 3); // Buffer
        SetItem(Channels(drive, "_length"), 2, 256);
        byte[] open = m.SaveState();
        var back = Empty(kind);
        Frames(back, 20);
        string got = Refusal(back, open);
        var d2 = back.GetType().GetField("Drive8")!.GetValue(back)!;
        var kept = (byte[]?)Channels(d2, "_data").GetValue(2);
        bool same = kept != null && kept.AsSpan().SequenceEqual(buffer);
        Check(got == "loaded" && Convert.ToInt32(Channels(d2, "_mode").GetValue(2)) == 3 && Convert.ToInt32(Channels(d2, "_length").GetValue(2)) == 256 && same,
            $"{n}: a state with an open channel loads it open, with its mode, length and buffer ({got}, buffer kept {same})");
    }

    /// <summary>The true drive's disk-change timer is state: a load keeps the timer the state has (the disk the load puts in would start it again).</summary>
    static void DiskChangeKept(CbmKind kind, string n)
    {
        var on = Empty(kind, false, FakeOriginals(true));
        Frames(on, 20);
        var drive = on.GetType().GetField("TrueDrive")!.GetValue(on);
        if (drive == null) { Check(false, $"{n}: a machine on original ROMs with a 1541 ROM has a true drive"); return; }
        drive.GetType().GetField("_diskChange", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(drive, 4242);
        byte[] s = on.SaveState();
        var back = Empty(kind, false, FakeOriginals(true));
        Frames(back, 20);
        string got = Refusal(back, s);
        int kept = (int)Private(back.GetType().GetField("TrueDrive")!.GetValue(back)!, "_diskChange");
        Check(got == "loaded" && kept == 4242, $"{n}: the true drive's disk-change timer keeps its saved value ({got}, timer {kept})");
    }

    /// <summary>A state with the true drive loaded into a machine without one (or the other way) is refused, and the refusal names the 1541
    /// setting (the layout differs in that field, and the setting is what the user changes).</summary>
    static void DriveSetting(CbmKind kind, string n)
    {
        var with = Empty(kind, false, FakeOriginals(true));
        Frames(with, 20);
        var without = Empty(kind, false, FakeOriginals(false));
        Frames(without, 20);
        string a = Refusal(without, with.SaveState()), b = Refusal(with, without.SaveState());
        Check(a.Contains("the 1541 drive is", StringComparison.Ordinal) && b.Contains("the 1541 drive is", StringComparison.Ordinal),
            $"{n}: a state with the 1541 drive set the other way is refused, and the message names the 1541 ({a}; {b})");
    }

    static string Refusal(CbmMachine m, byte[] s)
    {
        try { m.LoadState(s); return "loaded"; }
        catch (InvalidDataException e) { return e.Message; }
        catch (Exception e) { return "threw " + e.GetType().Name + ": " + e.Message; }
    }

    static bool RunUntil(CbmMachine m, string text)
    {
        for (int f = 0; f < 3000; f += 50)
        {
            if (Screen(m).Contains(text, StringComparison.Ordinal)) return true;
            Frames(m, 50);
        }
        return Screen(m).Contains(text, StringComparison.Ordinal);
    }

    /// <summary>Many disks written all over (incompressible) in the media of a machine: the state holds them all, and a load into a new
    /// machine brings each disk back as saved. The console's own part of a state is about 8 MB, so this passes only when the disks count
    /// toward the state's limit.</summary>
    static void LargeDisks(CbmKind kind, string n, int count, int size, string ext)
    {
        var imgs = RandomDisks.Empty(count, size, ext);
        CbmMachine src = kind == CbmKind.C64 ? new C64() : new Vic20();
        src.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        src.Load("disk0" + ext, imgs[0].Data, [], new MediaSet(imgs));
        RandomDisks.Fill(new Random(count + size), imgs);
        byte[] file;
        try { file = src.SaveState(); }
        catch (Exception e) { Check(false, $"{n}: {count} disks of {size >> 10} KB written all over are saved ({e.GetType().Name}: {e.Message})"); return; }
        var dsts = RandomDisks.Empty(count, size, ext);
        CbmMachine dst = kind == CbmKind.C64 ? new C64() : new Vic20();
        dst.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        dst.Load("disk0" + ext, dsts[0].Data, [], new MediaSet(dsts));
        string got = Refusal(dst, file);
        Check(got == "loaded" && RandomDisks.Same(dsts, imgs),
            $"{n}: {count} disks of {size >> 10} KB written all over load back as saved ({file.Length >> 20} MB compressed, {got})");
    }

    /// <summary>A rewind to a state taken in the middle of a LOAD from a .d64 (the transfer in progress, its channel open): after the rewind
    /// the load goes on to the program's end (it prints PRG OK). Over the true drive (the originals and a 1541 ROM) the LOAD takes 190 frames
    /// or more, so the snapshot is in its middle, and the drive's track and disk-change timer come back as saved (a disk put in again restarts
    /// the timer). Over the virtual drive the built-in LOAD is over within a frame or so: the snapshot is at LOADING, and that run is a smoke test.</summary>
    static void RewindMidLoad(CbmKind kind, string n, CbmRoms? roms)
    {
        int start = kind == CbmKind.C64 ? 0x0801 : 0x1001;
        var line = new List<byte> { 0, 0, 10, 0, 0x99, 0x20, 0x22 };
        line.AddRange("PRG OK"u8.ToArray());
        line.AddRange(new byte[] { 0x22, 0 });
        int next = start + line.Count;
        line[0] = (byte)next; line[1] = (byte)(next >> 8);
        line.AddRange(new byte[] { 0, 0 });
        var prg = new byte[] { (byte)start, (byte)(start >> 8) }.Concat(line).ToArray();
        var img = new MediaImage("test", "test.d64", CbmDisk.Blank("BEAMRACER", "BR"));
        new CbmDisk(img).WriteFile(CbmDisk.Petscii("RWTEST"), CbmFileType.Prg, prg);
        CbmMachine m = kind == CbmKind.C64 ? new C64() : new Vic20();
        if (roms != null) { m.SetOriginals(roms); m.FirmwareChoice = CbmFirmwareChoice.Original; }
        else m.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        m.Load("test.d64", img.Data, [], new MediaSet([img]));
        int f = 0;
        bool MidLoad() => Screen(m).Contains("LOADING", StringComparison.Ordinal);
        while (f < 3000 && !MidLoad()) { Frames(m, 1); f++; }
        Check(MidLoad(), $"{n}: a LOAD from a .d64 is in progress ({f} frames; {FirstLines(Screen(m))})");
        // the true drive's timer is set to a value that a disk change (which restarts it at DiskChangeCycles) would not leave; its head's
        // track is noted as the state holds it
        object? td = TrueDriveOf(m);
        int half = 0, length = 0;
        byte[] track = [];
        if (td != null)
        {
            SetField(td, "_diskChange", 123456);
            half = (int)Field(td, "_trackHalf"); length = (int)Field(td, "_trackLength");
            track = ((byte[])Field(td, "_track"))[..length];
        }
        byte[] mid = m.SaveState();
        bool done = RunUntil(m, "PRG OK");
        Check(done, $"{n}: the LOAD runs to the program when it is not rewound ({FirstLines(Screen(m))})");
        string got = Refusal(m, mid);
        // over the true drive the rewind is to the middle of a LOAD of 190 frames or more: no PRG OK yet, and the drive is as the state holds it
        bool restored = td == null || ((int)Field(td, "_trackHalf") == half && ((byte[])Field(td, "_track"))[..length].AsSpan().SequenceEqual(track)
            && (int)Field(td, "_diskChange") == 123456 && !Screen(m).Contains("PRG OK", StringComparison.Ordinal));
        Check(got == "loaded" && restored,
            $"{n}: the rewind puts the LOAD back to the middle, with the true drive's track and disk-change timer as saved ({got}, track half {half}, timer {(td == null ? "none" : Field(td, "_diskChange"))})");
        // the LOAD goes on from there, and the program it delivers prints PRG OK
        bool again = RunUntil(m, "PRG OK");
        Check(got == "loaded" && again, $"{n}: a rewind to the middle of the LOAD goes on to the program ({got}; {FirstLines(Screen(m))})");
    }

    /// <summary>A state whose Brotli body inflates to 64 MB (a few kilobytes of Brotli) is refused, and the load allocates no more than
    /// the cap: the body is read up to the cap, then refused, not copied whole.</summary>
    static void BrotliBomb(CbmMachine m, string n)
    {
        byte[] file = m.SaveState();
        using var bomb = new MemoryStream();
        bomb.Write(file, 0, 24);
        using (var z = new System.IO.Compression.BrotliStream(bomb, System.IO.Compression.CompressionLevel.Fastest, true))
        {
            var zeros = new byte[1 << 20];
            for (int i = 0; i < 64; i++) z.Write(zeros);
        }
        byte[] evil = bomb.ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        string got;
        try { m.LoadState(evil); got = "loaded"; }
        catch (InvalidDataException) { got = "refused"; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(got == "refused" && allocated < 64L << 20, $"{n}: a 64 MB Brotli bomb in a {evil.Length >> 10} KB state is refused ({got}, {allocated >> 20} MB allocated)");
    }

    static void Cartridge()
    {
        var booted = Empty(CbmKind.C64, originals: _fwC64);
        Frames(booted, 60);
        byte BootVector(int i) => booted.Ram[0x0314 + i];
        // a C64 8 KB cartridge with the CBM80 autostart: writes a marker and loops
        var rom = new byte[0x2000];
        rom[0] = 0x09; rom[1] = 0x80; rom[2] = 0x09; rom[3] = 0x80;
        rom[4] = 0xC3; rom[5] = 0xC2; rom[6] = 0xCD; rom[7] = 0x38; rom[8] = 0x30;
        byte[] code = [0xA9, 0x77, 0x8D, 0x00, 0xC0, 0x4C, 0x0E, 0x80];
        code.CopyTo(rom, 9);
        var m = NewC64();
        m.Load("cart.bin", rom);
        Frames(m, 30);
        Check(m.Ram[0xC000] == 0x77, "C64: an 8 KB cartridge autostarts (CBM80)");
        // the same image as a raw dump: a $8000 load address in front (some .bin dumps keep it), and a 4 KB image (mirrored)
        var prefixed = new byte[2 + rom.Length];
        prefixed[0] = 0x00; prefixed[1] = 0x80;
        rom.CopyTo(prefixed, 2);
        var pm = NewC64();
        bool pLoaded = LoadOrFail(pm, "dump.bin", prefixed);
        Frames(pm, 30);
        Check(pLoaded && pm.Ram[0xC000] == 0x77, "C64: a .bin dump with a $8000 load address in front autostarts");
        var quarter = new byte[0x1000];
        rom.AsSpan(0, 0x1000).CopyTo(quarter);
        var qm = NewC64();
        bool qLoaded = LoadOrFail(qm, "quarter.bin", quarter);
        Frames(qm, 30);
        Check(qLoaded && qm.Ram[0xC000] == 0x77, "C64: a 4 KB .bin dump with CBM80 autostarts (mirrored in the 8 KB window)");
        // a 16 KB cartridge whose start code reads the chips as the reset left them, then calls CINT before RAMTAS (as Galaxian and
        // other Atarisoft / Commodore cartridges do), with HIBASE (0288h) still the power-on RAM's 00h: LDA DC0E / STA C001,
        // LDA 00 / STA C002, JSR FF81, LDA #$77 / STA C000, LDA D011 / STA C003,
        // LDA DC0E / STA C004, loop
        var big = new byte[0x4000];
        big[0] = 0x09; big[1] = 0x80; big[2] = 0x09; big[3] = 0x80;
        big[4] = 0xC3; big[5] = 0xC2; big[6] = 0xCD; big[7] = 0x38; big[8] = 0x30;
        byte[] cint = [0xAD, 0x0E, 0xDC, 0x8D, 0x01, 0xC0, 0xA5, 0x00, 0x8D, 0x02, 0xC0, 0x20, 0x81, 0xFF,
            0xA9, 0x77, 0x8D, 0x00, 0xC0, 0xAD, 0x11, 0xD0, 0x8D, 0x03, 0xC0, 0xAD, 0x0E, 0xDC, 0x8D, 0x04, 0xC0, 0x4C, 0x28, 0x80];
        cint.CopyTo(big, 9);
        var bm = NewC64();
        bm.Load("big.bin", big);
        Frames(bm, 30);
        Check(bm.Ram[0x0288] == 0x20 && bm.Ram[0xC000] == 0x77, $"C64: a cartridge calling CINT with HIBASE 0 gets back from it (stack kept; HIBASE ${bm.Ram[0x0288]:X2}, marker ${bm.Ram[0xC000]:X2})");
        Check((bm.Ram[0xC001] & 1) == 0 && bm.Ram[0xC002] == 0, $"C64: a cartridge starts with CIA 1's timer stopped and the port's DDR 0, as the reset left them (DC0E ${bm.Ram[0xC001]:X2}, 00 ${bm.Ram[0xC002]:X2})");
        Check((bm.Ram[0xC003] & 0x10) != 0 && (bm.Ram[0xC004] & 1) != 0,
            $"C64: CINT turns the screen on and starts CIA 1's 60 Hz timer, as the original's does (D011 ${bm.Ram[0xC003]:X2}, DC0E ${bm.Ram[0xC004]:X2})");
        // a 16 KB cartridge whose start vector is the KERNAL's reset after the cartridge check (FCEFh, as Miner 2049er's): the machine
        // is set up and the cartridge starts through BASIC's cold start vector at A000h, its ROMH: LDA #$66 / STA C000, loop
        var viaBasic = new byte[0x4000];
        viaBasic[0] = 0xEF; viaBasic[1] = 0xFC; viaBasic[2] = 0xEF; viaBasic[3] = 0xFC;
        viaBasic[4] = 0xC3; viaBasic[5] = 0xC2; viaBasic[6] = 0xCD; viaBasic[7] = 0x38; viaBasic[8] = 0x30;
        viaBasic[0x2000] = 0x09; viaBasic[0x2001] = 0xA0; viaBasic[0x2002] = 0x09; viaBasic[0x2003] = 0xA0;
        byte[] romh = [0xA9, 0x66, 0x8D, 0x00, 0xC0, 0x4C, 0x0E, 0xA0];
        romh.CopyTo(viaBasic, 0x2009);
        var vb = NewC64();
        vb.Load("viabasic.bin", viaBasic);
        Frames(vb, Settle(30));
        Check(vb.Ram[0xC000] == 0x66 && vb.Ram[0x0288] == 0x04, $"C64: a 16 KB cartridge starting at FCEFh (the reset after the cartridge check) runs from its ROMH through A000h (marker ${vb.Ram[0xC000]:X2})");
        // Kindercomp's start-up: IOINIT, RAMTAS, RESTOR, then the screen editor's E518h entry (the video chip, not the timer: the
        // original, run as a black box, leaves DC0E as it was), and 0314h hooked to EA34h, the IRQ routine after its clock update:
        // JSR FF84 / FF87 / FF8A, LDA #0 / STA DC0E, JSR E518, D011 -> 03F3, DC0E -> 03F4, start the timer, 0314 = EA34, CLI,
        // loop: INC 03F0
        var kc = new byte[0x4000];
        kc[0] = 0x09; kc[1] = 0x80; kc[2] = 0x09; kc[3] = 0x80;
        kc[4] = 0xC3; kc[5] = 0xC2; kc[6] = 0xCD; kc[7] = 0x38; kc[8] = 0x30;
        byte[] kcCode = [0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0xA9, 0x00, 0x8D, 0x0E, 0xDC, 0x20, 0x18, 0xE5, 0xAD, 0x11, 0xD0,
            0x8D, 0xF3, 0x03, 0xAD, 0x0E, 0xDC, 0x8D, 0xF4, 0x03, 0xA9, 0x01, 0x8D, 0x0E, 0xDC, 0xA9, 0x34, 0x8D, 0x14, 0x03, 0x58,
            0xEE, 0xF0, 0x03, 0x4C, 0x31, 0x80];
        kcCode.CopyTo(kc, 9);
        var km = NewC64();
        km.Load("kc.bin", kc);
        Frames(km, Settle(30));
        int loops = 0;
        km.BeforeInstruction = x => { if (x.Cpu.PC == 0x8031) loops++; };
        Frames(km, 30);
        km.BeforeInstruction = null;
        Check((km.Ram[0x03F3] & 0x10) != 0 && km.Ram[0x03F4] == 0, $"C64: the editor's E518h entry sets up the video chip and leaves CIA 1's timer alone (D011 ${km.Ram[0x03F3]:X2}, DC0E ${km.Ram[0x03F4]:X2})");
        Check(loops > 1000 && km.Ram[0xA2] == 0 && !km.Cpu.Jammed,
            $"C64: IRQs through EA34h (the routine after its clock update) return to the program ({loops} loops in 30 frames, jiffy {km.Ram[0xA2]})");
        // 64 Doctor's keyboard test: the scan routine (EA87h) and the STOP key update (F6BCh) called directly, the key number in
        // CBh looked up in the decode table at EB81h. IOINIT, RAMTAS, RESTOR, CINT, SEI, loop: JSR EA87 / CB -> 03F0,
        // JSR F6BC / 91 -> 03F1
        var doc = new byte[0x4000];
        doc[0] = 0x09; doc[1] = 0x80; doc[2] = 0x09; doc[3] = 0x80;
        doc[4] = 0xC3; doc[5] = 0xC2; doc[6] = 0xCD; doc[7] = 0x38; doc[8] = 0x30;
        byte[] docCode = [0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF, 0x78, 0x20, 0x87, 0xEA, 0xA5, 0xCB, 0x8D, 0xF0, 0x03,
            0x20, 0xBC, 0xF6, 0xA5, 0x91, 0x8D, 0xF1, 0x03, 0x4C, 0x16, 0x80];
        docCode.CopyTo(doc, 9);
        var dm = NewC64();
        dm.Load("doctor.bin", doc);
        var dkb = dm.Input.Keyboard!;
        var keyA = dkb.Find("A")!;
        var stopKey = dkb.Find("RunStop")!;
        Frames(dm, Settle(20));
        Frames(dm, 3, _ => { var f = new InputFrame(); dkb.Set(ref f, keyA.Bit, true); return f; });
        byte gotA = dm.Ram[0x03F0];
        Frames(dm, 3, _ => { var f = new InputFrame(); dkb.Set(ref f, stopKey.Bit, true); return f; });
        byte gotStop = dm.Ram[0x03F1];
        Frames(dm, 3);
        Check(gotA == keyA.Bit && gotStop == 0x7F && dm.Ram[0x03F1] == 0xFF && dm.Ram[0x03F0] == 64,
            $"C64: the keyboard scan at EA87h and the STOP key update at F6BCh (A: CB {gotA}, STOP: 91 ${gotStop:X2}, released: {dm.Ram[0x03F0]} / ${dm.Ram[0x03F1]:X2})");
        if (_fwC64 == null) // these read the ROM: the built-in firmware's only (the clean room)
            Check(dm.Peek((ushort)(0xEB81 + keyA.Bit)) == 0x41 && dm.Peek((ushort)(0xEBC2 + keyA.Bit)) == 0xC1 && dm.Peek(0xEB81 + 64) == 0xFF,
            $"C64: the keyboard decode tables at EB81h / EBC2h (A = ${dm.Peek((ushort)(0xEB81 + keyA.Bit)):X2} / ${dm.Peek((ushort)(0xEBC2 + keyA.Bit)):X2})");
        // the VIC-II set-up alone at E5A0h (the Fun Play / Power Play menus call it): D011 = 55h / HIBASE = 77h, JSR E5A0,
        // D011 -> 03F0, HIBASE -> 03F1, loop
        var vicInit = new byte[0x2000];
        vicInit[0] = 0x09; vicInit[1] = 0x80; vicInit[2] = 0x09; vicInit[3] = 0x80;
        vicInit[4] = 0xC3; vicInit[5] = 0xC2; vicInit[6] = 0xCD; vicInit[7] = 0x38; vicInit[8] = 0x30;
        byte[] vicCode = [0xA9, 0x55, 0x8D, 0x11, 0xD0, 0xA9, 0x77, 0x8D, 0x88, 0x02, 0x20, 0xA0, 0xE5, 0xAD, 0x11, 0xD0, 0x8D, 0xF0, 0x03,
            0xAD, 0x88, 0x02, 0x8D, 0xF1, 0x03, 0x4C, 0x22, 0x80];
        vicCode.CopyTo(vicInit, 9);
        var vm64 = NewC64();
        vm64.Load("vicinit.bin", vicInit);
        Frames(vm64, 10);
        Check(vm64.Ram[0x03F0] == 0x1B && vm64.Ram[0x03F1] == 0x77, $"C64: E5A0h sets up the VIC-II and leaves HIBASE alone, as the original does (D011 ${vm64.Ram[0x03F0]:X2}, HIBASE ${vm64.Ram[0x03F1]:X2})");
        // RESTOR's vector table at FD30h, which the Action Replay cartridges copy to 0314h themselves
        if (_fwC64 == null)
        {
            bool same = true;
            for (int i = 0; i < 32; i++) same &= vm64.Peek((ushort)(0xFD30 + i)) == BootVector(i);
            Check(same, "C64: the table of RAM vectors at FD30h holds what RESTOR sets at 0314h-0333h");
        }
        // an IRQ handler ending with JMP EA7Eh (BadLands, Cyberball): the KERNAL acknowledges CIA 1 there and returns, so the next
        // interrupt is the next timer underflow (about one a frame) and the main loop keeps running, as on the original (black box).
        // IOINIT, 0314 = handler, CLI, loop: INC 03F4; handler: INC 03F0/03F1, JMP EA7E
        var ack = Autostart8K([0x20, 0x84, 0xFF, 0x78, 0xA9, 0x1E, 0x8D, 0x14, 0x03, 0xA9, 0x80, 0x8D, 0x15, 0x03, 0x58, 0xEE, 0xF4, 0x03, 0x4C, 0x18, 0x80,
            0xEE, 0xF0, 0x03, 0xD0, 0x03, 0xEE, 0xF1, 0x03, 0x4C, 0x7E, 0xEA]);
        var am = NewC64();
        am.Load("ack.bin", ack);
        Frames(am, 60);
        int irqs = am.Ram[0x03F0] | am.Ram[0x03F1] << 8;
        Check(irqs is > 40 and < 120 && am.Cpu.PC is >= 0x8018 and <= 0x801D, $"C64: an IRQ handler ending at EA7Eh is acknowledged ({irqs} interrupts in 60 frames, PC ${am.Cpu.PC:X4})");
        // the processor port after the reset (Pitfall II): DDR = 2Fh before any write to 01h leaves the cartridge mapped (the output
        // latch holds 1s in LORAM / HIRAM), so the marker after it is written; LDA #2F, STA 00, LDA #77, STA 03F0, loop
        var pp = NewC64();
        pp.Load("port.bin", Autostart8K([0xA9, 0x2F, 0x85, 0x00, 0xA9, 0x77, 0x8D, 0xF0, 0x03, 0x4C, 0x12, 0x80]));
        Frames(pp, 10);
        Check(pp.Ram[0x03F0] == 0x77 && pp.Cpu.PC is >= 0x8012 and <= 0x8014, $"C64: setting the port's direction first keeps the cartridge mapped (marker {pp.Ram[0x03F0]:X2}, PC ${pp.Cpu.PC:X4})");
        // the word at the reset vector + 11h is IOINIT's address, the operand of the reset's JSR (Jumpman Junior calls it that way; the
        // original holds FDA3h there). LDA FFFC, CLC, ADC #11, STA FB, LDA FFFD, ADC #0, STA FC, LDY #0, LDA (FB),Y, STA 03F0, INY,
        // LDA (FB),Y, STA 03F1, loop
        if (_fwC64 == null)
        {
            var rv = NewC64();
            rv.Load("resetvec.bin", Autostart8K([0xAD, 0xFC, 0xFF, 0x18, 0x69, 0x11, 0x85, 0xFB, 0xAD, 0xFD, 0xFF, 0x69, 0x00, 0x85, 0xFC, 0xA0, 0x00, 0xB1, 0xFB,
                0x8D, 0xF0, 0x03, 0xC8, 0xB1, 0xFB, 0x8D, 0xF1, 0x03, 0x4C, 0x25, 0x80]));
            Frames(rv, 10);
            Check(rv.Ram[0x03F0] == 0xA3 && rv.Ram[0x03F1] == 0xFD, $"C64: the reset vector + 11h holds IOINIT's address (${rv.Ram[0x03F1]:X2}{rv.Ram[0x03F0]:X2}, original $FDA3)");
        }
        // MEMTOP's setting half at FE2Dh (Ninja Remix): X / Y into 0283h / 0284h even with the carry set, X and Y kept (the original's
        // result as a black box). MEMSIZ = 1111, X = 34, Y = 56, SEC, JSR FE2D, X / Y / MEMSIZ -> 03F2 / 03F3 / 03F0-03F1
        var mt = Autostart8K([0xA9, 0x11, 0x8D, 0x83, 0x02, 0x8D, 0x84, 0x02, 0xA2, 0x34, 0xA0, 0x56, 0x38, 0x20, 0x2D, 0xFE, 0x8E, 0xF2, 0x03,
            0x8C, 0xF3, 0x03, 0xAD, 0x83, 0x02, 0x8D, 0xF0, 0x03, 0xAD, 0x84, 0x02, 0x8D, 0xF1, 0x03, 0x4C, 0x2B, 0x80]);
        var mm = NewC64();
        mm.Load("memtop.bin", mt);
        Frames(mm, 10);
        string mtGot = Convert.ToHexString(mm.Ram, 0x03F0, 4);
        Check(mtGot == "34563456", $"C64: FE2Dh sets MEMSIZ from X / Y (0283 0284 X Y = {mtGot}, original 34563456)");
        // CHROUT to the screen returns with interrupts enabled on both machines, GETIN leaves the I flag alone (the originals as black
        // boxes: P 30h after SEI + CHROUT, 36h after SEI + GETIN); Trashman's title waits on the jiffy clock after printing with the I
        // flag still set from the reset. RAMTAS, RESTOR, IOINIT, CINT; SEI, LDA #41, JSR FFD2, PHP, PLA -> 03F0; SEI, JSR FFE4, PHP,
        // PLA -> 03F1
        foreach (var kind in new[] { CbmKind.C64, CbmKind.Vic20 })
        {
            byte[] init = kind == CbmKind.C64 ? [0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x84, 0xFF, 0x20, 0x81, 0xFF]
                : [0x20, 0x8D, 0xFD, 0x20, 0x52, 0xFD, 0x20, 0xF9, 0xFD, 0x20, 0x18, 0xE5];
            // then "B" and RETURN in the keyboard buffer (0277h, NDX C6h = 2), so the screen line is "AB"; three times CLV, SEI,
            // JSR FFCF, PHP, STA 03F5+i (the character), PLA, STA 03F2+i (P): the line input, then the rest of the line, then its RETURN
            byte[] chrin = [];
            for (int i = 0; i < 3; i++) chrin = [.. chrin, 0xB8, 0x78, 0x20, 0xCF, 0xFF, 0x08, 0x8D, (byte)(0xF5 + i), 0x03, 0x68, 0x8D, (byte)(0xF2 + i), 0x03];
            byte[] body = [.. init, 0x78, 0xA9, 0x41, 0x20, 0xD2, 0xFF, 0x08, 0x68, 0x8D, 0xF0, 0x03, 0x78, 0x20, 0xE4, 0xFF, 0x08, 0x68, 0x8D, 0xF1, 0x03,
                0xA9, 0x42, 0x8D, 0x77, 0x02, 0xA9, 0x0D, 0x8D, 0x78, 0x02, 0xA9, 0x02, 0x85, 0xC6, .. chrin];
            ushort basePc = kind == CbmKind.C64 ? (ushort)0x8000 : (ushort)0xA000;
            int loop = basePc + 9 + body.Length;
            var img = new byte[0x2000];
            img[0] = 0x09; img[1] = (byte)(basePc >> 8); img[2] = 0x09; img[3] = (byte)(basePc >> 8);
            byte[] sig = kind == CbmKind.C64 ? [0xC3, 0xC2, 0xCD, 0x38, 0x30] : [0x41, 0x30, 0xC3, 0xC2, 0xCD];
            sig.CopyTo(img, 4);
            body.CopyTo(img, 9);
            img[9 + body.Length] = 0x4C; img[10 + body.Length] = (byte)loop; img[11 + body.Length] = (byte)(loop >> 8);
            CbmMachine cm = kind == CbmKind.C64 ? NewC64() : (CbmMachine)NewVic20();
            cm.Load(kind == CbmKind.C64 ? "cli.bin" : "cli.a0", img);
            Frames(cm, Settle(30));
            string nm = kind == CbmKind.C64 ? "C64" : "VIC-20";
            Check(cm.Ram[0x03F0] == 0x30 && cm.Ram[0x03F1] == 0x36,
                $"{nm}: CHROUT to the screen returns with interrupts enabled, GETIN leaves them off (P {cm.Ram[0x03F0]:X2} / {cm.Ram[0x03F1]:X2}, original 30 / 36)");
            string chrinGot = Convert.ToHexString(cm.Ram, 0x03F2, 6);
            Check(chrinGot == ChrinOriginal,
                $"{nm}: CHRIN's line input starts at the cursor and runs with interrupts enabled; its RETURN comes back with V set and I as the caller left it (P P P A A A = {chrinGot}, original {ChrinOriginal})");
        }
        // a cartridge holding a BASIC program (States and Capitals Tutorial on the C64, Kindercomp on the VIC-20): the KERNAL set-up,
        // then BASIC's cold start in its parts (initialize the vectors, BASIC's RAM, the start-up message), TXTTAB set to the program
        // in the cartridge ROM (10 POKE 830,77), RUN in the keyboard buffer, and the jump into the main loop (C64 E39Dh, VIC-20 C474h)
        foreach (var kind in new[] { CbmKind.C64, CbmKind.Vic20 })
        {
            bool c64 = kind == CbmKind.C64;
            ushort basePc = c64 ? (ushort)0x8000 : (ushort)0xA000, prog = (ushort)(basePc + 0x100);
            byte[] init = c64 ? [0x20, 0xA3, 0xFD, 0x20, 0x50, 0xFD, 0x20, 0x15, 0xFD, 0x20, 0x5B, 0xFF, 0x58, 0x20, 0x53, 0xE4, 0x20, 0xBF, 0xE3, 0x20, 0x22, 0xE4]
                : [0x20, 0x8D, 0xFD, 0x20, 0x52, 0xFD, 0x20, 0xF9, 0xFD, 0x20, 0x18, 0xE5, 0x58, 0x20, 0x5B, 0xE4, 0x20, 0xA4, 0xE3, 0x20, 0x04, 0xE4];
            byte[] bcode = [.. init, 0xA9, (byte)prog, 0x85, 0x2B, 0xA9, (byte)(prog >> 8), 0x85, 0x2C,
                0xA9, (byte)'R', 0x8D, 0x77, 0x02, 0xA9, (byte)'U', 0x8D, 0x78, 0x02, 0xA9, (byte)'N', 0x8D, 0x79, 0x02, 0xA9, 0x0D, 0x8D, 0x7A, 0x02,
                0xA9, 0x04, 0x85, 0xC6, 0x4C, c64 ? (byte)0x9D : (byte)0x74, c64 ? (byte)0xE3 : (byte)0xC4];
            var img = new byte[0x2000];
            img[0] = 0x09; img[1] = (byte)(basePc >> 8); img[2] = 0x09; img[3] = (byte)(basePc >> 8);
            byte[] sig = c64 ? [0xC3, 0xC2, 0xCD, 0x38, 0x30] : [0x41, 0x30, 0xC3, 0xC2, 0xCD];
            sig.CopyTo(img, 4);
            bcode.CopyTo(img, 9);
            BasicPrg(prog, (10, [0x97, 0x20, .. "830"u8, 0x2C, .. "77"u8]))[2..].CopyTo(img, 0x100);
            CbmMachine bm2 = c64 ? NewC64() : (CbmMachine)NewVic20();
            bm2.Load(c64 ? "basiccart.bin" : "basiccart.a0", img);
            Frames(bm2, Settle(60));
            Check(bm2.Ram[830] == 77, $"{(c64 ? "C64" : "VIC-20")}: a cartridge's BASIC program runs through BASIC's cold start in parts and the main loop ({(c64 ? "E453h E3BFh E422h E39Dh" : "E45Bh E3A4h E404h C474h")}; marker {bm2.Ram[830]})");
        }
        // joystick 1 shares CIA 1's port B with the keyboard rows: held up it closes row 0 in every column, and the built-in scan
        // reads the highest key number, "1" (Congo Bongo's "1 for one player" prompt takes it). The original types nothing for
        // joystick 1 up (cbmtest --roms, "joystick 1 types what it does on the original"), though the eight row-0 keys pressed
        // together give "1" on both: an open difference, so this check is the built-in's alone
        if (_fwC64 == null)
        {
            var jm = Empty(CbmKind.C64);
            Frames(jm, 120);
            Type(jm, "10 GET A$:IF A$=\"\"GOTO 10\n20 POKE 830,ASC(A$):END\nRUN\n", 20);
            Frames(jm, 4, _ => { var f = new InputFrame(); f[1] = 0x10; return f; });
            Frames(jm, 20);
            Check(jm.Ram[830] == (byte)'1', $"C64: joystick 1 up reads as the key \"1\" with the built-in firmware (GET gave {jm.Ram[830]})");
        }
        // a VIC-20 cartridge at A000h with the A0CBM signature
        var v = new byte[0x2000];
        v[0] = 0x09; v[1] = 0xA0; v[2] = 0x09; v[3] = 0xA0;
        v[4] = 0x41; v[5] = 0x30; v[6] = 0xC3; v[7] = 0xC2; v[8] = 0xCD;
        byte[] vc = [0xA9, 0x66, 0x8D, 0x3C, 0x03, 0x4C, 0x0E, 0xA0];
        vc.CopyTo(v, 9);
        var vm = NewVic20();
        vm.Load("game.a0", v);
        Frames(vm, 30);
        Check(vm.Ram[0x033C] == 0x66, "VIC-20: a cartridge at A000h autostarts (A0CBM)");
        // the VIC-20's VIC set-up at E5C3h (Tomarc the Barbarian) and colour pointer at EAB2h (Menagerie), and the C64's EA24h; the
        // results are the original KERNALs' as black boxes: 9002h 16h, 9005h C0h, HIBASE kept; F3h / F4h = 9400h / D800h + the line
        // pointer's offset within 1 KB. 9002 = 55, HIBASE = 77, JSR E5C3, 9002 / 9005 / HIBASE -> 03F0-03F2; D1/D2 = 1E2C,
        // JSR EAB2, F3 / F4 / D1 / D2 -> 03F3-03F6
        var vv = new byte[0x2000];
        vv[0] = 0x09; vv[1] = 0xA0; vv[2] = 0x09; vv[3] = 0xA0;
        vv[4] = 0x41; vv[5] = 0x30; vv[6] = 0xC3; vv[7] = 0xC2; vv[8] = 0xCD;
        byte[] vvCode = [0xA9, 0x55, 0x8D, 0x02, 0x90, 0xA9, 0x77, 0x8D, 0x88, 0x02, 0x20, 0xC3, 0xE5, 0xAD, 0x02, 0x90, 0x8D, 0xF0, 0x03, 0xAD, 0x05, 0x90,
            0x8D, 0xF1, 0x03, 0xAD, 0x88, 0x02, 0x8D, 0xF2, 0x03, 0xA9, 0x2C, 0x85, 0xD1, 0xA9, 0x1E, 0x85, 0xD2, 0xA9, 0x11, 0x85, 0xF3, 0x85, 0xF4,
            0x20, 0xB2, 0xEA, 0xA5, 0xF3, 0x8D, 0xF3, 0x03, 0xA5, 0xF4, 0x8D, 0xF4, 0x03, 0xA5, 0xD1, 0x8D, 0xF5, 0x03, 0xA5, 0xD2, 0x8D, 0xF6, 0x03,
            0x4C, 0x4D, 0xA0];
        vvCode.CopyTo(vv, 9);
        var vvm = NewVic20();
        vvm.Load("vicinit.a0", vv);
        Frames(vvm, 10);
        string got = Convert.ToHexString(vvm.Ram, 0x03F0, 7);
        Check(got == "16C0772C962C1E", $"VIC-20: E5C3h and EAB2h leave what the original does (9002 9005 HIBASE F3 F4 D1 D2 = {got}, original 16C0772C962C1E)");
        var cp = new byte[0x2000];
        cp[0] = 0x09; cp[1] = 0x80; cp[2] = 0x09; cp[3] = 0x80;
        cp[4] = 0xC3; cp[5] = 0xC2; cp[6] = 0xCD; cp[7] = 0x38; cp[8] = 0x30;
        byte[] cpCode = [0xA9, 0x28, 0x85, 0xD1, 0xA9, 0x04, 0x85, 0xD2, 0xA9, 0x11, 0x85, 0xF3, 0x85, 0xF4, 0x20, 0x24, 0xEA, 0xA5, 0xF3, 0x8D, 0xF3, 0x03,
            0xA5, 0xF4, 0x8D, 0xF4, 0x03, 0x4C, 0x24, 0x80];
        cpCode.CopyTo(cp, 9);
        var cpm = NewC64();
        cpm.Load("colour.bin", cp);
        Frames(cpm, 10);
        Check(cpm.Ram[0x03F3] == 0x28 && cpm.Ram[0x03F4] == 0xD8, $"C64: EA24h sets the colour pointer from the line pointer (F3/F4 ${cpm.Ram[0x03F4]:X2}{cpm.Ram[0x03F3]:X2}, original $D828)");
    }

    static void Originals(string root, string? shots)
    {
        foreach (var (kind, zip) in new[] { (CbmKind.C64, @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip"), (CbmKind.Vic20, @"Commodore - VIC-20\[BIOS] Commodore VIC-20 (USA).zip") })
        {
            string path = Path.Combine(root, zip);
            string n = kind == CbmKind.C64 ? "C64" : "VIC-20";
            if (!File.Exists(path)) { Console.WriteLine($"SKIP  {n}: original ROMs not found ({path})"); continue; }
            string drive = Path.Combine(root, @"Commodore - 64\[BIOS] Commodore 1541 (World) (R2).zip");
            var roms = CbmRomFiles.Read(path, kind, File.Exists(drive) ? drive : null);
            Check(roms != null, $"{n}: the original ROM set is recognized");
            if (roms == null) continue;
            var m = Empty(kind, originals: roms);
            Frames(m, 200);
            string s = Screen(m);
            Check(s.Contains("READY."), $"{n}: the original firmware boots (black box) to READY");
            Type(m, "PRINT 6*7\n");
            Check(Screen(m).Contains(" 42"), $"{n}: the original firmware reads the emulated keyboard (every row / column wired as documented)");
            Shot(m, shots, n + "-original");
            if (roms.Drive == null) { Console.WriteLine($"SKIP  {n}: no 1541 ROM for the true drive"); continue; }
            RewindMidLoad(kind, n + " over the true drive", roms);
            // the original KERNAL loading over the serial bus from the true 1541 (its own 6502, VIAs and GCR head)
            int start = kind == CbmKind.C64 ? 0x0801 : 0x1001;
            var prg = new List<byte> { (byte)start, (byte)(start >> 8) };
            int next = start + 15;
            prg.AddRange(new byte[] { (byte)next, (byte)(next >> 8), 10, 0, 0x99, 0x20, 0x22 });
            prg.AddRange("DISK OK"u8.ToArray());
            prg.AddRange(new byte[] { 0x22, 0, 0, 0 });
            var img = new MediaImage("test", "test.d64", CbmDisk.Blank("BEAMRACER", "BR"));
            new CbmDisk(img).WriteFile(CbmDisk.Petscii("DISKTEST"), CbmFileType.Prg, prg.ToArray());
            CbmMachine d = kind == CbmKind.C64 ? new C64() : new Vic20();
            d.SetOriginals(roms);
            d.FirmwareChoice = CbmFirmwareChoice.Original;
            d.Load("test.d64", img.Data, [], new MediaSet([img]));
            int f = 0;
            while (f < 3000 && !Screen(d).Contains("DISK OK", StringComparison.Ordinal)) { Frames(d, 50); f += 50; }
            Check(Screen(d).Contains("DISK OK", StringComparison.Ordinal), $"{n}: the original KERNAL LOADs from the true 1541 over the serial bus and RUNs ({f} frames; {FirstLines(Screen(d))})");
            Shot(d, shots, n + "-truedrive");
        }
    }

    // ------------------------------------------------------------------ the compat sweep's judgement

    // a sweep run, seconds long, as `compat` judges it: of a file's bytes on the built-in firmware (name: the title it is judged as),
    // or of a file from the user's sets
    static CompatTest.Result Judge(CbmKind kind, byte[] data, string file, string name, double seconds)
    {
        var content = CbmContent.Open(data, file, siblings: false);
        CbmMachine m = kind == CbmKind.C64 ? new C64(false) : new Vic20();
        m.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        content.LoadInto(m);
        return CompatTest.JudgeCbm(m, name, kind == CbmKind.C64 ? "C64" : "VIC20", content, null, 0, seconds, null, System.Diagnostics.Stopwatch.StartNew());
    }

    static CompatTest.Result JudgeFile(string path, double seconds, CbmRoms? originals = null)
    {
        var m = Boot(path, originals != null ? CbmFirmwareChoice.Original : CbmFirmwareChoice.BuiltIn, originals, out var content);
        return CompatTest.JudgeCbm(m, path, m.Kind == CbmKind.C64 ? "C64" : "VIC20", content, originals, 0, seconds, null, System.Diagnostics.Stopwatch.StartNew());
    }

    // a .crt file: the 64-byte header (hardware type, EXROM / GAME as the cartridge's lines, name) and one 8 KB CHIP at 8000h
    internal static byte[] Crt(int hardware, byte[] rom, string name)
    {
        var f = new byte[0x40 + 0x10 + rom.Length];
        "C64 CARTRIDGE   "u8.CopyTo(f);
        f[0x13] = 0x40; f[0x14] = 1; // header length, version 1.0
        f[0x16] = (byte)(hardware >> 8); f[0x17] = (byte)hardware;
        f[0x18] = 0; f[0x19] = 1; // EXROM active, GAME inactive: 8 KB at 8000h
        Encoding.ASCII.GetBytes(name).CopyTo(f, 0x20);
        "CHIP"u8.CopyTo(f.AsSpan(0x40));
        int len = 0x10 + rom.Length;
        f[0x44] = (byte)(len >> 24); f[0x45] = (byte)(len >> 16); f[0x46] = (byte)(len >> 8); f[0x47] = (byte)len;
        f[0x4C] = 0x80; f[0x4E] = (byte)(rom.Length >> 8); f[0x4F] = (byte)rom.Length;
        rom.CopyTo(f, 0x50);
        return f;
    }

    // a BASIC program file from tokenized lines (line number, bytes), linked from the start of BASIC
    internal static byte[] BasicPrg(int start, params (int Line, byte[] Code)[] lines)
    {
        var p = new List<byte> { (byte)start, (byte)(start >> 8) };
        int at = start;
        foreach (var (line, code) in lines)
        {
            int next = at + 4 + code.Length + 1;
            p.AddRange([(byte)next, (byte)(next >> 8), (byte)line, (byte)(line >> 8), .. code, 0]);
            at = next;
        }
        p.AddRange([0, 0]);
        return [.. p];
    }

    static void Harness()
    {
        // a cartridge of a hardware type the core runs as a plain ROM (Final Cartridge III, 3) that ends on the bare machine's
        // READY.: not a utility at work, and not ok
        // the start code sets the machine up as the KERNAL's reset would and starts BASIC (JMP (A000h)); a utility would also move the
        // IRQ vector (0314h), as a fast loader does
        // blank: the display is turned off before BASIC starts, so its READY. is in screen RAM only; write: bytes placed before the start
        byte[] Toolkit(bool hook, bool blank = false, byte[]? write = null)
        {
            var img = Autostart8K([0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF,
                .. hook ? new byte[] { 0xA9, 0x00, 0x8D, 0x18, 0x03, 0xA9, 0x81, 0x8D, 0x19, 0x03 } : [0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA],
                .. blank ? new byte[] { 0xA9, 0x0B, 0x8D, 0x11, 0xD0 } : [], .. write ?? [], 0x58, 0x6C, 0x00, 0xA0]);
            return img;
        }
        var r = Judge(CbmKind.C64, Crt(20, Toolkit(false), "SUPER SNAPSHOT 5"), "ss5.crt", "Super Snapshot 5 (Test) (Program).crt", 20);
        Check(r.Status == "unsupported" && CompatJson.Map(r.Status) != "ok", $"compat: a Super Snapshot 5 (type 20, not emulated) left on the bare READY. is unsupported, not ok ({r.Status}: {r.Detail})");
        // a utility cartridge that took over (the NMI vector, 0318h, moved into its own window); the same cartridge without the vector is the bare READY.
        // An IRQ vector into the window with a real handler is a utility too (HarnessVectors). An earlier freeze with one was the type-10 Epyx ROM
        // switched off at IRQ time, not the IRQ.
        r = Judge(CbmKind.C64, Toolkit(true), "toolkit.bin", "Test Toolkit (Program).bin", 20);
        Check(r.Status == "utility" && CompatJson.Map(r.Status) == "utility", $"compat: a utility cartridge that moved the NMI vector (0318h) into its window is a utility, counted apart from ok ({r.Status}: {r.Detail})");
        r = Judge(CbmKind.C64, Crt(0, Toolkit(true), "FASTLOAD"), "pos10.crt", "Test Toolkit (Program).crt", 20);
        Check(r.Status == "utility", $"compat: a utility cartridge (type 0) whose NMI vector (0318h) moved into its window is a utility (positive case) ({r.Status}: {r.Detail})");
        r = Judge(CbmKind.C64, Toolkit(false), "toolkit0.bin", "Test Toolkit (Program).bin", 20);
        Check(r.Status == "basic-ready", $"compat: a utility cartridge that changed nothing is basic-ready ({r.Status}: {r.Detail})");
        // a KCS Power Cartridge (type 2) that moved the IRQ vector is unsupported: the core runs that type as a plain ROM, so it cannot
        // have taken over, and the utility test is not made
        r = Judge(CbmKind.C64, Crt(2, Toolkit(true), "POWER CARTRIDGE"), "kcs2.crt", "Power Cartridge (Test) (Program).crt", 20);
        Check(r.Status == "unsupported", $"compat: a type-2 cartridge (not emulated) that moved a vector is unsupported, not a utility ({r.Status}: {r.Detail})");
        // a loader (type 10) that starts BASIC in parts (E453h, E3BFh, E422h, the parts States and Capitals calls), writes 0300h and leaves
        // TXTTAB and MEMSIZ at 0000h, then goes to BASIC's main loop (E39Dh): BASIC cannot store a line, so it is a failure, not a utility
        byte[] broken = Autostart8K([0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF, 0x20, 0x53, 0xE4, 0x20, 0xBF, 0xE3, 0x20, 0x22, 0xE4,
            0xA9, 0x00, 0x8D, 0x00, 0x03, 0xA9, 0x80, 0x8D, 0x01, 0x03, 0xA9, 0x00, 0x85, 0x2B, 0x85, 0x2C, 0x85, 0x37, 0x85, 0x38, 0x4C, 0x9D, 0xE3]);
        r = Judge(CbmKind.C64, Crt(0, broken, "BROKEN"), "broken10.crt", "Test Broken Toolkit (Program).crt", 20);
        Check(r.Status == "basic-error" && CompatJson.Map(r.Status) == "fails", $"compat: a utility that zeroes TXTTAB and MEMSIZ (and hooks 0300h) is a failure, not a utility ({r.Status}: {r.Detail})");
        // a type-10 cartridge that hooks BASIC's vectors (0300h-030Bh) only: the built-in BASIC does not dispatch through them
        // (started in parts, as the broken loader is: the cold start would set 0300h again, as BasicVectors does)
        byte[] parts = [0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF, 0x20, 0x53, 0xE4, 0x20, 0xBF, 0xE3, 0x20, 0x22, 0xE4];
        byte[] hook0300 = Autostart8K([.. parts, 0xA9, 0x00, 0x8D, 0x00, 0x03, 0xA9, 0x80, 0x8D, 0x01, 0x03, 0x4C, 0x9D, 0xE3]);
        r = Judge(CbmKind.C64, Crt(0, hook0300, "BASICHOOK"), "basichook10.crt", "Test BASIC Toolkit (Program).crt", 20);
        Check(r.Status == "unsupported" && r.Detail.Contains("0300h-030Bh", StringComparison.Ordinal), $"compat: a cartridge whose only change is a hook of BASIC's vectors is unsupported on the built-in ({r.Status}: {r.Detail})");
        // a KERNAL I/O vector (0328h, which the built-in does not call) set to the built-in KERNAL at E1EDh: the firmware's own code, not a takeover
        r = Judge(CbmKind.C64, Crt(0, Toolkit(false, write: [0xA9, 0xED, 0x8D, 0x28, 0x03, 0xA9, 0xE1, 0x8D, 0x29, 0x03]), "KERNALVEC"), "kernalvec10.crt", "Test Kernal Toolkit (Program).crt", 20);
        Check(r.Status == "basic-ready", $"compat: a vector moved to a KERNAL address is not a takeover ({r.Status}: {r.Detail})");
        // a utility whose READY. is on a blanked display: the picture is judged first, so it is blank, not a utility
        r = Judge(CbmKind.C64, Crt(0, Toolkit(true, blank: true), "FASTLOAD"), "fl10b.crt", "Test Fast Toolkit (Program).crt", 20);
        Check(r.Status == "blank" || r.Status == "blank-end", $"compat: a utility over a blanked display is blank, not a utility ({r.Status}: {r.Detail})");
        // a cartridge that blanks the screen and loops: no READY., a picture that is one colour
        byte[] loop = Autostart8K([0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF, 0xA9, 0x0B, 0x8D, 0x11, 0xD0, 0x4C, 0x1A, 0x80]);
        r = Judge(CbmKind.C64, Crt(0, loop, "BLANK LOOP"), "loop.crt", "Blank Loop (Test).crt", 20);
        Check(r.Status is "blank" or "blank-end" or "frozen", $"compat: a cartridge that blanks the screen and loops is blank or frozen ({r.Status}: {r.Detail})");
        // a loader whose start screen has one stray character (screen code 34h, the "4" of VIC-20 BASIC 4.0) above READY.: not a start screen
        r = Judge(CbmKind.C64, Crt(0, Toolkit(false, write: [0xA9, 0x34, 0x8D, 0x00, 0x04]), "STRAY"), "stray.crt", "Test Stray Toolkit (Program).crt", 20);
        Check(r.Status == "basic-ready", $"compat: a stray character on the start screen is not a utility's start screen ({r.Status}: {r.Detail})");
        // the harness types RUN only for what the app starts by typing: programs, tapes and disks, never cartridges
        Check(!CompatTest.TypedByApp(CbmContent.Open(new byte[0x2000], "game.crt", siblings: false)) && !CompatTest.TypedByApp(CbmContent.Open(new byte[0x2000], "game.bin", siblings: false))
            && CompatTest.TypedByApp(CbmContent.Open([1, 8, 0, 0], "game.prg", siblings: false)) && CompatTest.TypedByApp(CbmContent.Open(CbmDisk.Blank("X", "XX"), "game.d64", siblings: false)),
            "compat: RUN is typed for programs and disks, not for cartridges");
        // a program that ends on its first RUN and stops on a still picture after the second: frozen counts from the RUN the
        // harness typed (its picture history starts again there)
        foreach (var kind in new[] { CbmKind.C64, CbmKind.Vic20 })
        {
            int start = kind == CbmKind.C64 ? 0x0801 : 0x1001;
            var prg = BasicPrg(start,
                (10, [0x8B, 0x20, 0xC2, 0x28, .. "251"u8, 0x29, 0xB2, (byte)'7', 0x20, 0xA7, 0x20, .. "30"u8]), // IF PEEK(251)=7 THEN 30
                (20, [0x97, 0x20, .. "251"u8, 0x2C, (byte)'7', 0x3A, 0x80]), // POKE 251,7:END
                (30, [0x89, 0x20, .. "30"u8])); // GOTO 30
            r = Judge(kind, prg, "still.prg", "Still (Test).prg", 20);
            Check(r.Status == "frozen", $"compat: {kind}: a picture that stops after the harness's RUN is frozen ({r.Status}: {r.Detail})");
        }
        // the built-in's C= and CTRL codes and keyboard tables against what the originals gave (cbmtest --roms records them: KeysOnOriginals,
        // KeyTablesOnOriginals)
        foreach (var (kind, modifier, codes) in KeyCodesOriginal)
        {
            string line = KeyCodesLine(kind, KeyCodes(kind, null, modifier));
            Check(line == codes, $"{(kind == CbmKind.C64 ? "C64" : "VIC-20")}: the built-in's codes {(modifier.Length > 0 ? "with " + modifier : "alone")} are the originals' ({(line == codes ? "as recorded" : line)})");
        }
    }

    // the vector cases on the built-in firmware: a changed vector counts only where the firmware runs it (the IRQ, BRK and NMI vectors, 0314h-0319h),
    // and a hook of BASIC's or the KERNAL I/O vectors, which the built-in does not call, is unsupported (it needs the original BASIC or KERNAL)
    static void HarnessVectors()
    {
        // a loader that sets the vector at 'at' to 'to' (low byte first, as LDA / STA)
        byte[] Vec(int at, int to) => [0xA9, (byte)to, 0x8D, (byte)at, (byte)(at >> 8), 0xA9, (byte)(to >> 8), 0x8D, (byte)(at + 1), (byte)((at + 1) >> 8)];
        // a type-0 cartridge (not type 10: its Epyx ROM switches off 512 cycles after the last ROML or I/O1 read, and the built-in KERNAL's
        // traps take no cycles, so type 10 worked here only because of that; the originals' RAMTAS outlasts it): the KERNAL's reset set-up,
        // the writes, then BASIC's cold start (JMP (A000h)), as the Toolkit cases start. The names carry a utility family ("Toolkit"), which
        // is how a type-0 cartridge is judged a utility (IsUtility)
        byte[] Loader(params byte[][] writes) => Autostart8K([0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF, .. writes.SelectMany(w => w), 0x58, 0x6C, 0x00, 0xA0]);

        // a hook of BASIC's vectors (0308h, 0316h) into the cartridge's window: the built-in BASIC does not call 0308h, so it is unsupported on the built-in
        // (and a utility with the original ROMs: VectorsOnOriginals)
        var r = Judge(CbmKind.C64, Crt(0, Loader(Vec(0x0308, 0x8000), Vec(0x0316, 0x8000)), "HOOKS"), "hooks10.crt", "Test Hook Toolkit (Program).crt", 20);
        Check(r.Status == "unsupported" && r.Detail.Contains("0300h-030Bh", StringComparison.Ordinal), $"compat: a loader hooking BASIC's 0308h and the BRK vector is unsupported on the built-in ({r.Status}: {r.Detail})");
        // a hook of a KERNAL I/O vector (0328h) into the cartridge window: the built-in KERNAL and BASIC do not call it
        r = Judge(CbmKind.C64, Crt(0, Loader(Vec(0x0328, 0x8000)), "IOHOOK"), "iohook10.crt", "Test I-O Toolkit (Program).crt", 20);
        Check(r.Status == "unsupported" && r.Detail.Contains("KERNAL I/O", StringComparison.Ordinal), $"compat: a loader hooking a KERNAL I/O vector (0328h) is unsupported on the built-in ({r.Status}: {r.Detail})");
        // a vector into RAM at C000h (the IRQ vector): a utility. The routine there is JMP EA31h, the built-in IRQ main, so the IRQs go on
        byte[] ramRoutine = [0xA9, 0x4C, 0x8D, 0x00, 0xC0, 0xA9, 0x31, 0x8D, 0x01, 0xC0, 0xA9, 0xEA, 0x8D, 0x02, 0xC0];
        r = Judge(CbmKind.C64, Crt(0, Loader(ramRoutine, Vec(0x0314, 0xC000)), "RAMVEC"), "ramvec10.crt", "Test RAM Toolkit (Program).crt", 20);
        Check(r.Status == "utility", $"compat: a vector moved into RAM (C000h) is a utility on the built-in ({r.Status}: {r.Detail})");
        // a vector into the built-in BASIC (A483h, its main loop) is the firmware's own code, not a takeover: the program can not have taken over (it may jam)
        r = Judge(CbmKind.C64, Crt(0, Loader(Vec(0x0314, 0xA483)), "BASICVEC"), "basicvec10.crt", "Test BASIC Toolkit (Program).crt", 20);
        Check(r.Status != "utility", $"compat: an 8K cartridge that sets the IRQ vector to A483h (BASIC's ROM) is not a utility ({r.Status}: {r.Detail})");
        // BASIC's pointers with TXTTAB equal to MEMSIZ: no line can be stored (TXTTAB below MEMSIZ is needed), a failure, never a utility
        byte[] equal = Autostart8K([0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF, 0x20, 0x53, 0xE4, 0x20, 0xBF, 0xE3, 0x20, 0x22, 0xE4,
            0xA9, 0x00, 0x85, 0x2B, 0xA9, 0x90, 0x85, 0x2C, 0xA9, 0x00, 0x85, 0x37, 0xA9, 0x90, 0x85, 0x38, 0x4C, 0x9D, 0xE3]);
        r = Judge(CbmKind.C64, Crt(0, equal, "EQUAL"), "equal10.crt", "Test Equal Toolkit (Program).crt", 20);
        Check(r.Status == "basic-error" && r.Detail.Contains("TXTTAB 9000h, MEMSIZ 9000h", StringComparison.Ordinal), $"compat: TXTTAB equal to MEMSIZ is a failure (no line can be stored), not a utility ({r.Status}: {r.Detail})");

        SaveStubHook();
        // the VIC-20: a cartridge at A000h (A0CBM) that sets the NMI vector (0318h) to 'to' after starting BASIC in parts (E45Bh, E3A4h,
        // E404h), then goes to the main loop (C474h); the NMI never fires in the test
        byte[] Vic(int to)
        {
            var v = new byte[0x2000];
            v[0] = 0x09; v[1] = 0xA0; v[2] = 0x09; v[3] = 0xA0; v[4] = 0x41; v[5] = 0x30; v[6] = 0xC3; v[7] = 0xC2; v[8] = 0xCD;
            byte[] code = [0x20, 0x8D, 0xFD, 0x20, 0x52, 0xFD, 0x20, 0xF9, 0xFD, 0x20, 0x18, 0xE5, // the KERNAL's set-up, as the cold-start test does
                0x20, 0x5B, 0xE4, 0x20, 0xA4, 0xE3, 0x20, 0x04, 0xE4, .. Vec(0x0318, to), 0x4C, 0x74, 0xC4];
            code.CopyTo(v, 9);
            return v;
        }
        r = Judge(CbmKind.Vic20, Vic(0xA800), "vicram.a0", "Test Toolkit (Program).a0", 20);
        Check(r.Status == "utility", $"VIC-20: a vector into A000h-BFFFh (the cartridge) is a utility ({r.Status}: {r.Detail})");
        r = Judge(CbmKind.Vic20, Vic(0xC100), "vicbasic.a0", "Test Toolkit (Program).a0", 20);
        Check(r.Status != "utility", $"VIC-20: a vector into C000h-FFFFh (BASIC and KERNAL) is not a utility ({r.Status}: {r.Detail})");

        // the cartridge windows a vector may point into: DE00h (the I/O window) is outside the firmware with a cartridge, and A000h-BFFFh
        // only where the cartridge maps its ROMH (EXROM and GAME both active, a 16K type-0 image). Each image starts as the built-in's cold start
        // in parts (E453h, E3BFh, E422h), writes its vector, and goes to BASIC's main loop (E39Dh)
        byte[] Parts(int size, bool cli, params byte[][] writes)
        {
            var img = new byte[size];
            Autostart8K([0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF, 0x20, 0x53, 0xE4, 0x20, 0xBF, 0xE3, 0x20, 0x22, 0xE4,
                .. writes.SelectMany(w => w), .. cli ? new byte[] { 0x58 } : [], 0x4C, 0x9D, 0xE3]).CopyTo(img, 0);
            return img;
        }
        // the cartridge sets the IRQ vector to DE00h (its I/O window, outside the firmware with a cartridge). It masks the CIA and VIC
        // interrupts first (an IRQ taken into DE00h jams the CPU), sets BASIC's pointers and the two vectors the built-in cold start sets
        // (0300h and 0302h, so they are not hooks), then the IRQ vector, prints READY. and spins on INC 0400h (the masked cursor does not blink)
        var io8 = new List<byte> { 0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF, 0xA9, 0x7F, 0x8D, 0x0D, 0xDC, 0xA9, 0x00, 0x8D, 0x1A, 0xD0 };
        io8.AddRange([0xA9, 0x00, 0x85, 0x2B, 0xA9, 0x08, 0x85, 0x2C, 0xA9, 0x00, 0x85, 0x37, 0xA9, 0xA0, 0x85, 0x38]);
        io8.AddRange(Vec(0x0300, 0xE38B));
        io8.AddRange(Vec(0x0302, 0xA483));
        io8.AddRange(Vec(0x0314, 0xDE00));
        io8.AddRange([0xA9, 0x0D, 0x20, 0xD2, 0xFF]);
        foreach (char ch in "READY.") io8.AddRange([0xA9, (byte)ch, 0x20, 0xD2, 0xFF]);
        io8.AddRange([0xA9, 0x0D, 0x20, 0xD2, 0xFF]);
        int spinAt = 0x8009 + io8.Count;
        io8.AddRange([0xEE, 0x00, 0x04, 0x4C, (byte)spinAt, (byte)(spinAt >> 8)]);
        r = Judge(CbmKind.C64, Crt(0, Autostart8K(io8.ToArray()), "IO8"), "io8.crt", "Test Toolkit (Program).crt", 20);
        Check(r.Status == "utility", $"compat: an 8K type-0 cartridge that sets the IRQ vector to DE00h (its I/O window, outside the firmware with a cartridge) is a utility ({r.Status}: {r.Detail})");
        // the same vector with no cartridge: DE00h is the chips' own I/O, not outside the firmware, so the program is not a utility
        // (the interrupts masked, so the program reaches READY. and only the vector decides)
        byte[] noCart = [0x01, 0x08, 0x0B, 0x08, 0x0A, 0x00, 0x9E, 0x32, 0x30, 0x36, 0x31, 0x00, 0x00, 0x00, 0xA9, 0x7F, 0x8D, 0x0D, 0xDC, 0xA9, 0x00, 0x8D, 0x1A, 0xD0, 0xA9, 0x00, 0x8D, 0x14, 0x03, 0xA9, 0xDE, 0x8D, 0x15, 0x03, 0x60];
        r = Judge(CbmKind.C64, noCart, "io.prg", "Test Toolkit (Program).prg", 20);
        Check(r.Status == "basic-ready", $"compat: the same vector with no cartridge is basic-ready, not a utility ({r.Status}: {r.Detail})");
        // a 16K type-0 image with GAME active as well as EXROM: its ROMH is at A000h, so a vector there is outside the firmware
        // a 16K cartridge replaces BASIC's ROM at A000h, so BASIC's own cold start (which sets the vectors) cannot be run from it: the cartridge
        // sets the KERNAL, the pointers (TXTTAB 0800h, MEMSIZ A000h) and its vector, and prints READY. on a loop
        byte[] Ready16(params byte[][] writes)
        {
            var code = new List<byte> { 0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF,
                0xA9, 0x00, 0x85, 0x2B, 0xA9, 0x08, 0x85, 0x2C, 0xA9, 0x00, 0x85, 0x37, 0xA9, 0xA0, 0x85, 0x38 };
            code.AddRange(writes.SelectMany(w => w));
            foreach (char ch in "READY.\r") code.AddRange([0xA9, (byte)ch, 0x20, 0xD2, 0xFF]);
            code.AddRange([0x4C, 0x9D, 0xE3]); // BASIC's READY loop (E39Dh), which blinks the cursor
            var img = new byte[0x2000];
            Autostart8K(code.ToArray()).CopyTo(img, 0);
            return img;
        }
        var rom16 = new byte[0x4000];
        Ready16(Vec(0x0318, 0xA100)).CopyTo(rom16, 0);
        var c16 = Crt(0, rom16, "ROMH16");
        c16[0x19] = 0; // GAME active: 16K at 8000h and A000h
        r = Judge(CbmKind.C64, c16, "romh16.crt", "Test Toolkit (Program).crt", 20);
        Check(r.Status == "utility", $"compat: a 16K type-0 cartridge (EXROM and GAME) that sets the NMI vector to A100h (its ROMH) is a utility ({r.Status}: {r.Detail})");
        // the same vector in an 8K cartridge: A000h-BFFFh is then BASIC's ROM, not outside the firmware, so not a utility
        r = Judge(CbmKind.C64, Crt(0, Parts(0x2000, false, Vec(0x0318, 0xA100)), "ROMH8"), "romh8.crt", "Test Toolkit (Program).crt", 20);
        Check(r.Status != "utility", $"compat: an 8K cartridge that sets the NMI vector to A100h (BASIC's ROM, no ROMH) is not a utility ({r.Status}: {r.Detail})");
        // S3: an IRQ vector into the window with a real handler: INC C100h (a RAM counter), then the built-in IRQ main at EA31h, which returns
        var irq8 = Parts(0x2000, true, Vec(0x0314, 0x8100));
        irq8[0x100] = 0xEE; irq8[0x101] = 0x00; irq8[0x102] = 0xC1; irq8[0x103] = 0x4C; irq8[0x104] = 0x31; irq8[0x105] = 0xEA;
        r = Judge(CbmKind.C64, Crt(0, irq8, "IRQ8"), "irq8.crt", "Test Toolkit (Program).crt", 20);
        Check(r.Status == "utility", $"compat: a type-0 cartridge whose IRQ vector (0314h) runs its own handler in its window (INC C100h; JMP EA31h) is a utility ({r.Status}: {r.Detail})");
        Check(RunJudged(CbmKind.C64, Crt(0, irq8, "IRQ8"), "irq8.crt", 60).Ram[0xC100] > 0, "compat: the IRQ handler in the cartridge ran (its counter at C100h is counted)");

        // the VIC-20 cartridge at A000h with its own start (the set-up, then the writes, CLI, and the main loop at C474h)
        byte[] VicCart(params byte[][] writes)
        {
            var v = new byte[0x2000];
            v[0] = 0x09; v[1] = 0xA0; v[2] = 0x09; v[3] = 0xA0; v[4] = 0x41; v[5] = 0x30; v[6] = 0xC3; v[7] = 0xC2; v[8] = 0xCD;
            byte[] code = [0x20, 0x8D, 0xFD, 0x20, 0x52, 0xFD, 0x20, 0xF9, 0xFD, 0x20, 0x18, 0xE5, 0x20, 0x5B, 0xE4, 0x20, 0xA4, 0xE3, 0x20, 0x04, 0xE4,
                .. writes.SelectMany(w => w), 0x58, 0x4C, 0x74, 0xC4];
            code.CopyTo(v, 9);
            return v;
        }
        // S3, the VIC-20: an IRQ vector (0314h) into A800h with its own handler: INC 900Fh (the border), then the built-in IRQ main at EABFh
        var vicIrq = VicCart(Vec(0x0314, 0xA800));
        vicIrq[0x800] = 0xEE; vicIrq[0x801] = 0x00; vicIrq[0x802] = 0x11; vicIrq[0x803] = 0x4C; vicIrq[0x804] = 0xBF; vicIrq[0x805] = 0xEA;
        r = Judge(CbmKind.Vic20, vicIrq, "vicirq.a0", "Test Toolkit (Program).a0", 20);
        Check(RunJudged(CbmKind.Vic20, vicIrq, "vicirq.a0", 60).Ram[0x1100] > 0, "VIC-20: the IRQ handler in the cartridge ran (its counter at 1100h is counted)");
        Check(r.Status == "utility", $"VIC-20: an IRQ vector (0314h) into its cartridge with its own handler (INC 1100h; JMP EABFh) is a utility ({r.Status}: {r.Detail})");
        // BASIC's vectors on the VIC-20: a hook of 0304h into the cartridge is unsupported (the built-in BASIC does not dispatch through it);
        // so is 0308h with 0316h; 0316h alone is the BRK vector, which the built-in dispatches, so it is a utility
        r = Judge(CbmKind.Vic20, VicCart(Vec(0x0304, 0xA800)), "vic304.a0", "Test Toolkit (Program).a0", 20);
        Check(r.Status == "unsupported" && r.Detail.Contains("0300h-030Bh", StringComparison.Ordinal), $"VIC-20: a cartridge hooking 0304h into its window is unsupported (hooks BASIC's vectors) ({r.Status}: {r.Detail})");
        r = Judge(CbmKind.Vic20, VicCart(Vec(0x0308, 0xA800), Vec(0x0316, 0xA800)), "vic308.a0", "Test Toolkit (Program).a0", 20);
        Check(r.Status == "unsupported" && r.Detail.Contains("0300h-030Bh", StringComparison.Ordinal), $"VIC-20: a cartridge hooking 0308h and 0316h into its window is unsupported (hooks BASIC's vectors) ({r.Status}: {r.Detail})");
        r = Judge(CbmKind.Vic20, VicCart(Vec(0x0316, 0xA800)), "vic316.a0", "Test Toolkit (Program).a0", 20);
        Check(r.Status == "utility", $"VIC-20: a cartridge moving only the BRK vector (0316h) into its window is a utility ({r.Status}: {r.Detail})");
    }

    // the built-in SAVE stub at E008h: with the vector at 0332h set to a hook in RAM, JSR FFD8h reaches the hook with the start pointer
    // at C1h / C2h (from the zero page at A = FBh) and the end at AEh / AFh (X and Y)
    static void SaveStubHook()
    {
        byte[] hook = [0xA5, 0xC1, 0x8D, 0x41, 0x03, 0xA5, 0xC2, 0x8D, 0x42, 0x03, 0xA5, 0xAE, 0x8D, 0x43, 0x03, 0xA5, 0xAF, 0x8D, 0x44, 0x03, 0xA9, 0x01, 0x8D, 0x45, 0x03, 0x60];
        var code = new List<byte> { 0x20, 0x84, 0xFF, 0x20, 0x87, 0xFF, 0x20, 0x8A, 0xFF, 0x20, 0x81, 0xFF };
        for (int i = 0; i < hook.Length; i++) code.AddRange([0xA9, hook[i], 0x8D, (byte)(0x60 + i), 0x03]); // the hook at 0360h
        code.AddRange([0xA9, 0x60, 0x8D, 0x32, 0x03, 0xA9, 0x03, 0x8D, 0x33, 0x03]); // the SAVE vector (0332h) to 0360h
        code.AddRange([0xA9, 0x00, 0x85, 0xFB, 0xA9, 0x04, 0x85, 0xFC]); // the start pointer at FBh-FCh: 0400h
        code.AddRange([0xA9, 0xFB, 0xA2, 0x00, 0xA0, 0x05, 0x20, 0xD8, 0xFF]); // SAVE: A = FBh, X = 00h, Y = 05h (the end 0500h)
        int here = 0x8009 + code.Count;
        code.AddRange([0x4C, (byte)here, (byte)(here >> 8)]);
        var m = new C64(false);
        Use(m, _fwC64);
        CbmContent.Open(Crt(0, Autostart8K([.. code]), "SAVESTUB"), "savestub.crt", siblings: false).LoadInto(m);
        Frames(m, 30);
        Check(m.Ram[0x345] == 1 && m.Ram[0x341] == 0x00 && m.Ram[0x342] == 0x04 && m.Ram[0x343] == 0x00 && m.Ram[0x344] == 0x05,
            $"C64: the built-in SAVE stub reaches the vector at 0332h with C1h/C2h = 0400h (the start) and AEh/AFh = 0500h (the end) (the hook was reached: {m.Ram[0x345]})");
    }

    // the originals run the same cartridges (VectorsOnOriginals): a hook of BASIC's vectors is dispatched by the original BASIC's firmware,
    // and a changed vector that points into the cartridge is a utility
    static void VectorsOnOriginals(string root)
    {
        var c64 = CbmRomFiles.Read(Path.Combine(root, @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip"), CbmKind.C64, null);
        if (c64 == null) { Console.WriteLine("SKIP  vector hooks with the original ROMs: no C64 ROM set"); return; }
        byte[] Vec(int at, int to) => [0xA9, (byte)to, 0x8D, (byte)at, (byte)(at >> 8), 0xA9, (byte)(to >> 8), 0x8D, (byte)(at + 1), (byte)((at + 1) >> 8)];
        // in parts, as the broken loader is: the original BASIC's cold start copies its own default vectors to 0300h-0333h (E453h), so the
        // hooks are written after that, and BASIC goes on at its main loop (E39Dh)
        byte[] hooks = Autostart8K([0x20, 0xA3, 0xFD, 0x20, 0x50, 0xFD, 0x20, 0x15, 0xFD, 0x20, 0x5B, 0xFF, 0x58, 0x20, 0x53, 0xE4, 0x20, 0xBF, 0xE3, 0x20, 0x22, 0xE4,
            .. Vec(0x0308, 0x8100), .. Vec(0x0316, 0x8100), 0x4C, 0x9D, 0xE3]);
        // the handler at 8100h (8000h is the CBM80 header, not code): it prints an X and goes back to BASIC's main loop
        byte[] handler = [0xA9, 0x58, 0x20, 0xD2, 0xFF, 0x4C, 0x9D, 0xE3];
        handler.CopyTo(hooks, 0x100);
        // judged as the sweep judges a file (JudgeFile: Boot, the file's name): a scratch folder, removed after
        string dir = Path.Combine(Path.GetTempPath(), "beamracer-cbmtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        CompatTest.Result r;
        try
        {
            string file = Path.Combine(dir, "Simons' BASIC (Program).crt");
            // a type-0 cartridge named as Simons' BASIC is the utility family the sweep judges by name (a type-10 one is blank on the
            // originals in this test, a fault of the test cartridge that is not yet explained)
            File.WriteAllBytes(file, Crt(0, hooks, "HOOKS"));
            r = JudgeFile(file, 20, c64);
        }
        finally { Directory.Delete(dir, true); }
        Check(r.Status == "utility", $"compat: with the original ROMs, the same loader's hooks of 0308h and the BRK vector are dispatched: a utility ({r.Status}: {r.Detail})");
    }

    static void HarnessOriginals(string root)
    {
        var c64 = CbmRomFiles.Read(Path.Combine(root, @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip"), CbmKind.C64, null);
        if (c64 == null) { Console.WriteLine("SKIP  compat with the original ROMs: no C64 ROM set"); return; }
        // cbmprobe --original --trace prints nothing of the ROMs: no bytes where the PC (or the next two bytes) fall in a firmware
        // ROM's range; the built-in firmware's trace, the control, does print them there
        foreach (bool original in new[] { true, false })
        {
            var m = Empty(CbmKind.C64, originals: original ? c64 : null);
            var o = new StringWriter();
            Probe(m, 30, 4000, -1, original, o);
            int rom = 0, shown = 0, blankRegs = 0;
            foreach (var line in o.ToString().Split('\n'))
            {
                var t = System.Text.RegularExpressions.Regex.Match(line, @"^\s*\d+ \$([0-9A-F]{4})  (.{8})  A ");
                if (!t.Success || !FirmwareRange(CbmKind.C64, Convert.ToUInt16(t.Groups[1].Value, 16))) continue;
                rom++;
                if (t.Groups[2].Value.Trim().Length > 0) shown++;
                if (line.Contains("A -- X -- Y --", StringComparison.Ordinal)) blankRegs++;
            }
            bool irqv = o.ToString().Contains("IRQv", StringComparison.Ordinal);
            if (original) Check(rom > 1000 && shown == 0 && blankRegs == rom && !irqv, $"cbmprobe --original --trace: no ROM bytes, and no A/X/Y, printed ({rom} instructions in ROM, {shown} with bytes, {blankRegs} with A/X/Y blank, IRQv {irqv})");
            else Check(rom > 1000 && shown == rom && blankRegs == 0, $"cbmprobe --trace with the built-in firmware prints its bytes and A/X/Y ({shown} of {rom} with bytes, {rom - blankRegs} with A/X/Y)");
        }
        // the --at dump's rows: with the original ROMs the firmware's copies at 0300h and 0320h are not printed (the built-in's are)
        {
            var ram = new byte[0x400];
            ram[0x300] = 0x5A; ram[0x320] = 0xA5;
            string orig300 = CbmTest.AtRow(true, ram, 0x300), orig320 = CbmTest.AtRow(true, ram, 0x320), origZero = CbmTest.AtRow(true, ram, 0x000);
            string built300 = CbmTest.AtRow(false, ram, 0x300);
            Check(orig300.Contains("not printed", StringComparison.Ordinal) && orig320.Contains("not printed", StringComparison.Ordinal) && origZero.Contains("not printed", StringComparison.Ordinal)
                && !System.Text.RegularExpressions.Regex.IsMatch(orig300 + orig320 + origZero, ": [0-9A-F]{2}"), "cbmprobe --at: with the original ROMs no RAM row is printed");
            Check(built300.StartsWith("  0300: 5A", StringComparison.Ordinal) && CbmTest.AtRow(false, ram, 0x000).StartsWith("  0000: 00000000", StringComparison.Ordinal),
                "cbmprobe --at: the built-in's rows are printed (0300h holds its bytes, 0000h its zeros)");
        }

        // the guard on the probe's output with the original ROMs, both machines: the --at dump has the original's RAM rows left out, and
        // nothing printed holds a run of four ROM bytes
        {
            var images = OriginalImages(root);
            var vicSet = CbmRomFiles.Read(Path.Combine(root, @"Commodore - VIC-20\[BIOS] Commodore VIC-20 (USA).zip"), CbmKind.Vic20, null);
            var p64 = new StringWriter();
            Probe(Empty(CbmKind.C64, originals: c64), 300, 0, 0xFFD2, true, p64);
            Check(p64.ToString().Contains("at $FFD2:", StringComparison.Ordinal) && RomClean(p64.ToString(), images, out _, out _),
                "cbmprobe --at (original ROMs, C64): the dump is printed and holds no run of four ROM bytes");
            if (vicSet != null)
            {
                var pv = new StringWriter();
                Probe(Empty(CbmKind.Vic20, originals: vicSet), 300, 0, 0xFF72, true, pv);
                Check(pv.ToString().Contains("at $FF72:", StringComparison.Ordinal) && RomClean(pv.ToString(), images, out _, out _),
                    "cbmprobe --at (original ROMs, VIC-20): the dump is printed and holds no run of four ROM bytes");
            }
            else Console.WriteLine("SKIP  cbmprobe --at (VIC-20): the VIC-20 ROM set is missing");
        }
        // the compat judgement on the original ROMs: the Final Cartridge III (type 3) goes to its desktop, a bitmap picture, under
        // the sweep's stick (its fire), with READY. left in screen memory under it: judged by the picture the VIC-II shows, not
        // by that READY.; Checkers, which the app starts without typing, is judged on what its own autostart does
        string fc3 = Path.Combine(root, @"Commodore - 64\Final Cartridge III, The (USA, Europe) (Dec 88) (Program).zip");
        if (File.Exists(fc3))
        {
            var r = JudgeFile(fc3, 60, c64);
            Check(r.Status == "ok", $"compat (original ROMs): the Final Cartridge III's desktop (bitmap mode) is judged by its picture, not by the READY. in screen memory ({r.Status}: {r.Detail})");
        }
        // States and Capitals Tutorial and Kindercomp run their BASIC program through BASIC's cold start in parts (the check above);
        // Checkers returns from its start code with RTS onto the power-on stack and is not started by the built-in firmware
        foreach (var (game, builtIn) in new[] { (@"Commodore - 64\Checkers (USA, Europe).zip", false), (@"Commodore - 64\States and Capitals Tutorial (USA).zip", true), (@"Commodore - VIC-20\Kindercomp (World).zip", true) })
        {
            string path = Path.Combine(root, game);
            if (!File.Exists(path)) { Console.WriteLine($"SKIP  compat: {game} not found"); continue; }
            var r = JudgeFile(path, 60);
            Check(builtIn ? r.Status == "ok" : r.Status != "ok", $"compat (built-in): {Path.GetFileNameWithoutExtension(game)} {(builtIn ? "starts by itself" : "is not ok while the built-in firmware leaves it at READY")} ({r.Status}: {r.Detail})");
        }
    }

    // the codes the keyboard scan puts in the buffer for every key with C= or CTRL held, on the original and the built-in firmware
    // (black box: a BASIC loop runs while each key is held for three frames, and the buffer at 0277h is read, never the ROM)
    // the C64's keyboard decode tables, byte for byte: the built-in's (KeyTables) against the originals' as the CPU reads them (the
    // copy in KeyTablesRead). The entries that differ are the known ones, by table offset (EB81h + 41h x table + key number, or FFh
    // fill), and are named in docs/cleanroom/COMMODORE.md; a difference that is not listed here fails, and so does a listed one that
    // agrees
    static readonly int[] KnownTableDiffs = [210, 247, 253, 256]; // the CTRL table (EC78h) at LeftShift, RightShift, Ctrl and Commodore: FFh in the original

    static void KeyTablesOnOriginals(string root)
    {
        var roms = CbmRomFiles.Read(Path.Combine(root, @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip"), CbmKind.C64, null);
        if (roms == null) { Console.WriteLine("SKIP  C64 keyboard tables: no ROM set"); return; }
        var orig = KeyTablesRead(roms);
        var built = KeyTablesRead(null);
        var diff = Enumerable.Range(0, orig.Length).Where(i => orig[i] != built[i]).ToList();
        var same = Enumerable.Range(0, 4).Select(t => Enumerable.Range(0, 65).Count(k => orig[t * 65 + k] == built[t * 65 + k])).ToArray();
        Check(diff.SequenceEqual(KnownTableDiffs), $"C64: the keyboard tables EB81h, EBC2h, EC03h, EC78h equal the original's byte for byte except the known entries ({diff.Count} differ; the same per table: {string.Join(", ", same)} of 65)");
    }

    static void KeysOnOriginals(string root)
    {
        foreach (var (kind, zip) in new[] { (CbmKind.C64, @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip"), (CbmKind.Vic20, @"Commodore - VIC-20\[BIOS] Commodore VIC-20 (USA).zip") })
        {
            var roms = CbmRomFiles.Read(Path.Combine(root, zip), kind, null);
            string n = kind == CbmKind.C64 ? "C64" : "VIC-20";
            if (roms == null) { Console.WriteLine($"SKIP  {n}: the keyboard decode against the original: no ROM set"); continue; }
            foreach (string modifier in new[] { "Commodore", "Ctrl", "LeftShift", "", "LeftShift+Ctrl", "Commodore+Ctrl", "LeftShift+Commodore" })
            {
                var orig = KeyCodes(kind, roms, modifier);
                var ours = KeyCodes(kind, null, modifier);
                var diff = orig.Keys.Where(k => orig[k] != ours[k]).ToList();
                Check(diff.Count == 0, $"{n}: the keys {(modifier.Length > 0 ? "with " + modifier : "alone")} give the original's codes ({orig.Count - diff.Count} of {orig.Count} the same" +
                    (diff.Count > 0 ? "; " + string.Join(", ", diff.Select(k => $"{k} {Code(orig[k])} / ours {Code(ours[k])}")) : "") + ")");
                // the originals' codes are the recorded ones (KeyCodesOriginal), which plain cbmtest holds the built-in to
                string line = KeyCodesLine(kind, orig), recorded = KeyCodesOriginal.FirstOrDefault(r => r.Kind == kind && r.Modifier == modifier).Codes;
                Check(line == recorded, $"{n}: the originals' codes {(modifier.Length > 0 ? "with " + modifier : "alone")} are the recorded ones" + (line == recorded ? "" : $" (now {line})"));
            }
        }
        // joystick 1 on the C64's keyboard lines: each direction and fire held alone, the code the scan buffers
        var c64 = CbmRomFiles.Read(Path.Combine(root, @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip"), CbmKind.C64, null);
        if (c64 != null)
        {
            var orig = StickCodes(c64);
            var ours = StickCodes(null);
            // up: the original types nothing, the built-in "1" (an open difference, docs/cleanroom/COMMODORE.md); the rest must agree
            var diff = orig.Keys.Where(k => k != "up" && orig[k] != ours[k]).ToList();
            Check(diff.Count == 0, $"C64: joystick 1 types what it does on the original, up aside ({string.Join(", ", orig.Keys.Select(k => $"{k} {Code(orig[k])}{(orig[k] != ours[k] ? $" / ours {Code(ours[k])}" : "")}"))})");
        }
        if (c64 != null)
        {
            string[] combos = ["Del", "1", "Del+1", "Del+3", "1+3", "3+5", "Return+LeftArrow", "Del+3+5+7+9+Plus+Pound+1", "3+5+7+9+Plus+Pound+1",
                "Del+3+5+7+9+Plus+Pound", "Del+Return", "Del+W", "Return+W", "Del+F7", "Del+CursorDown", "Pound+1", "Plus+1", "9+1", "7+1", "5+1", "Return+1", "W+1", "Q+1"];
            // several keys at once: the highest key number wins on both (the eight row-0 keys give "1")
            var o = ComboCodes(c64, combos);
            var b = ComboCodes(null, combos);
            var diff = combos.Where(k => o[k] != b[k]).ToList();
            Check(diff.Count == 0, $"C64: keys pressed together give the original's codes ({combos.Length - diff.Count} of {combos.Length} the same" +
                (diff.Count > 0 ? "; " + string.Join(", ", diff.Select(k => $"{k} {Code(o[k])} / ours {Code(b[k])}")) : "") + ")");
        }
        static string Code(int c) => c < 0 ? "none" : c.ToString("X2", System.Globalization.CultureInfo.InvariantCulture);
    }

    // the originals' codes with C= and CTRL, by key bit 0-63 (ByBit): two hex digits per key, "--" for no key or no code. What
    // cbmtest --roms gives on the originals (KeysOnOriginals); plain cbmtest holds the built-in to them (Harness)
    static readonly (CbmKind Kind, string Modifier, string Codes)[] KeyCodesOriginal =
    [
        (CbmKind.C64, "Commodore", "948D9D8C898A8B9196B3B097ADAEB1--98B2AC99BCBBA3BD9AB7A59BBFB4B8BE29A2B530A7A1B9AAA6AFB6DC3E5BA43CA8DF5D93--3DDE3F815F--95A0--AB--"),
        (CbmKind.C64, "Ctrl", "----------------1C17019F1A1305--9C12041E030614181F19079E0208151612090A920D0B0F0E--100C----1B00--1C--1D----1F1E--9006--05----11--"),
        (CbmKind.C64, "LeftShift", "948D9D8C898A8B9123D7C124DAD3C5--25D2C426C3C6D4D827D9C728C2C8D5D629C9CA30CDCBCFCEDBD0CCDD3E5BBA3CA9C05D93--3DDE3F215F--22A0--D1--"),
        (CbmKind.C64, "", "140D1D8885868711335741345A5345--3552443643465458375947384248555639494A304D4B4F4E2B504C2D2E3A402C5C2A3B13--3D5E2F315F--3220--51--"),
        (CbmKind.C64, "LeftShift+Ctrl", "----------------1C17019F1A1305--9C12041E030614181F19079E0208151612090A920D0B0F0E--100C----1B00--1C--1D----1F1E--9006--05----11--"),
        (CbmKind.C64, "Commodore+Ctrl", "----------------1C17019F1A1305--9C12041E030614181F19079E0208151612090A920D0B0F0E--100C----1B00--1C--1D----1F1E--9006--05----11--"),
        (CbmKind.C64, "LeftShift+Commodore", "140D1D8885868711335741345A5345--3552443643465458375947384248555639494A304D4B4F4E2B504C2D2E3A402C5C2A3B13--3D5E2F315F--3220--51--"),
        (CbmKind.Vic20, "Commodore", "2123252729A6A8945FB3B2B7A2AFDF8D--B0ACA5B5B65D9D----BDBEAA3C3F91A0ADBCBFA73E--89--AEBBB4A15B3D8AABB1A3B8B9A4DE8B2224262830DC938C"),
        (CbmKind.Vic20, "Ctrl", "901C9C1F12------06--12------------------------------------------------------------------------------------------059F1E9E92------"),
        (CbmKind.Vic20, "LeftShift", "2123252729DBA9945FD7D2D9C9D0C08D--C1C4C7CACC5D9D----D8D6CE3C3F91A0DAC3C2CD3E--89--D3C6C8CB5B3D8AD1C5D4D5CFBADE8B2224262830DD938C"),
        (CbmKind.Vic20, "", "31333537392B5C145F57525949502A0D--4144474A4C3B1D----58564E2C2F11205A43424D2E--85--5346484B3A3D86514554554F405E8732343638302D1388"),
        (CbmKind.Vic20, "LeftShift+Ctrl", "901C9C1F12------06--12------------------------------------------------------------------------------------------059F1E9E92------"),
        (CbmKind.Vic20, "Commodore+Ctrl", "901C9C1F12------06--12------------------------------------------------------------------------------------------059F1E9E92------"),
        (CbmKind.Vic20, "LeftShift+Commodore", "31333537392B5C145F57525949502A0D--4144474A4C3B1D----58564E2C2F11205A43424D2E--85--5346484B3A3D86514554554F405E8732343638302D1388"),
    ];

    static string KeyCodesLine(CbmKind kind, Dictionary<string, int> codes)
    {
        var kb = Empty(kind).Input.Keyboard!;
        var sb = new StringBuilder();
        for (int n = 0; n < 64; n++)
        {
            var k = kb.ByBit(n);
            sb.Append(k != null && codes.TryGetValue(k.Name, out int c) && c >= 0 ? c.ToString("X2", System.Globalization.CultureInfo.InvariantCulture) : "--");
        }
        return sb.ToString();
    }

    // the C64's keyboard decode tables (EB81h, EBC2h, EC03h, EC78h, 65 bytes each) as the firmware in the machine holds them: a
    // cartridge copies them to C000h upward and jumps to itself. Run on the built-in and on the originals (black box: the CPU reads them)
    static byte[] KeyTablesRead(CbmRoms? roms)
    {
        var code = new List<byte>();
        int dst = 0xC000;
        foreach (int at in new[] { 0xEB81, 0xEBC2, 0xEC03, 0xEC78 })
            for (int k = 0; k < 65; k++, dst++)
                code.AddRange([0xAD, (byte)(at + k), (byte)((at + k) >> 8), 0x8D, (byte)dst, (byte)(dst >> 8)]); // LDA at+k / STA dst
        int here = 0x8009 + code.Count;
        code.AddRange([0x4C, (byte)here, (byte)(here >> 8)]); // JMP here
        var m = new C64(false) { SampleRate = 44100 };
        m.FirmwareChoice = roms != null ? CbmFirmwareChoice.Original : CbmFirmwareChoice.BuiltIn;
        m.SetOriginals(roms);
        m.Load("tables.crt", Crt(0, Autostart8K([.. code]), "KEY TABLES"));
        Frames(m, 5);
        return m.Ram.AsSpan(0xC000, 4 * 65).ToArray();
    }


    // firmware bytes as the CPU reads them (black box: a copy runs on the firmware in the machine and lands in RAM for the comparison
    // only): each (address, length) range in order, from C000h (C64) or 1000h (VIC-20, unexpanded RAM) upward
    static byte[] FirmwareRead(CbmKind kind, CbmRoms? roms, params (int At, int Len)[] ranges)
    {
        var code = new List<byte>();
        int start = kind == CbmKind.C64 ? 0xC000 : 0x1000, dst = start;
        foreach (var (at, len) in ranges)
            for (int k = 0; k < len; k++, dst++)
                code.AddRange([0xAD, (byte)(at + k), (byte)((at + k) >> 8), 0x8D, (byte)dst, (byte)(dst >> 8)]); // LDA at+k / STA dst
        int basePc = kind == CbmKind.C64 ? 0x8009 : 0xA009, here = basePc + code.Count;
        code.AddRange([0x4C, (byte)here, (byte)(here >> 8)]); // JMP here
        byte[] image;
        if (kind == CbmKind.C64) image = Autostart8K([.. code]);
        else
        {
            image = new byte[0x2000];
            image[0] = 0x09; image[1] = 0xA0; image[2] = 0x09; image[3] = 0xA0;
            image[4] = 0x41; image[5] = 0x30; image[6] = 0xC3; image[7] = 0xC2; image[8] = 0xCD; // A0CBM
            code.ToArray().CopyTo(image, 9);
        }
        CbmMachine m = kind == CbmKind.C64 ? new C64(false) { SampleRate = 44100 } : new Vic20(false) { SampleRate = 44100 };
        m.FirmwareChoice = roms != null ? CbmFirmwareChoice.Original : CbmFirmwareChoice.BuiltIn;
        m.SetOriginals(roms);
        m.Load(kind == CbmKind.C64 ? "fw.crt" : "fw.a0", kind == CbmKind.C64 ? Crt(0, image, "FIRMWARE READ") : image);
        Frames(m, 5);
        return m.Ram.AsSpan(start, dst - start).ToArray();
    }

    // the stub at E008h (SAVE) and the IRQ entry (C64 FF48h, VIC-20 FF72h) against the originals' (SAVE at F5DDh on the C64, F675h on
    // the VIC-20), and the jump table FFC0h-FFD5h. Only counts are printed: the originals' bytes are never shown
    static void FirmwareOnOriginals(string root)
    {
        foreach (var (kind, zip, saveAt, irqAt) in new[] {
            (CbmKind.C64, @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip", 0xF5DD, 0xFF48),
            (CbmKind.Vic20, @"Commodore - VIC-20\[BIOS] Commodore VIC-20 (USA).zip", 0xF675, 0xFF72) })
        {
            string n = kind == CbmKind.C64 ? "C64" : "VIC-20";
            var roms = CbmRomFiles.Read(Path.Combine(root, zip), kind, null);
            if (roms == null) { Console.WriteLine($"SKIP  {n}: the SAVE stub and IRQ entry: no ROM set"); continue; }
            var orig = FirmwareRead(kind, roms, (saveAt, 16), (irqAt, 19), (0xFFC0, 22));
            var built = FirmwareRead(kind, null, (0xE008, 16), (irqAt, 19), (0xFFC0, 22));
            int same(int a, int len) => Enumerable.Range(0, len).Count(k => orig[a + k] == built[a + k]);
            Check(same(0, 16) == 16, $"{n}: the SAVE stub at E008h equals the original's at {saveAt:X4}h ({same(0, 16)} of 16 the same)");
            Check(same(16, 19) == 19, $"{n}: the IRQ entry at {irqAt:X4}h equals the original's (19-byte entry, {same(16, 19)} of 19 the same)");
            Check(same(35, 22) == 22, $"{n}: the jump table FFC0h-FFD5h equals the original's ({same(35, 22)} of 22 bytes the same: seven JMP (vector) entries through 031Ah-0327h, and the opcode of LOAD's JMP at FFD5h, whose address bytes are outside the range)");
        }
    }

    static Dictionary<string, int> ComboCodes(CbmRoms? roms, string[] combos)
    {
        var m = Empty(CbmKind.C64, originals: roms);
        Frames(m, 300);
        Type(m, "10 GOTO 10\nRUN\n");
        Frames(m, 30);
        var kb = m.Input.Keyboard!;
        var codes = new Dictionary<string, int>();
        foreach (var combo in combos)
        {
            var keys = combo.Split('+').Select(x => kb.Find(x)!).ToArray();
            m.Ram[0xC6] = 0;
            Frames(m, 3, _ => { var f = new InputFrame(); foreach (var k in keys) kb.Set(ref f, k.Bit, true); return f; });
            Frames(m, 4);
            codes[combo] = m.Ram[0xC6] > 0 ? m.Ram[0x0277] : -1;
        }
        return codes;
    }

    static Dictionary<string, int> StickCodes(CbmRoms? roms)
    {
        var m = Empty(CbmKind.C64, originals: roms);
        Frames(m, 300);
        Type(m, "10 GOTO 10\nRUN\n");
        Frames(m, 30);
        var codes = new Dictionary<string, int>();
        foreach (var (name, bit) in new[] { ("up", 0x10), ("down", 0x20), ("left", 0x40), ("right", 0x80), ("fire", 0x01) })
        {
            m.Ram[0xC6] = 0;
            Frames(m, 3, _ => { var f = new InputFrame(); f[1] = (byte)bit; return f; });
            Frames(m, 4);
            codes[name] = m.Ram[0xC6] > 0 ? m.Ram[0x0277] : -1;
        }
        return codes;
    }

    internal static Dictionary<string, int> KeyCodes(CbmKind kind, CbmRoms? roms, string modifier)
    {
        var m = Empty(kind, originals: roms);
        Frames(m, 300);
        Type(m, "10 GOTO 10\nRUN\n");
        Frames(m, 30);
        var kb = m.Input.Keyboard!;
        var mods = modifier.Split('+', StringSplitOptions.RemoveEmptyEntries).Select(x => kb.Find(x)!).ToArray();
        var codes = new Dictionary<string, int>();
        for (int n = 0; n < 64; n++)
        {
            var k = kb.ByBit(n);
            if (k == null || k.Name is "LeftShift" or "RightShift" or "Commodore" or "Ctrl" or "RunStop") continue;
            m.Ram[0xC6] = 0;
            Frames(m, 3, _ => { var f = new InputFrame(); foreach (var mk in mods) kb.Set(ref f, mk.Bit, true); kb.Set(ref f, k.Bit, true); return f; });
            Frames(m, 4);
            codes[k.Name] = m.Ram[0xC6] > 0 ? m.Ram[0x0277] : -1;
        }
        return codes;
    }

    // ------------------------------------------------------------------ cbmdebug: the keyboard / interrupt state of a machine

    public static int DebugCmd(string[] a)
    {
        var kind = a.Length > 1 && a[1] == "vic20" ? CbmKind.Vic20 : CbmKind.C64;
        CbmRoms? roms = a.Length > 2 ? CbmRomFiles.Read(a[2], kind, null) : null;
        var m = Empty(kind, originals: roms);
        Frames(m, 120);
        void Dump(string when)
        {
            string via = m is Vic20 v ? $"VIA2 IER={v.Via2.Ier:X2} IFR={v.Via2.Ifr:X2} T1={v.Via2.T1Counter:X4} DDRB={v.Via2.Ddrb:X2} DDRA={v.Via2.Ddra:X2} ORB={v.Via2.Orb:X2} PAin={v.Via2.PortAIn:X2} ACR={v.Via2.Acr:X2} PCR={v.Via2.Pcr:X2}" : "";
            Console.WriteLine($"{when}: jiffy={m.Ram[0xA0]:X2}{m.Ram[0xA1]:X2}{m.Ram[0xA2]:X2} C5={m.Ram[0xC5]:X2} CB={m.Ram[0xCB]:X2} C6={m.Ram[0xC6]:X2} CC={m.Ram[0xCC]:X2} PC={m.Cpu.PC:X4} P={m.Cpu.P:X2} keys={Convert.ToHexString(m.Keys)} {via}");
        }
        Dump("idle");
        var kb = m.Input.Keyboard!;
        var key = kb.Find("A")!;
        Frames(m, 3, _ => { var f = new InputFrame(); kb.Set(ref f, key.Bit, true); return f; });
        Dump("A held (bit " + key.Bit + ")");
        Frames(m, 5);
        Dump("released");
        Type(m, "PRINT 6*7\n");
        Console.WriteLine(Screen(m));
        return 0;
    }

    // ------------------------------------------------------------------ cbmshot

    public static int ShotCmd(string[] a)
    {
        if (a.Length < 3) { Console.WriteLine("cbmshot <file> <out.png> [--frames N] [--type text]"); return 2; }
        int frames = 600;
        string? type = null;
        for (int i = 3; i < a.Length; i++)
        {
            if (a[i] == "--frames") frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--type") type = a[++i].Replace("\\n", "\n", StringComparison.Ordinal);
        }
        var m = Boot(a[1]);
        Frames(m, frames);
        if (type != null) Type(m, type, 120);
        CompatTest.Png.Save(m.FrameBuffer, a[2], m.FrameWidth, m.FrameHeight);
        Console.WriteLine($"PC={m.Cpu.PC:X4} P={m.Cpu.P:X2} S={m.Cpu.S:X2} jammed={m.Cpu.Jammed} screen page {m.Ram[0x0288]:X2} TXTTAB {m.Ram[0x2C]:X2}{m.Ram[0x2B]:X2} MEMSIZ {m.Ram[0x38]:X2}{m.Ram[0x37]:X2} jiffy {m.Ram[0xA2]:X2} keybuf {m.Ram[0xC6]}"
            + (m is Vic20 v ? $" memory {v.Expansion} VIC {Convert.ToHexString(v.Vic.Regs)}" : ""));
        Console.WriteLine(Screen(m));
        return 0;
    }
}

/// <summary>Writes a .tap of one program in the standard KERNAL tape format (header block and data block, each twice).</summary>
static class TapWriter
{
    const int Short = 0x30, Medium = 0x42, Long = 0x56; // in TAP units (8 cycles): ~384, ~528, ~688 cycles

    public static byte[] Make(int start, byte[] data, string name)
    {
        var p = new List<byte>();
        var header = new byte[192];
        Array.Fill(header, (byte)0x20);
        header[0] = 1; // a relocatable program
        int end = start + data.Length;
        header[1] = (byte)start; header[2] = (byte)(start >> 8); header[3] = (byte)end; header[4] = (byte)(end >> 8);
        var nb = Encoding.ASCII.GetBytes(name);
        Array.Copy(nb, 0, header, 5, Math.Min(16, nb.Length));
        Block(p, header, 0x6A00 / 8);
        Block(p, data, 0x1A00 / 8);
        var file = new List<byte>();
        file.AddRange("C64-TAPE-RAW"u8.ToArray());
        file.Add(1); file.AddRange(new byte[3]);
        int len = p.Count;
        file.AddRange(BitConverter.GetBytes(len));
        file.AddRange(p);
        return file.ToArray();
    }

    static void Block(List<byte> p, byte[] data, int leader)
    {
        for (int copy = 0; copy < 2; copy++)
        {
            for (int i = 0; i < (copy == 0 ? leader : 0x4F); i++) p.Add(Short);
            byte check = 0;
            for (int i = 0; i < 9; i++) Byte(p, (byte)((copy == 0 ? 0x89 : 0x09) - i), true);
            foreach (byte b in data) { Byte(p, b, true); check ^= b; }
            Byte(p, check, true);
            // end of block: a long-short marker then a pause of short pulses
            p.Add(Long); p.Add(Short);
            for (int i = 0; i < 0x4E; i++) p.Add(Short);
        }
        p.Add(0); p.AddRange(new byte[] { 0x00, 0x40, 0x06 }); // a pause (TAP v1: 24-bit cycles) between blocks
    }

    // a byte: the marker (long, medium), then 8 bits LSB first (0 = short-medium, 1 = medium-short), then the odd parity bit
    static void Byte(List<byte> p, byte b, bool marker)
    {
        if (marker) { p.Add(Long); p.Add(Medium); }
        int ones = 0;
        for (int i = 0; i < 8; i++)
        {
            bool one = (b >> i & 1) != 0;
            if (one) ones++;
            Bit(p, one);
        }
        Bit(p, (ones & 1) == 0);
    }

    static void Bit(List<byte> p, bool one)
    {
        if (one) { p.Add(Medium); p.Add(Short); }
        else { p.Add(Short); p.Add(Medium); }
    }
}

/// <summary>Writes to two writers: the console, and a buffer the guard reads.</summary>
sealed class TeeWriter(TextWriter first, StringBuilder second) : TextWriter
{
    public override Encoding Encoding => first.Encoding;
    public override void Write(char value) { first.Write(value); second.Append(value); }
    public override void Write(string? value) { first.Write(value); second.Append(value); }
}
