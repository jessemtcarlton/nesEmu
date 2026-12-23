using System.Text;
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
static class CbmTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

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
        if (roms != null) Originals(roms, shots);
        Console.WriteLine(_fail == 0 ? "cbmtest: all passed" : $"cbmtest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ helpers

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
    internal static CbmMachine Boot(string path, CbmFirmwareChoice fw = CbmFirmwareChoice.BuiltIn, CbmRoms? originals = null)
    {
        var sys = RomFiles.Detect(path);
        var content = CbmContent.Open(File.ReadAllBytes(path), path);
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

    /// <summary>NesTest cbmprobe &lt;file&gt; [frames] [--trace N] [--at hex] [--original dir]: runs a file the way the compat sweep does (the same
    /// pad script on joystick port 2) and prints the CPU's PC, the raster, the IRQ lines and the VIC-II's control registers every few
    /// frames, to see what a picture that does not change is waiting for. --trace N prints the first N instructions from reset
    /// (PC, opcode bytes, registers, the processor port 00h / 01h and the cartridge's EXROM / GAME lines); --at hex dumps RAM
    /// 0000h-03FFh the first time the CPU reaches that address; --original runs the
    /// user's original ROMs (the [BIOS] zips under dir) as a black box instead of the built-in firmware.</summary>
    public static int Probe(string[] a)
    {
        string path = a[1];
        int frames = 600, trace = 0, at = -1;
        string? original = null;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--trace") trace = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--original") original = a[++i];
            else if (a[i] == "--at") at = Convert.ToInt32(a[++i], 16);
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
                    Console.WriteLine($"at ${c.PC:X4}: RAM 0000-03FF");
                    for (int r = 0; r < 0x400; r += 32) Console.WriteLine($"  {r:X4}: {Convert.ToHexString(x.Ram, r, 32)}");
                }
                if (traced++ >= trace) { if (at < 0) x.BeforeInstruction = null; return; }
                ushort pc = c.PC;
                string port = x is C64 k ? $" 00 ${k.PortDdr:X2} 01 ${k.PortData:X2} exrom {(k.Cart?.Exrom == true ? 1 : 0)} game {(k.Cart?.Game == true ? 1 : 0)}" : "";
                Console.WriteLine($"{c.Cycles,9} ${pc:X4}  {x.Peek(pc):X2} {x.Peek((ushort)(pc + 1)):X2} {x.Peek((ushort)(pc + 2)):X2}  " +
                    $"A {c.A:X2} X {c.X:X2} Y {c.Y:X2} S {c.S:X2} P {c.P:X2}{port} irq {(c.IrqLine ? 1 : 0)}");
            };
        }
        var input = new InputFrame();
        for (int f = 0; f < frames; f++)
        {
            byte b = DiffTest.DefaultInput(f);
            input[0] = b; // port 2, as the compat sweep drives it
            m.ApplyInput(input);
            m.RunFrame();
            if (m is not C64 c || (f >= 20 && f % 60 != 0)) continue;
            Console.WriteLine($"frame {f,5} PC ${m.Cpu.PC:X4} raster {c.Vic.Raster,3} vicIrq {c.Vic.Irq} ciaIrq {c.Cia1.Irq}/{c.Cia2.Irq} " +
                $"D011 ${c.Peek(0xD011):X2} D016 ${c.Peek(0xD016):X2} D018 ${c.Peek(0xD018):X2} D019 ${c.Peek(0xD019):X2} D01A ${c.Peek(0xD01A):X2} " +
                $"01 ${c.Peek(0x01):X2} IRQv ${c.Peek(0xFFFE) | c.Peek(0xFFFF) << 8:X4} " +
                $"0314 ${c.Peek(0x0314) | c.Peek(0x0315) << 8:X4} DC0D ${c.Peek(0xDC0D):X2} DC0E ${c.Peek(0xDC0E):X2} " +
                $"cart {(c.Cart is null ? "none" : c.Cart.Hardware.ToString())} exrom {c.Cart?.Exrom} game {c.Cart?.Game}");
        }
        return 0;
    }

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

    static void Cartridge()
    {
        var booted = Empty(CbmKind.C64);
        Frames(booted, 60);
        byte BootVector(int i) => booted.Ram[0x0314 + i];
        // a C64 8 KB cartridge with the CBM80 autostart: writes a marker and loops
        var rom = new byte[0x2000];
        rom[0] = 0x09; rom[1] = 0x80; rom[2] = 0x09; rom[3] = 0x80;
        rom[4] = 0xC3; rom[5] = 0xC2; rom[6] = 0xCD; rom[7] = 0x38; rom[8] = 0x30;
        byte[] code = [0xA9, 0x77, 0x8D, 0x00, 0xC0, 0x4C, 0x0E, 0x80];
        code.CopyTo(rom, 9);
        var m = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
        m.Load("cart.bin", rom);
        Frames(m, 30);
        Check(m.Ram[0xC000] == 0x77, "C64: an 8 KB cartridge autostarts (CBM80)");
        // the same image as a raw dump: a $8000 load address in front (some .bin dumps keep it), and a 4 KB image (mirrored)
        var prefixed = new byte[2 + rom.Length];
        prefixed[0] = 0x00; prefixed[1] = 0x80;
        rom.CopyTo(prefixed, 2);
        var pm = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
        bool pLoaded = LoadOrFail(pm, "dump.bin", prefixed);
        Frames(pm, 30);
        Check(pLoaded && pm.Ram[0xC000] == 0x77, "C64: a .bin dump with a $8000 load address in front autostarts");
        var quarter = new byte[0x1000];
        rom.AsSpan(0, 0x1000).CopyTo(quarter);
        var qm = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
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
        var bm = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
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
        var vb = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
        vb.Load("viabasic.bin", viaBasic);
        Frames(vb, 30);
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
        var km = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
        km.Load("kc.bin", kc);
        Frames(km, 30);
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
        var dm = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
        dm.Load("doctor.bin", doc);
        var dkb = dm.Input.Keyboard!;
        var keyA = dkb.Find("A")!;
        var stopKey = dkb.Find("RunStop")!;
        Frames(dm, 20);
        Frames(dm, 3, _ => { var f = new InputFrame(); dkb.Set(ref f, keyA.Bit, true); return f; });
        byte gotA = dm.Ram[0x03F0];
        Frames(dm, 3, _ => { var f = new InputFrame(); dkb.Set(ref f, stopKey.Bit, true); return f; });
        byte gotStop = dm.Ram[0x03F1];
        Frames(dm, 3);
        Check(gotA == keyA.Bit && gotStop == 0x7F && dm.Ram[0x03F1] == 0xFF && dm.Ram[0x03F0] == 64,
            $"C64: the keyboard scan at EA87h and the STOP key update at F6BCh (A: CB {gotA}, STOP: 91 ${gotStop:X2}, released: {dm.Ram[0x03F0]} / ${dm.Ram[0x03F1]:X2})");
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
        var vm64 = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
        vm64.Load("vicinit.bin", vicInit);
        Frames(vm64, 10);
        Check(vm64.Ram[0x03F0] == 0x1B && vm64.Ram[0x03F1] == 0x77, $"C64: E5A0h sets up the VIC-II and leaves HIBASE alone, as the original does (D011 ${vm64.Ram[0x03F0]:X2}, HIBASE ${vm64.Ram[0x03F1]:X2})");
        // RESTOR's vector table at FD30h, which the Action Replay cartridges copy to 0314h themselves
        bool same = true;
        for (int i = 0; i < 32; i++) same &= vm64.Peek((ushort)(0xFD30 + i)) == BootVector(i);
        Check(same, "C64: the table of RAM vectors at FD30h holds what RESTOR sets at 0314h-0333h");
        // an IRQ handler ending with JMP EA7Eh (BadLands, Cyberball): the KERNAL acknowledges CIA 1 there and returns, so the next
        // interrupt is the next timer underflow (about one a frame) and the main loop keeps running, as on the original (black box).
        // IOINIT, 0314 = handler, CLI, loop: INC 03F4; handler: INC 03F0/03F1, JMP EA7E
        var ack = Autostart8K([0x20, 0x84, 0xFF, 0x78, 0xA9, 0x1E, 0x8D, 0x14, 0x03, 0xA9, 0x80, 0x8D, 0x15, 0x03, 0x58, 0xEE, 0xF4, 0x03, 0x4C, 0x18, 0x80,
            0xEE, 0xF0, 0x03, 0xD0, 0x03, 0xEE, 0xF1, 0x03, 0x4C, 0x7E, 0xEA]);
        var am = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
        am.Load("ack.bin", ack);
        Frames(am, 60);
        int irqs = am.Ram[0x03F0] | am.Ram[0x03F1] << 8;
        Check(irqs is > 40 and < 120 && am.Cpu.PC is >= 0x8018 and <= 0x801D, $"C64: an IRQ handler ending at EA7Eh is acknowledged ({irqs} interrupts in 60 frames, PC ${am.Cpu.PC:X4})");
        // the processor port after the reset (Pitfall II): DDR = 2Fh before any write to 01h leaves the cartridge mapped (the output
        // latch holds 1s in LORAM / HIRAM), so the marker after it is written; LDA #2F, STA 00, LDA #77, STA 03F0, loop
        var pp = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
        pp.Load("port.bin", Autostart8K([0xA9, 0x2F, 0x85, 0x00, 0xA9, 0x77, 0x8D, 0xF0, 0x03, 0x4C, 0x12, 0x80]));
        Frames(pp, 10);
        Check(pp.Ram[0x03F0] == 0x77 && pp.Cpu.PC is >= 0x8012 and <= 0x8014, $"C64: setting the port's direction first keeps the cartridge mapped (marker {pp.Ram[0x03F0]:X2}, PC ${pp.Cpu.PC:X4})");
        // the word at the reset vector + 11h is IOINIT's address, the operand of the reset's JSR (Jumpman Junior calls it that way; the
        // original holds FDA3h there). LDA FFFC, CLC, ADC #11, STA FB, LDA FFFD, ADC #0, STA FC, LDY #0, LDA (FB),Y, STA 03F0, INY,
        // LDA (FB),Y, STA 03F1, loop
        var rv = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
        rv.Load("resetvec.bin", Autostart8K([0xAD, 0xFC, 0xFF, 0x18, 0x69, 0x11, 0x85, 0xFB, 0xAD, 0xFD, 0xFF, 0x69, 0x00, 0x85, 0xFC, 0xA0, 0x00, 0xB1, 0xFB,
            0x8D, 0xF0, 0x03, 0xC8, 0xB1, 0xFB, 0x8D, 0xF1, 0x03, 0x4C, 0x25, 0x80]));
        Frames(rv, 10);
        Check(rv.Ram[0x03F0] == 0xA3 && rv.Ram[0x03F1] == 0xFD, $"C64: the reset vector + 11h holds IOINIT's address (${rv.Ram[0x03F1]:X2}{rv.Ram[0x03F0]:X2}, original $FDA3)");
        // MEMTOP's setting half at FE2Dh (Ninja Remix): X / Y into 0283h / 0284h even with the carry set, X and Y kept (the original's
        // result as a black box). MEMSIZ = 1111, X = 34, Y = 56, SEC, JSR FE2D, X / Y / MEMSIZ -> 03F2 / 03F3 / 03F0-03F1
        var mt = Autostart8K([0xA9, 0x11, 0x8D, 0x83, 0x02, 0x8D, 0x84, 0x02, 0xA2, 0x34, 0xA0, 0x56, 0x38, 0x20, 0x2D, 0xFE, 0x8E, 0xF2, 0x03,
            0x8C, 0xF3, 0x03, 0xAD, 0x83, 0x02, 0x8D, 0xF0, 0x03, 0xAD, 0x84, 0x02, 0x8D, 0xF1, 0x03, 0x4C, 0x2B, 0x80]);
        var mm = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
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
            // then "A" and RETURN in the keyboard buffer (0277h, NDX C6h = 2); SEI, JSR FFCF, PHP, PLA -> 03F2 (the line input), and
            // again -> 03F3 (the rest of the line): the originals give 30h then 74h (I clear, then as the caller left it)
            byte[] body = [.. init, 0x78, 0xA9, 0x41, 0x20, 0xD2, 0xFF, 0x08, 0x68, 0x8D, 0xF0, 0x03, 0x78, 0x20, 0xE4, 0xFF, 0x08, 0x68, 0x8D, 0xF1, 0x03,
                0xA9, 0x41, 0x8D, 0x77, 0x02, 0xA9, 0x0D, 0x8D, 0x78, 0x02, 0xA9, 0x02, 0x85, 0xC6,
                0x78, 0x20, 0xCF, 0xFF, 0x08, 0x68, 0x8D, 0xF2, 0x03, 0x78, 0x20, 0xCF, 0xFF, 0x08, 0x68, 0x8D, 0xF3, 0x03];
            ushort basePc = kind == CbmKind.C64 ? (ushort)0x8000 : (ushort)0xA000;
            int loop = basePc + 9 + body.Length;
            var img = new byte[0x2000];
            img[0] = 0x09; img[1] = (byte)(basePc >> 8); img[2] = 0x09; img[3] = (byte)(basePc >> 8);
            byte[] sig = kind == CbmKind.C64 ? [0xC3, 0xC2, 0xCD, 0x38, 0x30] : [0x41, 0x30, 0xC3, 0xC2, 0xCD];
            sig.CopyTo(img, 4);
            body.CopyTo(img, 9);
            img[9 + body.Length] = 0x4C; img[10 + body.Length] = (byte)loop; img[11 + body.Length] = (byte)(loop >> 8);
            CbmMachine cm = kind == CbmKind.C64 ? new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn } : new Vic20 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
            cm.Load(kind == CbmKind.C64 ? "cli.bin" : "cli.a0", img);
            Frames(cm, 30);
            string nm = kind == CbmKind.C64 ? "C64" : "VIC-20";
            Check((cm.Ram[0x03F0] & 0x04) == 0 && (cm.Ram[0x03F1] & 0x04) != 0,
                $"{nm}: CHROUT to the screen returns with interrupts enabled, GETIN leaves them off (P {cm.Ram[0x03F0]:X2} / {cm.Ram[0x03F1]:X2}, original 30 / 36)");
            Check((cm.Ram[0x03F2] & 0x04) == 0 && (cm.Ram[0x03F3] & 0x04) != 0,
                $"{nm}: CHRIN's line input runs with interrupts enabled, the rest of the line leaves them (P {cm.Ram[0x03F2]:X2} / {cm.Ram[0x03F3]:X2}, original 30 / 74)");
        }
        // joystick 1 shares CIA 1's port B with the keyboard rows: held up it closes row 0 in every column, and the KERNAL's scan
        // reads the highest key number, "1" (Congo Bongo's "1 for one player" prompt takes it), as the original does as a black box
        var jm = Empty(CbmKind.C64);
        Frames(jm, 120);
        Type(jm, "10 GET A$:IF A$=\"\"GOTO 10\n20 POKE 830,ASC(A$):END\nRUN\n", 20);
        Frames(jm, 4, _ => { var f = new InputFrame(); f[1] = 0x10; return f; });
        Frames(jm, 20);
        Check(jm.Ram[830] == (byte)'1', $"C64: joystick 1 up reads as the key \"1\" (GET gave {jm.Ram[830]})");
        // a VIC-20 cartridge at A000h with the A0CBM signature
        var v = new byte[0x2000];
        v[0] = 0x09; v[1] = 0xA0; v[2] = 0x09; v[3] = 0xA0;
        v[4] = 0x41; v[5] = 0x30; v[6] = 0xC3; v[7] = 0xC2; v[8] = 0xCD;
        byte[] vc = [0xA9, 0x66, 0x8D, 0x3C, 0x03, 0x4C, 0x0E, 0xA0];
        vc.CopyTo(v, 9);
        var vm = new Vic20 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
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
        var vvm = new Vic20 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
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
        var cpm = new C64 { FirmwareChoice = CbmFirmwareChoice.BuiltIn };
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
