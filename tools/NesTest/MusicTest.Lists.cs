using NesCore.Music;

static partial class MusicTest
{
    /// <summary>The list rules the Android app uses for a playlist of its library (a folder it cannot give a path to): the names are bound by a
    /// finder (the app's documents here: synthetic paths), the list is written back by its names, a title is renamed, and the playing file's
    /// tracks are listed. Same rules as the desktop's disk lists; the finder stands in for the folder.</summary>
    static void ListChecks()
    {
        const string root = "/library/tree/";
        string listPath = root + "list.m3u";
        var found = new Dictionary<string, string>(StringComparer.Ordinal) { ["a.nsf"] = root + "a.nsf", ["sub/b.spc"] = root + "sub/b.spc" };
        int finds = 0;
        string? Find(string name) { finds++; return found.TryGetValue(name, out var p) ? p : null; }

        Check("a relative name is a bare name or a path inside the folder; rooted, drive, '..', empty part and colon are not",
            NesCore.Media.PathRules.IsRelativeName("a.nsf") && NesCore.Media.PathRules.IsRelativeName("sub/b.spc") && NesCore.Media.PathRules.IsRelativeName("sub\\b.spc")
            && !NesCore.Media.PathRules.IsRelativeName("/a.nsf") && !NesCore.Media.PathRules.IsRelativeName("C:a.nsf") && !NesCore.Media.PathRules.IsRelativeName("../a.nsf")
            && !NesCore.Media.PathRules.IsRelativeName("sub//b.spc") && !NesCore.Media.PathRules.IsRelativeName("") && !NesCore.Media.PathRules.IsRelativeName("\\\\server\\a.nsf"));

        string text = "# BeamRacer playlist\na.nsf::NSF,2,Second\\, the song,1:10,,5\nsub/b.spc\nmissing.gbs\n/abs.nsf\n../up.nsf\nnotes.txt\nbad.vgm::NOPE!\n";
        var entries = MusicPlaylist.Parse(text, null);
        Check("a playlist read with no folder holds its lines unresolved (a bad format line keeps its error)",
            entries.Count == 7 && entries.All(e => e.Path.Length == 0) && entries[6].Error != null);
        MusicPlaylist.Bind(entries, Find);
        Check("binding gives a found name its path, keeps a missing file as missing, refuses names outside the folder and non-music names",
            entries[0].Path == root + "a.nsf" && entries[0].Error == null && entries[0].Track == 1 && entries[0].Title == "Second, the song"
            && entries[1].Path == root + "sub/b.spc" && entries[1].Error == null
            && entries[2].Path.Length == 0 && (entries[2].Error ?? "").Contains("not found next to it", StringComparison.Ordinal)
            && (entries[3].Error ?? "").Contains("not a file in its folder", StringComparison.Ordinal)
            && (entries[4].Error ?? "").Contains("not a file in its folder", StringComparison.Ordinal)
            && (entries[5].Error ?? "").Contains("not a music file", StringComparison.Ordinal),
            $"(errors: {string.Join(" | ", entries.Select(e => e.Error ?? "-"))})");
        Check("binding asks the finder only for the names that pass the rules (a parse error or a refused name is not searched)",
            finds == 3, $"(finder asked {finds} times)");

        // a list's text: each file by its name relative to the list's folder; a missing file as the list gave it
        string written = MusicPlaylist.Text(listPath, entries, "Mine");
        var back = MusicPlaylist.Parse(written, null);
        Check("the text of a bound list writes the names relative to the folder, the missing line as it was, and the title",
            written.Contains("# @TITLE Mine", StringComparison.Ordinal) && written.Contains("sub/b.spc", StringComparison.Ordinal) && written.Contains("missing.gbs", StringComparison.Ordinal)
            && !written.Contains("/library/", StringComparison.Ordinal),
            $"(text: {written.Replace('\n', '|')})");
        Check("the text reads back to the same names, tracks and titles (a missing entry keeps its name)",
            back.Count == 7 && back[0].Name == "a.nsf" && back[0].Track == 1 && back[0].Title == "Second, the song" && back[1].Name == "sub/b.spc"
            && back[2].Name == "missing.gbs" && back[2].Path.Length == 0,
            $"(read back {back.Count} entries: {string.Join(", ", back.Select(e => e.Name))})");

        Check("a list's title is read from its # @TITLE line (none: null)",
            MusicPlaylist.TitleOf(written) == "Mine" && MusicPlaylist.TitleOf("# BeamRacer playlist\na.nsf\n") is null);

        // a file outside the list's folder cannot be written into it (the same rule as Save)
        var outside = new List<MusicEntry> { new() { Path = "/elsewhere/x.nsf", Name = "x.nsf", Track = -1 } };
        bool refusedOutside = false;
        try { MusicPlaylist.Text(listPath, outside); }
        catch (InvalidDataException) { refusedOutside = true; }
        Check("a text refuses a file outside the list's folder, as Save does", refusedOutside);

        // Save writes exactly the text Text gives (the desktop's list file and the app's document share one writer)
        string saveDir = Path.Combine(_dir, "lists");
        Directory.CreateDirectory(Path.Combine(saveDir, "sub"));
        string saved = Path.Combine(saveDir, "saved.m3u");
        var disk = new List<MusicEntry>
        {
            new() { Path = Path.Combine(saveDir, "sub", "b.spc"), Name = "sub/b.spc", Format = "SPC", Track = 0, Title = "B" },
            new() { Path = "", Name = "gone.nsf", Track = -1 },
        };
        MusicPlaylist.Save(saved, disk, "Disk");
        Check("Save writes the text Text gives, byte for byte",
            File.ReadAllBytes(saved).SequenceEqual(new System.Text.UTF8Encoding(false).GetBytes(MusicPlaylist.Text(saved, disk, "Disk"))));

        // rename: the title is one trimmed line, clipped like a title read from a list; an empty title is the file's own
        var rp = new MusicPlayer(_ => new RampEngine()) { SampleRate = 48000 };
        rp.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = 0 });
        rp.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0 });
        rp.Modified = false;
        rp.Rename(0, "  New\r\nname  ");
        bool oneLine = rp.Entries[0].Title == "New  name" && rp.Modified;
        rp.Rename(0, new string('x', MusicLimits.MaxTextChars + 40));
        bool clipped = rp.Entries[0].Title.Length == MusicLimits.MaxTextChars;
        rp.Rename(1, "Second");
        rp.Rename(1, "");
        rp.Rename(7, "nothing");
        Check("a rename sets one trimmed line, clips it, an empty title is the file's own, and a bad index changes nothing",
            oneLine && clipped && rp.Entries[1].Title.Length == 0 && rp.Entries.Count == 2,
            $"(title {rp.Entries[0].Title.Length} chars, one line {oneLine}, clipped {clipped})");

        // the playing file's tracks: every track of the file as an entry of that file, none when no file plays (no read)
        var mp = new MusicPlayer(_ => new TracksEngine(3)) { SampleRate = 48000 };
        mp.Entries.Add(new MusicEntry { Path = "multi.ramp", Name = "multi.ramp", Track = -1 });
        bool noneBefore = mp.CurrentFileTracks().Count == 0;
        mp.Start(0);
        var tracks = mp.CurrentFileTracks();
        Check("the playing file's tracks are listed as entries of that file, and none before a file plays",
            noneBefore && tracks.Count == 3 && tracks.Select(t => t.Track).SequenceEqual(new[] { 0, 1, 2 }) && tracks.All(t => t.Path == "multi.ramp"),
            $"(before {noneBefore}, tracks {tracks.Count})");
    }
}
