using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using BeamRacer.Sdk;
using NesCore;
using NesCore.Achievements;
using NesCore.Display;
using NesCore.Library;
using NesCore.NetplayContent;
using NesCore.Systems;
using NesEmu;

[assembly: BeamRacerPlugin(typeof(ThrowingPlugin))] // NesTest.dll copied into a plugins folder is the "throws while starting" fixture

/// <summary>A plugin whose start-up throws: plugintest copies NesTest.dll into a plugins folder to check that the app records it
/// as failed and carries on.</summary>
sealed class ThrowingPlugin : IPlugin
{
    public PluginInfo Info { get; } = new("Throwing test plugin", "0.0.1", "plugintest");
    public IReadOnlyList<IPlatform> Initialize(IPluginHost host) => throw new InvalidOperationException("this plugin always fails to start");
}

/// <summary>
/// plugintest: the platform plugin contract end to end with the sample plugin (samples/SamplePlatform, built here unless
/// <c>--no-build</c>): discovery and the trust decisions, a plugin built against a newer SDK refused with a clear message, a plugin
/// that throws while starting and a core that throws while running isolated, then the Glimmer platform through the registry:
/// probe (also inside a zip), library folder and scan, load, frames, states, determinism and the shared coretest checks (rewind,
/// run-ahead, rollback netplay, movies), settings schema round trip, input layout and controller drawing, its own frame, BIOS
/// choice, netplay and movie ids. Exit code 1 on any failure.
/// </summary>
static partial class CoreTest
{
    public static int RunPlugins(string[] args)
    {
        string root = Directory.GetCurrentDirectory();
        string sampleDir = Path.Combine(root, "samples", "SamplePlatform");
        string dll = Path.Combine(sampleDir, "bin", "Release", "net11.0", "Glimmer.dll");
        if (!args.Contains("--no-build") && !BuildSample(sampleDir)) { Console.WriteLine("FAIL  could not build samples/SamplePlatform"); return 1; }
        if (!File.Exists(dll)) { Console.WriteLine("FAIL  missing " + dll); return 1; }
        string temp = Path.Combine(Path.GetTempPath(), "beamracer-plugintest-" + Environment.ProcessId);
        try
        {
            Directory.CreateDirectory(temp);
            Platforms.ResetPlugins();
            var glimmer = LoaderChecks(dll, temp);
            if (glimmer == null) { Console.WriteLine("FAIL  the sample platform was not registered: the rest cannot run"); return 1; }
            byte[] rom = File.ReadAllBytes(Path.Combine(sampleDir, "roms", "starcatch.glim"));
            ContentChecks(glimmer, rom, temp);
            CoreChecks(glimmer, rom);
            SettingsChecks(glimmer, temp);
            InputAndDisplayChecks(glimmer);
            IdChecks(glimmer, rom);
            FaultChecks(rom);
        }
        finally
        {
            Platforms.ResetPlugins();
            try { Directory.Delete(temp, true); }
            catch (IOException) { } // a load context may still hold a copied DLL until the process ends
            catch (UnauthorizedAccessException) { }
        }
        Console.WriteLine(_fail == 0 ? "plugintest: all passed" : $"plugintest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static bool BuildSample(string dir)
    {
        var psi = new ProcessStartInfo("dotnet", $"build \"{dir}\" -c Release -nodeReuse:false -m:1 -v:q -nologo") { UseShellExecute = false, RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (InvalidOperationException) { } // it ended already
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) Console.WriteLine(output);
        return p.ExitCode == 0;
    }

    sealed class MemoryTrust : PluginLoader.ITrustStore
    {
        public Dictionary<string, (string Sha, bool Ok)> Decisions { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Off { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool IsDisabled(string path) => Off.Contains(path);
        public bool? Decision(string path, string sha256) => Decisions.TryGetValue(path, out var d) && d.Sha == sha256 ? d.Ok : null;
        public void Remember(string path, string sha256, bool allowed) => Decisions[path] = (sha256, allowed);
    }

    /// <summary>Discovery, the trust decisions, version refusal and a plugin that throws while starting. Returns the registered
    /// Glimmer platform.</summary>
    static PlatformEntry? LoaderChecks(string sampleDll, string temp)
    {
        string app = Path.Combine(temp, "app");
        string plugins = Path.Combine(app, "plugins");
        Directory.CreateDirectory(Path.Combine(plugins, "Glimmer"));
        string glimmerDll = Path.Combine(plugins, "Glimmer", "Glimmer.dll");
        File.Copy(sampleDll, glimmerDll, true);
        File.WriteAllBytes(Path.Combine(app, "NotAnAssembly.dll"), [1, 2, 3, 4]); // a DLL beside the exe that is no plugin: ignored

        // a plugin built against SDK 1.9 (newer than this app's 1.1): the sample with its BeamRacer.Sdk reference patched
        string newer = Path.Combine(plugins, "GlimmerNewer.dll");
        File.WriteAllBytes(newer, WithSdkReference(File.ReadAllBytes(sampleDll), 1, 9));
        // a plugin built against SDK 2.0: another major version
        string major = Path.Combine(plugins, "GlimmerMajor.dll");
        File.WriteAllBytes(major, WithSdkReference(File.ReadAllBytes(sampleDll), 2, 0));
        // a plugin that throws while it starts (this test assembly carries [assembly: BeamRacerPlugin(typeof(ThrowingPlugin))])
        string throwing = Path.Combine(plugins, "Throwing", "NesTest.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(throwing)!);
        File.Copy(typeof(ThrowingPlugin).Assembly.Location, throwing, true);

        var found = PluginLoader.Discover(app);
        var g = found.FirstOrDefault(r => r.Path == Path.GetFullPath(glimmerDll));
        Check(found.Count == 4 && g != null && g.Name == "Glimmer sample platform" && g.Version == "1.0.0" && g.Author == "BeamRacer contributors"
            && g.SdkVersion == new Version(SdkVersion.Major, SdkVersion.Minor, 0, 0) && g.Sha256.Length == 64,
            $"discovery: {found.Count} plugin DLLs found (beside the exe and in plugins\\, plugins\\Name\\), name / version / author / SDK / SHA-256 read without loading");

        // the user has not decided yet and is not asked (a test run): nothing loads
        var trust = new MemoryTrust();
        var recs = PluginLoader.LoadAll(app, trust, _ => null, temp);
        Check(recs.All(r => r.State is PluginState.NotApproved or PluginState.Incompatible) && Platforms.Plugins.Count == 0,
            "trust: a plugin the user has not allowed is not loaded");
        // refused: remembered, not asked again
        int asked = 0;
        PluginLoader.LoadAll(app, trust, _ => { asked++; return false; }, temp);
        PluginLoader.LoadAll(app, trust, _ => { asked++; return true; }, temp);
        Check(asked == 2 && Platforms.Plugins.Count == 0, "trust: a refusal is remembered (asked once per plugin, never loaded)");
        // switched off in Help > Plugins
        trust = new MemoryTrust();
        trust.Off.Add(Path.GetFullPath(glimmerDll));
        recs = PluginLoader.LoadAll(app, trust, _ => true, temp);
        Check(recs.First(r => r.Path == Path.GetFullPath(glimmerDll)).State == PluginState.Disabled && Platforms.Plugins.Count == 0,
            "a plugin switched off is not loaded");

        // allowed: loaded; the incompatible ones refused with a message saying why; the throwing one recorded as failed
        trust = new MemoryTrust();
        recs = PluginLoader.LoadAll(app, trust, _ => true, temp);
        var rg = recs.First(r => r.Path == Path.GetFullPath(glimmerDll));
        var rn = recs.First(r => r.Path == Path.GetFullPath(newer));
        var rm = recs.First(r => r.Path == Path.GetFullPath(major));
        var rt = recs.First(r => r.Path == Path.GetFullPath(throwing));
        Check(rg.State == PluginState.Loaded && rg.Platforms.Count == 1 && rg.Platforms[0].Id == "sample.glimmer", $"the sample loads: {rg.State} {rg.Reason}");
        Check(rn.State == PluginState.Incompatible && rn.Reason.Contains("1.9", StringComparison.Ordinal) && rn.Reason.Contains("update BeamRacer", StringComparison.OrdinalIgnoreCase),
            $"a plugin for a newer SDK minor is refused: \"{rn.Reason}\"");
        Check(rm.State == PluginState.Incompatible && rm.Reason.Contains("2.0", StringComparison.Ordinal),
            $"a plugin for another SDK major is refused: \"{rm.Reason}\"");
        Check(rt.State == PluginState.Failed && rt.Reason.Contains("always fails", StringComparison.Ordinal) && Platforms.Plugins.Count == 1,
            $"a plugin that throws while starting is isolated: \"{rt.Reason}\"");
        // the bytes changed: asked again
        trust.Decisions[Path.GetFullPath(glimmerDll)] = ("0000", true);
        Check(trust.Decision(Path.GetFullPath(glimmerDll), rg.Sha256) == null, "a changed file counts as new (asked again)");
        Check(SdkVersion.IsCompatible(new Version(1, 0)) && SdkVersion.IsCompatible(new Version(1, 1)) && !SdkVersion.IsCompatible(new Version(1, 2)) && !SdkVersion.IsCompatible(new Version(0, 9)),
            "SDK rule: same major, minor no newer than the app's");
        // a second registration of the same id is refused
        bool refused = false;
        try { Platforms.Register(rg.Platforms[0].Platform!, null, "again"); }
        catch (ArgumentException) { refused = true; }
        Check(refused && Platforms.Plugins.Count == 1, "a platform id can only be registered once");
        return Platforms.Find("sample.glimmer");
    }

    /// <summary>The DLL with its BeamRacer.Sdk reference set to another version (a plugin built against another SDK).</summary>
    static byte[] WithSdkReference(byte[] dll, ushort major, ushort minor)
    {
        var copy = (byte[])dll.Clone();
        using var pe = new PEReader(new MemoryStream(dll, false));
        var md = pe.GetMetadataReader();
        int table = md.GetTableMetadataOffset(TableIndex.AssemblyRef), rowSize = md.GetTableRowSize(TableIndex.AssemblyRef);
        int row = 0;
        foreach (var h in md.AssemblyReferences)
        {
            if (md.GetString(md.GetAssemblyReference(h).Name) == "BeamRacer.Sdk")
            {
                int at = pe.PEHeaders.MetadataStartOffset + table + row * rowSize;
                BitConverter.TryWriteBytes(copy.AsSpan(at), major);
                BitConverter.TryWriteBytes(copy.AsSpan(at + 2), minor);
            }
            row++;
        }
        return copy;
    }

    /// <summary>Files: probes by content and by name, inside a zip, the library's folder and scan.</summary>
    static void ContentChecks(PlatformEntry g, byte[] rom, string temp)
    {
        var sys = g.System;
        Check(Platforms.IsPlugin(sys) && (int)sys >= Platforms.FirstPluginValue && ConsoleSystems.Name(sys) == "Glimmer" && Platforms.IdOf(sys) == "sample.glimmer",
            $"registry: Glimmer is system value {(int)sys}, id {Platforms.IdOf(sys)}");
        Check(RomFiles.Detect(rom, "starcatch.glim") == sys && RomFiles.Detect(rom, "renamed.bin") == sys && RomFiles.SystemOfName("x.glim") == sys,
            "probe: by content (also under another extension) and by the .glim extension");
        Check(RomFiles.Detect("#!glimmerish"u8.ToArray()[..4], "x.nes") == ConsoleSystem.Nes, "probe: other files stay the built-in consoles'");
        string lib = Path.Combine(temp, "library");
        string folder = Path.Combine(lib, "Glimmer");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "Star Catch.glim"), rom);
        string zip = Path.Combine(lib, "Star Catch (zip).zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var s = z.CreateEntry("starcatch.glim").Open();
            s.Write(rom);
        }
        using (var zs = File.OpenRead(zip)) Check(RomFiles.DetectZip(zs) == sys, "probe: a zip holding a Glimmer cartridge");
        Check(RomProbe.OfFile(zip).System == sys && RomProbe.OfFile(Path.Combine(folder, "Star Catch.glim")).System == sys, "library probe: the file and the zip");
        Check(RomIndex.IsRom("a.glim") && RomIndex.FolderHint("Glimmer").System == sys, "library: .glim files listed, the \"Glimmer\" folder is Glimmer's");
        var index = RomIndex.Scan(lib);
        Check(index.Entries.Count(e => e.System == sys) == 2 && index.Entries.All(e => e.SystemLabel == "Glimmer"), $"library scan lists both as Glimmer ({index.Entries.Count} entries)");
        Check(Platforms.Signature.Contains("sample.glimmer@1.0.0", StringComparison.Ordinal), "scan cache: keyed by the plugin set (" + Platforms.Signature + ")");
        Check(AchievementSession.GameHash(rom, sys) == Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(rom)),
            "achievements: a plugin's game hash is the file's MD5");
    }

    static PluginConsoleCore MakeGlimmer(PlatformEntry g, byte[] rom, ISettingsView? settings = null)
    {
        var c = new PluginConsoleCore(g) { SampleRate = 48000 };
        c.Load(rom, "starcatch.glim", settings ?? PluginSettings.Defaults(g), null, 48000);
        return c;
    }

    /// <summary>The core through the adapter: picture, sound, states, battery, memory, and the shared coretest checks.</summary>
    static void CoreChecks(PlatformEntry g, byte[] rom)
    {
        string sys = "Glimmer";
        var c = MakeGlimmer(g, rom);
        var audio = new float[8192];
        int samples = 0;
        for (int k = 0; k < 240; k++)
        {
            c.ApplyInput(GbScript(k));
            c.RunFrame();
            samples += c.ReadSamples(audio);
        }
        Check(c.IsLoaded && c.System == g.System && c.FrameWidth == 160 && c.FrameHeight == 144 && c.AudioChannels == 2 && Math.Abs(c.FrameRate - 60) < 1e-9,
            $"{sys}: loaded, 160x144, stereo, 60 fps");
        Check(samples > 240 * 48000 / 60 * 2 * 9 / 10 && samples < 240 * 48000 / 60 * 2 * 11 / 10, $"{sys}: {samples} stereo samples in 240 frames at 48 kHz (resampled from 32 kHz)");
        Check(c.FrameBuffer.Take(160 * 144).Distinct().Count() >= 3, $"{sys}: the picture has the playfield, the tray and the star");
        var st = c.SaveState();
        uint h = c.StateHash();
        for (int k = 0; k < 30; k++) { c.ApplyInput(GbScript(k)); c.RunFrame(); }
        c.LoadState(st);
        Check(c.StateHash() == h, $"{sys}: state file round trip");
        bool refused = false;
        var other = MakeGlimmer(g, [.. rom, .. "\n; another game\n"u8.ToArray()]);
        try { other.LoadState(st); }
        catch (InvalidDataException) { refused = true; }
        Check(refused, $"{sys}: a state of another game is refused");
        var bad = (byte[])st.Clone(); bad[^5] ^= 0x55;
        refused = false;
        try { c.LoadState(bad); }
        catch (InvalidDataException) { refused = true; }
        Check(refused && c.StateHash() == h, $"{sys}: a damaged state is refused and changes nothing");
        Check(c.HasBattery && c.GetBatteryRam() is { Length: 64 } && c.Memory.Any(m => m.Kind == MemoryKind.Achievements) && c.Memory.Any(m => m.Searchable),
            $"{sys}: battery RAM, RAM search and achievement memory");
        bool sizeRefused = false;
        try { CartridgeSaves.CheckImport(c, 100); }
        catch (InvalidDataException) { sizeRefused = true; }
        Check(sizeRefused, $"{sys}: a save file of the wrong size is refused");

        Func<IConsoleCore?> make = () => MakeGlimmer(g, rom);
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
    }

    static void SettingsChecks(PlatformEntry g, string temp)
    {
        var keys = g.Settings.Items.Select(d => d.Key).ToList();
        Check(keys.Contains(PluginSettings.BiosMode) && keys.Contains(PluginSettings.BiosFile) && keys.Contains("palette") && keys.Contains("volume"),
            "settings: the plugin's schema plus the app's BIOS settings (" + string.Join(", ", keys) + ")");
        var s = new PluginSettings();
        s.Set(g, "volume", "250");
        s.Set(g, "palette", "nonsense");
        s.Set(g, "backdrop", "#abcdef");
        s.Set(g, "volume", "40", "Star Catch");
        string json = JsonSerializer.Serialize(s);
        var back = JsonSerializer.Deserialize<PluginSettings>(json)!;
        Check(back.Get(g, "volume") == "100" && back.Get(g, "palette") == "classic" && back.Get(g, "backdrop") == "#ABCDEF"
            && back.Get(g, "volume", "Star Catch") == "40" && back.Get(g, "volume", "Another") == "100" && back.Get(g, "ghosting") == "false",
            "settings: values kept in range, per-game values, JSON round trip");
        bool perGameRefused = false;
        try { s.Set(g, "ghosting", "true", "Star Catch"); }
        catch (ArgumentException) { perGameRefused = true; }
        Check(perGameRefused, "settings: a setting not marked per-game cannot be stored per game");
        // the BIOS: built-in by default, the user's file when chosen, a clear message when "original only" finds none
        Check(PluginBios.For(g, PluginSettings.Defaults(g), null, temp) == null, "BIOS: none needed (the built-in replacement)");
        var bios = new byte[64]; "GLIMBIOS"u8.CopyTo(bios);
        for (int i = 16; i < 64; i++) bios[i] = (byte)(i * 5);
        string biosPath = Path.Combine(temp, "glimmer.bin");
        File.WriteAllBytes(biosPath, bios);
        s.Set(g, PluginSettings.BiosMode, "auto");
        Check(PluginBios.For(g, s.View(g), null, temp) is { Length: 64 }, "BIOS: auto finds glimmer.bin in the BIOS folder");
        s.Set(g, PluginSettings.BiosMode, "original");
        bool missing = false;
        try { PluginBios.For(g, s.View(g), null, Path.Combine(temp, "nowhere")); }
        catch (InvalidDataException e) { missing = e.Message.Contains("glimmer.bin", StringComparison.Ordinal); }
        Check(missing, "BIOS: \"original only\" without the file says which file it needs");
    }

    static void InputAndDisplayChecks(PlatformEntry g)
    {
        Check(g.Layout is { Ports.Count: 1 } l && l.Ports[0].Buttons.Count == 8 && l.FlagsOffset == 11, "input: one pad of eight buttons, flags at byte 11");
        int std = Platforms.StandardBit(StandardButton.Up) | Platforms.StandardBit(StandardButton.A) | Platforms.StandardBit(StandardButton.Start);
        Check(g.PortBitsFromStandard(0, std) == (1u | 16u | 64u) && !g.FourFaceButtons, "input: standard buttons map onto Glimmer's bits by role");
        Check(InputDisplayShape.For(g.System) is { } shape && shape.Slots.Count == 8, "input display / controller setup: the plugin's drawing");
        var o = new DisplayOptions { Filter = FilterMode.Crt };
        var ro = o.ForSystem(g.System, 160, 144);
        Check(ro.SourceWidth == 160 && ro.SourceHeight == 144 && ro.Filter != FilterMode.Crt && SystemFrames.IsHandheldSystem(g.System),
            $"display: 160x144, no CRT filter on an LCD platform ({ro.Filter}), a handheld");
        Check(SystemFrames.For(new DisplayOptions { HandheldFrame = HandheldFrameChoice.Auto }, g.System) == TvFrameStyle.PlatformFrame,
            "frame: Auto gives the platform's own frame");
        var fo = ro.Clone(); fo.System = g.System;
        var layout = TvFrame.Layout(TvFrameStyle.PlatformFrame, fo, 800, 900);
        var px = new uint[800 * 900];
        TvFrame.Render(TvFrameStyle.PlatformFrame, layout, px, 800, 900);
        var p = layout.Picture;
        Check(layout.Valid && p.W > 300 && px.Count(v => v != 0) > 100000 && px[(p.Y + p.H / 2) * 800 + p.X + p.W / 2] == 0,
            $"frame: the plugin paints its case ({p.W}x{p.H} picture), the picture stays clear");
    }

    static void IdChecks(PlatformEntry g, byte[] rom)
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) { Platforms.WriteSystem(w, ConsoleSystem.MegaDrive); Platforms.WriteSystem(w, g.System); }
        ms.Position = 0;
        using (var r = new BinaryReader(ms))
        {
            var a = Platforms.ReadSystem(r, out var ida);
            var b = Platforms.ReadSystem(r, out var idb);
            Check(a == ConsoleSystem.MegaDrive && ida == null && b == g.System && idb == "sample.glimmer", "netplay / files: system ids round trip (built-in by value, plugin by id)");
        }
        var offer = new NetplayGameOffer { System = g.System, FileName = "starcatch.glim", ContentSize = rom.Length, ImageSize = rom.Length };
        var buf = new MemoryStream();
        using (var w = new BinaryWriter(buf, System.Text.Encoding.UTF8, true)) offer.Write(w);
        buf.Position = 0;
        NetplayGameOffer back;
        using (var r = new BinaryReader(buf, System.Text.Encoding.UTF8, true)) back = NetplayGameOffer.Read(r);
        Check(back.System == g.System && back.PlatformId == "sample.glimmer" && !NetplayGameOffer.Unsupported(back.System), "netplay: the game announcement names the plugin platform");
        Check(NetplayGameOffer.MaxRomBytes(g.System) == 256 * 1024 && NetplaySession.ProtocolVersion >= 15, "netplay: the plugin's size limit, protocol 15 or later");
        var movie = new Movie { System = g.System, RomCrc = 1 };
        byte[] movieBytes = movie.ToBytes();
        var m2 = Movie.FromBytes(movieBytes);
        Check(m2.System == g.System && m2.PlatformId == "sample.glimmer", "movies: the platform is stored by id");
        // the same files where the plugin is not installed: named, refused
        Platforms.ResetPlugins();
        var gone = Movie.FromBytes(movieBytes);
        buf.Position = 0;
        using (var r = new BinaryReader(buf, System.Text.Encoding.UTF8, true)) back = NetplayGameOffer.Read(r);
        Check((byte)gone.System == Platforms.WireExternal && gone.PlatformId == "sample.glimmer" && NetplayGameOffer.Unsupported(back.System)
            && Platforms.NameOf(gone.System, gone.PlatformId).Contains("sample.glimmer", StringComparison.Ordinal),
            $"without the plugin: movie and netplay name it (\"{Platforms.NameOf(gone.System, gone.PlatformId)}\") and refuse it");
        Platforms.Register(g.Platform!, g.Plugin, g.Source); // back for the checks after this
    }

    /// <summary>A platform whose core throws: load errors become messages, a throw while running stops the game.</summary>
    static void FaultChecks(byte[] rom)
    {
        var entry = Platforms.Register(new FaultyPlatform(), new PluginInfo("Faulty", "1.0", "plugintest"), "test");
        var c = new PluginConsoleCore(entry) { SampleRate = 48000 };
        bool loadRefused = false;
        try { c.Load("not a game"u8.ToArray(), "x.fault", PluginSettings.Defaults(entry), null, 48000); }
        catch (InvalidDataException e) { loadRefused = e.Message.Contains("not a fault game", StringComparison.Ordinal); }
        Check(loadRefused && !c.IsLoaded, "a game the core refuses: a message, nothing loaded");
        c.Load(rom, "x.fault", PluginSettings.Defaults(entry), null, 48000);
        bool stopped = false;
        try { for (int k = 0; k < 20; k++) c.RunFrame(); }
        catch (PluginFaultException e) { stopped = e.Message.Contains("Faulty", StringComparison.Ordinal) && e.Message.Contains("boom", StringComparison.Ordinal); }
        Check(stopped && c.Faulted && !c.IsLoaded, "a core that throws while running: stopped with a message naming the platform");
        bool still = true; // the core is not called: the fault is repeated
        try { c.RunFrame(); }
        catch (PluginFaultException) { still = false; }
        Check(!still, "a faulted core is never run again");
    }

    sealed class FaultyPlatform : IPlatform
    {
        public PlatformInfo Info { get; } = new()
        {
            Id = "test.faulty", Name = "Faulty", Extensions = [".fault"],
            Input = new InputLayoutSpec([new PortSpec("Pad", 0, 1, [new ButtonSpec("A", StandardButton.A)])]),
        };
        public ProbeResult Probe(ReadOnlySpan<byte> head, string fileName, long fileSize) => ProbeResult.No;
        public IPlatformCore CreateCore() => new FaultyCore();
    }

    sealed class FaultyCore : IPlatformCore
    {
        readonly uint[] _video = new uint[64 * 64];
        int _frames;
        public void Load(LoadRequest request)
        {
            if (!request.Image.AsSpan().StartsWith("#!"u8)) throw new PlatformContentException("not a fault game");
        }
        public double FrameRate => 60;
        public string RegionName => "";
        public int VideoWidth => 64;
        public int VideoHeight => 64;
        public uint[] VideoBuffer => _video;
        public int AudioSampleRate => 48000;
        public int AudioChannels => 1;
        public int ReadAudio(Span<float> dest) => 0;
        public void SetInput(ReadOnlySpan<byte> frame) { }
        public bool LagFrame => false;
        public void RunFrame() { if (++_frames == 10) throw new InvalidOperationException("boom"); }
        public void Reset() { }
        public void PowerOn() => _frames = 0;
        public int StateVersion => 1;
        public void SaveState(Stream output) => output.WriteByte((byte)_frames);
        public void LoadState(ReadOnlySpan<byte> data, int version) => _frames = data[0];
        public byte[]? SaveRam => null;
        public IReadOnlyList<MemoryRegion> Memory => [];
        public void Dispose() { }
    }
}
