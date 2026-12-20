using NesCore;
using NesCore.Display;
using NesCore.Scripting;

/// <summary>
/// gamerig &lt;profile&gt; &lt;rom&gt; --out &lt;dir&gt; [--frames N] [--shot-every N] [--ram-every N] [--state-every N] [--no-cheats | --without code] [--nospritelimit] [--oam-corruption]
/// [--state file [--clock N]] [--lua script] [--video]
///
/// Plays a game headless from power on with a per-game profile: cheats (Game Genie / RAM codes, applied through the console's
/// cheat engine, the ROM file is not touched) and an input policy. Writes into the out folder: a movie from power on
/// (<c>rig.nesmov</c>, the app's format; enter the same cheats - <c>rig.cht</c> - before playing it back), a save state at every
/// level start (<c>level-NN-stageS.state</c>: NN counts levels played, S is the game's own stage number, the app's portable format), a screenshot every N frames and at every level start, and
/// optionally a video per level (<c>--video</c>, needs ffmpeg, see <see cref="RigVideo"/>) and a RAM dump every N frames (<c>ram.bin</c>: 2 KB per dump) for finding addresses. Stops at the frame limit or when
/// the profile says the game is over.
/// </summary>
static class GameRig
{
    /// <summary>One game's rig: the cheats to apply, the buttons to press on a frame, and how to read the level.</summary>
    sealed class Profile
    {
        public string Name = "";
        public (string code, string what)[] Cheats = [];
        /// <summary>Buttons for player 1 on frame f (Controller bits).</summary>
        public Func<Nes, int, byte> Input = (_, _) => 0;
        /// <summary>The level being played, or -1 while not in play (title, transitions).</summary>
        public Func<Nes, int> Level = _ => -1;
        public int Frames = 60 * 60 * 30;
    }

    static Profile? Find(string name) => name.ToLowerInvariant() switch
    {
        "skyshark" => SkyShark(),
        _ => null,
    };

    /// <summary>
    /// Sky Shark (U), MMC1 SLROM. Addresses found from RAM dumps of rig runs and the game's disassembly: $0021 lives, $0023 bombs, $0061 level (0-based), $0655 nonzero while a level is being played (0 on the title and between levels).
    /// The policy presses Start on the title, holds fire (B), sweeps left and right across the whole screen near the bottom,
    /// and drops a bomb (A) twice a second.
    /// </summary>
    static Profile SkyShark() => new()
    {
        Name = "Sky Shark",
        Cheats =
        [
            ("GXUEALVI", "infinite bombs"),
            ("OZNEAAVS", "infinite lives"),
            ("AVNAUYVA", "invincibility"),
            // the bomb's hit test (bank 1, $8483) keeps an enemy when |enemy - blast centre| is outside the blast's half size, for
            // X ($84C7) and Y ($84D1); never taking those two branches makes every enemy on screen inside the blast
            ("84C8?30:00+84D2?26:00", "bomb hits the whole screen"),
        ],
        Input = (nes, f) =>
        {
            if (f < 600) return (byte)(f is >= 150 and < 155 or >= 300 and < 305 ? Controller.Start : 0);
            // B shoots (held, released every 4th frame so the shot repeats); A drops a bomb on a new press ($8105: bit 7 of $1A)
            byte b = (byte)((f & 3) != 3 ? Controller.B : 0);
            if (f % 30 < 2) b |= Controller.A;
            // full sweeps from one edge to the other (the plane stops at the edges), staying low so shots travel the whole screen
            b |= (f / 150) % 2 == 0 ? Controller.Left : Controller.Right;
            if (f % 600 < 90) b |= Controller.Down;
            return b;
        },
        Level = nes => nes.Peek(0x0655) != 0 ? nes.Peek(0x0061) : -1,
    };

    public static int Run(string[] a)
    {
        if (a.Length < 3 || Find(a[1]) is not { } p) { Console.WriteLine("usage: gamerig <skyshark> <rom> --out <dir> [--frames N] [--shot-every N] [--ram-every N] [--state-every N] [--no-cheats | --without code] [--nospritelimit] [--oam-corruption] [--state file [--clock N]] [--lua script] [--video]"); return 2; }
        string rom = a[2];
        string? outDir = Opt(a, "--out");
        if (outDir == null) { Console.WriteLine("gamerig: --out <dir> is required"); return 2; }
        int frames = int.Parse(Opt(a, "--frames") ?? p.Frames.ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);
        int shotEvery = int.Parse(Opt(a, "--shot-every") ?? "600", System.Globalization.CultureInfo.InvariantCulture);
        int ramEvery = int.Parse(Opt(a, "--ram-every") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        int stateEvery = int.Parse(Opt(a, "--state-every") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        Directory.CreateDirectory(outDir);

        var nes = new Nes();
        nes.Ppu.RemoveSpriteLimit = a.Contains("--nospritelimit");
        nes.Ppu.EmulateOamCorruption = a.Contains("--oam-corruption"); // the apps' default is off (Settings.EmulateOamCorruption)
        RevEnv.Apply(nes);
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        if (!a.Contains("--no-cheats"))
        {
            // --without <code>: leave one of the profile's cheats out (A/B checks of what a cheat does)
            string? without = Opt(a, "--without");
            foreach (var (code, what) in p.Cheats)
                if (!string.Equals(code, without, StringComparison.OrdinalIgnoreCase)) nes.Cheats.Add(code, what);
            File.WriteAllText(Path.Combine(outDir, "rig.cht"), nes.Cheats.ToText());
        }

        // --state: start from a save state (the movie then embeds it) instead of power on; --lua: a script runs alongside (logging, probes)
        string? start = Opt(a, "--state");
        if (start != null) nes.LoadState(File.ReadAllBytes(start));
        var ms = new MovieSession();
        var movie = ms.StartRecording(nes, start == null, "gamerig", p.Name + " rig");
        LuaHost? lua = null;
        if (Opt(a, "--lua") is { } script)
        {
            lua = new LuaHost(nes, new LuaTest.Env { Nes = nes, Dir = Path.GetDirectoryName(Path.GetFullPath(script)) });
            lua.ConsoleLine += Console.WriteLine;
            lua.Start(File.ReadAllText(script), Path.GetFileName(script));
        }
        // the profile's input clock: 0 at power on; from a state, --clock N resumes it (the frame number in the shot names), so the
        // same input follows as in the run that saved the state; default 600, past the menus
        int f0 = start == null ? 0 : int.Parse(Opt(a, "--clock") ?? "600", System.Globalization.CultureInfo.InvariantCulture);
        using var ram = ramEvery > 0 ? File.Create(Path.Combine(outDir, "ram.bin")) : null;
        using var log = new StreamWriter(Path.Combine(outDir, "rig.log"));
        // pad 1 per frame from power on, for replaying the same run elsewhere (NesTest diff --input)
        using var inputLog = start == null ? File.Create(Path.Combine(outDir, "input.bin")) : null;
        int level = -1, played = 0;
        // --video: one .mp4 per level (and one for the title before the first), picture and sound, for watching a problem back
        bool video = a.Contains("--video");
        double fps = nes.Region != Region.Ntsc ? 50.0070 : 60.0988;
        RigVideo? vid = video ? new RigVideo(Path.Combine(outDir, "level-00-title.mp4"), fps, nes.Apu.SampleRate) : null;
        var audio = new float[4096];
        var frameAudio = new List<float>(2048);
        var buf = new byte[0x800];
        for (int f = 0; f < frames; f++)
        {
            var input = new PortInput { Pad1 = p.Input(nes, f + f0) };
            if (lua != null) input = lua.BeforeFrame(input);
            inputLog?.WriteByte(input.Pad1);
            nes.ApplyInput(ms.Process(input));
            nes.RunFrame();
            ms.AfterFrame(nes);
            lua?.AfterFrame();
            frameAudio.Clear();
            int got;
            while ((got = nes.Apu.ReadSamples(audio)) > 0) for (int i = 0; i < got; i++) frameAudio.Add(audio[i]);
            int lv = p.Level(nes);
            if (lv >= 0 && lv != level)
            {
                level = lv;
                played++;
                string name = $"level-{played:D2}-stage{lv + 1}";
                File.WriteAllBytes(Path.Combine(outDir, name + ".state"), nes.SaveState());
                if (video) { vid!.Dispose(); vid = new RigVideo(Path.Combine(outDir, name + ".mp4"), fps, nes.Apu.SampleRate); }
                Shot(nes, Path.Combine(outDir, $"{name}-f{f + f0:D6}.png"));
                log.WriteLine($"frame {f + f0}: level {played} (stage {lv + 1})");
                Console.WriteLine($"frame {f + f0}: level {played} (stage {lv + 1})");
            }
            vid?.Add(nes.Ppu.FrameBuffer, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(frameAudio));
            if (shotEvery > 0 && f % shotEvery == 0) Shot(nes, Path.Combine(outDir, $"f{f + f0:D6}.png"));
            if (stateEvery > 0 && f % stateEvery == 0) File.WriteAllBytes(Path.Combine(outDir, $"f{f + f0:D6}.state"), nes.SaveState());
            if (ram != null && f % ramEvery == 0)
            {
                for (int i = 0; i < buf.Length; i++) buf[i] = nes.Peek((ushort)i);
                ram.Write(buf);
            }
        }
        vid?.Dispose();
        ms.Stop(nes);
        movie.Save(Path.Combine(outDir, "rig" + Movie.Extension));
        File.WriteAllBytes(Path.Combine(outDir, "end.state"), nes.SaveState());
        Console.WriteLine($"gamerig: {frames} frames, {played} level starts, out {outDir}");
        return 0;
    }

    static void Shot(Nes nes, string path) => PngWriter.Save(path, nes.Ppu.FrameBuffer, 256, 240);

    static string? Opt(string[] a, string name)
    {
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
}
