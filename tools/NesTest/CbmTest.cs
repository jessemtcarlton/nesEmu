using System.Reflection;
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
static partial class CbmTest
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
