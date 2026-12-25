using System.Text;
using NesAndroid;
using NesCore.Nsf;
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

    /// <summary>The Android list rules that need no device: the shared rule for adding a track (AppendText), the folder of a document from its
    /// storage ids (MusicFolders, linked from src/NesAndroid), the Save list refusal of another folder, a name written with "\", and a file
    /// that cannot be opened when its entry plays (it is refused and the list goes on).</summary>
    static void FileChecks()
    {
        const string root = "/library/tree/";
        string listPath = root + "list.m3u";
        var track = new MusicEntry { Path = root + "sub/b.spc", Name = "sub/b.spc", Format = "SPC", Track = -1 };

        // AppendText: a track is added to a playlist, or to an empty text; a file that is not a music playlist is refused before anything is written
        string added = MusicPlaylist.AppendText("", listPath, track);
        var addedBack = MusicPlaylist.Parse(added, null);
        Check("adding a track to an empty text writes a playlist with that track by its name in the folder",
            addedBack.Count == 1 && addedBack[0].Name == "sub/b.spc" && added.StartsWith("# BeamRacer playlist", StringComparison.Ordinal));
        string kept = MusicPlaylist.AppendText("# BeamRacer playlist\n# @TITLE Mine\na.nsf::NSF,2,Second\n", listPath, track);
        var keptBack = MusicPlaylist.Parse(kept, null);
        Check("adding a track to a playlist keeps its lines and its # @TITLE, and the track is the last line",
            keptBack.Count == 2 && keptBack[0].Name == "a.nsf" && keptBack[0].Track == 1 && keptBack[1].Name == "sub/b.spc"
            && MusicPlaylist.TitleOf(kept) == "Mine");
        bool binaryRefused = Refuses(() => MusicPlaylist.AppendText("NES\u001a\0\u0001binary", listPath, track));
        bool diskSetRefused = Refuses(() => MusicPlaylist.AppendText("game.nes\nother.nes\n", listPath, track));
        bool notM3uRefused = Refuses(() => MusicPlaylist.AppendText("", root + "list.txt", track));
        bool outsideRefused = Refuses(() => MusicPlaylist.AppendText("", listPath, new MusicEntry { Path = "/elsewhere/x.spc", Name = "x.spc", Track = -1 }));
        bool fullRefused = Refuses(() => MusicPlaylist.AppendText(string.Concat(Enumerable.Repeat("a.nsf\n", MusicLimits.MaxPlaylistEntries)), listPath, track));
        Check("adding a track to a file that is not a music playlist, a disk-set list, a file that is not .m3u, a track outside the folder or a full list is refused",
            binaryRefused && diskSetRefused && notM3uRefused && outsideRefused && fullRefused,
            $"(binary {binaryRefused}, disk set {diskSetRefused}, not m3u {notM3uRefused}, outside {outsideRefused}, full {fullRefused})");

        // a name written with "\" is the file the finder is asked for with "/"
        var backslash = MusicPlaylist.Parse("sub\\b.spc\n", null);
        string? asked = null;
        MusicPlaylist.Bind(backslash, n => { asked = n; return root + "sub/b.spc"; });
        Check("a name written with a backslash is asked of the finder with forward slashes, and binds to its file",
            asked == "sub/b.spc" && backslash[0].Path == root + "sub/b.spc" && backslash[0].Error == null, $"(asked \"{asked}\")");

        // a text's names are written relative to its folder from the file's path (the name the list read is not used)
        var renamed = new MusicEntry { Path = root + "sub/b.spc", Name = "b.spc", Format = "SPC", Track = -1 };
        var back = MusicPlaylist.Parse(MusicPlaylist.Text(listPath, [renamed], null), null);
        Check("a track whose name is only its file name is written with its folder (sub/b.spc) and reads back with it",
            back.Count == 1 && back[0].Name == "sub/b.spc", $"(written as \"{(back.Count > 0 ? back[0].Name : "")}\")");

        // the folder of a document, from the storage ids (MusicFolders, the Android side's pure rule)
        var nested = MusicFolders.FolderOf("primary:Music", "primary:Music/sub/list.m3u", true, out _);
        Check("a document in a subfolder of a library folder has that subfolder as its folder, with its path below the tree",
            nested != null && nested.DirId == "primary:Music/sub" && nested.Rel == "sub/", $"({nested})");
        var direct = MusicFolders.FolderOf("primary:Music", "primary:Music/list.m3u", true, out _);
        Check("a document directly in the library folder has the library folder as its folder",
            direct != null && direct.DirId == "primary:Music" && string.IsNullOrEmpty(direct?.Rel), $"({direct})");
        var sibling = MusicFolders.FolderOf("primary:Music", "primary:Music2/list.m3u", true, out string? siblingRefusal);
        Check("a document of a folder whose name starts with the library folder's (Music2 for Music) is not in the library folder",
            sibling == null && siblingRefusal == MusicFolders.NotInLibrary);
        var volumeSub = MusicFolders.FolderOf("primary:", "primary:Music/list.m3u", true, out _);
        var volumeRoot = MusicFolders.FolderOf("primary:", "primary:list.m3u", true, out _);
        Check("a volume's root tree ('primary:') holds its folders and the files in its root (the rip's folder is found, not refused)",
            volumeSub != null && volumeSub.DirId == "primary:Music" && volumeSub.Rel == "Music/" && volumeRoot != null && volumeRoot.DirId == "primary:" && string.IsNullOrEmpty(volumeRoot.Rel),
            $"(sub {volumeSub}, root {volumeRoot})");
        var notDoc = MusicFolders.FolderOf("primary:Music", "primary:Music/list.m3u", false, out string? notDocRefusal);
        Check("a uri that is not a document of the storage (a file:// or another app's uri) has no folder: refused with the message to open from the library",
            notDoc == null && notDocRefusal == MusicFolders.NotInLibrary);
        var tree = MusicFolders.FolderOf("primary:Music", "primary:Music", true, out _);
        var opaque = MusicFolders.FolderOf("1234-ABCD:Music", "msf:123", true, out string? opaqueRefusal);
        var bare = MusicFolders.FolderOf("1234-ABCD:Music", "123", true, out _);
        Check("the library folder itself, and opaque ids (msf:123, 123) that are not below it, have no folder: refused",
            tree == null && opaque == null && opaqueRefusal == MusicFolders.NotInLibrary && bare == null);
        // an opaque id under a volume's root ("msf:123": no file name, no extension) is refused; a file named in the root ("primary:list.m3u") is not
        var msfRoot = MusicFolders.FolderOf("msf:", "msf:123", true, out string? msfRefusal);
        var namedRoot = MusicFolders.FolderOf("msf:", "msf:list.m3u", true, out _);
        Check("an opaque id in a volume's root ('msf:123') has no folder and is refused; a file named in the root ('msf:list.m3u') is in it",
            msfRoot == null && msfRefusal == MusicFolders.NotInLibrary && namedRoot != null && namedRoot.DirId == "msf:" && string.IsNullOrEmpty(namedRoot?.Rel));
        Check("a Save list in its own folder is saved there, and one in a sibling folder (Music2) or the parent is not",
            MusicFolders.SameFolder("/library/x/Music/list.m3u", "/library/x/Music/")
            && !MusicFolders.SameFolder("/library/x/Music2/list.m3u", "/library/x/Music/")
            && !MusicFolders.SameFolder("/library/x/list.m3u", "/library/x/Music/"));

        // a file that cannot be opened when its entry plays: refused with its message, and the list goes on to its next entry (no exception escapes Render)
        var opens = new Dictionary<string, int>(StringComparer.Ordinal);
        var lf = new MusicPlayer(p =>
        {
            opens[p] = opens.GetValueOrDefault(p) + 1;
            if (p == "b.ramp" && opens[p] == 2) throw new KeyNotFoundException("b.ramp is gone");
            return new RampEngine();
        }) { SampleRate = 48000 };
        foreach (var n in new[] { "b.ramp", "a.ramp", "b.ramp" }) lf.Entries.Add(new MusicEntry { Path = n, Name = n, Track = 0, LengthMs = 1000, FadeMs = 0 });
        Exception? escaped = null;
        lf.Start(0);
        var buf = new float[4096 * 2];
        try { for (int i = 0; i < 2000 && !lf.Stopped; i++) lf.Render(buf); }
        catch (Exception ex) { escaped = ex; }
        // the list played its other entry, then stopped on the refused last entry (Repeat off: a refusal at the end does not wrap, as a track's end does not)
        Check("a file that cannot be opened when its entry plays refuses that entry; the list plays on to it and stops there, nothing escapes Render",
            escaped == null && lf.Entries[2].Error != null && lf.Entries[2].Error!.Contains("gone", StringComparison.Ordinal) && lf.Stopped && lf.Index == 2,
            $"(escaped {escaped?.GetType().Name ?? "none"}, error \"{lf.Entries[2].Error}\", stopped {lf.Stopped}, index {lf.Index})");
    }


    /// <summary>A refused entry moves on as a track that ends does (MusicPlayer.Start): with Repeat list the list wraps to its first playable
    /// entry; with Repeat off or track it moves to the next entry and does not pass the list's end. At the end of the list (Repeat off or
    /// track) the list stops on the refused entry, which keeps its error, as if it had run out.</summary>
    static void StartEndChecks()
    {
        static IMusicEngine Engine(string path) => path == "bad.ramp" ? new StartFailEngine(1, 0) : new RampEngine();
        static MusicPlayer Make(NsfRepeat repeat, params string[] names)
        {
            var pl = new MusicPlayer(Engine) { SampleRate = 48000, Repeat = repeat };
            foreach (var n in names) pl.Entries.Add(new MusicEntry { Path = n, Name = n, Track = 0, LengthMs = 1000, FadeMs = 0 });
            return pl;
        }

        var off = Make(NsfRepeat.Off, "a.ramp", "bad.ramp");
        bool offOk = off.Start(1);
        Check("a refused last entry with Repeat off stops the list on that entry, which keeps its error: no wrap to the first track",
            !offOk && off.Stopped && off.Index == 1 && off.Entries[1].Error != null && off.Entries[0].Error == null,
            $"(started {offOk}, stopped {off.Stopped}, index {off.Index})");

        var all = Make(NsfRepeat.All, "a.ramp", "bad.ramp");
        bool allOk = all.Start(1);
        Check("a refused last entry with Repeat list wraps to the first playable entry, which plays",
            allOk && !all.Stopped && all.Index == 0 && all.Entries[1].Error != null,
            $"(started {allOk}, stopped {all.Stopped}, index {all.Index})");

        var oneMid = Make(NsfRepeat.One, "bad.ramp", "a.ramp");
        bool oneMidOk = oneMid.Start(0);
        Check("a refused track with Repeat track moves to the next entry, which plays",
            oneMidOk && !oneMid.Stopped && oneMid.Index == 1 && oneMid.Entries[0].Error != null,
            $"(started {oneMidOk}, stopped {oneMid.Stopped}, index {oneMid.Index})");

        var oneLast = Make(NsfRepeat.One, "a.ramp", "bad.ramp");
        bool oneLastOk = oneLast.Start(1);
        Check("a refused last entry with Repeat track stops the list on it, with no wrap past the end",
            !oneLastOk && oneLast.Stopped && oneLast.Index == 1 && oneLast.Entries[1].Error != null,
            $"(started {oneLastOk}, stopped {oneLast.Stopped}, index {oneLast.Index})");
    }

    static bool Refuses(Action a)
    {
        try { a(); return false; }
        catch (InvalidDataException) { return true; }
    }

    /// <summary>A list of files: the ones named "bad..." refuse their start (a damaged track), "nre..." throws a NullReferenceException on open (a
    /// bug of an engine or a host), the others play as RAMP tones.</summary>
    static MusicPlayer ListOf(NsfRepeat repeat, params string[] names)
    {
        var pl = new MusicPlayer(path => path.StartsWith("bad", StringComparison.Ordinal) ? new StartFailEngine(1, 0)
            : path.StartsWith("nre", StringComparison.Ordinal) ? Slip() : new RampEngine())
        { SampleRate = 48000, Repeat = repeat };
        foreach (var n in names) pl.Entries.Add(new MusicEntry { Path = n, Name = n, Track = 0, LengthMs = 1000, FadeMs = 0 });
        return pl;
    }

    static IMusicEngine Slip() { string? none = null; _ = none!.Length; return new RampEngine(); } // a real NullReferenceException, as a bug raises it
    /// <summary>The user's steps and the stop at a refused end (MusicPlayer.StartFrom): Next and Previous wrap around the list and skip the entries
    /// that cannot play; the stopped list has no length and no sound, so a seek on it plays nothing.</summary>
    static void StepChecks()
    {
        var buf = new float[4096 * 2];

        var stop = ListOf(NsfRepeat.Off, "a.ramp", "bad.ramp");
        stop.Start(0);
        for (int i = 0; i < 2000 && !stop.Stopped; i++) stop.Render(buf);
        bool stoppedOnBad = stop.Stopped && stop.Index == 1;
        stop.Seek(1000);
        bool pendingAfterSeek = stop.SeekPending; // the guard plans no seek at all
        DrainSeek(stop);
        float stopPeak = 0;
        for (int i = 0; i < 3; i++) { stop.Render(buf); stopPeak = Math.Max(stopPeak, Peak(buf)); }
        Check("a list stopped on a refused entry keeps no engine of the file before it: a seek plays nothing and the list has no length",
            stoppedOnBad && !pendingAfterSeek && !stop.SeekPending && stopPeak == 0 && stop.TotalMs == 0,
            $"(stopped on bad {stoppedOnBad}, seek pending {stop.SeekPending}, peak {stopPeak}, total {stop.TotalMs} ms)");

        var toBad = ListOf(NsfRepeat.Off, "a.ramp", "b.ramp", "bad.ramp");
        toBad.Start(1);
        bool nextWrapped = toBad.Next() && toBad.Index == 0 && !toBad.Stopped;
        Check("Next from the second-last entry onto a refused last entry wraps to the first playable entry, which plays",
            nextWrapped, $"(index {toBad.Index}, stopped {toBad.Stopped})");

        var fromFirst = ListOf(NsfRepeat.Off, "a.ramp", "bad.ramp", "c.ramp");
        fromFirst.Start(0);
        bool prevWrapped = fromFirst.Previous() && fromFirst.Index == 2 && !fromFirst.Stopped;
        Check("Previous from the first entry wraps to the last playable entry, which plays",
            prevWrapped, $"(index {fromFirst.Index}, stopped {fromFirst.Stopped})");

        var backOver = ListOf(NsfRepeat.Off, "a.ramp", "bad.ramp", "c.ramp");
        backOver.Start(2);
        bool skipped = backOver.Previous() && backOver.Index == 0 && !backOver.Stopped;
        Check("Previous from the last entry onto a refused middle entry goes on backward to the first playable entry",
            skipped, $"(index {backOver.Index}, stopped {backOver.Stopped})");

        var nre = ListOf(NsfRepeat.Off, "a.ramp", "nre.ramp");
        nre.Start(0);
        bool refused = !nre.Start(1);
        string nreError = nre.Entries[1].Error ?? "";
        Check("a file whose open throws a bug's exception refuses its entry with the file's name and the type, and nothing escapes",
            refused && nre.Stopped && nreError.Contains("nre.ramp", StringComparison.Ordinal) && nreError.Contains("NullReferenceException", StringComparison.Ordinal)
            , $"(error \"{nreError}\")");
    }

    /// <summary>AppendText keeps the existing text exactly and adds one line; the byte cap refuses a result past MaxPlaylistBytes.</summary>
    static void AppendChecks()
    {
        const string root = "/library/tree/";
        string listPath = root + "list.m3u";
        var track = new MusicEntry { Path = root + "sub/b.spc", Name = "sub/b.spc", Format = "SPC", Track = -1 };

        string existing = "# a comment, kept as it is\n# @TITLE Kept\nbad line:: NOPE!\na.nsf::NSF,2,Second\nx" + new string('q', 5000) + ".nsf\n";
        string kept = MusicPlaylist.AppendText(existing, listPath, track);
        Check("adding a track keeps the existing text exactly (a comment, a title, a bad line and a 5000-character line) and adds one line after it",
            kept == existing + "sub/b.spc\n", $"(length {kept.Length} vs {existing.Length + 10})");
        string noEnd = MusicPlaylist.AppendText("a.nsf", listPath, track);
        Check("a text without a final newline gets one before the track's line", noEnd == "a.nsf\nsub/b.spc\n", $"(\"{noEnd.Replace("\n", "\\n")}\")");

        string probe = MusicPlaylist.AppendText("a.nsf\n", listPath, track);
        int addBytes = Encoding.UTF8.GetByteCount(probe) - 6; // "a.nsf\n" is six bytes
        string Fill(int bytes) => "a.nsf\n#" + new string('p', bytes - 8) + "\n"; // exactly that many bytes, with a music line
        int room = MusicLimits.MaxPlaylistBytes - addBytes;
        string under = MusicPlaylist.AppendText(Fill(room - 10), listPath, track);
        string over = "";
        bool overRefused = false;
        try { over = MusicPlaylist.AppendText(Fill(room + 1), listPath, track); } // one byte past the cap
        catch (InvalidDataException) { overRefused = true; }
        Check("a playlist whose result is 10 bytes under MaxPlaylistBytes is written; one a byte past it is refused as full",
            Encoding.UTF8.GetByteCount(under) == MusicLimits.MaxPlaylistBytes - 10 && overRefused && over.Length == 0,
            $"(under {Encoding.UTF8.GetByteCount(under)} bytes, over refused {overRefused})");
    }

    /// <summary>The Android folder rules that need no device (MusicFolders): a child folder's id, a folder that cannot be listed has no names (its
    /// lines are missing), a name matches its file ignoring case when it is the only one, and the library tree at the top holds a document.</summary>
    static void FolderHelperChecks()
    {
        Check("a child folder of a volume's root is 'primary:Music'; a child of a folder is 'primary:Music/sub'",
            MusicFolders.ChildDirId("primary:", "Music") == "primary:Music" && MusicFolders.ChildDirId("primary:Music", "sub") == "primary:Music/sub");
        var none = MusicFolders.NamesOf(null);
        Check("a folder that cannot be listed (missing, or the provider failed) has no children: a file in it is missing",
            none.Count == 0 && MusicFolders.FindChild(none, "b.spc") == null);
        var listed = MusicFolders.NamesOf(new[] { ("id1", "b.spc"), ("", "empty"), ("id2", "b.spc") });
        Check("a listing keeps the first child of a name and drops rows with no id or no name",
            listed.Count == 1 && listed["b.spc"] == "id1");
        var names = MusicFolders.NamesOf(new[] { ("d1", "Sub.spc"), ("d2", "other.nsf") });
        Check("a file name matches its child ignoring case when that is the only match; the exact name wins; two matches are none",
            MusicFolders.FindChild(names, "sub.spc") == "d1" && MusicFolders.FindChild(names, "Sub.spc") == "d1" && MusicFolders.FindChild(names, "sub.nsf") == null);
        var twins = MusicFolders.NamesOf(new[] { ("t1", "A.spc"), ("t2", "a.spc") });
        Check("two children whose names differ only by case are ambiguous: a name that matches neither exactly is none",
            MusicFolders.FindChild(twins, "A.SPC") == null && MusicFolders.FindChild(twins, "A.spc") == "t1");
        var outer = MusicFolders.OutermostFolderOf(new[] { "primary:Music", "primary:" }, "primary:Music/sub/x.m3u", true);
        var outerRev = MusicFolders.OutermostFolderOf(new[] { "primary:", "primary:Music" }, "primary:Music/sub/x.m3u", true);
        Check("a document in two library trees (a volume and a folder in it) is in the outermost: the volume's root, whichever is listed first",
            outer != null && outer.TreeId == "primary:" && outer.Folder.DirId == "primary:Music/sub" && outer.Folder.Rel == "Music/sub/"
            && outerRev != null && outerRev.TreeId == "primary:", $"(outer {outer?.TreeId}, reversed {outerRev?.TreeId})");
        Check("no library tree holds a document of another storage: no folder",
            MusicFolders.OutermostFolderOf(new[] { "1234-ABCD:Music" }, "primary:Music/x.m3u", true) == null);
    }
}
