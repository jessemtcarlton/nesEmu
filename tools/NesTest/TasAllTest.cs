using System.Globalization;
using NesCore;
using NesCore.Systems;
using NesCore.Tas;

/// <summary>
/// `NesTest tasall [--frames N] [--sets dir] [system ids]`: the TAS editor on every system, headless, through the same
/// TasEditor the desktop apps drive. Per game: record in the editor from power on with scripted input on two controllers, check
/// the lag frames it logged against the core's, save a branch, re-record part of the past with only P1 recorded (P2 must keep
/// its logged input), seek back and resync, load the branch (log and state as saved), save and reopen the native movie, export
/// a BizHawk .bk2 and import it again (same input on every frame BizHawk can name), and replay each log straight on a fresh core:
/// every frame's picture and the final state must match what the editor showed.
/// </summary>
static class TasAllTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) _fail++;
    }

    /// <summary>A game per system (the ROM sets; a missing one is skipped with a note).</summary>
    static readonly (string Id, string Path)[] Games =
    [
        ("nes", @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Definitive\Super Mario Bros. (W).nes"),
        ("snes", @"Nintendo - Super Nintendo Entertainment System\Gradius III (USA).zip"),
        ("md", @"Sega - Mega Drive - Genesis\Sonic The Hedgehog 2 (World) (Rev B).zip"),
        ("32x", @"Sega - 32X\Space Harrier (Japan, USA) (En).zip"),
        ("sms", @"Sega - Master System - Mark III\Sonic The Hedgehog (USA, Europe, Brazil) (En).zip"),
        ("gg", @"Sega - Game Gear\Sonic The Hedgehog 2 (World).zip"),
        ("sg1000", @"Sega - SG-1000\Zaxxon (Japan).zip"),
        ("pce", @"NEC - PC Engine - TurboGrafx-16\R-Type (USA).zip"),
        ("gb", @"Nintendo - Game Boy\Tetris (World) (Rev 1).zip"),
        ("gbc", @"Nintendo - Game Boy Color\Pokemon - Gold Version (USA, Europe) (SGB Enhanced) (GB Compatible).zip"),
        ("gba", @"Nintendo - Game Boy Advance\Metroid Fusion (USA).zip"),
        ("vb", @"Nintendo - Virtual Boy\Virtual Boy Wario Land (Japan, USA) (En).zip"),
        ("pokemini", @"Nintendo - Pokemon Mini\Pokemon Party Mini (USA).zip"),
        ("atari.2600", @"Atari - 2600\Pitfall! - Pitfall Harry's Jungle Adventure (USA).zip"),
        ("atari.7800", @"Atari - 7800\Joust (USA).zip"),
        ("atari.lynx", @"Atari - Lynx (LYX)\California Games (World).zip"),
    ];

    public static int Run(string[] a)
    {
        _fail = 0;
        CoreTest.AtariEntry("atari.2600"); // the Atari consoles are a built-in plugin: registered as the apps do at start
        string sets = Environment.GetEnvironmentVariable("NES_ROMSETS") ?? @"X:\Emulators\Roms";
        int frames = 480;
        var only = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--sets") sets = a[++i];
            else if (a[i] == "--frames") frames = int.Parse(a[++i], CultureInfo.InvariantCulture);
            else only.Add(a[i]);
        }
        int ran = 0;
        foreach (var (id, rel) in Games)
        {
            if (only.Count > 0 && !only.Contains(id)) continue;
            string path = Path.IsPathRooted(rel) ? rel : Path.Combine(sets, rel);
            if (!File.Exists(path)) { Console.WriteLine($"{id}: skipped, {path} not found"); continue; }
            var core = Open(path, out string why);
            if (core == null) { Console.WriteLine($"{id}: FAIL could not open ({why})"); _fail++; continue; }
            Console.WriteLine($"{id}: {Path.GetFileName(path)}");
            try { Game(id, path, core, frames); ran++; }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
            {
                Check(false, $"{id}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        Console.WriteLine($"tasall: {ran} systems, {_fail} failure(s)");
        return _fail == 0 && ran > 0 ? 0 : 1;
    }

    /// <summary>The game in its core as the apps run it.</summary>
    internal static IConsoleCore? Open(string path, out string why)
    {
        why = "";
        var sys = RomFiles.Detect(path);
        if (sys == ConsoleSystem.Nes)
        {
            var nes = new Nes();
            nes.LoadCartridge(Cartridge.Load(nes, path));
            return nes;
        }
        if (sys == ConsoleSystem.PokemonMini)
        {
            var pm = new PmCore.Pm { DiscardOutput = true };
            pm.Load(PmTest.ReadRom(path));
            return pm;
        }
        return EnhanceTest.Open(path, out why) ?? LayerRig.Boot(path);
    }

    static readonly float[] Drain = new float[65536];

    static uint Fnv(uint h, uint v) => (h ^ v) * 16777619u;

    static uint Picture(IConsoleCore core)
    {
        uint h = 2166136261u;
        foreach (var px in core.FrameBuffer) h = Fnv(h, px);
        return h;
    }

    /// <summary>The core's hash of its emulated state (the netplay desync check's: no audio output filter, which a seek runs
    /// without sound).</summary>
    static uint StateHash(IConsoleCore core) => core.StateHash();

    static void Step(IConsoleCore core, in InputFrame f)
    {
        core.ApplyInput(f);
        core.RunFrame();
        while (core.ReadSamples(Drain) > 0) { }
    }

    /// <summary>The live controllers on frame <paramref name="f"/>: the sweeps' script on P1, another rhythm on P2 (when the
    /// core has a second pad), and the console's other bytes left at rest.</summary>
    static PortInput Live(IConsoleCore core, int f, int salt)
    {
        var input = core.Input;
        var fr = new InputFrame();
        if (input.Ports.Count > 0) input.SetButtons(ref fr, 0, EnhanceTest.Script(core, f + 240) ^ (uint)(salt != 0 && f % 7 == 0 ? 1 : 0));
        if (input.Ports.Count > 1 && input.Ports[1].Buttons.Count > 0)
            input.SetButtons(ref fr, 1, (uint)((f / 5 + salt) % 3 == 0 ? 1 << ((f / 15) % input.Ports[1].Buttons.Count) : 0));
        return PortInput.FromFrame(fr);
    }

    /// <summary>The editor's frame loop, as EmulatorHost runs it: input from the editor, the frame, then AfterFrame.</summary>
    static bool EditorFrame(TasEditor ed, IConsoleCore core, in PortInput live)
    {
        if (!ed.NextInput(core, live, out var applied)) return false;
        Step(core, applied.ToFrame());
        ed.AfterFrame(core);
        return true;
    }

    /// <summary>A straight replay of <paramref name="frames"/> on a fresh core from power on: each frame's picture, the state at
    /// the end and the lag frames.</summary>
    static (uint[] Pictures, uint State, int Lag) Replay(string path, Movie m, IReadOnlyList<PortInput> frames)
    {
        var core = Open(path, out _)!;
        if (core is Nes nes) { nes.InputConfig = m.InputConfig; nes.PowerOn(); Array.Clear(nes.Ppu.FrameBuffer); }
        else
        {
            MovieSession.UseMovieBios(core, m);
            core.PowerOn();
            Array.Clear(core.FrameBuffer);
            if (core is IEnhancedCore ec) ec.Enhancements = m.Enhancements.Shared with { ColourCorrection = ec.Enhancements.ColourCorrection };
        }
        var pics = new uint[frames.Count];
        int lag = 0;
        for (int i = 0; i < frames.Count; i++)
        {
            Step(core, frames[i].ToFrame());
            if (core.LagFrame) lag++;
            pics[i] = core is Nes n2 ? NesPicture(n2) : Picture(core);
        }
        return (pics, StateHash(core), lag);
    }

    static uint NesPicture(Nes nes)
    {
        uint h = 2166136261u;
        foreach (var px in nes.Ppu.FrameBuffer) h = Fnv(h, (uint)px);
        return h;
    }

    static uint Pic(IConsoleCore core) => core is Nes n ? NesPicture(n) : Picture(core);

    static void Game(string id, string path, IConsoleCore core, int frames)
    {
        // ---- record in the editor
        var movie = TasEditor.NewMovie(core);
        var ed = new TasEditor(movie) { Recording = true };
        ed.Start(core);
        var layout = ed.Layout;
        Check(layout.Columns.Count > 0 && layout.Groups.Count > 0,
            $"{id}: piano roll columns from the core's buttons: {string.Join(" | ", layout.Groups.Select(g => g.Name + " " + string.Concat(g.Columns.Select(c => c.Label + " "))))}");
        Check(layout.Columns.Select(c => (c.Port, c.Label)).Distinct().Count() == layout.Columns.Count, $"{id}: column labels are unique in each group");
        var pictures = new uint[frames];
        int lagSeen = 0;
        for (int f = 0; f < frames; f++)
        {
            if (!EditorFrame(ed, core, Live(core, f, 0))) { Check(false, $"{id}: the editor refused frame {f} while recording"); return; }
            pictures[f] = Pic(core);
            if (core.LagFrame) lagSeen++;
        }
        Check(movie.Frames.Count == frames && ed.Frame == frames, $"{id}: {frames} frames recorded");
        Check(ed.Greenzone.StateBytes > 0 && ed.Greenzone.DenseWindow >= Greenzone.MinDenseWindow,
            $"{id}: greenzone states of {ed.Greenzone.StateBytes / 1024.0:0.#} KB, {ed.Greenzone.DenseWindow} frames kept every frame, about {ed.Greenzone.FramesThatFit} fit in {ed.Greenzone.MemoryBudget >> 20} MB");
        Check(movie.LagFrameCount == lagSeen, $"{id}: lag frames logged = the core's ({lagSeen})");
        var recorded = movie.Frames.ToList();
        uint stateAtEnd = StateHash(core);

        // ---- the recording replays frame for frame on a fresh core
        var r1 = Replay(path, movie, recorded);
        int firstDiff = FirstDiff(r1.Pictures, pictures);
        Check(firstDiff < 0 && r1.State == stateAtEnd && r1.Lag == lagSeen,
            $"{id}: straight replay matches the editor on every frame (first picture difference {firstDiff}, same end state {r1.State == stateAtEnd}, lag {r1.Lag})");

        // ---- a branch at the end
        var branch = ed.SaveBranch(core, "end");
        uint branchState = StateHash(core);

        // ---- seek back to frame `from` through the greenzone and play on: the same pictures as the recording, to the end
        int from = Math.Min(100, frames / 4), to = Math.Min(from + 60, frames);
        ed.Recording = false;
        ed.SeekTo(core, from);
        int dSeek = PlayOn(ed, core, from, frames, pictures);
        Check(ed.Frame == frames && dSeek < 0, $"{id}: seek back to frame {from} and play on: every frame's picture as recorded (first difference {dSeek})");
        Check(StateHash(core) == stateAtEnd, $"{id}: ... and the same state at the end");

        // ---- re-record frames from..to-1 with only P1 recorded: P2 keeps the log, P1 takes the new live input
        ed.SeekTo(core, from);
        ed.Recording = true;
        ed.RecordPads = 1;
        for (int f = from; f < to; f++) EditorFrame(ed, core, Live(core, f, 1));
        ed.Recording = false;
        var input = core.Input;
        bool p1Live = true, p2Kept = true, changed = false;
        for (int f = from; f < to; f++)
        {
            var now = movie.Frames[f].ToFrame();
            var live = Live(core, f, 1).ToFrame();
            var was = recorded[f].ToFrame();
            if (input.GetButtons(now, 0) != input.GetButtons(live, 0)) p1Live = false;
            if (input.Ports.Count > 1 && input.GetButtons(now, 1) != input.GetButtons(was, 1)) p2Kept = false;
            if (!movie.Frames[f].Equals(recorded[f])) changed = true;
        }
        Check(p1Live && p2Kept && changed, $"{id}: recording P1 only over frames {from}-{to - 1}: P1 from the live input {p1Live}, P2 kept from the log {p2Kept}, log changed {changed}");
        Check(movie.Frames.Count == frames, $"{id}: re-recording the past keeps the log's length");

        // ---- an edit in the past while the cursor is at the end (auto-restore resyncs), then play the edited log from `from`
        PlayOn(ed, core, to, frames, null);
        var col = layout.Columns[0];
        ed.SetButtons(from + 5, col.Port, col.Mask, !ed.GetButton(from + 5, col.Port, col.Mask));
        bool queued = ed.Seeking && ed.SeekTarget == frames;
        while (ed.Seeking) ed.SeekStep(core, 1000); // the host's seek tick (EmulatorHost.TasSeekTick)
        Check(queued && ed.Frame == frames, $"{id}: an edit in the past re-syncs the emulation back to the cursor (auto-restore: seek to {frames} queued {queued}, at frame {ed.Frame})");
        var edited = movie.Frames.ToList();
        var r2 = Replay(path, movie, edited);
        Check(StateHash(core) == r2.State, $"{id}: ... with a straight run's state");
        ed.SeekTo(core, from);
        int dEdit = PlayOn(ed, core, from, frames, r2.Pictures);
        Check(dEdit < 0 && movie.LagFrameCount == r2.Lag, $"{id}: the edited log plays from frame {from} as a straight run of it (first difference {dEdit}, lag {movie.LagFrameCount} / {r2.Lag})");

        // ---- load the branch: its log and its state come back
        ed.LoadBranch(core, branch);
        Check(movie.Frames.SequenceEqual(recorded) && ed.Frame == frames && StateHash(core) == branchState, $"{id}: loading the branch puts back its log and its state");

        // ---- the native movie
        var back = Movie.FromBytes(movie.ToBytes());
        Check(back.System == movie.System && back.RomCrc == core.ContentCrc && back.Frames.SequenceEqual(movie.Frames) && back.Branches.Count == 1 && back.LagFrameCount == movie.LagFrameCount,
            $"{id}: the native movie saves and opens with the same input, lag frames and branch");
        var ed2 = new TasEditor(back);
        var fresh = Open(path, out _)!;
        ed2.Start(fresh);
        int half = frames / 2;
        ed2.SeekTo(fresh, half);
        int dOpen = PlayOn(ed2, fresh, half, frames, pictures);
        Check(dOpen < 0, $"{id}: the reopened project seeks to frame {half} and plays on as recorded (first difference {dOpen})");

        // ---- BizHawk .bk2
        if (core is Nes) { NesBk2(id, path, movie, core, pictures); return; }
        var spec = Bk2Platform.For(core.System);
        if (spec == null)
        {
            try { movie.ToBk2(core.Input); Check(false, $"{id}: .bk2 export refused (no BizHawk input names known)"); }
            catch (InvalidOperationException ex) { Check(true, $"{id}: .bk2 export refused: {ex.Message}"); }
            return;
        }
        var warnings = new List<string>();
        byte[] bk2 = movie.ToBk2(core.Input, Path.GetFileNameWithoutExtension(path), null, false, warnings);
        var imported = Movie.FromBk2(bk2, null, Open(path, out _));
        bool same = imported.Frames.Count == movie.Frames.Count && imported.System == movie.System;
        int diffAt = -1;
        var groups = movie.Bk2Groups(core.Input);
        // the buttons the .bk2 names (a PC Engine pad's Turbo I / II are not among them: the export says so)
        var carried = new Dictionary<int, uint>();
        foreach (var k in groups.SelectMany(g => g).Where(k => k.Kind == Bk2KeyKind.Button))
        {
            int bit = input.Ports[k.Port].Buttons.ToList().IndexOf(k.Button);
            if (bit >= 0) carried[k.Port] = carried.GetValueOrDefault(k.Port) | 1u << bit;
        }
        for (int f = 0; same && f < movie.Frames.Count; f++)
        {
            var x = movie.Frames[f].ToFrame();
            var y = imported.Frames[f].ToFrame();
            foreach (var (p, mask) in carried) if ((input.GetButtons(x, p) & mask) != (input.GetButtons(y, p) & mask)) { same = false; diffAt = f; }
            if ((x[input.FlagsOffset] & layout.CommandFlags) != (y[input.FlagsOffset] & layout.CommandFlags)) { same = false; diffAt = f; }
        }
        Check(same, $"{id}: .bk2 ({spec.Platform}/{spec.Core}) export and import give the same input on every frame{(diffAt >= 0 ? " (first difference at " + diffAt + ")" : "")}{(warnings.Count > 0 ? "; " + string.Join("; ", warnings) : "")}");
        string log = Bk2InputLog(bk2);
        string key = log.Split('\n').Select(l => l.TrimEnd('\r')).FirstOrDefault(l => l.StartsWith("LogKey:", StringComparison.Ordinal)) ?? "(no LogKey line)";
        string want = "LogKey:" + PublishedKeys.GetValueOrDefault(id, "?");
        Check(key.StartsWith(want, StringComparison.Ordinal), $"{id}: the .bk2 LogKey starts as in BizHawk's published movies ({key[..Math.Min(90, key.Length)]}…)");
        // what the .bk2 can hold of the log: the named buttons and the reset / power commands (all of it when nothing was reported lost)
        var held = movie.Frames.Select(p =>
        {
            var x = p.ToFrame();
            var m = new InputFrame();
            foreach (var (port, mask) in carried) input.SetButtons(ref m, port, input.GetButtons(x, port) & mask);
            m[input.FlagsOffset] |= (byte)(x[input.FlagsOffset] & layout.CommandFlags);
            return PortInput.FromFrame(m);
        }).ToList();
        int dHeld = -1;
        for (int f = 0; f < held.Count && dHeld < 0; f++) if (!held[f].Equals(imported.Frames[f])) dHeld = f;
        Check(dHeld < 0 && (warnings.Count > 0 || held.SequenceEqual(movie.Frames)), $"{id}: the imported log is exactly what the .bk2 can hold of it (first difference {dHeld}; lost: {(warnings.Count > 0 ? string.Join("; ", warnings) : "nothing")})");
        var r3 = Replay(path, imported, imported.Frames);
        var rHeld = warnings.Count > 0 ? Replay(path, movie, held).Pictures : pictures;
        int d3 = FirstDiff(r3.Pictures, rHeld);
        Check(d3 < 0, $"{id}: the imported .bk2 replays frame for frame{(warnings.Count > 0 ? " (as the log without what it cannot hold)" : "")} (first picture difference {d3})");
    }

    /// <summary>The start of the LogKey line in BizHawk movies published on TASVideos (their Input Log.txt), per system.</summary>
    static readonly Dictionary<string, string> PublishedKeys = new()
    {
        ["snes"] = "#Reset|Power|#P1 Up|P1 Down|P1 Left|P1 Right|P1 Select|P1 Start|P1 Y|P1 B|P1 X|P1 A|P1 L|P1 R|",
        ["md"] = "#Power|Reset|#P1 Up|P1 Down|P1 Left|P1 Right|P1 A|P1 B|P1 C|P1 Start|",
        ["32x"] = "#Power|Reset|#P1 Up|P1 Down|P1 Left|P1 Right|P1 A|P1 B|P1 C|P1 Start|",
        ["sms"] = "#Reset|Pause|#P1 Up|P1 Down|P1 Left|P1 Right|P1 B1|P1 B2|",
        ["gg"] = "#Reset|#P1 Up|P1 Down|P1 Left|P1 Right|P1 B1|P1 B2|P1 Start|",
        ["sg1000"] = "#Reset|Pause|#P1 Up|P1 Down|P1 Left|P1 Right|P1 B1|P1 B2|",
        ["pce"] = "#Power|Reset|#P1 Up|P1 Down|P1 Left|P1 Right|P1 Select|P1 Run|P1 Mode: Set 2-button|P1 Mode: Set 6-button|P1 IV|P1 V|P1 VI|P1 III|P1 II|P1 I|",
        ["gb"] = "#Up|Down|Left|Right|Start|Select|B|A|Power|",
        ["gbc"] = "#Up|Down|Left|Right|Start|Select|B|A|Power|",
        ["gba"] = "#Tilt X|Tilt Y|Tilt Z|Light Sensor|Up|Down|Left|Right|Start|Select|B|A|L|R|Power|",
        ["vb"] = "#Power|Reset|#P1 L_Up|P1 L_Down|P1 L_Left|P1 L_Right|P1 Select|P1 Start|P1 B|P1 A|P1 R_Up|P1 R_Down|P1 R_Left|P1 R_Right|P1 L|P1 R|",
        ["atari.2600"] = "#Reset|Select|Power|Toggle Left Difficulty|Toggle Right Difficulty|#P1 Up|P1 Down|P1 Left|P1 Right|P1 Button|",
        ["atari.7800"] = "#Power|Reset|Select|BW|Toggle Left Difficulty|Toggle Right Difficulty|Pause|#P1 Up|P1 Down|P1 Left|P1 Right|P1 Trigger|P1 Trigger 2|",
        ["atari.lynx"] = "#Up|Down|Left|Right|A|B|Option 1|Option 2|Pause|Power|",
    };

    static void NesBk2(string id, string path, Movie movie, IConsoleCore core, uint[] pictures)
    {
        var bk2 = movie.ToBk2();
        var imported = Movie.FromBk2(bk2, null, core);
        var r = Replay(path, imported, imported.Frames);
        Check(imported.Frames.Count == movie.Frames.Count && FirstDiff(r.Pictures, pictures) < 0, $"{id}: .bk2 export and import replay frame for frame");
    }

    static string Bk2InputLog(byte[] zip)
    {
        using var z = new System.IO.Compression.ZipArchive(new MemoryStream(zip));
        using var rd = new StreamReader(z.GetEntry("Input Log.txt")!.Open());
        return rd.ReadToEnd();
    }

    /// <summary>Plays the editor's log from <paramref name="from"/> to <paramref name="to"/> (the app's frame loop, not
    /// recording); the first frame whose picture differs from <paramref name="want"/>, or -1.</summary>
    static int PlayOn(TasEditor ed, IConsoleCore core, int from, int to, uint[]? want)
    {
        int diff = -1;
        for (int f = from; f < to; f++)
        {
            if (!EditorFrame(ed, core, default)) return f;
            if (want != null && diff < 0 && Pic(core) != want[f]) diff = f;
        }
        return diff;
    }

    static int FirstDiff(uint[] a, uint[] b)
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++) if (a[i] != b[i]) return i;
        return a.Length == b.Length ? -1 : Math.Min(a.Length, b.Length);
    }
}
