using System.Reflection;
using System.Text;

// statecompat, the PC Engine (HuCard, SuperGrafx, CD), PlayStation, Commodore 64 and Nintendo 64 states of earlier builds.
//
// A scenario runs the same way on this build and on an earlier one: the earlier build's cores are loaded in a context of their own
// (statecompat --earlier <dir>, a folder with that build's NesCore.dll, PceCore.dll, Ps1Core.dll, CommodoreCore.dll and N64Core.dll, built by
// scripts/state-layouts.sh or by hand) and driven through reflection on that build's IConsoleCore. The earlier build runs the
// scenario's content with a fixed input script, saves a state, loads it into a fresh console of its own and runs on N frames: the
// StateHash right after its load and the hashes of the picture and the sound of those N frames are what this build must give from
// the same state. The content is made here (BeamRacer's test card, a test disc built by pcecdtest's code, programs on a disk, a
// tape and a cartridge for the C64's built-in firmware), so those states hold nothing copyrighted and are committed as fixtures
// (fixtures/States/cores, --write); the PlayStation scenario needs the user's BIOS (PS1_BIOS) and a disc (--ps1disc), and is run
// only against a built earlier commit, never kept.
static partial class StateCompatTest
{
    /// <summary>How a console is made in one build: its assemblies by name (this process's, or the earlier build's context).</summary>
    sealed class Build(Func<string, Assembly> assembly)
    {
        public Assembly Asm(string name) => assembly(name);
        public Type T(string asm, string type) => Asm(asm).GetType(type, true)!;
        public object New(string asm, string type, params object?[] args) => Construct(T(asm, type), args);
    }

    /// <summary>One scenario: its name, how its console is made and its content loaded in a build, the frames before the state is
    /// saved and the frames compared after it.</summary>
    sealed record Scenario(string Name, Func<Build, object> Make, int Before, int After, bool Shareable = true);

    // ------------------------------------------------------------------------------------------------ reflection

    static object Construct(Type t, object?[] args)
    {
        foreach (var c in t.GetConstructors())
            if (Bind(c.GetParameters(), args) is { } full) return c.Invoke(full);
        throw new MissingMethodException(t.FullName, ".ctor");
    }

    /// <summary>The arguments for <paramref name="ps"/>: those given, then the defaults of the optional ones; null if they do not fit.</summary>
    static object?[]? Bind(ParameterInfo[] ps, object?[] args)
    {
        if (args.Length > ps.Length) return null;
        var full = new object?[ps.Length];
        for (int i = 0; i < ps.Length; i++)
        {
            if (i < args.Length)
            {
                var a = args[i];
                if (a == null ? ps[i].ParameterType.IsValueType && Nullable.GetUnderlyingType(ps[i].ParameterType) == null : !ps[i].ParameterType.IsInstanceOfType(a)) return null;
                full[i] = a;
            }
            else if (ps[i].HasDefaultValue) full[i] = ps[i].DefaultValue;
            else return null;
        }
        return full;
    }

    static object? Call(object o, string name, params object?[] args)
    {
        foreach (var m in o.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.Static))
            if (m.Name == name && Bind(m.GetParameters(), args) is { } full) return m.Invoke(m.IsStatic ? null : o, full);
        throw new MissingMethodException(o.GetType().FullName, name);
    }

    static object? CallStatic(Type t, string name, params object?[] args)
    {
        foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            if (m.Name == name && Bind(m.GetParameters(), args) is { } full) return m.Invoke(null, full);
        throw new MissingMethodException(t.FullName, name);
    }

    static void Set(object o, string name, object? v)
    {
        var t = o.GetType();
        if (t.GetProperty(name) is { } p) p.SetValue(o, v);
        else t.GetField(name)!.SetValue(o, v);
    }

    /// <summary>A console of either build behind its own build's IConsoleCore.</summary>
    sealed class Core(object o)
    {
        public readonly object Object = o;
        readonly Type _ic = o.GetType().GetInterfaces().First(i => i.FullName == "NesCore.Systems.IConsoleCore");
        object? I(string name, params object?[] args) => _ic.GetMethod(name)!.Invoke(Object, args);
        object? P(string name) => _ic.GetProperty(name)!.GetValue(Object);
        public void RunFrame() => I("RunFrame");
        public void SetPort(int port, uint buttons) => I("SetPortButtons", port, buttons);
        public uint[] FrameBuffer => (uint[])P("FrameBuffer")!;
        public int FrameWidth => (int)P("FrameWidth")!;
        public int FrameHeight => (int)P("FrameHeight")!;
        public int ReadSamples(float[] buf) => (int)I("ReadSamples", buf)!;
        public byte[] SaveState() => (byte[])I("SaveState")!;
        public void LoadState(byte[] st) => I("LoadState", st);
        public uint StateHash() => (uint)I("StateHash")!;
        /// <summary>Closes the console's disc files (the PlayStation's discs, the PC Engine CD's).</summary>
        public void Dispose()
        {
            foreach (var name in new[] { "CloseDiscs", "CloseCd" })
                if (Object.GetType().GetMethod(name, Type.EmptyTypes) is { } m) m.Invoke(Object, null);
        }
    }

    /// <summary>The scenarios' input: pad 1 goes left, nothing, right, nothing, ten frames each, with button 1 on the odd tens.</summary>
    static uint ScriptButtons(int frame)
    {
        int k = frame / 10;
        uint dir = (k & 3) switch { 0 => 1u << 2, 2 => 1u << 3, _ => 0 };
        return dir | ((k & 1) != 0 ? 1u << 4 : 0);
    }

    static void Frame(Core c, int frame, float[] buf, ref uint picture, ref uint sound)
    {
        c.SetPort(0, ScriptButtons(frame));
        c.RunFrame();
        var fb = c.FrameBuffer;
        int n = Math.Min(fb.Length, c.FrameWidth * c.FrameHeight);
        for (int i = 0; i < n; i++) picture = (picture ^ fb[i]) * 16777619;
        int got;
        while ((got = c.ReadSamples(buf)) > 0)
            for (int i = 0; i < got; i++) sound = (sound ^ (uint)BitConverter.SingleToInt32Bits(buf[i])) * 16777619;
    }

    /// <summary>What a build gives from a state: the StateHash right after the load, the picture and sound hashes of the frames after.</summary>
    record struct Outcome(uint Loaded, uint Picture, uint Sound)
    {
        public override readonly string ToString() => $"0x{Loaded:X8} 0x{Picture:X8} 0x{Sound:X8}";
        public static Outcome Parse(string s)
        {
            var p = s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return new(Convert.ToUInt32(p[0], 16), Convert.ToUInt32(p[1], 16), Convert.ToUInt32(p[2], 16));
        }
    }

    /// <summary>Loads <paramref name="state"/> into a new console of <paramref name="build"/> and runs on.</summary>
    static Outcome RunFrom(Scenario s, Build build, byte[] state)
    {
        var c = new Core(s.Make(build));
        try
        {
            c.LoadState(state);
            uint loaded = c.StateHash(), picture = 2166136261, sound = 2166136261;
            var buf = new float[16384];
            for (int f = 0; f < s.After; f++) Frame(c, s.Before + f, buf, ref picture, ref sound);
            return new(loaded, picture, sound);
        }
        finally { c.Dispose(); }
    }

    /// <summary>The earlier build's state of the scenario, and what that build gives from it.</summary>
    static (byte[] State, Outcome Then) RunEarlier(Scenario s, Build earlier)
    {
        var c = new Core(s.Make(earlier));
        byte[] st;
        try
        {
            var buf = new float[16384];
            uint p = 0, q = 0;
            for (int f = 0; f < s.Before; f++) Frame(c, f, buf, ref p, ref q);
            st = c.SaveState();
        }
        finally { c.Dispose(); }
        return (st, RunFrom(s, earlier, st));
    }

    // ------------------------------------------------------------------------------------------------ the scenarios

    /// <summary>The scenarios, with the content made here. <paramref name="work"/> holds the files a scenario opens (the test disc);
    /// <paramref name="ps1Disc"/> (a .cue) and PS1_BIOS give the PlayStation scenario.</summary>
    static List<Scenario> CoreScenarios(string work, string? ps1Disc)
    {
        var card = PceCore.PceTestCard.Build();
        var list = new List<Scenario>
        {
            new("pce", b => PceWith(b, card, false), 120, 120),
            new("sgx", b => PceWith(b, card, true), 120, 120),
        };
        // the pcecdtest disc: its program boots on the built-in System Card, reads sectors and plays a track
        string cue = Path.Combine(work, "pcecd", "test.cue");
        Directory.CreateDirectory(Path.GetDirectoryName(cue)!);
        if (!File.Exists(cue))
            foreach (var (name, bytes) in PceCdTest.TestDiscFiles()) File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(cue)!, name), bytes);
        list.Add(new("pcecd", b =>
        {
            var pce = b.New("PceCore", "PceCore.Pce");
            Set(pce, "SampleRate", 48000);
            Call(pce, "LoadCd", CallStatic(b.T("NesCore", "NesCore.Media.CdImage"), "Open", cue), "test");
            return pce;
        }, 200, 120));

        // the C64 on its built-in firmware: a BASIC program in memory, one on a disk, one on a tape (saved while it loads) and a cartridge
        byte[] prg = CbmStatePrg(0x0801);
        list.Add(new("c64-prg", b => C64With(b, "statecompat.prg", prg), 300, 120));
        var d64 = DiskWith("STATECOMPAT", prg);
        list.Add(new("c64-disk", b => C64With(b, "statecompat.d64", d64), 300, 120));
        // a program that saves itself to its disk, then loops: the media bay's record holds the written sectors
        var saver = DiskWith("STATESAVE", SaverPrg());
        list.Add(new("c64-save", b => C64With(b, "statesave.d64", saver), 300, 120));
        var tap = TapWriter.Make(0x0801, prg[2..], "STATECOMPAT");
        list.Add(new("c64-tape", b => C64With(b, "statecompat.tap", tap), 400, 120));
        list.Add(new("c64-cart", b => C64With(b, "statecompat.crt", CbmTest.Crt(0, StateCart(), "STATECOMPAT")), 120, 120));

        // the Nintendo 64 on n64test's own cartridge (a program of loops past the boot code, a counter in RDRAM)
        var n64Rom = N64Test.TestRom();
        list.Add(new("n64", b =>
        {
            var n = b.New("N64Core", "N64Core.Nintendo64");
            Set(n, "SampleRate", 48000);
            Call(n, "LoadRom", n64Rom);
            return n;
        }, 60, 60));

        // the Saturn on BeamRacer's own test BIOS and disc (SaturnTestImages: a program counting in high work RAM, no Sega code)
        var satBios = SaturnCore.SaturnTestImages.Bios();
        var satIso = SaturnCore.SaturnTestImages.DiscIso();
        list.Add(new("saturn", b => SaturnWith(b, satBios, satIso), 60, 60));

        string? bios = Environment.GetEnvironmentVariable("PS1_BIOS");
        if (bios != null && ps1Disc != null)
            list.Add(new("ps1", b => Ps1With(b, bios, ps1Disc), 900, 60, Shareable: false));
        return list;
    }

    static object PceWith(Build b, byte[] card, bool sgx)
    {
        var pce = b.New("PceCore", "PceCore.Pce");
        Set(pce, "SampleRate", 48000);
        Call(pce, "Load", card, sgx, "test card (Japan).pce");
        return pce;
    }

    static object C64With(Build b, string name, byte[] data)
    {
        var m = b.New("CommodoreCore", "CommodoreCore.C64", false);
        Set(m, "SampleRate", 44100);
        Set(m, "FirmwareChoice", Enum.Parse(b.T("CommodoreCore", "CommodoreCore.CbmFirmwareChoice"), "BuiltIn"));
        Call(m, "Load", name, data);
        return m;
    }

    /// <summary>The PlayStation on the BIOS file, booting the disc (the BIOS intro is skipped: fast boot).</summary>
    static object Ps1With(Build b, string biosPath, string cue)
    {
        var ps = b.New("Ps1Core", "Ps1Core.Playstation");
        var biosType = b.T("Ps1Core", "Ps1Core.Ps1Bios");
        var bios = CallStatic(biosType, "FromFile", biosPath);
        var funcType = typeof(Func<,>).MakeGenericType(typeof(char), biosType);
        var region = System.Linq.Expressions.Expression.Parameter(typeof(char));
        Set(ps, "BiosFor", System.Linq.Expressions.Expression.Lambda(funcType, System.Linq.Expressions.Expression.Constant(bios, biosType), region).Compile());
        Set(ps, "FastBoot", true);
        var cdType = b.T("NesCore", "NesCore.Media.CdImage");
        var discs = Array.CreateInstance(cdType, 1);
        discs.SetValue(CallStatic(cdType, "Open", cue), 0);
        Call(ps, "LoadDiscs", discs, new List<(string, string)> { ("disc", Path.GetFileName(cue)) }, 0);
        return ps;
    }

    /// <summary>The Saturn on a BIOS image with a disc image (.iso), in North America with the clock unset.</summary>
    static object SaturnWith(Build b, byte[] biosImage, byte[] iso)
    {
        var sat = b.New("SaturnCore", "SaturnCore.Saturn");
        var biosType = b.T("SaturnCore", "SaturnCore.SaturnBios");
        var bios = CallStatic(biosType, "FromImage", biosImage);
        var funcType = typeof(Func<>).MakeGenericType(biosType);
        Set(sat, "BiosProvider", System.Linq.Expressions.Expression.Lambda(funcType, System.Linq.Expressions.Expression.Constant(bios, biosType)).Compile());
        Set(sat, "SampleRate", 48000);
        var cdType = b.T("NesCore", "NesCore.Media.CdImage");
        var discs = Array.CreateInstance(cdType, 1);
        discs.SetValue(CallStatic(cdType, "FromIso", "statecompat.iso", new MemoryStream(iso, false)), 0);
        Call(sat, "LoadDiscs", discs, new List<(string, string)> { ("statecompat", "statecompat.iso") }, 0);
        return sat;
    }

    /// <summary>A D64 named STATECOMPAT with one program file.</summary>
    static byte[] DiskWith(string file, byte[] prg)
    {
        var img = new NesCore.Media.MediaImage("disk", "statecompat.d64", CommodoreCore.CbmDisk.Blank("STATECOMPAT", "BR"));
        new CommodoreCore.CbmDisk(img).WriteFile(Encoding.ASCII.GetBytes(file), CommodoreCore.CbmFileType.Prg, prg);
        return img.Data;
    }

    /// <summary>10 SAVE"COPY",8 / 20 POKE 830,PEEK(162):PRINT"X";:GOTO 20 at the C64's start of BASIC.</summary>
    static byte[] SaverPrg() => CbmTest.BasicPrg(0x0801,
        (10, [0x94, .. "\"COPY\",8"u8]),
        (20, [0x97, 0x20, .. "830"u8, 0x2C, 0xC2, 0x28, .. "162"u8, 0x29, 0x3A, 0x99, 0x20, 0x22, 0x58, 0x22, 0x3B, 0x3A, 0x89, 0x20, .. "20"u8]));

    /// <summary>10 OPEN 2,8,2,"OUT,S,W" / 20 PRINT#2,"X...X";:POKE 830,PEEK(162):GOTO 20: a file that is written for ever, so the
    /// drive channel's buffer keeps growing.</summary>
    static byte[] WriterPrg() => CbmTest.BasicPrg(0x0801,
        (10, [0x9F, .. " 2,8,2,\"OUT,S,W\""u8]),
        (20, [0x98, .. "2,\"XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX\";:"u8, 0x97, 0x20, .. "830"u8, 0x2C, 0xC2, 0x28, .. "162"u8, 0x29, 0x3A, 0x89, 0x20, .. "20"u8]));

    /// <summary>An 8 KB cartridge at 8000h that starts itself (CBM80) and keeps changing the border and a byte of RAM.</summary>
    static byte[] StateCart()
    {
        var rom = new byte[0x2000];
        byte[] code =
        [
            0x09, 0x80, 0x09, 0x80, 0xC3, 0xC2, 0xCD, 0x38, 0x30, // cold and warm start at 8009h, "CBM80"
            0x78, 0xA2, 0xFF, 0x9A,                               // SEI; LDX #$FF; TXS
            0xEE, 0x20, 0xD0,                                     // loop: INC $D020
            0xEE, 0x00, 0x04,                                     // INC $0400 (a character of the screen)
            0x4C, 0x0D, 0x80,                                     // JMP loop
        ];
        code.CopyTo(rom, 0);
        return rom;
    }

    static Build ThisBuild() => new(name => name switch
    {
        "NesCore" => typeof(NesCore.Nes).Assembly,
        "PceCore" => typeof(PceCore.Pce).Assembly,
        "Ps1Core" => typeof(Ps1Core.Playstation).Assembly,
        "CommodoreCore" => typeof(CommodoreCore.C64).Assembly,
        "N64Core" => typeof(N64Core.Nintendo64).Assembly,
        "SaturnCore" => typeof(SaturnCore.Saturn).Assembly,
        _ => throw new ArgumentException(name),
    });

    static Build EarlierBuild(string dir)
    {
        dir = Path.GetFullPath(dir);
        var alc = new EarlierContext(dir);
        return new(name => alc.LoadFromAssemblyName(new AssemblyName(name)));
    }

    // ------------------------------------------------------------------------------------------------ the checks

    /// <summary>statecompat --earlier &lt;dir&gt; [--build &lt;name&gt;] [--write &lt;fixtures dir&gt;] [--ps1disc &lt;cue&gt;] [--only &lt;scenario,...&gt;]:
    /// each scenario's state made by the earlier build in &lt;dir&gt; loads here and runs on as that build ran on from it. With
    /// --write, the shareable ones are kept as fixtures (&lt;build&gt;-&lt;scenario&gt;.ss and .txt).</summary>
    static int CheckEarlier(string[] a)
    {
        string dir = a[2];
        string? write = null, ps1Disc = null, only = null, build = Path.GetFileName(Path.GetFullPath(dir).TrimEnd('\\', '/'));
        for (int i = 3; i + 1 < a.Length; i++)
            switch (a[i])
            {
                case "--write": write = a[++i]; break;
                case "--ps1disc": ps1Disc = a[++i]; break;
                case "--build": build = a[++i]; break;
                case "--only": only = a[++i]; break;
            }
        bool time = a.Contains("--time");
        _fail = _pass = 0;
        string work = Path.Combine(Path.GetTempPath(), "brstatecores-" + Environment.ProcessId);
        try
        {
            var earlier = EarlierBuild(dir);
            var here = ThisBuild();
            foreach (var s in CoreScenarios(work, ps1Disc))
            {
                if (only != null && !only.Split(',').Contains(s.Name)) continue;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                byte[] st;
                Outcome then;
                try { (st, then) = RunEarlier(s, earlier); }
                catch (Exception e) when (e is MissingMethodException or MissingFieldException or TypeLoadException or ArgumentException
                    or TargetInvocationException or NullReferenceException)
                {
                    // an older build without the scenario's content or calls (the test card, the CD unit, the cartridge port)
                    Console.WriteLine($"SKIP  {s.Name}: build {build} cannot run it ({(e as TargetInvocationException)?.InnerException?.Message ?? e.Message})");
                    continue;
                }
                string? err = null;
                Outcome now = default;
                try { now = RunFrom(s, here, st); }
                catch (TargetInvocationException e) when (e.InnerException is InvalidDataException d) { err = d.Message; }
                bool valuesOnly = err == null && now != then && now.Loaded == then.Loaded && !SameFromPowerOn(s, earlier, here);
                if (valuesOnly)
                    // every value loaded, but this build runs the content differently from power on too (a fix since that build):
                    // the frames after the load cannot be the same, so the check is the values and that it runs on
                    Check($"{s.Name}: the state of build {build} loads with every value that build had, and runs on (this build runs the content differently from power on)",
                        true, $"({now}, that build {then}; {st.Length} bytes)");
                else
                    Check($"{s.Name}: the state of build {build} loads and runs on the same frames as that build",
                        err == null && now == then, $"({err ?? now.ToString()}, that build {then}; {st.Length} bytes, {sw.Elapsed.TotalSeconds:F1} s)");
                if (time) Console.WriteLine($"      {s.Name}: earlier build {Timing(s, earlier)}; this build {Timing(s, here)}");
                if (write != null && s.Shareable)
                {
                    Directory.CreateDirectory(write);
                    File.WriteAllBytes(Path.Combine(write, $"{build}-{s.Name}.ss"), st);
                    File.WriteAllText(Path.Combine(write, $"{build}-{s.Name}.txt"), then + (valuesOnly ? " values" : "") + "\n");
                }
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Console.WriteLine($"statecompat --earlier: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>The two builds show the same pictures and play the same sound over the scenario's frames from power on.</summary>
    static bool SameFromPowerOn(Scenario s, Build a, Build b)
    {
        uint Run(Build build)
        {
            var c = new Core(s.Make(build));
            try
            {
                var buf = new float[16384];
                uint p = 2166136261, q = 2166136261;
                for (int f = 0; f < s.Before + s.After; f++) Frame(c, f, buf, ref p, ref q);
                return p ^ q * 31;
            }
            finally { c.Dispose(); }
        }
        return Run(a) == Run(b);
    }

    /// <summary>The file state's size and the mean time of a save and of a load (of its own state, 20 of each) on a build.</summary>
    static string Timing(Scenario s, Build build)
    {
        var c = new Core(s.Make(build));
        try
        {
            var buf = new float[16384];
            uint p = 0, q = 0;
            for (int f = 0; f < s.Before; f++) Frame(c, f, buf, ref p, ref q);
            byte[] st = c.SaveState();
            c.LoadState(st);
            const int n = 20;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < n; i++) st = c.SaveState();
            double save = sw.Elapsed.TotalMilliseconds / n;
            sw.Restart();
            for (int i = 0; i < n; i++) c.LoadState(st);
            double load = sw.Elapsed.TotalMilliseconds / n;
            var raw = new MemoryStream();
            object o = c.Object;
            var ic = o.GetType().GetInterfaces().First(i => i.FullName == "NesCore.Systems.IConsoleCore");
            ic.GetMethod("SaveStateRaw")!.Invoke(o, [raw]);
            return $"{st.Length} bytes, save {save:F2} ms, load {load:F2} ms (raw snapshot {raw.Length} bytes)";
        }
        finally { c.Dispose(); }
    }

    /// <summary>The committed states of earlier builds (fixtures/States/cores/&lt;build&gt;-&lt;scenario&gt;.ss, made with --earlier --write):
    /// each loads with the values that build had right after loading it, and runs on the frames that build ran (or, where that
    /// build ran the content differently from power on, marked "values" in the .txt, runs on).</summary>
    static void CoreFixtures(string fixtures)
    {
        string dir = Path.Combine(fixtures, "cores");
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.ss") : [];
        Check("PC Engine / C64 fixtures found", files.Length > 0, dir);
        string work = Path.Combine(Path.GetTempPath(), "brstatecores-" + Environment.ProcessId);
        try
        {
            var scenarios = CoreScenarios(work, null).ToDictionary(s => s.Name);
            var here = ThisBuild();
            foreach (var f in files.Order(StringComparer.Ordinal))
            {
                string stem = Path.GetFileNameWithoutExtension(f);
                int dash = stem.IndexOf('-', StringComparison.Ordinal);
                if (dash < 0 || !scenarios.TryGetValue(stem[(dash + 1)..], out var s)) { Check("fixture " + stem + ": a known scenario", false); continue; }
                string text = File.ReadAllText(Path.ChangeExtension(f, ".txt"));
                var want = Outcome.Parse(text);
                // "values": that build ran the content differently from power on than this one, so only the values at the load are compared
                bool valuesOnly = text.Contains("values", StringComparison.Ordinal);
                string? err = null;
                Outcome now = default;
                try { now = RunFrom(s, here, File.ReadAllBytes(f)); }
                catch (TargetInvocationException e) when (e.InnerException is InvalidDataException d) { err = d.Message; }
                if (valuesOnly)
                    Check($"{s.Name}: the state of build {stem[..dash]} loads with every value that build had, and runs on", err == null && now.Loaded == want.Loaded,
                        $"({err ?? now.ToString()}, that build {want})");
                else
                    Check($"{s.Name}: the state of build {stem[..dash]} loads and runs on the same frames as that build", err == null && now == want,
                        $"({err ?? now.ToString()}, that build {want})");
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>The PC Engine, C64 and (with a BIOS) PlayStation named format on this build: a state runs on identically, a state of
    /// a later build with a field this one lacks loads (the field skipped) and gives the field it lacks its power-on value, a state of
    /// a later format version, a cut body and a version 1 state of a build whose layout is not kept are refused, the console
    /// unchanged.</summary>
    static void CoreNamedStates()
    {
        string work = Path.Combine(Path.GetTempPath(), "brstatecores-" + Environment.ProcessId);
        try
        {
            var here = ThisBuild();
            foreach (var s in CoreScenarios(work, null))
            {
                if (s.Name is not ("pce" or "sgx" or "pcecd" or "c64-disk" or "n64" or "saturn")) continue;
                var a = new Core(s.Make(here));
                var buf = new float[16384];
                uint p = 0, q = 0;
                for (int f = 0; f < s.Before; f++) Frame(a, f, buf, ref p, ref q);
                var st = a.SaveState();
                var x = RunFrom(s, here, st);
                // the same state again: a fresh console has no earlier load to differ from
                var y = RunFrom(s, here, st);
                Check($"{s.Name}: a state of this build runs on identically", x == y && BitConverter.ToInt32(st, 4) == 2, $"({x}, {st.Length} bytes)");

                var b = new Core(s.Make(here));
                for (int f = 0; f < 5; f++) b.RunFrame();
                var before = b.SaveState();
                void Refused(string what, byte[] bad, string says)
                {
                    string? err = null;
                    try { b.LoadState(bad); } catch (TargetInvocationException e) when (e.InnerException is InvalidDataException d) { err = d.Message; }
                    Check($"{s.Name}: {what} is refused, the game unchanged", err != null && err.Contains(says, StringComparison.Ordinal)
                        && b.SaveState().AsSpan().SequenceEqual(before), $"({err ?? "loaded"})");
                }
                var newer = (byte[])st.Clone(); newer[4] = 3;
                Refused("a state of a later format version", newer, "newer version");
                Refused("a cut state", CoreEdit(st, body => body[..^7]), "corrupt");
                var v1 = (byte[])st.Clone(); v1[4] = 1;
                Refused("a version 1 state of a build whose layout is not kept", v1, "incompatible");

                // a later build that renamed a field: the field is unknown here (skipped) and this build's field gets its power-on value
                bool c64 = s.Name.StartsWith("c64", StringComparison.Ordinal), n64 = s.Name == "n64", sat = s.Name == "saturn";
                string field = c64 ? "_todDivider" : n64 ? "_branch" : sat ? "_doneAt" : "_timerReload";
                string? rerr = null;
                var renamed = CoreEdit(st, body => SnesRename(body, field, field[..^1] + "Z"));
                var c = new Core(s.Make(here));
                object owner = c64 ? ((CommodoreCore.C64)c.Object).Cia1 : n64 ? ((N64Core.Nintendo64)c.Object).Machine.Cpu
                    : sat ? ((SaturnCore.Saturn)c.Object).Machine.Smpc : c.Object;
                var fi = owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!;
                fi.SetValue(owner, Convert.ChangeType(77, fi.FieldType, System.Globalization.CultureInfo.InvariantCulture)); // to be set back to its power-on value by the load
                try { c.LoadState(renamed); } catch (TargetInvocationException e) when (e.InnerException is InvalidDataException d) { rerr = d.Message; }
                var whole = new Core(s.Make(here));
                whole.LoadState(st);
                long left = Convert.ToInt64(fi.GetValue(owner), System.Globalization.CultureInfo.InvariantCulture);
                Check($"{s.Name}: a state with a field this build does not have loads, the rest with its values, the field it lacks at power on",
                    rerr == null && left == 0 && SameRam(c.Object, whole.Object), $"({rerr ?? "loaded"}: {field} {left})");
                a.Dispose(); b.Dispose(); c.Dispose(); whole.Dispose();
            }
            CbmGrownBuffer();
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>A buffer whose length is part of the state ([StateSized]) keeps the state's length when the layout differs: a C64
    /// program writes a file for ever, so the file's buffer in the built-in firmware grows; a state saved late, of another layout
    /// (a field renamed), loads into a machine saved early, whose buffer is shorter, with the long buffer, and both run on alike.</summary>
    static void CbmGrownBuffer()
    {
        var d64 = DiskWith("STATEWRITE", WriterPrg());
        CommodoreCore.C64 Make() => (CommodoreCore.C64)C64With(ThisBuild(), "statewrite.d64", d64);
        var firmware = typeof(CommodoreCore.CbmMachine).GetField("BuiltIn", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var data = typeof(CommodoreCore.CbmFirmware).GetField("_writeData", BindingFlags.Instance | BindingFlags.NonPublic)!;
        int Buffer(CommodoreCore.C64 m) => ((byte[])data.GetValue(firmware.GetValue(m))!).Length;
        var a = Make();
        for (int f = 0; f < 900; f++) a.RunFrame();
        var st = CoreEdit(a.SaveState(), body => SnesRename(body, "_todDivider", "_todDivideZ"));
        var c = Make();
        for (int f = 0; f < 330; f++) c.RunFrame();
        int early = Buffer(c);
        string? err = null;
        try { c.LoadState(st); } catch (InvalidDataException e) { err = e.Message; }
        int loaded = Buffer(c);
        string? run = null;
        try { for (int f = 0; f < 300; f++) { a.RunFrame(); c.RunFrame(); } }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException) { run = e.GetType().Name; }
        Check("C64: a file buffer keeps the state's length from a state of another layout, and runs on alike",
            err == null && run == null && loaded > early && a.Ram.AsSpan().SequenceEqual(c.Ram) && Buffer(a) == Buffer(c) && Buffer(a) > loaded,
            $"({err ?? run ?? "loaded"}: buffer {early} before the load, {loaded} after, then {Buffer(a)} / {Buffer(c)})");
    }

    /// <summary>The work RAM of two consoles of the same system is the same.</summary>
    static bool SameRam(object x, object y)
    {
        byte[] Ram(object o) => o switch
        {
            PceCore.Pce p => Enumerable.Range(0, p.SuperGrafx ? 0x8000 : 0x2000).Select(i => p.Peek(0x1F0000 + i)).ToArray(),
            CommodoreCore.CbmMachine m => m.Ram,
            N64Core.Nintendo64 n => n.Machine.Rdram,
            SaturnCore.Saturn sat => sat.Machine.HighWram,
            _ => throw new ArgumentException(o.GetType().Name),
        };
        return Ram(x).AsSpan().SequenceEqual(Ram(y));
    }

    /// <summary>Unpacks a PC Engine / PlayStation / Commodore state (its header, then a Brotli body), changes its body and packs it again.</summary>
    static byte[] CoreEdit(byte[] state, Func<byte[], byte[]> change)
    {
        uint magic = BitConverter.ToUInt32(state, 0);
        int head = magic is 0x58535350 or 0x54415353 ? 20 : magic == 0x34364E42 ? 16 : 24; // the PlayStation's and the Saturn's ("SSAT"), the Nintendo 64's ("BN64"), the others'
        var z = new MemoryStream();
        using (var br = new System.IO.Compression.BrotliStream(new MemoryStream(state, head, state.Length - head), System.IO.Compression.CompressionMode.Decompress)) br.CopyTo(z);
        var body = change(z.ToArray());
        var o = new MemoryStream();
        o.Write(state, 0, head);
        using (var br = new System.IO.Compression.BrotliStream(o, System.IO.Compression.CompressionLevel.Fastest, true)) br.Write(body);
        return o.ToArray();
    }
}
