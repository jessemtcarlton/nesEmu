using GbCore;
using GbaCore;
using MdCore;
using NesCore.Systems;
using PceCore;
using SmsCore;
using SnesCore;

/// <summary>
/// statewalk: the hostile state checks of coretest on their own, so that a core can be checked without the whole coretest run:
/// the lengths and nulls of a probe state, then <see cref="CoreTest.StateFileMutations"/> on the real cores, each built the way its
/// coretest section builds it.
/// </summary>
static partial class CoreTest
{
    public static int RunStateWalk(string[] args)
    {
        _fail = 0;
        var names = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Want(string n) => names.Count == 0 || names.Contains(n);
        if (names.Count == 0 || names.Contains("lengths")) StateLengths(); // the hostile lengths and nulls (CoreTest.StateHostile.cs)
        if (Want("gb") || Want("gbc")) GameBoyWalk();
        if (Want("snes")) SnesWalk();
        if (Want("gba")) GbaWalk();
        if (Want("pce")) PceWalk();
        if (Want("md")) MdWalk();
        if (Want("sms")) SmsWalk();
        if (Want("saturn")) SaturnWalk();
        Console.WriteLine(_fail == 0 ? "statewalk: all passed" : $"statewalk: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void GameBoyWalk()
    {
        string b = Path.Combine("testroms", "gb", "blargg");
        foreach (var (rom, model) in new[]
        {
            (Path.Combine(b, "dmg_sound", "dmg_sound", "dmg_sound.gb"), GbModel.Dmg),
            (Path.Combine(b, "cgb_sound", "cgb_sound", "cgb_sound.gb"), GbModel.Cgb),
        })
        {
            Func<IConsoleCore?> make = () => GbBoot(rom, model);
            if (make() is not { } probe) continue;
            string sys = ConsoleSystems.Name(probe.System);
            // main measures 472 bytes for this load (the brief's 424 was not reproduced): the limit is main's figure, not lower
            RawLoadAllocation(make()!, sys, 472);
            EmptiedObjectRefused(make, sys, "Ppu");
            StateFileMutations(make, sys, 40);
            if (model == GbModel.Dmg) GbPpuIndexes(rom);
        }
    }

    /// <summary>A Game Boy state whose PPU holds an index the next frame would fail on is refused, and the console keeps its state.
    /// The damage is made on a second console with reflection and saved, so the file is what a hostile state would be.</summary>
    static void GbPpuIndexes(string rom)
    {
        var good = GbBoot(rom, GbModel.Dmg);
        if (good == null) return;
        for (int k = 0; k < 30; k++) { good.ApplyInput(GbScript(k)); good.RunFrame(); }
        byte[] file = good.SaveState();
        // a scalar field, or element 0 of an array field
        static void Set(object o, string name, object value)
        {
            var f = o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            if (f.GetValue(o) is Array a) a.SetValue(value, 0); else f.SetValue(o, value);
        }

        // (name, the damage): an LCD pixel queued at X 160 (the line has 160 pixels: LcdDot writes past the buffer on line 143),
        // an object's OAM index 40 (OAM has 40 entries)
        var damages = new (string What, Action<GbPpu> Damage)[]
        {
            ("a queued pixel at X 160 on line 143", p => { Set(p, "_lcdX", (byte)160); Set(p, "_lcdCount", 1); Set(p, "_line", 143); }),
            ("an object index 40 (OAM has 40 entries)", p => Set(p, "_objIndex", (byte)40)),
        };
        foreach (var (what, damage) in damages)
        {
            var src = GbBoot(rom, GbModel.Dmg)!;
            for (int k = 0; k < 30; k++) { src.ApplyInput(GbScript(k)); src.RunFrame(); }
            damage(src.Ppu);
            byte[] bad = src.SaveState();
            var dst = GbBoot(rom, GbModel.Dmg)!;
            for (int k = 0; k < 40; k++) { dst.ApplyInput(GbScript(k)); dst.RunFrame(); } // not the picture the state holds: a load that went through would change the hash
            uint h = dst.StateHash();
            string got;
            try { dst.LoadState(bad); got = "loaded"; }
            catch (InvalidDataException) { got = "refused"; }
            catch (Exception e) { got = "threw " + e.GetType().Name; }
            Check(got == "refused" && dst.StateHash() == h, $"game boy: a state with {what} is refused and the console unchanged ({got})");
        }
        var ok = GbBoot(rom, GbModel.Dmg)!;
        try { ok.LoadState(file); Check(true, "game boy: the state of an undamaged console still loads"); }
        catch (Exception e) { Check(false, $"game boy: the state of an undamaged console still loads ({e.GetType().Name}: {e.Message})"); }
    }

    static void SnesWalk()
    {
        string music = Path.Combine("testroms", "snes", "peterlemon", "SPC700", "Twinkle", "Twinkle.sfc");
        string rom = File.Exists(music) ? music : Path.Combine("testroms", "snes", "gilyon", "spctest", "spctest.sfc");
        if (!File.Exists(rom)) { Check(false, $"super nes: missing {rom} (scripts/fetch-snes-testroms.sh)"); return; }
        byte[] data = File.ReadAllBytes(rom);
        Func<IConsoleCore?> make = () => { var s = new Snes { SampleRate = 48000 }; s.Load(data); return s; };
        string sys = ConsoleSystems.Name(make()!.System);
        RawLoadAllocation(make()!, sys, 376);
        EmptiedObjectRefused(make, sys, "Ppu");
        StateFileMutations(make, sys, 40);
        SnesPortQueue(data);
        SnesBodyCrc(data);
    }

    /// <summary>A Super NES state whose header carries the loaded game's CRC but whose body carries another (a file edited, or put
    /// together from two): refused, and the console keeps its state and its game's CRC.</summary>
    static void SnesBodyCrc(byte[] rom)
    {
        var crc = typeof(Snes).GetField("_romCrc", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var src = new Snes { SampleRate = 48000 };
        src.Load(rom);
        for (int k = 0; k < 30; k++) { src.ApplyInput(GbScript(k)); src.RunFrame(); }
        uint real = src.ContentCrc;
        crc.SetValue(src, real ^ 0x5A5A5A5A);
        byte[] bad = src.SaveState();
        BitConverter.GetBytes(real).CopyTo(bad, 8); // the header says the loaded game
        var dst = new Snes { SampleRate = 48000 };
        dst.Load(rom);
        for (int k = 0; k < 40; k++) { dst.ApplyInput(GbScript(k)); dst.RunFrame(); }
        uint h = dst.StateHash();
        string got;
        try { dst.LoadState(bad); got = "loaded"; }
        catch (InvalidDataException e) { got = "refused: " + e.Message; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        Check(got.StartsWith("refused", StringComparison.Ordinal) && dst.StateHash() == h && dst.ContentCrc == real,
            $"super nes: a state whose body has another game's CRC under this game's header is refused and the console unchanged ({got}, CRC {dst.ContentCrc:X8})");
    }

    /// <summary>A Super NES state whose sound-port queue (SnesApu: a count of writes waiting for the SPC700, the port of each)
    /// holds a count outside the queue or a fifth port is refused and the console unchanged; the next run would index past an
    /// array. The damage is made on a second console with reflection and saved. (Raw snapshots, which the console makes for
    /// itself for rewind and run-ahead, are not checked, as before.)</summary>
    static void SnesPortQueue(byte[] rom)
    {
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var count = typeof(SnesApu).GetField("_portInCount", Any)!;
        var port = typeof(SnesApu).GetField("_portInPort", Any)!;
        int size = ((byte[])port.GetValue(new Snes().Apu)!).Length;
        Snes Make(int frames)
        {
            var s = new Snes { SampleRate = 48000 };
            s.Load(rom);
            for (int k = 0; k < frames; k++) { s.ApplyInput(GbScript(k)); s.RunFrame(); }
            return s;
        }
        foreach (var (what, damage) in new (string, Action<SnesApu>)[]
        {
            ($"a queue count of {size + 1} (the queue holds {size})", a => count.SetValue(a, size + 1)),
            ("a queue count of -1", a => count.SetValue(a, -1)),
            ("a queued write to port 4", a => { count.SetValue(a, 1); ((byte[])port.GetValue(a)!)[0] = 4; }),
        })
        {
            var src = Make(30);
            damage(src.Apu);
            byte[] file = src.SaveState();
            {
                var dst = Make(40); // not the picture the state holds: a load that went through would change the hash
                uint h = dst.StateHash();
                string got;
                try { dst.LoadState(file); got = "loaded"; }
                catch (InvalidDataException) { got = "refused"; }
                catch (Exception e) { got = "threw " + e.GetType().Name; }
                uint after = dst.StateHash();
                string run = "runs on";
                try { dst.RunFrame(); } catch (Exception e) { run = "then threw " + e.GetType().Name; }
                Check(got == "refused" && after == h && run == "runs on",
                    $"super nes: a state with {what} is refused and the console unchanged ({got}, {(after == h ? "unchanged" : "changed")}, {run})");
            }
        }
    }

    static void GbaWalk()
    {
        string rom = Path.Combine("testroms", "gba", "jsmolka", "nes", "nes.gba");
        if (!File.Exists(rom)) { Check(false, $"game boy advance: missing {rom} (scripts/fetch-gba-testroms.sh)"); return; }
        byte[] data = File.ReadAllBytes(rom);
        Func<IConsoleCore?> make = () => { var g = new Gba { SampleRate = 48000, RtcStartTime = 1700000000 }; g.Load(data); return g; };
        string sys = ConsoleSystems.Name(make()!.System);
        RawLoadAllocation(make()!, sys, 312);
        EmptiedObjectRefused(make, sys, "Ppu");
        StateFileMutations(make, sys, 40);
    }

    static void PceWalk()
    {
        var card = PceTestCard.Build();
        Func<IConsoleCore?> make = () => { var p = new Pce { SampleRate = 48000, Multitap = true }; p.Load(card, false, "test card (Japan).pce"); p.Multitap = true; return p; };
        PceCutState((Pce)make()!, "PC Engine test card");
        RawLoadAllocation(make()!, "PC Engine test card", 312);
        EmptiedObjectRefused(make, "PC Engine test card", "Vdc1");
        StateFileMutations(make, "PC Engine test card", 40);
    }

    static void MdWalk()
    {
        string rom = Path.Combine("testroms", "md", "240p", "240pSuite-1.21.bin");
        if (!File.Exists(rom)) { Check(false, $"mega drive: missing {rom} (scripts/fetch-md-testroms.sh)"); return; }
        byte[] data = MdCartridge.Normalize(File.ReadAllBytes(rom));
        Func<IConsoleCore?> make = () => { var m = new Md { SampleRate = 48000, RegionOverride = MdRegion.Usa }; m.Load(data, "240pSuite.bin"); return m; };
        RawLoadAllocation(make()!, "Mega Drive 240p suite", 312);
        StateFileMutations(make, "Mega Drive 240p suite", 40);
    }

    /// <summary>The Saturn on BeamRacer's own test BIOS and disc (CoreTest.Saturn.cs): damaged state files are refused, the
    /// console unchanged.</summary>
    static void SaturnWalk()
    {
        Func<IConsoleCore?> make = () => SaturnTestConsole(0);
        StateFileMutations(make, "Saturn test BIOS", 40);
    }

    static void SmsWalk()
    {
        string rom = Path.Combine("testroms", "sms", "vdptest", "VDPTEST.sms");
        if (!File.Exists(rom)) { Check(false, $"sega: missing {rom} (scripts/fetch-sms-testroms.sh)"); return; }
        byte[] data = File.ReadAllBytes(rom);
        Func<IConsoleCore?> make = () => { var s = new Sms { SampleRate = 48000 }; s.Load(data, SmsModel.MasterSystem, "VDPTEST.sms"); return s; };
        StateFileMutations(make, "Master System VDP test", 40);
        SmsVdpDamage(make, "Master System VDP test");
    }

    /// <summary>VDP values a state may carry that the core would index with: an address past the 16 KB of video RAM, a code of 4, a short
    /// video RAM. Each is refused by the core's own check (StateIsConsistent), and the console keeps its state.</summary>
    static void SmsVdpDamage(Func<IConsoleCore?> make, string sys)
    {
        static void Set(SmsVdp v, string name, object value) => FieldOf(typeof(SmsVdp), name).SetValue(v, value);
        var damages = new (string What, Action<SmsVdp> Damage)[]
        {
            ("an address of 0x4000 (the video RAM has 0x4000 bytes)", v => Set(v, "_addr", 0x4000)),
            ("a code of 4 (codes are 0 to 3)", v => Set(v, "_code", 4)),
            ("a video RAM of 100 bytes", v => Set(v, "Vram", new byte[100])),
        };
        foreach (var (what, damage) in damages)
        {
            var src = (Sms)make()!;
            for (int k = 0; k < 30; k++) { src.ApplyInput(Script(k)); src.RunFrame(); }
            damage(src.Vdp);
            byte[] bad = src.SaveState();
            var dst = (Sms)make()!;
            for (int k = 0; k < 40; k++) { dst.ApplyInput(Script(k)); dst.RunFrame(); } // not the picture the state holds
            uint h = dst.StateHash();
            string got;
            try { dst.LoadState(bad); got = "loaded"; }
            catch (InvalidDataException) { got = "refused"; }
            catch (Exception e) { got = "threw " + e.GetType().Name; }
            Check(got == "refused" && dst.StateHash() == h, $"{sys}: a state with {what} is refused and the console unchanged ({got})");
        }
    }
}
