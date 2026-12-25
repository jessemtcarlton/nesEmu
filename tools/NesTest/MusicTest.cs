using MusicCore;
using NesCore.Music;
using NesCore.Nsf;
using NesCore.Systems;

/// <summary>
/// The music player (`NesTest musictest [--sweep dir]`): extended .m3u playlists (fields, 0- / 1-based track numbers, times, the
/// loop field, escapes, round trips) and the path rules for the files a list names; the player (gapless track changes, lengths
/// and fades, silence, repeat, shuffle, seeking, editing the list); every format's engine on synthetic rips made here (tags,
/// track switching, pinned audio hashes); hostile input (bounded mutation loops under an allocation budget for every parser).
/// With --sweep, every music file under a folder is opened and played for a few seconds (at most two at a time).
/// </summary>
static partial class MusicTest
{
    static int _fail;
    static void Check(string name, bool ok, string extra = "")
    {
        if (!ok) _fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name} {extra}");
    }

    /// <summary>FNV-1a of the samples as 16-bit values (stable across machines: the engines are deterministic).</summary>
    static uint Hash(ReadOnlySpan<float> s)
    {
        uint h = 2166136261;
        foreach (float f in s) { short v = (short)Math.Round(Math.Clamp(f, -1f, 1f) * 32767f); h = (h ^ (byte)v) * 16777619; h = (h ^ (byte)(v >> 8)) * 16777619; }
        return h;
    }

    static float Peak(ReadOnlySpan<float> s) { float p = 0; foreach (float f in s) p = Math.Max(p, Math.Abs(f)); return p; }

    /// <summary>Renders <paramref name="ms"/> of a track of an engine at 48 kHz.</summary>
    static float[] Play(IMusicEngine e, int track, int ms)
    {
        var buf = new float[48 * ms * 2];
        e.Start(track, 48000);
        e.Render(buf);
        return buf;
    }

    static string _dir = "";

    static string WriteFile(string name, byte[] data)
    {
        string p = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, data);
        return p;
    }

    public static int Run(string[] args)
    {
        _fail = 0;
        int sweep = Array.IndexOf(args, "--sweep");
        if (sweep >= 0 && sweep + 1 < args.Length) return Sweep(args[sweep + 1]);
        _dir = Path.Combine(Path.GetTempPath(), "musictest-" + Environment.ProcessId);
        Directory.CreateDirectory(_dir);
        try
        {
            Playlists();
            PathRules();
            NsfPlaylists();
            PlayerChecks();
            StateChecks();
            ListChecks();
            FileChecks();
            StartEndChecks();
            StepChecks();
            AppendChecks();
            FolderHelperChecks();
            Formats();
            Hostile();
        }
        finally
        {
            try { Directory.Delete(_dir, true); } catch (IOException) { } // best effort: the temp folder
        }
        Console.WriteLine(_fail == 0 ? "musictest: all passed" : $"musictest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>The format engines' checks (one partial file each).</summary>
    static void Formats()
    {
        foreach (var (name, run) in FormatChecks) { Console.WriteLine($"-- {name}"); run(); }
    }

    static readonly List<(string Name, Action Run)> FormatChecks = [("GBS", GbsChecks), ("SPC", SpcChecks), ("SID", SidChecks), ("VGM", VgmChecks), ("HES", HesChecks), ("KSS", KssChecks), ("SAP", SapChecks), ("GSF", GsfChecks)];

    // ------------------------------------------------------------------ playlists

    static void Playlists()
    {
        var e = MusicPlaylist.ParseLine("Mega Man 2.nsf::NSF,3,Dr. Wily Stage 1,2:10,,5");
        Check("extended line: fields", e.Name == "Mega Man 2.nsf" && e.Format == "NSF" && e.Track == 2 && e.Title == "Dr. Wily Stage 1"
            && e.LengthMs == 130_000 && e.LoopMs == -1 && e.FadeMs == 5000 && e.LoopCount == -1, $"(track {e.Track}, {e.LengthMs} ms, fade {e.FadeMs})");
        Check("NSF decimal is 1-based, $hex 0-based", MusicPlaylist.ParseTrack("1", "NSF") == 0 && MusicPlaylist.ParseTrack("$0A", "NSF") == 10
            && MusicPlaylist.ParseTrack("0", "NSF") == null);
        Check("KSS / GBS / HES decimal are 0-based", MusicPlaylist.ParseTrack("0", "KSS") == 0 && MusicPlaylist.ParseTrack("5", "GBS") == 5
            && MusicPlaylist.ParseTrack("$1f", "HES") == 31);
        Check("track numbers past 255 refused", MusicPlaylist.ParseTrack("300", "KSS") == null && MusicPlaylist.ParseTrack("$100", "KSS") == null
            && MusicPlaylist.ParseTrack("-1", "KSS") == null && MusicPlaylist.ParseTrack("x", "KSS") == null);
        Check("times: s, m:s, h:m:s, fractions", MusicPlaylist.ParseTime("90") == 90_000 && MusicPlaylist.ParseTime("1:30") == 90_000
            && MusicPlaylist.ParseTime("1:00:00") == 3_600_000 && MusicPlaylist.ParseTime("0:01.5") == 1500 && MusicPlaylist.ParseTime("") == -1
            && MusicPlaylist.ParseTime("a:b") == -1 && MusicPlaylist.ParseTime("1:2:3:4") == -1 && MusicPlaylist.ParseTime("99999:00:00") == MusicLimits.MaxTrackMs);
        var l1 = MusicPlaylist.ParseLine("a.kss::KSS,$0c,Loop start,1:00,0:20-,3,2");
        Check("loop start with '-', loop count", l1.Track == 12 && l1.LoopIsStart && l1.LoopMs == 20_000 && l1.LoopCount == 2
            && l1.PlayMs(60_000) == 100_000, $"(play {l1.PlayMs(60_000)})");
        var l2 = MusicPlaylist.ParseLine("a.gbs::GBS,0,Whole loop,0:30,-,,3");
        Check("loop '-' is the whole play time", l2.LoopWhole && l2.PlayMs(30_000) == 90_000 && l2.FadeMs == -1);
        var l3 = MusicPlaylist.ParseLine("a.hes::HES,1,Title\\, with comma,0:10,0:04,1");
        Check("escaped comma in the title; loop length", l3.Title == "Title, with comma" && l3.LoopMs == 4000 && !l3.LoopIsStart && l3.FadeMs == 1000);
        Check("plain line: whole file", MusicPlaylist.ParseLine("Sonic.vgm") is { Track: -1, Format: "" } p && p.Name == "Sonic.vgm");
        Check("bad format / track refused", MusicPlaylist.ParseLine("a.nsf::N$F,1").Error != null && MusicPlaylist.ParseLine("a.nsf::NSF,zz").Error != null);

        // round trip
        var list = new List<MusicEntry>
        {
            MusicPlaylist.ParseLine("Mega Man 2.nsf::NSF,3,Dr. Wily Stage 1,2:10,,5"),
            MusicPlaylist.ParseLine("a.kss::KSS,$0c,Loop start,1:00,0:20-,3,2"),
            MusicPlaylist.ParseLine("b/c.gbs::GBS,0,Comma\\, title,0:30.250,-,,3"),
            MusicPlaylist.ParseLine("Sonic.vgm"),
        };
        string text = MusicPlaylist.Format(list, "Test list");
        var back = MusicPlaylist.Parse(text, null);
        bool same = back.Count == list.Count && back.Zip(list).All(t => t.First.Name == t.Second.Name && t.First.Track == t.Second.Track
            && t.First.Title == t.Second.Title && t.First.LengthMs == t.Second.LengthMs && t.First.LoopMs == t.Second.LoopMs
            && t.First.LoopIsStart == t.Second.LoopIsStart && t.First.LoopWhole == t.Second.LoopWhole && t.First.FadeMs == t.Second.FadeMs
            && t.First.LoopCount == t.Second.LoopCount);
        Check("playlist round trip", same, same ? "" : "\n" + text);
        Check("written NSF track is 1-based", text.Contains("Mega Man 2.nsf::NSF,3,", StringComparison.Ordinal));
        Check("music list detection", MusicPlaylist.IsMusicText("# x\nGame.nsf::NSF,1\n") && MusicPlaylist.IsMusicText("song.spc\n")
            && !MusicPlaylist.IsMusicText("Disk 1.d64\nDisk 2.d64\n"));
        Check("UTF-8 and Latin-1 text", MusicPlaylist.Decode([0xEF, 0xBB, 0xBF, (byte)'a']) == "a" && MusicPlaylist.Decode([(byte)'a', 0xE9]) == "a\u00E9");
    }

    static void PathRules()
    {
        string dir = Path.Combine(_dir, "rules");
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        File.WriteAllBytes(Path.Combine(dir, "ok.nsf"), [1]);
        File.WriteAllBytes(Path.Combine(dir, "sub", "deep.gbs"), [1]);
        File.WriteAllBytes(Path.Combine(dir, "notes.txt"), [1]);
        Directory.CreateDirectory(Path.Combine(dir, "folder.nsf"));
        File.WriteAllBytes(Path.Combine(_dir, "outside.nsf"), [1]);
        bool Refused(string name) { try { MusicPlaylist.ResolveFile(dir, name); return false; } catch (InvalidDataException) { return true; } }
        Check("plain and sub-folder names resolve", !Refused("ok.nsf") && !Refused("sub/deep.gbs") && !Refused("sub\\deep.gbs"));
        Check("rooted, drive, UNC, colon refused", Refused("/etc/ok.nsf") && Refused("C:\\x\\ok.nsf") && Refused("\\\\server\\share\\ok.nsf")
            && Refused("//server/share/ok.nsf") && Refused("ok.nsf:stream") && Refused("C:ok.nsf"));
        Check("'..' and empty parts refused", Refused("../outside.nsf") && Refused("sub/../../outside.nsf") && Refused("sub//deep.gbs") && Refused(""));
        Check("other extensions, folders, missing files refused", Refused("notes.txt") && Refused("folder.nsf") && Refused("missing.nsf"));
        var parsed = MusicPlaylist.Parse("ok.nsf::NSF,1\n../outside.nsf::NSF,1\n\\\\server\\share\\x.nsf\n", dir);
        Check("refused lines kept with an error, others resolved", parsed.Count == 3 && parsed[0].Error == null && parsed[0].Path.EndsWith("ok.nsf", StringComparison.Ordinal)
            && parsed[1].Error != null && parsed[2].Error != null);
        string big = Path.Combine(dir, "big.m3u");
        File.WriteAllBytes(big, new byte[MusicLimits.MaxPlaylistBytes + 1]);
        bool bigRefused; try { MusicPlaylist.Load(big); bigRefused = false; } catch (InvalidDataException) { bigRefused = true; }
        Check("oversized playlist refused", bigRefused);
        var many = string.Concat(Enumerable.Repeat("ok.nsf\n", MusicLimits.MaxPlaylistEntries + 1));
        bool manyRefused; try { MusicPlaylist.Parse(many, null); manyRefused = false; } catch (InvalidDataException) { manyRefused = true; }
        Check("too many entries refused", manyRefused);
        bool outsideRefused; try { MusicPlaylist.RelativeName(dir, Path.Combine(_dir, "outside.nsf")); outsideRefused = false; } catch (InvalidDataException) { outsideRefused = true; }
        Check("saving refuses a file outside the list's folder", outsideRefused && MusicPlaylist.RelativeName(dir, Path.Combine(dir, "sub", "deep.gbs")) == "sub/deep.gbs");
        LinkRules(dir);
    }

    /// <summary>A junction (mklink /J: no privilege needed) sends a name to another folder, so every folder on the way is checked,
    /// not only the last part; a file symbolic link needs the privilege and is skipped without it. The links are removed after
    /// (rmdir without /S removes a junction and not what it points at).</summary>
    static void LinkRules(string dir)
    {
        string real = Path.Combine(dir, "real");
        Directory.CreateDirectory(real);
        File.WriteAllBytes(Path.Combine(real, "x.nsf"), [1]);
        File.WriteAllBytes(Path.Combine(real, "y.gsflib"), [1]);
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        string top = Path.Combine(dir, "jct"), deep = Path.Combine(dir, "sub", "jct2");
        bool made = Junction(top, real) && Junction(deep, real);
        bool Refused(string name) { try { MusicPlaylist.ResolveFile(dir, name); return false; } catch (InvalidDataException) { return true; } }
        try
        {
            Check("a junction made the test links (Windows)", made || !OperatingSystem.IsWindows(), made ? "" : "(skipped: not on Windows or mklink refused)");
            if (made)
            {
                Check("a file through a junction in the list's folder refused", Refused("jct/x.nsf") && Refused("jct\\x.nsf"));
                Check("a file through a junction below it refused", Refused("sub/jct2/x.nsf"));
                Check("the same file by its own folder still resolves", !Refused("real/x.nsf"));
                string lib = Path.Combine(dir, "junction-lib.gsf");
                File.WriteAllBytes(lib, TestPsf(0x08000000, TestGbaRom(1792), "_lib=jct/y.gsflib\n"));
                bool libRefused; try { MusicEngines.Open(lib); libRefused = false; } catch (InvalidDataException) { libRefused = true; }
                Check("a GSF _lib through a junction refused", libRefused);
                var parsed = MusicPlaylist.Parse("jct/x.nsf::NSF,1\n", dir);
                Check("a list line through a junction keeps an error", parsed.Count == 1 && parsed[0].Error != null && parsed[0].Path.Length == 0);
            }
            // on Android (MusicConsole.LoadData: a document, no folder to read libraries from) a set that names libraries is refused with
            // the desktop message, before any file is read
            string androidMsg = "";
            try { new MusicCore.MusicConsole().LoadData(TestPsf(0x08000000, TestGbaRom(1792), "_lib=lib/x.gsflib\n"), "set.minigsf"); }
            catch (InvalidDataException e) { androidMsg = e.Message; }
            Check("GSF on Android: a set that names libraries needs the desktop app (no library is read)", androidMsg.Contains("needs the desktop app", StringComparison.Ordinal), androidMsg);
            // a file symbolic link (needs the privilege: skipped when it is missing)
            string fileLink = Path.Combine(dir, "linked.nsf");
            bool linked = false;
            try { File.CreateSymbolicLink(fileLink, Path.Combine(real, "x.nsf")); linked = true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or PlatformNotSupportedException) { Console.WriteLine($"  skipped: file symbolic link ({ex.GetType().Name}: no privilege)"); }
            if (linked) Check("a file symbolic link refused (not a plain file)", Refused("linked.nsf"));
        }
        finally
        {
            if (made) { Unlink(deep); Unlink(top); }
            Check("the junctions are removed and their target is kept", !Directory.Exists(top) && File.Exists(Path.Combine(real, "x.nsf")));
        }
    }

    static bool Junction(string link, string target)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            if (p == null) return false;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 && Directory.Exists(link);
        }
        catch (IOException) { return false; }
    }

    /// <summary>Removes a junction without touching its target (rmdir, no /S).</summary>
    static void Unlink(string link)
    {
        if (!Directory.Exists(link)) return;
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c rmdir \"{link}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
        p?.WaitForExit();
    }

    // ------------------------------------------------------------------ NSF tracks in playlists, the player

    /// <summary>A 3-song NSF whose pulse plays a different pitch per song (song n: period 0x100 + 0x40 n), with NSFe-like times absent.</summary>
    internal static byte[] TestNsf(int songs = 3)
    {
        var prg = new byte[0x8000];
        byte[] init = [0xAA, 0xA9, 0x01, 0x8D, 0x15, 0x40, 0xA9, 0xBF, 0x8D, 0x00, 0x40, // TAX; LDA #1; STA $4015; LDA #$BF; STA $4000
            0x8A, 0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 0x8D, 0x02, 0x40, 0xA9, 0x01, 0x8D, 0x03, 0x40, 0x60]; // TXA; ASL x6; STA $4002; LDA #1; STA $4003; RTS
        init.CopyTo(prg, 0);
        prg[0x100] = 0x60; // play: RTS
        return NsfFile.BuildNsf(prg, 0x8000, 0x8000, 0x8100, songs, 1, "Music Test", "NesTest", "2026 public domain");
    }

    static void NsfPlaylists()
    {
        string nsf = WriteFile("test.nsf", TestNsf());
        var engine = MusicEngines.Open(nsf);
        Check("NSF engine: tags", engine.TrackCount == 3 && engine.Tags.Title == "Music Test" && engine.Tags.Artist == "NesTest" && engine.Tags.System == ConsoleSystem.Nes);
        var a = Play(engine, 0, 200); var b = Play(engine, 1, 200); var a2 = Play(engine, 0, 200);
        Check("NSF engine: tracks differ, restart repeats", Peak(a) > 0.05f && Hash(a) != Hash(b) && Hash(a) == Hash(a2), $"({Hash(a):X8} {Hash(b):X8})");

        // a playlist mixing two NSF tracks, with times; gapless change and the fade
        string m3u = WriteFile("list.m3u", System.Text.Encoding.UTF8.GetBytes("# test\ntest.nsf::NSF,2,Second,0:01,,0:00.5\ntest.nsf::NSF,1,First,0:00.5,,0\n"));
        var c = new MusicConsole { SampleRate = 48000 };
        c.Load(m3u);
        var pl = c.Player;
        Check("playlist opens: 2 entries, NSF song 2 first", pl.Entries.Count == 2 && pl.Current?.Track == 1 && pl.TitleOf(pl.Entries[0]) == "Second" && pl.TotalMs == 1500);
        int changes = 0;
        pl.TrackChanged += () => changes++;
        var buf = new float[48000 * 2]; // one second a call
        pl.Render(buf);
        float fadeStart = Peak(buf.AsSpan(48000 - 2400, 2400)), atEnd = 0;
        pl.Render(buf);
        atEnd = Peak(buf.AsSpan(24000 * 2 - 400, 200));
        Check("fade runs over the fade time, next track starts in the same call (gapless)", changes == 1 && pl.Index == 1 && fadeStart > 0.05f && Peak(buf.AsSpan(2 * 21600, 2400)) < fadeStart * 0.5f,
            $"(changes {changes}, index {pl.Index}, before the fade {fadeStart:0.000}, near its end {Peak(buf.AsSpan(2 * 21600, 2400)):0.000})");
        Check("second track plays right after", Peak(buf.AsSpan(24000 * 2 + 200, 2000)) > 0.05f, $"(end-of-fade peak {atEnd:0.000})");
        pl.Render(buf);
        Check("list once: stops after the last track", pl.Stopped && Peak(buf.AsSpan(48000)) == 0);
        pl.Repeat = NsfRepeat.All;
        pl.Start(1);
        pl.Render(buf); pl.Render(buf);
        Check("repeat list wraps to the first", pl.Index is 0 or 1 && !pl.Stopped);
        pl.Repeat = NsfRepeat.One;
        pl.Start(1);
        for (int i = 0; i < 3; i++) pl.Render(buf);
        Check("repeat track keeps playing past its time", pl.Index == 1 && pl.ElapsedMs >= 2900 && Peak(buf) > 0.05f);

        // seeking: the same audio as playing through
        pl.Repeat = NsfRepeat.Off;
        var p2 = new MusicPlayer(MusicEngines.Open) { SampleRate = 48000 };
        p2.Entries.Add(new MusicEntry { Path = nsf, Name = "test.nsf", Format = "NSF", Track = 0, LengthMs = 10_000 });
        p2.Start(0);
        var through = new float[48000 * 2];
        p2.Render(through); // 0-1 s
        p2.Render(through); // 1-2 s
        p2.Seek(1000);
        // the seek runs on its worker: the output is silent until it is done, and the call that applies it renders the frame at the
        // target, so the audio after the seek starts one frame later than the 1 s mark
        var one = new float[2];
        for (int i = 0; p2.SeekPending && i < 100000; i++) { p2.Render(one); Thread.Sleep(1); }
        var seeked = new float[48000 * 2];
        p2.Render(seeked);
        bool same = Hash(seeked.AsSpan(0, 2 * 47999)) == Hash(through.AsSpan(2, 2 * 47999));
        Check("seek back to 1 s gives the same audio", same && Math.Abs(p2.ElapsedMs - 2000) < 1, $"(elapsed {p2.ElapsedMs:0.0} ms)");

        // a whole file expands into its tracks; editing; shuffle; save and reopen
        var p3 = new MusicPlayer(MusicEngines.Open, seed: 7) { SampleRate = 48000 };
        p3.Entries.Add(new MusicEntry { Path = nsf, Name = "test.nsf" });
        p3.Start(0);
        Check("whole-file entry expands to its tracks", p3.Entries.Count == 3 && p3.Entries.All(x => x.Format == "NSF") && p3.Entries.Select(x => x.Track).SequenceEqual([0, 1, 2]));
        p3.Move(0, 2);
        Check("move keeps the playing entry", p3.Index == 2 && p3.Current?.Track == 0 && p3.Entries[0].Track == 1);
        p3.RemoveAt(0);
        Check("remove before the playing entry", p3.Index == 1 && p3.Entries.Count == 2);
        p3.Add(p3.TracksOf(nsf));
        p3.Shuffle = true;
        var order = p3.ShuffleOrder.ToArray();
        Check("shuffle: a permutation starting at the playing entry", order.Length == 5 && order.Distinct().Count() == 5 && order[0] == p3.Index);
        var seen = new HashSet<int> { p3.Index };
        for (int i = 0; i < 4; i++) { p3.Next(); seen.Add(p3.Index); }
        Check("shuffle: next visits every entry once", seen.Count == 5);
        string saved = Path.Combine(_dir, "saved.m3u");
        MusicPlaylist.Save(saved, p3.Entries, "Saved");
        var reopened = MusicPlaylist.Load(saved);
        Check("save and reopen", reopened.Count == 5 && reopened.All(x => x.Error == null && x.Name == "test.nsf")
            && reopened.Select(x => x.Track).SequenceEqual(p3.Entries.Select(x => x.Track)));

        // a missing file and a refused line are skipped, the rest plays
        string bad = WriteFile("bad.m3u", System.Text.Encoding.UTF8.GetBytes("missing.nsf::NSF,1\n../x.nsf\ntest.nsf::NSF,3\n"));
        var c2 = new MusicConsole { SampleRate = 48000 };
        c2.Load(bad);
        Check("unplayable lines skipped", c2.Player.Index == 2 && c2.Player.Entries[0].Error != null && c2.Player.Entries[1].Error != null);
        string none = WriteFile("none.m3u", System.Text.Encoding.UTF8.GetBytes("missing.nsf\n"));
        bool refused; try { new MusicConsole().Load(none); refused = false; } catch (InvalidDataException) { refused = true; }
        Check("a list with nothing playable is refused", refused);

        // the console: a frame's worth of stereo per frame, its state is the position
        var c3 = new MusicConsole { SampleRate = 48000 };
        c3.Load(nsf);
        var fb = new float[4096];
        int got = 0;
        for (int i = 0; i < 60; i++) { c3.RunFrame(); got += c3.ReadSamples(fb); }
        Check("console: one second of stereo in 60 frames", Math.Abs(got - 2 * 48000 * 60 / 60.0988) < 4, $"({got} floats)");
        var st = c3.SaveState();
        for (int i = 0; i < 30; i++) c3.RunFrame();
        c3.LoadState(st);
        Check("console state: back to the saved time", Math.Abs(c3.Player.ElapsedMs - 1000) < 20, $"({c3.Player.ElapsedMs:0} ms)");
        bool stRefused; try { c3.LoadState([1, 2, 3]); stRefused = false; } catch (InvalidDataException) { stRefused = true; }
        Check("console state: a bad state refused", stRefused);

        // offline render and WAV
        var wav = MusicPlayer.RenderEntry(MusicEngines.Open, new MusicEntry { Path = nsf, Name = "test.nsf", Format = "NSF", Track = 2, LengthMs = 300, FadeMs = 100 }, 48000);
        using var ms = new MemoryStream();
        MusicPlayer.WriteWav(ms, wav, 48000);
        Check("offline render: time + fade, stereo WAV", wav.Length == 2 * 48000 * 400 / 1000 && ms.Length == 44 + wav.Length * 2, $"({wav.Length})");
    }

    // ------------------------------------------------------------------ hostile input

    /// <summary>Hostile inputs every parser gets: mutations of the valid samples, under an allocation budget per input.</summary>
    static readonly List<(string Name, byte[] Valid, string Ext)> HostileSamples = [];

    static void Hostile()
    {
        HostileSamples.Insert(0, ("NSF", TestNsf(), ".nsf"));
        var rng = new Random(1234);
        foreach (var (name, valid, ext) in HostileSamples)
        {
            int opened = 0, refused = 0, other = 0;
            long worst = 0;
            string otherMsg = "";
            for (int i = 0; i < 300; i++)
            {
                var d = Mutate(valid, rng, i);
                long before = GC.GetAllocatedBytesForCurrentThread();
                try
                {
                    var e = MusicEngines.Open(d, "fuzz" + ext);
                    var buf = new float[2 * 4800];
                    for (int t = 0; t < Math.Min(e.TrackCount, 2); t++) { e.Start(t, 48000); e.Render(buf); }
                    _ = e.Track(0); _ = e.PlayOrder.Count;
                    opened++;
                }
                catch (InvalidDataException) { refused++; }
                catch (Exception ex) { other++; otherMsg = ex.GetType().Name + ": " + ex.Message; }
                worst = Math.Max(worst, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            Check($"hostile {name}: 300 mutations open or refuse, nothing else", other == 0, $"(opened {opened}, refused {refused}, other {other} {otherMsg})");
            Check($"hostile {name}: allocation per input bounded", worst < 8L << 20, $"(worst {worst >> 20} MB)");
            // a steady state: after the start, a Render call allocates (almost) nothing, so the emulation thread's per-frame work
            // does not feed the collector (the buffers are reused; the first calls may grow them)
            if (MusicEngines.Open(valid, "steady" + ext) is { } steady)
            {
                steady.Start(steady.DefaultTrack, 48000);
                var sbuf = new float[2 * 4800];
                for (int i = 0; i < 3; i++) steady.Render(sbuf);
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10; i++) steady.Render(sbuf);
                long perCall = (GC.GetAllocatedBytesForCurrentThread() - a0) / 10;
                Check($"steady render {name}: at most 1 KB a call after warm-up", perCall <= 1024, $"({perCall} bytes a call)");
            }
        }
        // playlist text
        var text = System.Text.Encoding.UTF8.GetBytes("a.nsf::NSF,3,Title\\, x,2:10,0:20-,5,2\nb.kss::KSS,$0c\nc.vgm\n");
        int bad = 0;
        for (int i = 0; i < 2000; i++)
        {
            var d = Mutate(text, rng, i);
            try { _ = MusicPlaylist.Parse(MusicPlaylist.Decode(d), null); }
            catch (InvalidDataException) { }
            catch (Exception) { bad++; }
        }
        Check("hostile playlists: 2000 mutations parse or refuse", bad == 0);
    }

    /// <summary>A mutation of a valid file: flipped bytes, truncation, extension with junk, or huge header values.</summary>
    static byte[] Mutate(byte[] valid, Random rng, int i)
    {
        var d = (byte[])valid.Clone();
        switch (i % 5)
        {
            case 0: for (int k = 0; k < 1 + rng.Next(8); k++) d[rng.Next(d.Length)] ^= (byte)(1 << rng.Next(8)); break;
            case 1: d = d.AsSpan(0, rng.Next(d.Length)).ToArray(); break;
            case 2: for (int k = 0; k < 4; k++) { int at = rng.Next(Math.Min(d.Length, 0x100)); d[at] = 0xFF; } break;
            case 3: { int at = rng.Next(Math.Min(d.Length, 0x100)); for (int k = 0; k < 4 && at + k < d.Length; k++) d[at + k] = 0xFF; break; }
            default: { var x = new byte[d.Length + rng.Next(64)]; d.CopyTo(x, 0); rng.NextBytes(x.AsSpan(d.Length)); d = x; break; }
        }
        return d;
    }

    // ------------------------------------------------------------------ sweep of the user's rips

    static int Sweep(string root)
    {
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(MusicFormats.IsMusicName).ToList();
        int ok = 0, refused = 0, crashed = 0, silent = 0;
        var byFormat = new SortedDictionary<string, (int Ok, int Refused, int Silent, int Crashed)>();
        var problems = new System.Collections.Concurrent.ConcurrentBag<string>();
        object lk = new();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 2 }, f =>
        {
            string code = MusicFormats.CodeOfName(f);
            int r; // 0 ok, 1 refused, 2 silent, 3 crashed
            try
            {
                var e = MusicEngines.Open(f);
                var buf = new float[48000 * 2 * 5];
                e.Start(e.DefaultTrack, 48000);
                e.Render(buf);
                r = Peak(buf) > 0.001f ? 0 : 2;
                if (r == 2) problems.Add($"silent  {f}");
            }
            catch (InvalidDataException ex) { r = 1; problems.Add($"refused {f}: {ex.Message}"); }
            catch (Exception ex) { r = 3; problems.Add($"CRASH   {f}: {ex.GetType().Name} {ex.Message}"); }
            lock (lk)
            {
                var t = byFormat.GetValueOrDefault(code);
                byFormat[code] = r switch { 0 => (t.Ok + 1, t.Refused, t.Silent, t.Crashed), 1 => (t.Ok, t.Refused + 1, t.Silent, t.Crashed), 2 => (t.Ok, t.Refused, t.Silent + 1, t.Crashed), _ => (t.Ok, t.Refused, t.Silent, t.Crashed + 1) };
                if (r == 0) ok++; else if (r == 1) refused++; else if (r == 2) silent++; else crashed++;
            }
        });
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal)) Console.WriteLine(p);
        foreach (var (k, v) in byFormat) Console.WriteLine($"{k,-4} plays {v.Ok}, silent {v.Silent}, refused {v.Refused}, crashed {v.Crashed}");
        Console.WriteLine($"music sweep: {files.Count} files, {ok} play, {silent} silent, {refused} refused, {crashed} crashed");
        return crashed == 0 ? 0 : 1;
    }
}
