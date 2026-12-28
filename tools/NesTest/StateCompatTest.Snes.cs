using System.IO.Compression;
using System.Reflection;
using System.Text;
using SnesCore;

// statecompat, Super NES: the named state format (version 2) and the states of earlier builds (version 1, read through the
// layouts recovered from the git history, src/SnesCore/Resources/state-layouts.txt.gz).
static partial class StateCompatTest
{
    /// <summary>The chip games of the Super NES fixtures: synthetic cartridges of the chip tests, one per coprocessor or board the
    /// core runs. The MSU-1 game needs its files beside it (<see cref="WriteMsuFiles"/>).</summary>
    static (string Name, byte[] Rom)[] SnesChipGames() =>
    [
        ("sa1", SnesSa1Test.Sa1Rom()),
        ("superfx", SuperFxTest.Cart([0x00])),
        ("dsp1", SnesChipTest.TestRom("DSP1 TEST", 0x03, 0)),
        ("dsp2", SnesChipTest.TestRom("DUNGEON MASTER", 0x05, 0, 5)),
        ("cx4", SnesChipTest.TestRom("CX4 TEST", 0xF3, 0x10)),
        ("st010", SnesChipTest.TestRom("F1 ROC II", 0xF6, 0x01)),
        ("sufami", SnesAddOnTest.FakeSufamiGame(4)),
        ("satellaview", SnesAddOnTest.FakeBsFile(false)),
        ("msu1", SnesMsuTest.MakeRom()),
    ];

    /// <summary>The MSU-1 game's data file and track 1 (2000 silent frames) beside <paramref name="sfc"/>.</summary>
    static void WriteMsuFiles(string sfc)
    {
        string stem = Path.Combine(Path.GetDirectoryName(sfc)!, Path.GetFileNameWithoutExtension(sfc));
        File.WriteAllBytes(stem + ".msu", new byte[16]);
        var track = new byte[8 + 2000 * 4];
        "MSU1"u8.CopyTo(track);
        File.WriteAllBytes(stem + "-1.pcm", track);
    }

    static int MakeSnesRoms(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var (name, rom) in SnesChipGames())
        {
            string path = Path.Combine(dir, name + ".sfc");
            File.WriteAllBytes(path, rom);
            if (name == "msu1") WriteMsuFiles(path);
        }
        return 0;
    }

    /// <summary>A console with a chip game loaded (the MSU-1 game from its files in <paramref name="work"/>).</summary>
    static Snes NewSnes(string name, byte[] rom, string work)
    {
        var s = new Snes();
        if (name == "msu1")
        {
            string path = Path.Combine(work, "msu1.sfc");
            if (!File.Exists(path)) { File.WriteAllBytes(path, rom); WriteMsuFiles(path); }
            s.MsuMedia = SnesMsuMedia.ForFile(path);
        }
        s.Load(rom);
        return s;
    }

    static readonly FieldInfo PortInCount = typeof(SnesApu).GetField("_portInCount", BindingFlags.NonPublic | BindingFlags.Instance)!;
    static readonly FieldInfo PortOutAt = typeof(SnesApu).GetField("_portOutAt", BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>
    /// The Super NES named format: a state of this build loads and runs on identically (also one saved while a console port
    /// write waits for the SPC700 and while an NMI waits for the next instruction), the chip games' states of this build and of
    /// an earlier build (fixtures/States/snes/chips, version 1) load with every value, a version 1 state gives the fields it lacks
    /// their power-on values, and layout changes load or are refused as the named format says.
    /// </summary>
    static void SnesNamedStates(string fixtures)
    {
        string work = Path.Combine(Path.GetTempPath(), "brsneschips-" + Environment.ProcessId);
        Directory.CreateDirectory(work);
        try
        {
            SnesChipStates(Path.Combine(fixtures, "snes", "chips"), work);
            SnesPendingStates();
            SnesMissingFields(Path.Combine(fixtures, "snes"));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static void SnesChipStates(string dir, string work)
    {
        foreach (var (name, rom) in SnesChipGames())
        {
            var a = NewSnes(name, rom, work);
            for (int i = 0; i < 60; i++) a.RunFrame();
            var st = a.SaveState();
            var b = NewSnes(name, rom, work);
            string? err = SnesError(() => b.LoadState(st));
            for (int i = 0; i < 60; i++) { a.RunFrame(); b.RunFrame(); }
            Check("Super NES " + name + ": a state of this build runs on identically",
                err == null && a.SaveState().AsSpan().SequenceEqual(b.SaveState()), $"({err ?? "loaded"})");
            a.CloseMsu(); b.CloseMsu();

            // the same game's state at frame 60 made by an earlier build (the raw format), and its StateHash then
            string ss = Path.Combine(dir, name + ".ss");
            if (!File.Exists(ss)) { Check("Super NES " + name + ": fixture found", false, ss); continue; }
            string want = File.ReadAllText(Path.Combine(dir, name + ".txt")).Trim();
            var c = NewSnes(name, rom, work);
            err = SnesError(() => c.LoadState(File.ReadAllBytes(ss)));
            string got = "0x" + c.StateHash().ToString("X8");
            string? run = SnesError(() => { for (int i = 0; i < 60; i++) c.RunFrame(); });
            Check("Super NES " + name + ": the state of build " + File.ReadAllText(Path.Combine(dir, "build.txt")).Trim() + " loads with every value and runs on",
                err == null && got == want && run == null, $"({err ?? got}, build had {want}{(run != null ? ", " + run : "")})");
            c.CloseMsu();
            if (name == "msu1" && err == null) SnesMsuSectionDamage(File.ReadAllBytes(ss), rom, work);
        }
    }

    /// <summary>The MSU-1 game's version 1 state (raw, its chip section after the console's body: the magic MSS1, the chip's
    /// layout signature, the length, the chip's body) with that section damaged: each is refused and the console unchanged.</summary>
    static void SnesMsuSectionDamage(byte[] good, byte[] rom, string work)
    {
        byte[] body = SnesMsuTest.Inflate(good);
        int at = SnesMsuTest.SectionAt(body);
        if (at <= 0) { Check("Super NES msu1: the version 1 state has its chip section", false); return; }
        int length = BitConverter.ToInt32(body, at + 8);
        foreach (var (what, bad, says) in new (string, byte[], string)[]
        {
            ("a wrong magic", SnesMsuTest.Flip(body, at), "the MSU-1 part"),
            ("a wrong layout signature", SnesMsuTest.Flip(body, at + 4), "incompatible emulator build"),
            ("a wrong length", SnesMsuTest.Patch(body, at + 8, BitConverter.GetBytes(length + 1)), "the MSU-1 part"),
            ("a byte cut off", body[..^1], "the MSU-1 part"),
            ("bytes after the chip's body", SnesMsuTest.Patch(body, at + 8, BitConverter.GetBytes(length + 4)).Concat(new byte[] { 1, 2, 3, 4 }).ToArray(), ""),
        })
        {
            var c = NewSnes("msu1", rom, work);
            for (int i = 0; i < 5; i++) c.RunFrame();
            byte[] before = c.SaveState();
            string? err = SnesError(() => c.LoadState(SnesMsuTest.WithBody(good, bad)));
            Check("Super NES msu1: a version 1 state whose chip section has " + what + " is refused, the game unchanged",
                err != null && err.Contains(says, StringComparison.Ordinal) && c.SaveState().AsSpan().SequenceEqual(before), $"({err ?? "loaded"})");
            c.CloseMsu();
        }
    }

    /// <summary>A console counting on port 0 while it enables the NMI again and again (during the vblank that NMI waits for the
    /// next instruction), and an SPC700 adding up what it reads from port 0 in its RAM, so that a write lost or changed by a
    /// state shows in the sum: a state saved while a console write waits in the queue, and one saved while that NMI waits,
    /// run on as the console they were saved from.</summary>
    static void SnesPendingStates()
    {
        byte[] program =
        [
            0x78, 0x18, 0xFB,       // SEI; CLC; XCE
            0x9C, 0x00, 0x42,       // loop: STZ $4200 (NMI off)
            0xA9, 0x80,             // LDA #$80
            0x8D, 0x00, 0x42,       // STA $4200: NMI on (during the vblank, with its flag set, it waits for the next instruction)
            0xE6, 0x00,             // INC $00
            0xA5, 0x00,             // LDA $00
            0x8D, 0x40, 0x21,       // STA $2140: the count to port 0
            0x80, 0xEF,             // BRA loop
        ];
        var rom = SnesTest.TimingRom(program);
        rom[0x40] = 0x40;                       // NMI handler at $8040: RTI
        rom[0x7FEA] = 0x40; rom[0x7FEB] = 0x80;
        Snes Start()
        {
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(rom);
            byte[] spc = [0xE4, 0xF4, 0x60, 0x84, 0x10, 0xC4, 0x10, 0x2F, 0xF7]; // MOV A,$F4; CLRC; ADC A,$10; MOV $10,A; BRA
            spc.CopyTo(s.Apu.Ram, 0x0200);
            s.Apu.Smp.PC = 0x0200;
            return s;
        }
        foreach (var (what, pending) in new (string, Func<Snes, bool>)[]
        {
            ("a console port write waiting for the SPC700", s => (int)PortInCount.GetValue(s.Apu)! > 0),
            ("an NMI waiting for the next instruction", s => s.Cpu.NmiAfterNext),
        })
        {
            var a = Start();
            byte[]? st = null;
            a.StepHook = () => { if (st == null && a.FrameCount >= 3 && pending(a)) st = a.SaveState(); };
            for (int f = 0; f < 6 && st == null; f++) a.RunFrame();
            a.StepHook = null;
            if (st == null) { Check("Super NES state with " + what + ": the moment is found", false); continue; }
            var b = Start();
            string? err = SnesError(() => b.LoadState(st));
            bool kept = err == null && pending(b);
            b.RunFrame(); // the rest of the frame the state was saved in (a finished it in the loop above)
            for (int f = 0; f < 10; f++) { a.RunFrame(); b.RunFrame(); }
            Check("Super NES state with " + what + ": loads with it and runs on identically",
                kept && a.StateHash() == b.StateHash() && a.FrameBuffer.AsSpan().SequenceEqual(b.FrameBuffer),
                $"({err ?? (kept ? "kept" : "lost")}, hash {a.StateHash():X8} / {b.StateHash():X8})");
            if (what.Contains("NMI", StringComparison.Ordinal))
            {
                // a later build that has no field NmiAfterNext (renamed, so the name is unknown here): skipped, and this build's
                // field gets its power-on value
                var renamed = SnesEdit(st, body => SnesRename(body, "NmiAfterNext", "NmiAfterNex2"));
                var c = Start();
                var whole = Start();
                whole.LoadState(st);
                c.Cpu.NmiAfterNext = true; // to be set back to its power-on value by the load
                err = SnesError(() => c.LoadState(renamed));
                Check("Super NES: a state with a field this build does not have loads, and the field it lacks is at power on",
                    err == null && !c.Cpu.NmiAfterNext && c.Cpu.PC == whole.Cpu.PC && c.Apu.Ram.AsSpan().SequenceEqual(whole.Apu.Ram),
                    $"({err ?? "loaded"}: NMI waiting {c.Cpu.NmiAfterNext}, PC {c.Cpu.PC:X4} / {whole.Cpu.PC:X4})");
                var other = SnesEdit(st, body => SnesRename(body, "SnesCore.SnesApu", "SnesCore.SnesXyz"));
                c = Start();
                var before = c.SaveState();
                err = SnesError(() => c.LoadState(other));
                Check("Super NES: a state whose class no longer fits is refused, the game unchanged",
                    err != null && err.Contains("does not fit", StringComparison.Ordinal) && c.SaveState().AsSpan().SequenceEqual(before), $"({err ?? "loaded"})");
                var newer = (byte[])st.Clone();
                newer[4] = 3;
                err = SnesError(() => c.LoadState(newer));
                Check("Super NES: a state of a later format version is refused, the game unchanged",
                    err != null && err.Contains("newer version", StringComparison.Ordinal) && c.SaveState().AsSpan().SequenceEqual(before), $"({err ?? "loaded"})");
            }
        }
    }

    /// <summary>A version 1 state (fixtures/States/snes/caff61c.ss) lacks this build's sound-port and NMI fields: loaded into a
    /// console where they hold other values, they come out at their power-on values (the queue empty, each port's write moment
    /// 0 so the current value is used, no NMI waiting).</summary>
    static void SnesMissingFields(string dir)
    {
        string f = Path.Combine(dir, "caff61c.ss");
        if (!File.Exists(f)) { Check("Super NES version 1 fixture found", false, f); return; }
        var s = new Snes();
        s.Load(File.ReadAllBytes(Path.Combine(dir, "rom.sfc")));
        for (int i = 0; i < 5; i++) s.RunFrame();
        PortInCount.SetValue(s.Apu, 1);
        ((long[])PortOutAt.GetValue(s.Apu)!)[0] = long.MaxValue;
        s.Cpu.NmiAfterNext = true;
        string? err = SnesError(() => s.LoadState(File.ReadAllBytes(f)));
        var at = (long[])PortOutAt.GetValue(s.Apu)!;
        Check("Super NES version 1 state: the fields it lacks get their power-on values",
            err == null && (int)PortInCount.GetValue(s.Apu)! == 0 && Array.TrueForAll(at, x => x == 0) && !s.Cpu.NmiAfterNext,
            $"({err ?? "loaded"}: queue {PortInCount.GetValue(s.Apu)}, port 0 written at {at[0]}, NMI waiting {s.Cpu.NmiAfterNext})");
    }

    static string? SnesError(Action a) { try { a(); return null; } catch (InvalidDataException e) { return e.Message; } }

    /// <summary>Unpacks a Super NES version 2 state (16-byte header, Brotli body), changes its body and packs it again.</summary>
    static byte[] SnesEdit(byte[] state, Func<byte[], byte[]> change)
    {
        var z = new MemoryStream();
        using (var b = new BrotliStream(new MemoryStream(state, 16, state.Length - 16), CompressionMode.Decompress)) b.CopyTo(z);
        var body = change(z.ToArray());
        var o = new MemoryStream();
        o.Write(state, 0, 16);
        using (var b = new BrotliStream(o, CompressionLevel.Fastest, true)) b.Write(body);
        return o.ToArray();
    }

    /// <summary>Replaces a string in the console's layout table (same length, so nothing moves).</summary>
    static byte[] SnesRename(byte[] body, string from, string to)
    {
        byte[] f = [(byte)from.Length, .. Encoding.UTF8.GetBytes(from)], t = [(byte)to.Length, .. Encoding.UTF8.GetBytes(to)];
        if (f.Length != t.Length) throw new ArgumentException("length");
        int at = body.AsSpan().IndexOf(f);
        if (at < 0) throw new InvalidOperationException("layout table has no " + from);
        body = (byte[])body.Clone();
        t.CopyTo(body, at);
        return body;
    }
}
