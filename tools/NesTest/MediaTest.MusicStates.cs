using System.Text;
using System.Diagnostics;
using NesEmu;
using NesCore.Music;

/// <summary>
/// mediatest's music-state part, through the headless desktop host: a music state saved in one session (a playlist of whole
/// files, plain lines) loads in a fresh host and plays at its position, the close state of a music file resumes its track and
/// position, and a NES state and an empty slot behave as before.
/// </summary>
static class MediaMusicStateTest
{
    static int _fail;

    static void Check(bool ok, string name, string extra = "")
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name} {extra}".TrimEnd());
        if (!ok) _fail++;
    }

    /// <summary>The entry of b.nsf: the list's first entry expands into its tracks when it starts, so b's index is found, not assumed.</summary>
    static int BIndex(MusicPlayer p) => p.Entries.FindIndex(e => e.Path.EndsWith("b.nsf", StringComparison.OrdinalIgnoreCase));

    /// <summary>Renders a host's music player until its seek is done (bounded): the calls render no frames, so the position stays.</summary>
    static void Drain(EmulatorHost host)
    {
        bool pending = true;
        var clock = Stopwatch.StartNew();
        while (pending && clock.Elapsed.TotalSeconds < 60)
        {
            host.WithMusic(p => { p.Render(Span<float>.Empty); pending = p.SeekPending; });
            Thread.Sleep(1);
        }
    }

    public static int Run(string dir)
    {
        _fail = 0;
        string saved = Settings.TestDir ?? "";
        string work = Path.Combine(dir, "music-states");
        Directory.CreateDirectory(work);
        try
        {
            Settings.TestDir = Path.Combine(work, "settings");
            File.WriteAllBytes(Path.Combine(work, "a.nsf"), MusicTest.TestNsf());
            File.WriteAllBytes(Path.Combine(work, "b.nsf"), MusicTest.TestNsf());
            string list = Path.Combine(work, "list.m3u");
            File.WriteAllText(list, "a.nsf\nb.nsf\n", Encoding.UTF8);

            // M2: a plain-line list (whole files until they play) saves b at 7 s; a new host loads the state: b plays at 7 s
            var h1 = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            h1.LoadRom(list);
            h1.WithMusic(p => p.Start(BIndex(p)));
            h1.WithMusic(p => p.Seek(7000));
            Drain(h1);
            h1.SaveState(3);
            var h2 = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            h2.LoadRom(list);
            string loadError = "";
            try { h2.LoadState(3); } catch (Exception e) { loadError = e.Message; }
            Drain(h2);
            string now = h2.Music.Player.Current?.Path ?? "";
            Check(loadError.Length == 0 && now.EndsWith("b.nsf", StringComparison.OrdinalIgnoreCase) && Math.Abs(h2.Music.Player.ElapsedMs - 7000) < 1,
                "music state: a plain-line list saved at b 7 s loads in a new host, and b plays at 7 s",
                $"(track {Path.GetFileName(now)}, elapsed {h2.Music.Player.ElapsedMs:0} ms, error \"{loadError}\")");

            // M1: a plain-line list whose played file expanded: the state of c's track 2 loads c, found by its file, after a restart with the same list
            foreach (string n in new[] { "c", "d", "e", "f" }) File.WriteAllBytes(Path.Combine(work, n + ".nsf"), MusicTest.TestNsf());
            string six = Path.Combine(work, "six.m3u");
            File.WriteAllText(six, "a.nsf\nb.nsf\nc.nsf\nd.nsf\ne.nsf\nf.nsf\n", Encoding.UTF8);
            var m1 = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            m1.LoadRom(six);
            m1.WithMusic(p => p.Start(BIndex(p)));
            m1.WithMusic(p => p.Start(p.Entries.FindIndex(e => e.Path.EndsWith("c.nsf", StringComparison.OrdinalIgnoreCase))));
            m1.WithMusic(p => p.Start(p.Entries.FindIndex(e => e.Path.EndsWith("c.nsf", StringComparison.OrdinalIgnoreCase) && e.Track == 1)));
            m1.WithMusic(p => p.Seek(4000));
            Drain(m1);
            m1.SaveState(3);
            var m1b = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            m1b.LoadRom(six);
            string m1Error = "";
            try { m1b.LoadState(3); } catch (Exception e) { m1Error = e.Message; }
            Drain(m1b);
            var cur = m1b.Music.Player.Current;
            Check(m1Error.Length == 0 && cur != null && cur.Path.EndsWith("c.nsf", StringComparison.OrdinalIgnoreCase) && cur.Track == 1
                && Math.Abs(m1b.Music.Player.ElapsedMs - 4000) < 1,
                "music state: the state of c's track 2 loads c's track 2 at 4 s after a restart, found by its file",
                $"(track {(cur == null ? "none" : Path.GetFileName(cur.Path) + " " + cur.Track)}, elapsed {m1b.Music.Player.ElapsedMs:0} ms, error \"{m1Error}\")");

            // an empty slot is refused as before; a NES state round-trips in the same host
            string empty = "";
            try { h2.LoadState(9); } catch (Exception e) { empty = e.Message; }
            Check(empty.Contains("empty", StringComparison.OrdinalIgnoreCase), "states: an empty slot is refused with its message", $"(\"{empty}\")");
            string nesRom = Path.GetFullPath("testroms/other/nestest.nes");
            if (File.Exists(nesRom))
            {
                var nes = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
                nes.LoadRom(nesRom);
                nes.SaveState(4);
                string nesError = "";
                try { nes.LoadState(4); } catch (Exception e) { nesError = e.Message; }
                Check(nesError.Length == 0 && nes.IsLoaded, "states: a NES state saves and loads in the same host", $"(error \"{nesError}\")");
            }

            // S6: the close state of a music file resumes its track and position (a music file's states work like a game's)
            var c1 = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            c1.LoadRom(list);
            c1.WithMusic(p => p.Start(BIndex(p)));
            c1.WithMusic(p => p.Seek(3000));
            Drain(c1);
            string closeNote = c1.SaveCloseState() ?? "";
            var c2 = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            c2.LoadRom(list);
            string resumeError = "";
            try { c2.LoadAutoState(0); } catch (Exception e) { resumeError = e.Message; }
            Drain(c2);
            Check(closeNote.Length == 0 && resumeError.Length == 0 && (c2.Music.Player.Current?.Path ?? "").EndsWith("b.nsf", StringComparison.OrdinalIgnoreCase)
                && Math.Abs(c2.Music.Player.ElapsedMs - 3000) < 1,
                "auto states: the close state of a music file resumes its track at its position",
                $"(note \"{closeNote}\", error \"{resumeError}\", elapsed {c2.Music.Player.ElapsedMs:0} ms)");
        }
        finally
        {
            Settings.TestDir = saved.Length == 0 ? null : saved;
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Console.WriteLine(_fail == 0 ? "music states: all passed" : $"music states: {_fail} FAILED");
        return _fail;
    }
}
