using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using NesCore;
using NesCore.Scripting;
using NesCore.Systems;
using NesEmu;

/// <summary>
/// layerview [--roms &lt;ROM-set root&gt;] [--games N, default 3] [--bookkeeping: the first part only]: the layer switches (<see cref="ILayerControl"/>, View > Layers).
///   - the view's own bookkeeping (bits, cut to a core's lists) and <see cref="LayerSettings"/> (per layer list, refusals);
///   - on the first games of every covered set (more, up to 8, until its first layer and its sprite layer have shown), at four
///     points of a run: each layer hidden, each layer alone, every layer hidden,
///     each option and each layer in front, four frames each from the same save state as a run with the console's picture. The
///     save state one frame later (some cores keep their last picture in the state) must be the same byte for byte (the view changes no emulated state: sprite 0 hit, collision
///     and overflow flags are in it), each set's first layer and its sprite layer must change the picture somewhere, every view
///     must change it somewhere, and a hidden layer may change only the pixels where that layer alone draws something (the other
///     layers stay as they were; at most 1% of the picture may differ from that rule, for a layer pixel of the backdrop's colour);
///   - the NES's sprite 0 hit comes at the same dots with the sprites or the background hidden;
///   - a core whose view went back to the default takes its normal path again (no edit flag left anywhere in it) and draws the
///     same pictures as one that never had a view;
///   - Lua's layers.* on the NES, and on a host: the switches are given to the core, refused and put back to the console's picture
///     in hardcore mode, while a movie records and in a netplay session, and come back after.
/// Sets kept as one zip (Commodore, MSX, Atari 8-bit) are read from NES_EXTRA_SETS unpacked, or their first games are taken from
/// the zip into the folder TEMP names.
/// </summary>
static class LayerViewTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _fail++;
    }

    /// <summary>The sets, by their folder (or zip) name on the ROM-set root.</summary>
    static readonly string[] Sets =
    [
        "Nintendo - Nintendo Entertainment System (Headered)", "Nintendo - Game Boy", "Nintendo - Game Boy Color",
        "Nintendo - Super Nintendo Entertainment System", "Nintendo - Game Boy Advance", "Nintendo - Virtual Boy",
        "Sega - Master System - Mark III", "Sega - Game Gear", "Sega - SG-1000", "Sega - Mega Drive - Genesis", "Sega - 32X",
        "NEC - PC Engine - TurboGrafx-16", "NEC - PC Engine SuperGrafx", "Atari - 2600", "Atari - 5200", "Atari - 7800",
        "Atari - 8-bit Family", "Commodore - Commodore 64", "Commodore - VIC-20", "Microsoft - MSX", "Microsoft - MSX2",
    ];

    /// <summary>Switches that turn an effect off rather than hide a drawn layer: left out of the "only its own pixels" rule.</summary>
    static readonly HashSet<string> Effects = new(StringComparer.Ordinal) { "colour math", "windows", "blending", "shadow / highlight" };

    public static int Run(string[] a)
    {
        if (a.Length > 2 && a[1] == "game") return GameTable(a[2], a.Length > 4 && a[3] == "--every" ? int.Parse(a[4], CultureInfo.InvariantCulture) : 150);
        string roms = Environment.GetEnvironmentVariable("NES_ROMSETS") ?? @"X:\Emulators\Roms";
        int games = 3;
        for (int i = 1; i < a.Length - 1; i++)
        {
            if (a[i] == "--roms") roms = a[++i];
            else if (a[i] == "--games") games = int.Parse(a[++i], CultureInfo.InvariantCulture);
        }
        CoreTest.AtariEntry(AtariCore.Atari2600Platform.Id);
        _fail = 0;

        Console.WriteLine("the view and the settings:");
        Bookkeeping();
        if (a.Contains("--bookkeeping")) // the fast part only (no games)
        {
            Console.WriteLine(_fail == 0 ? "layerview --bookkeeping: all passed" : $"layerview --bookkeeping: {_fail} FAILED");
            return _fail == 0 ? 0 : 1;
        }

        string tmp = Path.Combine(Path.GetTempPath(), "beamracer-layerview-" + Environment.ProcessId);
        try
        {
            Console.WriteLine("every covered set (hidden, alone, all hidden, options, in front):");
            foreach (var set in Sets) SetCheck(set, roms, tmp, games);
            Console.WriteLine("NES sprite 0 hit:");
            Sprite0(roms);
            Console.WriteLine("the default view is the normal path:");
            FastPath(roms);
            Console.WriteLine("Lua:");
            Lua();
            Console.WriteLine("on a host (locks):");
            HostLocks(tmp);
        }
        finally { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (IOException) { } }

        Console.WriteLine(_fail == 0 ? "layerview: all passed" : $"layerview: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ bookkeeping

    static void Bookkeeping()
    {
        var v = LayerView.Default.WithLayer(1, false).WithOption(0, true) with { OnTop = 2 };
        Check(v.Hides(1) && !v.Hides(0) && v.Has(0) && v.OnTop == 2 && !v.IsDefault, "a view hides, sets options and a layer in front");
        Check(v.WithLayer(1, true).WithOption(0, false) with { OnTop = -1 } == LayerView.Default, "undoing every change gives the default");
        var cut = (LayerView.Default with { Hidden = 0xFF, Options = 0xF, OnTop = 5 }).Within(3, 1, 0b011);
        Check(cut.Hidden == 7 && cut.Options == 1 && cut.OnTop == -1, "a view is cut to the core's layers, options and on-top layers");
        Check(LayerView.Default.OnTop == -1 && default(LayerView).IsDefault, "the default has no layer in front");

        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, SyntheticRomFile()));
        var s = new LayerSettings();
        s.BeforeFrames(nes, null);
        Check(s.SetLayer(nes, "SPRITES", false) == null && nes.LayerView.Hides(1), "a layer is hidden by name (case ignored), at once");
        Check(s.SetLayer(nes, "nope", false) is { } why && why.Contains("no layer", StringComparison.Ordinal), "an unknown layer is refused with the reason");
        Check(s.SetOnTop(nes, "BG") == null && nes.LayerView.OnTop == 0, "a layer is put in front by name");
        Check(s.SetOption(nes, "x", true) != null, "an option the core does not have is refused");
        s.BeforeFrames(nes, LayerSettings.LockReason(false, false, true));
        Check(nes.LayerView.IsDefault && s.Locked == "off in hardcore mode", "locked: the core draws the console's picture");
        Check(s.SetLayer(nes, "BG", false) == "off in hardcore mode" && nes.LayerView.IsDefault, "locked: a change is refused");
        s.BeforeFrames(nes, null);
        Check(nes.LayerView.Hides(1) && nes.LayerView.OnTop == 0, "unlocked: the choice comes back");
        Check(s.Reset(nes) == null && nes.LayerView.IsDefault && s.For(nes).IsDefault, "Reset all");
        Check(LayerSettings.LockReason(true, true, true) == "off in netplay" && LayerSettings.LockReason(false, true, true) == "off while a movie records or plays",
            "the lock reasons, netplay first");

        // the hotkeys (Input > Hotkeys: Layers: show / hide layer 1-8, Layers: reset all)
        Check(s.Toggle(nes, 1) == "Layers: sprites hidden" && nes.LayerView.Hides(1) && !nes.LayerView.Hides(0), "hotkey: layer 2 hidden, the others kept");
        Check(s.Toggle(nes, 1) == "Layers: sprites shown" && nes.LayerView.IsDefault, "hotkey again: layer 2 shown");
        Check(s.Toggle(nes, 2) == "Layers: no layer 3 on this system (it has 2)" && nes.LayerView.IsDefault, "hotkey for a layer the system does not have: refused, nothing changes");
        s.Toggle(nes, 0);
        s.BeforeFrames(nes, LayerSettings.LockReason(true, false, false));
        Check(s.Toggle(nes, 1) == "Layers: off in netplay" && s.ResetAll(nes) == "Layers: off in netplay" && s.For(nes).Hides(0) && !s.For(nes).Hides(1),
            "locked: the hotkeys are refused with the reason");
        s.BeforeFrames(nes, null);
        Check(s.ResetAll(nes) == "Layers: every layer shown, in the console's order" && nes.LayerView.IsDefault, "hotkey: reset all");
        Check(s.Toggle(null, 0) == "Layers: this system has no layer switches" && s.ResetAll(null) == "Layers: this system has no layer switches", "hotkeys with no layer control");
        var map = InputMap.Defaults();
        bool unbound = true, named = true;
        for (var h = Hotkey.ToggleLayer1; h <= Hotkey.ResetLayers; h++)
        {
            unbound &= map.HotkeyText(h).Length == 0;
            named &= InputMap.HotkeyName(h).StartsWith("Layers: ", StringComparison.Ordinal);
        }
        Check(unbound && named && InputMap.HotkeyName(Hotkey.ToggleLayer8) == "Layers: show / hide layer 8", "the layer hotkeys are named and unbound by default");
        Check(InputMap.HotkeyCount <= 128, $"every hotkey fits the controller hotkeys' 128-bit mask ({InputMap.HotkeyCount} hotkeys)");
        var bound = InputMap.Defaults();
        bound.Hotkeys[(int)Hotkey.ToggleLayer3, 0] = Bind.Parse("Ctrl+F3");
        var back = InputMap.FromSettings(bound.ToSettings());
        Check(back.HotkeyText(Hotkey.ToggleLayer3) == "Ctrl+F3" && back.HotkeyText(Hotkey.ToggleLayer2).Length == 0, "a layer hotkey is saved and read back");
    }

    static string? _synthetic;

    static string SyntheticRomFile()
    {
        if (_synthetic != null) return _synthetic;
        string dir = Path.Combine(Path.GetTempPath(), "beamracer-layerview-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        _synthetic = Path.Combine(dir, "synthetic.nes");
        File.WriteAllBytes(_synthetic, CheatTest.SyntheticRom());
        return _synthetic;
    }

    // ------------------------------------------------------------------ the sets

    const int MoreGames = 8;

    static void SetCheck(string set, string roms, string tmp, int games)
    {
        // at least `games` games, and more (up to MoreGames) while the first layer or the sprite layer has not changed the picture
        // yet: a set's first games may show a title without sprites at every sample
        var files = SetGames(set, roms, tmp, MoreGames + 6);
        if (files.Count == 0) { Console.WriteLine($"  skipped: {set} (not found)"); return; }
        int tried = 0, stateBad = 0, intactBad = 0;
        var changed = new Dictionary<string, int>(StringComparer.Ordinal);
        IReadOnlyList<string>? layers = null;
        var notes = new List<string>();
        string? sprite = null;
        bool Seen() => layers != null && changed.GetValueOrDefault("hide " + layers[0]) > 0 && (sprite == null || changed.GetValueOrDefault("hide " + sprite) > 0);
        foreach (var rom in files)
        {
            if (tried >= games && (Seen() || tried >= Math.Max(games, MoreGames))) break;
            IConsoleCore? core;
            try { core = LayerRig.Boot(rom); }
            catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException) { continue; }
            if (core == null || LayerSettings.Of(core) is not { } lc) continue;
            tried++;
            layers = lc.LayerSwitches;
            sprite = layers.Skip(1).FirstOrDefault(n => n is "sprites" or "OBJ" or "players" or "object worlds" or "character objects" or "VDC 1 sprites");
            var r = Game(core, lc, out var note);
            notes.Add(Path.GetFileNameWithoutExtension(rom) + note);
            stateBad += r.StateBad;
            intactBad += r.IntactBad;
            foreach (var (k, n) in r.Changed) changed[k] = changed.GetValueOrDefault(k) + n;
        }
        if (tried == 0 || layers == null) { Console.WriteLine($"  skipped: {set} (no game booted)"); return; }
        string Count(string k) => changed.GetValueOrDefault(k).ToString(CultureInfo.InvariantCulture);
        Console.WriteLine($"  {set}: {string.Join(", ", notes)}");
        Console.WriteLine($"    changed the picture (samples): {string.Join(", ", changed.Where(p => p.Key.StartsWith("hide ", StringComparison.Ordinal)).Select(p => p.Key[5..] + " " + p.Value))}");
        Check(stateBad == 0, $"{set}: every view leaves the save state as the console's ({stateBad} differ)");
        Check(intactBad == 0, $"{set}: a hidden layer changes only the pixels it draws ({intactBad} views over 1%)");
        Check(changed.GetValueOrDefault("hide " + layers[0]) > 0, $"{set}: hiding \"{layers[0]}\" changes the picture ({Count("hide " + layers[0])} samples)");
        if (sprite != null) Check(changed.GetValueOrDefault("hide " + sprite) > 0, $"{set}: hiding \"{sprite}\" changes the picture ({Count("hide " + sprite)} samples)");
        Check(changed.GetValueOrDefault("all hidden") > 0, $"{set}: hiding every layer changes the picture");
    }

    sealed record GameResult(int StateBad, int IntactBad, Dictionary<string, int> Changed);

    /// <summary>Runs one game and tries every view at four points (four frames each, from the same state as a default run).</summary>
    static GameResult Game(IConsoleCore core, ILayerControl lc, out string note)
    {
        int stateBad = 0, intactBad = 0;
        var changed = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = lc.LayerSwitches;
        var options = lc.PriorityOptions;
        uint all = names.Count >= 32 ? uint.MaxValue : (1u << names.Count) - 1;
        // "alone": every other drawn layer hidden (not the effects, not the layer's own priority groups or the layer they are
        // groups of); "none": every drawn layer hidden
        uint drawnLayers = 0;
        for (int i = 0; i < names.Count; i++) if (!Effects.Contains(names[i])) drawnLayers |= 1u << i;
        uint Alone(int i)
        {
            uint keep = 1u << i;
            for (int j = 0; j < names.Count; j++)
                if (names[i].StartsWith(names[j] + " (", StringComparison.Ordinal) || names[j].StartsWith(names[i] + " (", StringComparison.Ordinal)) keep |= 1u << j;
            return drawnLayers & ~keep;
        }
        var views = new List<(string Name, LayerView View, int Layer)>();
        for (int i = 0; i < names.Count; i++) views.Add(("hide " + names[i], LayerView.Default.WithLayer(i, false), i));
        for (int i = 0; i < names.Count; i++) views.Add(("alone " + names[i], LayerView.Default with { Hidden = Alone(i) }, -1));
        views.Add(("all hidden", LayerView.Default with { Hidden = all }, -1));
        for (int i = 0; i < options.Count; i++) views.Add(("option " + options[i], LayerView.Default.WithOption(i, true), -1));
        for (int i = 0; i < names.Count; i++) if ((lc.OnTopLayers >> i & 1) != 0) views.Add(("top " + names[i], LayerView.Default with { OnTop = i }, -1));
        int frame = 0;
        int n = core.FrameWidth * core.FrameHeight;
        for (int sample = 0; sample < 4; sample++)
        {
            for (int f = 0; f < 300; f++) Step(core, frame++);
            byte[] start = core.SaveState();
            var refPic = Run(core, lc, start, LayerView.Default, frame, out uint refState);
            var none = Run(core, lc, start, LayerView.Default with { Hidden = drawnLayers }, frame, out _);
            var alone = new uint[names.Count][];
            for (int i = 0; i < names.Count; i++) alone[i] = Run(core, lc, start, LayerView.Default with { Hidden = Alone(i) }, frame, out _);
            foreach (var (name, view, layer) in views)
            {
                var pic = Run(core, lc, start, view, frame, out uint st);
                if (st != refState) { stateBad++; Console.WriteLine($"    state differs with \"{name}\" at frame {frame}"); }
                int diff = 0, outside = 0;
                for (int p = 0; p < Math.Min(pic.Length, refPic.Length); p++)
                {
                    if (pic[p] == refPic[p]) continue;
                    diff++;
                    // explained: the layer alone draws something there, or the pixel was the layer's (the layer alone gives the
                    // same colour: a layer pixel of the backdrop's colour)
                    if (layer >= 0 && alone[layer][p] == none[p] && refPic[p] != alone[layer][p]) outside++;
                }
                if (diff > 0) changed[name] = changed.GetValueOrDefault(name) + 1;
                if (layer >= 0 && !Effects.Contains(names[layer]) && outside * 100 > n)
                {
                    intactBad++;
                    Console.WriteLine($"    \"{name}\" at frame {frame}: {outside} changed pixels where the layer alone draws nothing");
                }
            }
            core.LoadState(start);
            lc.LayerView = LayerView.Default;
        }
        note = $" ({frame} frames)";
        return new GameResult(stateBad, intactBad, changed);
    }

    const int ViewFrames = 4;

    /// <summary>The picture after <see cref="ViewFrames"/> frames from <paramref name="start"/> with <paramref name="view"/>, and the hash of the
    /// state one frame later with the console's picture. Some cores keep their last picture in the state (the NES's frame
    /// buffer, so that a loaded state shows at once); the next frame draws it again, and anything else the view changed would
    /// still differ then.</summary>
    static uint[] Run(IConsoleCore core, ILayerControl lc, byte[] start, LayerView view, int frame, out uint state)
    {
        core.LoadState(start);
        lc.LayerView = view;
        // four frames: the Virtual Boy shows a frame buffer drawn a frame or more before, and its games may draw every other frame
        for (int f = 0; f < ViewFrames; f++) Step(core, frame + f);
        lc.LayerView = LayerView.Default;
        int n = Math.Min(core.FrameBuffer.Length, core.FrameWidth * core.FrameHeight);
        var pic = core.FrameBuffer.AsSpan(0, n).ToArray();
        Step(core, frame + ViewFrames);
        state = Fnv(core.SaveState());
        return pic;
    }

    static void Step(IConsoleCore core, int f)
    {
        if (core is PluginConsoleCore pc) { core.ApplyInput(CompatTest.PluginInput(pc.Platform, f)); LayerRig.Input(core, null); }
        else if (core is VbCore.Vb)
        {
            // the Virtual Boy's Start is in its second byte: the same presses on both, or its games stay on the precaution screen
            var frame = new InputFrame();
            frame[0] = frame[1] = DiffTest.DefaultInput(f);
            core.ApplyInput(frame);
            LayerRig.Input(core, null);
        }
        else LayerRig.Input(core, DiffTest.DefaultInput(f));
        core.RunFrame();
    }

    static uint Fnv(byte[] data)
    {
        uint h = DiffTest.FnvBasis;
        foreach (byte b in data) h = (h ^ b) * DiffTest.FnvPrime;
        return h;
    }

    /// <summary>The first game files of a set: its folder, NES_EXTRA_SETS, or the first games of its zip copied out to <paramref name="tmp"/>.</summary>
    static List<string> SetGames(string set, string roms, string tmp, int count)
    {
        string extra = Environment.GetEnvironmentVariable("NES_EXTRA_SETS") ?? "";
        foreach (var dir in new[] { Path.Combine(roms, set), extra.Length > 0 ? Path.Combine(extra, set) : "" })
            if (dir.Length > 0 && Directory.Exists(dir))
                return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                    .Where(x => Path.GetExtension(x).ToLowerInvariant() is not (".txt" or ".dat" or ".xml" or ".nfo" or ".jpg" or ".png"))
                    .Order(StringComparer.OrdinalIgnoreCase).Take(count).ToList();
        string zip = Path.Combine(roms, set + ".zip");
        if (!File.Exists(zip)) return [];
        string outDir = Path.Combine(tmp, set);
        Directory.CreateDirectory(outDir);
        var list = new List<string>();
        using var z = ZipFile.OpenRead(zip);
        foreach (var e in z.Entries.Where(e => e.Length > 0 && e.Length < 16 << 20).OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase))
        {
            if (list.Count == count) break;
            string name = Path.GetFileName(e.FullName);
            if (Path.GetExtension(name).ToLowerInvariant() is ".txt" or ".dat" or ".xml" or ".nfo") continue;
            string path = Path.Combine(outDir, name);
            e.ExtractToFile(path, true);
            list.Add(path);
        }
        return list;
    }

    /// <summary>layerview game &lt;rom&gt; [--every N]: every N frames (12 times), the pixels each hidden layer changes.</summary>
    static int GameTable(string rom, int every)
    {
        CoreTest.AtariEntry(AtariCore.Atari2600Platform.Id);
        if (LayerRig.Boot(rom) is not { } core || LayerSettings.Of(core) is not { } lc) { Console.WriteLine("not loaded, or no layer switches"); return 2; }
        int frame = 0;
        for (int s = 0; s < 12; s++)
        {
            for (int f = 0; f < every; f++) Step(core, frame++);
            byte[] start = core.SaveState();
            var refPic = Run(core, lc, start, LayerView.Default, frame, out _);
            uint all = lc.LayerSwitches.Count >= 32 ? uint.MaxValue : (1u << lc.LayerSwitches.Count) - 1;
            var none = Run(core, lc, start, LayerView.Default with { Hidden = all }, frame, out _);
            var line = new System.Text.StringBuilder($"frame {frame} (hidden: changed pixels / alone: pixels drawn):");
            for (int i = 0; i < lc.LayerSwitches.Count; i++)
            {
                var pic = Run(core, lc, start, LayerView.Default.WithLayer(i, false), frame, out _);
                var alone = Run(core, lc, start, LayerView.Default with { Hidden = all & ~(1u << i) }, frame, out _);
                int d = 0, own = 0;
                for (int p = 0; p < pic.Length; p++) { if (pic[p] != refPic[p]) d++; if (alone[p] != none[p]) own++; }
                line.Append(CultureInfo.InvariantCulture, $" {lc.LayerSwitches[i]}={d}/{own}");
            }
            core.LoadState(start);
            Console.WriteLine(line);
        }
        return 0;
    }

    // ------------------------------------------------------------------ sprite 0 hit

    static void Sprite0(string roms)
    {
        string dir = Path.Combine(roms, "Nintendo - Nintendo Entertainment System (Headered)");
        if (!Directory.Exists(dir)) { Console.WriteLine("  skipped: no NES set"); return; }
        foreach (var rom in Directory.EnumerateFiles(dir, "*.zip").Order(StringComparer.OrdinalIgnoreCase).Take(40))
        {
            if (LayerRig.Boot(rom) is not Nes a || LayerRig.Boot(rom) is not Nes b || LayerRig.Boot(rom) is not Nes c) continue;
            var hitsA = new List<long>(); var hitsB = new List<long>(); var hitsC = new List<long>();
            a.Ppu.Sprite0Hook = () => hitsA.Add(a.Ppu.FrameCount << 20 | (long)a.Ppu.Scanline << 9 | (uint)a.Ppu.Dot);
            b.Ppu.Sprite0Hook = () => hitsB.Add(b.Ppu.FrameCount << 20 | (long)b.Ppu.Scanline << 9 | (uint)b.Ppu.Dot);
            c.Ppu.Sprite0Hook = () => hitsC.Add(c.Ppu.FrameCount << 20 | (long)c.Ppu.Scanline << 9 | (uint)c.Ppu.Dot);
            b.LayerView = LayerView.Default.WithLayer(1, false);
            c.LayerView = LayerView.Default.WithLayer(0, false) with { OnTop = 1 };
            for (int f = 0; f < 1200; f++)
            {
                byte inp = DiffTest.DefaultInput(f);
                LayerRig.Input(a, inp); LayerRig.Input(b, inp); LayerRig.Input(c, inp);
                a.RunFrame(); b.RunFrame(); c.RunFrame();
            }
            if (hitsA.Count == 0) continue;
            Check(hitsA.SequenceEqual(hitsB) && hitsA.SequenceEqual(hitsC),
                $"{Path.GetFileNameWithoutExtension(rom)}: {hitsA.Count} sprite 0 hits at the same dots with the sprites hidden, and with the BG hidden and the sprites in front");
            return;
        }
        Console.WriteLine("  skipped: no game with a sprite 0 hit among the first 40");
    }

    // ------------------------------------------------------------------ the default view's path

    static void FastPath(string roms)
    {
        foreach (var set in Sets)
        {
            var files = SetGames(set, roms, Path.Combine(Path.GetTempPath(), "beamracer-layerview-" + Environment.ProcessId), 3);
            foreach (var rom in files)
            {
                IConsoleCore? a, b;
                try { a = LayerRig.Boot(rom); b = LayerRig.Boot(rom); }
                catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException) { continue; }
                if (a == null || b == null || LayerSettings.Of(b) is not { } lc) continue;
                uint all = lc.LayerSwitches.Count >= 32 ? uint.MaxValue : (1u << lc.LayerSwitches.Count) - 1;
                for (int f = 0; f < 120; f++) { Step(a, f); Step(b, f); }
                lc.LayerView = LayerView.Default with { Hidden = all, Options = 1, OnTop = lc.OnTopLayers != 0 ? System.Numerics.BitOperations.TrailingZeroCount(lc.OnTopLayers) : -1 };
                Step(b, 120); Step(a, 120);
                lc.LayerView = LayerView.Default;
                var left = EditFlags(LayerSettings.Of(b)!, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));
                bool same = true;
                for (int f = 121; f < 241 && same; f++)
                {
                    Step(a, f); Step(b, f);
                    int n = Math.Min(a.FrameBuffer.Length, a.FrameWidth * a.FrameHeight);
                    same = a.FrameBuffer.AsSpan(0, n).SequenceEqual(b.FrameBuffer.AsSpan(0, n));
                }
                Check(left.Count == 0 && same, $"{set}: back to the default, no edit flag is left ({(left.Count == 0 ? "none" : string.Join(", ", left))}) and the pictures are a fresh core's");
                break;
            }
        }
    }

    /// <summary>The fields of the core's objects (its own assemblies' classes, a few levels deep) that say a view edits the
    /// picture: a bool named like "viewEdit" that is set, or a view buffer that is kept.</summary>
    static List<string> EditFlags(object o, int depth, HashSet<object> seen)
    {
        var found = new List<string>();
        if (depth > 4 || !seen.Add(o)) return found;
        for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                object? v = f.GetValue(o);
                if (f.Name is "_viewEdit" or "ViewEdit" && v is true) found.Add(t.Name + "." + f.Name);
                else if (f.Name == "_viewBuf" && v != null) found.Add(t.Name + "." + f.Name);
                else if (f.Name == "_viewVpc" && v is int vpc && vpc != 0) found.Add(t.Name + "." + f.Name);
                else if (f.Name == "ViewOrder" && v is int vo && vo != 0) found.Add(t.Name + "." + f.Name);
                else if (v != null && !f.FieldType.IsValueType && !f.FieldType.IsArray && f.FieldType != typeof(string)
                    && f.FieldType.Assembly.GetName().Name is { } asm && (asm.EndsWith("Core", StringComparison.Ordinal) || asm == "NesCore"))
                    found.AddRange(EditFlags(v, depth + 1, seen));
            }
        return found;
    }

    // ------------------------------------------------------------------ Lua

    static void Lua()
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, SyntheticRomFile()));
        var env = new LuaTest.Env { Nes = nes, CoreValue = nes };
        var lua = new LuaHost(nes, env);
        var output = new List<string>();
        lua.ConsoleLine += output.Add;
        lua.Start(@"
            local l = layers.list()
            assert(#l == 2 and l[1].name == 'BG' and l[2].name == 'sprites' and l[1].shown and l[2].cantop)
            assert(layers.set('sprites', false) == true)
            assert(layers.list()[2].shown == false)
            local ok, why = layers.set('nothing', false)
            assert(ok == false and why:find('no layer'))
            assert(layers.priority('top', 'BG') == true and layers.list()[1].top)
            assert(layers.top(nil) == true and not layers.list()[1].top)
            assert(#layers.options() == 0 and layers.locked() == nil)
            print('layers-ok')
        ", "layers");
        for (int i = 0; i < 2; i++) { var inp = lua.BeforeFrame(default); nes.ApplyInput(inp); nes.RunFrame(); lua.AfterFrame(); }
        Check(output.Contains("layers-ok") && lua.LastError == null, $"layers.list / set / priority / top / options / locked ({lua.LastError ?? "no error"})");
        Check(nes.LayerView.Hides(1) && nes.LayerView.OnTop < 0, "the script's switches reach the core");
        lua.Start("layers.reset() print('reset-ok')", "layers2");
        for (int i = 0; i < 2; i++) { var inp = lua.BeforeFrame(default); nes.ApplyInput(inp); nes.RunFrame(); lua.AfterFrame(); }
        Check(output.Contains("reset-ok") && nes.LayerView.IsDefault, "layers.reset() shows every layer again");
    }

    // ------------------------------------------------------------------ the host's locks

    static void HostLocks(string tmp)
    {
        string rom = SyntheticRomFile();
        var host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        try
        {
            host.LoadRom(rom);
            host.Start();
            string? Set(bool shown) { lock (host.EmuLock) return host.Layers.SetLayer(host.Core, "sprites", shown); }
            bool Hidden() { lock (host.EmuLock) return LayerSettings.Of(host.Core)!.LayerView.Hides(1); }
            Check(Set(false) == null && WaitFor(Hidden), "host: a switch is given to the core");
            host.HardcoreForTest = true;
            Check(WaitFor(() => !Hidden() && host.Layers.Locked == "off in hardcore mode"), "host: hardcore mode draws the console's picture");
            Check(Set(true) == "off in hardcore mode", "host: a change is refused in hardcore mode");
            host.HardcoreForTest = null;
            Check(WaitFor(Hidden) && host.Layers.Locked == null, "host: the choice comes back after hardcore mode");
            Directory.CreateDirectory(tmp);
            host.StartMovieRecording(Path.Combine(tmp, "layers.brm"), true);
            Check(WaitFor(() => !Hidden() && host.Layers.Locked == "off while a movie records or plays"), "host: a movie recording draws the console's picture");
            Check(Set(true) != null, "host: a change is refused while a movie records");
            host.StopMovie();
            Check(WaitFor(Hidden), "host: the choice comes back after the movie");
        }
        finally { host.Dispose(); }
        NetplayLock(rom);
    }

    static void NetplayLock(string rom)
    {
        int port;
        using (var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0)) { probe.Start(); port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; }
        var hostA = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        var hostB = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            hostA.LoadRom(rom); hostB.LoadRom(rom);
            hostA.Start(); hostB.Start();
            lock (hostB.EmuLock) hostB.Layers.SetLayer(hostB.Core, "BG", false);
            bool Hidden() { lock (hostB.EmuLock) return LayerSettings.Of(hostB.Core)!.LayerView.Hides(0); }
            Check(WaitFor(Hidden), "netplay: a switch is on before the session");
            var hosting = hostA.StartNetplayHostAsync(port, 2, 0, 2, "A", _ => { }, cts.Token);
            Thread.Sleep(1000);
            for (int attempt = 1; ; attempt++)
            {
                try { hostB.StartNetplayJoinAsync($"127.0.0.1:{port}", "B", _ => { }, cts.Token).Wait(cts.Token); break; }
                catch (AggregateException) when (attempt < 3 && !cts.IsCancellationRequested) { Thread.Sleep(1000); }
            }
            Check(hostB.NetplayActive && WaitFor(() => !Hidden() && hostB.Layers.Locked == "off in netplay"), "netplay: the session draws the console's picture");
            string? why;
            lock (hostB.EmuLock) why = hostB.Layers.SetLayer(hostB.Core, "BG", true);
            Check(why == "off in netplay", "netplay: a change is refused in a session");
            hostB.DisconnectNetplay();
            Check(WaitFor(Hidden), "netplay: the choice comes back after the session");
            cts.Cancel();
            try { hosting.Wait(5000); } catch (AggregateException) { }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Check(false, $"netplay: the session ran ({e.GetType().Name}: {e.Message})"); }
        finally { hostB.Dispose(); hostA.Dispose(); }
    }

    static bool WaitFor(Func<bool> cond, int ms = 15000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond()) { if (sw.ElapsedMilliseconds > ms) return false; Thread.Sleep(20); }
        return true;
    }
}
