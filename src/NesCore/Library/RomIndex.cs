using System.Globalization;
using System.Text;

namespace NesCore.Library;

/// <summary>Region groups used by the library filter (an entry can be in several, e.g. "(JU)").</summary>
[Flags]
public enum RegionGroup { None = 0, Usa = 1, Europe = 2, Japan = 4, World = 8, Other = 16 }

public enum LibrarySort { Title, LastPlayed, Region, Mapper }

/// <summary>One ROM of a library folder (a row of index.csv, or a file found by the fallback scan).</summary>
public sealed class RomEntry
{
    /// <summary>Display title: the file name without extension and trailing (tags) / [tags], e.g. "Legend of Zelda, The".</summary>
    public string Title = "";
    /// <summary>The trailing tags removed from the title, e.g. "(U) (PRG1)" or "(J) [T+Eng1.03_DvD Translations]".</summary>
    public string Tags = "";
    /// <summary>Normalized sort key: lower case, no diacritics, leading "The"/"A"/"An" moved to the end, leading punctuation dropped.</summary>
    public string SortTitle = "";
    /// <summary>Category as in index.csv ("Games", "_Translations", ...); for scanned folders the top-level subfolder name, "Games" at the top.</summary>
    public string Category = "Games";
    /// <summary>GoodNES region code(s) as written ("U", "JU", "R,PD", ...); may be empty.</summary>
    public string Region = "";
    public RegionGroup Regions;
    public bool Verified;
    /// <summary>iNES mapper number; -1 = unknown / not an iNES file.</summary>
    public int Mapper = -1;
    /// <summary>Path relative to the library root, '/' separated (as in index.csv).</summary>
    public string File = "";
    /// <summary>Full file-system path when the index was loaded from a directory (null for an index parsed from a stream, e.g. Android SAF).</summary>
    public string? FullPath;
    public uint? Crc32, Crc32NoHeader;
    public long Size;
    public string Note = "";
    /// <summary>The index's "game" column (GoodNES game folder), empty for scanned entries.</summary>
    public string Game = "";
    /// <summary>The console the file is for (by its extension; a zip by the file inside when headers are read, else NES).</summary>
    public Systems.ConsoleSystem System = Systems.ConsoleSystem.Nes;
    /// <summary>A music file (a rip, listed under its console) or a music playlist (listed under <see cref="Systems.ConsoleSystem.Music"/>):
    /// the "Music" filter shows them all (<see cref="RomIndex.ShowsUnder"/>).</summary>
    public bool IsMusic;
    /// <summary>"NES", "Game Boy", "Game Boy Color".</summary>
    public string SystemLabel => Systems.ConsoleSystems.Name(System);

    /// <summary>Stable key for favourites / play history: "crc:XXXXXXXX" (CRC32 without the iNES header) when known, else <see cref="PathKey"/>.</summary>
    public string Key = "";
    /// <summary>"path:" key of the full location (lower case, '/' separated).</summary>
    public string PathKey = "";

    internal string Search = "", Squashed = "";
    /// <summary>What the name says about the version (<see cref="GameVersion.Of"/>), read once.</summary>
    internal GameVersion? VersionCache;

    /// <summary>Set for a remembered ROM + patch combination (see <see cref="PatchedGame.Entries"/>); <see cref="FullPath"/> is then the base ROM.</summary>
    public PatchedGame? Patched;
    /// <summary>For a patched entry: the base ROM's own entry when it is in the index (else null).</summary>
    public RomEntry? Base;
    public bool IsPatched => Patched != null;

    public string FileName => File[(File.LastIndexOf('/') + 1)..];
    public string CategoryLabel => RomIndex.CategoryLabel(Category);
    public override string ToString() => File;
}

/// <summary>Filter + sort parameters for <see cref="RomIndex.Query"/>.</summary>
public sealed class LibraryQuery
{
    public string Text = "";
    /// <summary>Category to show (as stored, e.g. "_Homebrew"); null = all.</summary>
    public string? Category = "Games";
    /// <summary>Region groups to show; None = any.</summary>
    public RegionGroup Regions;
    /// <summary>Mapper to show; null = any.</summary>
    public int? Mapper;
    /// <summary>Console to show; null = any.</summary>
    public Systems.ConsoleSystem? System;
    public bool FavouritesOnly, PlayedOnly;
    public LibrarySort Sort;
    public bool Descending;
    /// <summary>While searching with the title sort: best matches first (whole-word-start matches, then the main categories), title order within.</summary>
    public bool RankMatches = true;
}

/// <summary>
/// Host-stored favourites and play history. Keys are <see cref="RomEntry.Key"/> ("crc:..." when the CRC is known, so they survive
/// renames and moves) or "path:..." keys. The hosts persist it (desktop settings.json, Android library file).
/// </summary>
public sealed class LibraryState
{
    public HashSet<string> Favourites = new(StringComparer.Ordinal);
    /// <summary>Key -> last played, unix milliseconds.</summary>
    public Dictionary<string, long> Played = new(StringComparer.Ordinal);

    public bool IsFavourite(RomEntry e) => e.Patched is { } p ? p.Favourite : Favourites.Contains(e.Key) || (e.PathKey.Length > 0 && Favourites.Contains(e.PathKey));

    public long LastPlayed(RomEntry e)
    {
        if (e.Patched is { } p) return p.LastPlayed;
        long t = Played.TryGetValue(e.Key, out var a) ? a : 0;
        if (e.PathKey.Length > 0 && Played.TryGetValue(e.PathKey, out var b) && b > t) t = b;
        return t;
    }

    public bool ToggleFavourite(RomEntry e)
    {
        if (e.Patched is { } p) return p.Favourite = !p.Favourite;
        if (IsFavourite(e)) { Favourites.Remove(e.Key); Favourites.Remove(e.PathKey); return false; }
        Favourites.Add(e.Key);
        return true;
    }

    /// <summary>Records a play under every given key (e.g. the CRC key and the path key); keeps the newest <paramref name="max"/>.</summary>
    public void MarkPlayed(long unixMs, int max, params string?[] keys)
    {
        foreach (var k in keys) if (!string.IsNullOrEmpty(k)) Played[k] = unixMs;
        if (Played.Count > max)
            foreach (var old in Played.OrderByDescending(p => p.Value).Skip(max).Select(p => p.Key).ToList()) Played.Remove(old);
    }
}

/// <summary>
/// A library folder: loaded from its index.csv (written by tools/romset/definitive.py; columns
/// category,game,file,source,region,verified,note,mapper,crc32,crc32_no_header,size) or, without one, by scanning the folder.
/// Search, filters and sorting are pure in-memory operations (a few ms for 3000+ entries).
/// </summary>
public sealed class RomIndex
{
    public const string IndexFileName = "index.csv";
    public static readonly string[] RomExtensions = { ".nes", ".unf", ".unif", ".fds", ".zip", ".nsf", ".nsfe", ".gb", ".gbc", ".sfc", ".smc", ".swc", ".fig", ".st", ".bs", ".gba", ".agb", ".sms", ".mk3", ".gg", ".sg", ".sc", ".md", ".gen", ".smd", ".bin", ".32x", ".vb", ".vboy", ".min", ".pce", ".sgx", ".cue", ".iso", ".pbp", ".7z", ".rom", ".mx1", ".mx2", ".cas", ".dsk", ".chd",
        ".gbs", ".vgm", ".vgz", ".spc", ".sid", ".hes", ".kss", ".sap", ".gsf", ".minigsf", ".m3u" };
    /// <summary>Every built-in system's own extensions (<see cref="Systems.RomFiles.Extensions"/>): the Commodore, Atari computer,
    /// FM Towns, PlayStation and Nintendo 64 types and .qd / .ccd are listed by the scan too, not only inside a zip.</summary>
    static readonly HashSet<string> BuiltInExtensions = new(
        Systems.Platforms.BuiltIn.SelectMany(p => p.Extensions).Select(e => e.ToLowerInvariant()), StringComparer.Ordinal);
    /// <summary>Known categories in display order (others found in a folder are appended).</summary>
    public static readonly string[] KnownCategories = { "Games", "_Translations", "_Homebrew", "_Asia Unlicensed", "_Arcade", "_Prototypes" };

    public string Root = "";
    public List<RomEntry> Entries = new();
    /// <summary>True when loaded from index.csv, false for a folder scan.</summary>
    public bool FromIndex;
    public double LoadMs;

    /// <summary>Categories present, in display order.</summary>
    public List<string> Categories
    {
        get
        {
            var present = Entries.Select(e => e.Category).Distinct().ToHashSet();
            var list = KnownCategories.Where(present.Contains).ToList();
            list.AddRange(present.Except(KnownCategories).OrderBy(c => c, StringComparer.OrdinalIgnoreCase));
            return list;
        }
    }

    public static string CategoryLabel(string cat) => cat.TrimStart('_');

    // ------------------------------------------------------------------ loading
    /// <summary>Loads <paramref name="folder"/>/index.csv if present, else scans the folder.</summary>
    public static RomIndex Load(string folder, bool readHeaders = true, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string csv = Path.Combine(folder, IndexFileName);
        RomIndex idx;
        if (System.IO.File.Exists(csv))
        {
            using var r = new StreamReader(csv, Encoding.UTF8, true);
            idx = Parse(r, folder, true);
        }
        else idx = Scan(folder, readHeaders, ct);
        idx.LoadMs = sw.Elapsed.TotalMilliseconds;
        return idx;
    }

    /// <summary>
    /// Parses an index.csv. <paramref name="root"/> is the folder path (or any root string, e.g. a SAF tree uri);
    /// with <paramref name="fileSystemRoot"/> the entries get a <see cref="RomEntry.FullPath"/>.
    /// </summary>
    public static RomIndex Parse(TextReader reader, string root, bool fileSystemRoot = false)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var idx = new RomIndex { Root = root, FromIndex = true };
        var rows = ReadCsv(reader);
        if (rows.Count == 0) return idx;
        var head = rows[0];
        int Col(string name) => head.FindIndex(h => string.Equals(h.Trim(), name, StringComparison.OrdinalIgnoreCase));
        int cCat = Col("category"), cGame = Col("game"), cFile = Col("file"), cRegion = Col("region"), cVer = Col("verified"), cNote = Col("note"),
            cMapper = Col("mapper"), cCrc = Col("crc32"), cCrcNh = Col("crc32_no_header"), cSize = Col("size");
        if (cFile < 0) throw new InvalidDataException("index.csv has no \"file\" column");
        string Get(List<string> row, int c) => c >= 0 && c < row.Count ? row[c] : "";
        for (int i = 1; i < rows.Count; i++)
        {
            var row = rows[i];
            string file = Get(row, cFile).Replace('\\', '/').Trim();
            if (file.Length == 0) continue;
            var e = new RomEntry
            {
                File = file,
                Category = Get(row, cCat) is { Length: > 0 } cat ? cat : "Games",
                Game = Get(row, cGame),
                Region = Get(row, cRegion),
                Verified = Get(row, cVer).Trim().ToLowerInvariant() is "yes" or "y" or "true" or "1",
                Note = Get(row, cNote),
                Mapper = int.TryParse(Get(row, cMapper), NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? m : -1,
                Crc32 = ParseHex(Get(row, cCrc)),
                Crc32NoHeader = ParseHex(Get(row, cCrcNh)),
                Size = long.TryParse(Get(row, cSize), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sz) ? sz : 0,
                System = NameSystem(Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) + "/" + file),
            };
            if (fileSystemRoot) e.FullPath = Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar));
            Finish(e, root);
            idx.Entries.Add(e);
        }
        idx.LoadMs = sw.Elapsed.TotalMilliseconds;
        return idx;
    }

    /// <summary>Fallback for a folder without index.csv: recursive scan; category = top-level subfolder; region from GoodNES tags.</summary>
    public static RomIndex Scan(string folder, bool readHeaders = true, CancellationToken ct = default)
        => Scan(folder, readHeaders ? new ScanCache(folder) : null, null, ct);

    /// <summary>Progress of <see cref="Scan(string, ScanCache?, Action{ScanProgress}?, CancellationToken, int)"/>.</summary>
    public sealed class ScanProgress
    {
        /// <summary>Files looked at so far and in all (-1 while the folders are still being listed).</summary>
        public int Scanned, Total = -1;
        /// <summary>Games found so far.</summary>
        public int Games;
        /// <summary>Files actually opened so far (the rest came from the cache).</summary>
        public int Opened;
        /// <summary>The games found since the previous report.</summary>
        public IReadOnlyList<RomEntry> Added = Array.Empty<RomEntry>();
        public bool Done;
    }

    /// <summary>How often <see cref="Scan(string, ScanCache?, Action{ScanProgress}?, CancellationToken, int)"/> reports.</summary>
    public static int ProgressIntervalMs { get; set; } = 250;
    /// <summary>Tests only: a pause before each file is opened, so a scan of a small folder lasts long enough to report progress
    /// part way (a fast disk opens 40 small files before the first progress check). 0 in the apps.</summary>
    public static int ProbeDelayMs { get; set; }

    /// <summary>
    /// Scans a folder without index.csv. Folders named after a system this app does not run (No-Intro / Redump names such as
    /// "Sega - Mega Drive - Genesis" or "Nintendo - Game Boy Advance", see <see cref="FolderHint"/>) are skipped without being
    /// listed. Each remaining file is probed (<see cref="Systems.RomProbe"/>) unless <paramref name="cache"/> already knows it
    /// with the same size and time; files that are not games for this app (a zip with nothing of ours in it) are left out.
    /// Probes run on up to <paramref name="threads"/> below-normal threads; <paramref name="progress"/> gets the games found
    /// in batches every <see cref="ProgressIntervalMs"/> and a last report with Done (on the calling thread). With a null
    /// cache, files are listed by name only. Cancelling returns what was found so far.
    /// </summary>
    public static RomIndex Scan(string folder, ScanCache? cache, Action<ScanProgress>? progress, CancellationToken ct, int threads = 2)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var idx = new RomIndex { Root = folder };
        var st = new ScanProgress();
        var found = new List<RomEntry>();
        int reported = 0;
        long lastReport = 0;
        void Report(bool done)
        {
            if (progress == null) return;
            if (!done && sw.ElapsedMilliseconds - lastReport < ProgressIntervalMs) return;
            lastReport = sw.ElapsedMilliseconds;
            lock (found)
            {
                st.Added = found.Skip(reported).ToList();
                reported = found.Count;
                st.Games = found.Count;
            }
            st.Done = done;
            progress(st);
        }

        // 1. list the files (names, sizes and times come with the listing: no file is opened)
        var files = new List<(string rel, string full, long size, long mod)>();
        var dirs = new Stack<(string path, int depth)>();
        dirs.Push((folder, 0));
        while (dirs.Count > 0 && !ct.IsCancellationRequested)
        {
            var (dir, depth) = dirs.Pop();
            var di = new DirectoryInfo(dir);
            try
            {
                foreach (var info in di.EnumerateFileSystemInfos())
                {
                    if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    if (info is DirectoryInfo sub)
                    {
                        if (depth < 8 && !FolderHint(sub.Name).Skip) dirs.Push((sub.FullName, depth + 1));
                    }
                    else if (info is FileInfo fi && IsRom(fi.Name))
                        files.Add((Path.GetRelativePath(folder, fi.FullName).Replace('\\', '/'), fi.FullName, fi.Length, fi.LastWriteTimeUtc.Ticks));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { } // unreadable folder: skipped
            st.Scanned = files.Count;
            Report(false);
        }
        files.Sort((a, b) => string.Compare(a.rel, b.rel, StringComparison.OrdinalIgnoreCase));
        st.Total = files.Count;
        st.Scanned = 0;

        RomEntry Make((string rel, string full, long size, long mod) f, Systems.RomProbe? probe)
        {
            var e = ScannedEntry(f.rel, probe);
            e.FullPath = f.full;
            e.Size = f.size;
            Finish(e, folder);
            return e;
        }
        var results = new RomEntry?[files.Count];
        void Done(int i, RomEntry? e)
        {
            results[i] = e;
            lock (found) { if (e != null) found.Add(e); }
            Interlocked.Increment(ref st.Scanned);
        }

        // the scanned folder's own name counts for the Game & Watch folder rule (WithFolder)
        string top = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) + "/";

        // 2. what the cache knows (or, without one, the names) costs nothing
        var misses = new List<int>();
        for (int i = 0; i < files.Count && !ct.IsCancellationRequested; i++)
        {
            var f = files[i];
            if (cache == null)
                Done(i, IsUnknownBin(top + f.rel) || (IsM3u(f.rel) && !Music.MusicPlaylist.IsMusicPlaylist(f.full)) ? null
                    : Make(f, Systems.RomFiles.SystemOfName(f.rel) == null && Systems.RomFiles.InGameAndWatchFolder(top + f.rel) ? new(Systems.ConsoleSystem.GameAndWatch, -1) : null));
            else if (cache.TryGet(f.rel, f.size, f.mod, out var hit))
            {
                var p = WithFolder(top + f.rel, hit.Probe);
                Done(i, p.System == null ? null : Make(f, p));
            }
            else misses.Add(i);
        }
        Report(false);

        // 3. open the new and changed files on a few low-priority threads
        if (misses.Count > 0 && cache != null)
        {
            int next = -1;
            void Worker()
            {
                int k;
                while (!ct.IsCancellationRequested && (k = Interlocked.Increment(ref next)) < misses.Count)
                {
                    int i = misses[k];
                    var f = files[i];
                    if (ProbeDelayMs > 0) Thread.Sleep(ProbeDelayMs);
                    var probe = Systems.RomProbe.OfFile(f.full);
                    Interlocked.Increment(ref st.Opened);
                    cache.Set(f.rel, new ScanCache.Item(f.size, f.mod, probe));
                    probe = WithFolder(top + f.rel, probe);
                    Done(i, probe.System == null ? null : Make(f, probe));
                }
            }
            var pool = Enumerable.Range(0, Math.Clamp(threads, 1, 8))
                .Select(_ => new Thread(Worker) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Library scan" }).ToList();
            foreach (var t in pool) t.Start();
            foreach (var t in pool)
                while (!t.Join(Math.Max(10, ProgressIntervalMs / 2))) Report(false);
        }

        if (!ct.IsCancellationRequested) cache?.RetainOnly(files.Select(f => f.rel).ToHashSet(StringComparer.Ordinal));
        foreach (var e in results) if (e != null) idx.Entries.Add(e);
        idx.LoadMs = sw.Elapsed.TotalMilliseconds;
        Report(true);
        return idx;
    }

    /// <summary>
    /// The list a <paramref name="cache"/> remembers, without touching the folder (shown at once while a rescan checks for changes).
    /// </summary>
    public static RomIndex FromCache(string folder, ScanCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var idx = new RomIndex { Root = folder };
        foreach (var (rel, it) in cache.Snapshot())
        {
            if (it.Probe.System == null) continue;
            var e = ScannedEntry(rel, it.Probe);
            e.FullPath = Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar));
            e.Size = it.Size;
            Finish(e, folder);
            idx.Entries.Add(e);
        }
        idx.LoadMs = sw.Elapsed.TotalMilliseconds;
        return idx;
    }

    /// <summary>What a folder's name says. No-Intro and Redump folders are named "Maker - System": a system of
    /// <see cref="SetSystems"/> this app does not run yet, or another system of a known maker, is <see cref="FolderInfo.Skip"/> (its
    /// files are not even listed); one it runs gives its <see cref="FolderInfo.System"/>. Any other folder name (including
    /// "Nintendo - " folders that are not a known system, e.g. "Nintendo - Hacks") says nothing.</summary>
    public static FolderInfo FolderHint(string folderName)
    {
        ArgumentNullException.ThrowIfNull(folderName);
        string n = folderName.Trim();
        if (Systems.Platforms.FolderSystem(n) is { } plugin) return new FolderInfo(false, plugin); // a plugin platform's folder
        int dash = n.IndexOf(" - ", StringComparison.Ordinal);
        if (dash <= 0 || !SetMakers.Contains(n[..dash])) return default;
        int paren = n.IndexOf(" (", dash, StringComparison.Ordinal);
        string bare = paren > 0 ? n[..paren] : n;
        if (SetSystems.TryGetValue(bare, out var sys)) return sys is { } s ? new FolderInfo(false, s) : new FolderInfo(true, null);
        return n[..dash] == "Nintendo" ? default : new FolderInfo(true, null);
    }

    /// <summary>
    /// The one place that says which No-Intro / Redump system folders the library lists: the system the app runs them as, or null
    /// for one it cannot run yet (skipped). Turning a system on (when its core is wired into the apps) is changing its null here.
    /// Makers' other systems (Sega's later ones, Atari, NEC, ...) are skipped without being listed.
    /// </summary>
    static readonly Dictionary<string, Systems.ConsoleSystem?> SetSystems = new(StringComparer.OrdinalIgnoreCase) // "Sony - Playstation" too
    {
        ["Nintendo - Nintendo Entertainment System"] = Systems.ConsoleSystem.Nes,
        ["Nintendo - Family Computer"] = Systems.ConsoleSystem.Nes,
        ["Nintendo - Family Computer Disk System"] = Systems.ConsoleSystem.Nes,
        ["Nintendo - Game Boy"] = Systems.ConsoleSystem.GameBoy,
        ["Nintendo - Game Boy Color"] = Systems.ConsoleSystem.GameBoyColor,
        ["Nintendo - Super Nintendo Entertainment System"] = Systems.ConsoleSystem.SuperNes,
        ["Nintendo - Game Boy Advance"] = Systems.ConsoleSystem.GameBoyAdvance,
        ["Sega - SG-1000"] = Systems.ConsoleSystem.Sg1000,
        ["Sega - Master System - Mark III"] = Systems.ConsoleSystem.MasterSystem,
        ["Sega - Game Gear"] = Systems.ConsoleSystem.GameGear,
        ["Sega - Mega Drive - Genesis"] = Systems.ConsoleSystem.MegaDrive,
        ["Commodore - VIC-20"] = Systems.ConsoleSystem.Vic20,
        ["Atari - 8-bit Family"] = Systems.ConsoleSystem.Atari8Bit,
        ["Fujitsu - FM Towns"] = Systems.ConsoleSystem.FmTowns,
        ["Sony - PlayStation"] = Systems.ConsoleSystem.PlayStation,
        ["Commodore - 64"] = Systems.ConsoleSystem.Commodore64, // also "(Tapes)" and "(PP)", the No-Intro Preservation Project's disks
        ["Commodore - Commodore 64"] = Systems.ConsoleSystem.Commodore64, // the name some front ends and collections use
        ["Sega - 32X"] = Systems.ConsoleSystem.Sega32X,
        ["Sega - Mega-CD - Sega CD"] = Systems.ConsoleSystem.SegaCd,
        ["Sega - Saturn"] = Systems.ConsoleSystem.Saturn,
        ["Microsoft - MSX"] = Systems.ConsoleSystem.Msx,
        ["Microsoft - MSX2"] = Systems.ConsoleSystem.Msx2,
        ["NEC - PC Engine - TurboGrafx-16"] = Systems.ConsoleSystem.PcEngine,
        ["NEC - PC Engine SuperGrafx"] = Systems.ConsoleSystem.SuperGrafx,
        ["NEC - PC Engine CD & TurboGrafx CD"] = Systems.ConsoleSystem.PcEngineCd, // Redump's name
        ["NEC - PC Engine CD-ROM2"] = Systems.ConsoleSystem.PcEngineCd,
        ["Nintendo - Satellaview"] = Systems.ConsoleSystem.SuperNes,
        ["Nintendo - Sufami Turbo"] = Systems.ConsoleSystem.SuperNes,
        ["Nintendo - Nintendo 64"] = Systems.ConsoleSystem.Nintendo64, // also "(BigEndian)" and "(ByteSwapped)", No-Intro's two byte orders
        ["Nintendo - Nintendo 64DD"] = null,
        ["Nintendo - GameCube"] = null,
        ["Nintendo - Wii"] = null,
        ["Nintendo - Wii U"] = null,
        ["Nintendo - Nintendo DS"] = null,
        ["Nintendo - Nintendo DSi"] = null,
        ["Nintendo - Nintendo 3DS"] = null,
        ["Nintendo - New Nintendo 3DS"] = null,
        ["Nintendo - Virtual Boy"] = Systems.ConsoleSystem.VirtualBoy,
        ["Nintendo - Pokemon Mini"] = Systems.ConsoleSystem.PokemonMini,
        ["Nintendo - Game & Watch"] = Systems.ConsoleSystem.GameAndWatch,
        ["Nintendo - Family BASIC"] = null,
        ["Nintendo - Family Computer Network System"] = null,
        ["Nintendo - amiibo"] = null,
        ["Nintendo - e-Reader"] = null,
        ["Nintendo - Switch"] = null,
        ["Nintendo - Play-Yan"] = null,
    };

    /// <summary>The answer of <see cref="FolderHint"/>.</summary>
    public readonly record struct FolderInfo(bool Skip, Systems.ConsoleSystem? System);

    /// <summary>Makers that No-Intro / Redump folder names start with ("Sega - Game Gear").</summary>
    static readonly HashSet<string> SetMakers = new(StringComparer.Ordinal)
    {
        "Acorn", "Amstrad", "APF", "Apple", "Atari", "Bally", "Bandai", "Benesse", "Casio", "Coleco", "Commodore", "Emerson", "Entex",
        "Epoch", "Fairchild", "Fujitsu", "Funtech", "GCE", "Hartung", "Interton", "LeapFrog", "Magnavox", "Mattel", "Microsoft", "NEC",
        "Nintendo", "Nokia", "Panasonic", "Philips", "RCA", "Sega", "Sharp", "Sinclair", "SNK", "Sony", "Thomson", "Tiger", "Tomy",
        "Toshiba", "VTech", "Watara", "Welback", "Yamaha",
    };

    public static bool IsRom(string name)
    {
        string ext = Path.GetExtension(name).ToLowerInvariant();
        return RomExtensions.Contains(ext) || BuiltInExtensions.Contains(ext)
            || Systems.Platforms.PluginExtensions.Contains(ext); // plugin platforms' own extensions
    }

    /// <summary>A scanned file's probe with its folder's say: a .bin or zip that is no game by its content but sits in the Game &amp;
    /// Watch set's folder (<see cref="Systems.RomFiles.InGameAndWatchFolder"/>, '/' separated <paramref name="relPath"/>) is a
    /// Game &amp; Watch program (the dumps carry no header). The Android scan uses it too.</summary>
    public static Systems.RomProbe WithFolder(string relPath, Systems.RomProbe probe) =>
        probe.System == null && Systems.RomFiles.InGameAndWatchFolder(relPath) ? new(Systems.ConsoleSystem.GameAndWatch, -1)
        : probe.System is { } s && Systems.RomFiles.IsMsx(s) ? new(Systems.RomFiles.RefineMsx(relPath), -1) // an MSX1 file in the MSX2 folder
        : probe.System == Systems.ConsoleSystem.SegaCd && Systems.RomFiles.CdFolderOf(relPath) is { } cd ? new(cd, -1) // a disc by its folder (a PC Engine CD set)
        : probe;

    static bool IsM3u(string name) => name.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase);

    /// <summary>A .bin whose name alone says nothing (outside the Game &amp; Watch folder): not listed by a name-only scan.</summary>
    static bool IsUnknownBin(string relPath) =>
        relPath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) && !Systems.RomFiles.InGameAndWatchFolder(relPath);

    /// <summary>The system a file's name and folders say (NES when nothing does).</summary>
    static Systems.ConsoleSystem NameSystem(string relPath) =>
        Systems.RomFiles.SystemOfName(relPath) ?? Music.MusicFormats.SystemOfName(relPath)
        ?? (relPath.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase) ? Systems.ConsoleSystem.Music : (Systems.ConsoleSystem?)null) ?? (Systems.RomFiles.InGameAndWatchFolder(relPath) ? Systems.ConsoleSystem.GameAndWatch : Systems.ConsoleSystem.Nes);

    /// <summary>
    /// The entry of a scanned file at <paramref name="relPath"/> ('/' separated, relative to the scanned folder): category from the
    /// top-level folder, region and "[!]" from the name (GoodNES and No-Intro tags), system and mapper from <paramref name="probe"/>
    /// (else from the name; a zip counts as NES until probed). No file access, so the Android scan (SAF documents) builds its
    /// entries with it too; call <see cref="Complete"/> afterwards.
    /// </summary>
    public static RomEntry ScannedEntry(string relPath, Systems.RomProbe? probe)
    {
        ArgumentNullException.ThrowIfNull(relPath);
        int slash = relPath.IndexOf('/');
        string name = relPath[(relPath.LastIndexOf('/') + 1)..];
        var e = new RomEntry { File = relPath, Category = slash > 0 ? relPath[..slash] : "Games" };
        e.Region = RegionFromFileName(name);
        e.Verified = name.Contains("[!]", StringComparison.Ordinal);
        e.System = probe?.System ?? NameSystem(relPath);
        if (probe is { } p && p.System == Systems.ConsoleSystem.Nes) e.Mapper = p.Mapper;
        e.IsMusic = Music.MusicFormats.IsMusicName(name) || e.System == Systems.ConsoleSystem.Music;
        return e;
    }

    /// <summary>Fills the derived fields of an entry made by <see cref="ScannedEntry"/> (title, sort key, regions, keys, search text);
    /// <paramref name="root"/> is the folder path or uri the entry's <see cref="RomEntry.File"/> is relative to.</summary>
    public static void Complete(RomEntry e, string root)
    {
        ArgumentNullException.ThrowIfNull(e);
        Finish(e, root);
    }

    static void Finish(RomEntry e, string root)
    {
        (e.Title, e.Tags) = SplitTitle(e.FileName);
        e.SortTitle = SortKey(e.Title);
        e.Regions = ParseRegion(e.Region);
        string full = e.FullPath ?? (root.TrimEnd('/', '\\') + "/" + e.File);
        e.PathKey = PathKey(full);
        e.Key = e.Crc32NoHeader is uint c ? CrcKey(c) : e.PathKey;
        SetSearchText(e, e.Title + " " + e.Tags);
    }

    /// <summary>Sets the text a search matches against (folded and squashed forms).</summary>
    public static void SetSearchText(RomEntry e, string text)
    {
        e.Search = Fold(text);
        e.Squashed = Squash(e.Search);
    }

    static uint? ParseHex(string s) => uint.TryParse(s.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>RFC 4180 CSV: quoted fields, doubled quotes, separators and line breaks inside quotes; CRLF or LF.</summary>
    public static List<List<string>> ReadCsv(TextReader r)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var sb = new StringBuilder();
        bool inQ = false, any = false;
        int ch;
        while ((ch = r.Read()) >= 0)
        {
            char c = (char)ch;
            if (inQ)
            {
                if (c == '"')
                {
                    if (r.Peek() == '"') { r.Read(); sb.Append('"'); }
                    else inQ = false;
                }
                else sb.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': inQ = true; any = true; break;
                case ',': row.Add(sb.ToString()); sb.Clear(); any = true; break;
                case '\r': break;
                case '\n':
                    if (any || sb.Length > 0) { row.Add(sb.ToString()); rows.Add(row); }
                    row = new List<string>(row.Count); sb.Clear(); any = false;
                    break;
                default: sb.Append(c); any = true; break;
            }
        }
        if (any || sb.Length > 0) { row.Add(sb.ToString()); rows.Add(row); }
        if (rows.Count > 0 && rows[0].Count > 0 && rows[0][0].Length > 0 && rows[0][0][0] == '﻿') rows[0][0] = rows[0][0][1..];
        return rows;
    }

    // ------------------------------------------------------------------ names, regions, keys
    /// <summary>"Legend of Zelda, The (U) (PRG1).nes" -> ("Legend of Zelda, The", "(U) (PRG1)").</summary>
    public static (string title, string tags) SplitTitle(string fileName)
    {
        string s = Path.GetFileNameWithoutExtension(fileName).Trim();
        int end = s.Length;
        while (end > 0)
        {
            int e = end;
            while (e > 0 && s[e - 1] == ' ') e--;
            if (e == 0) break;
            char close = s[e - 1];
            if (close != ')' && close != ']') break;
            char open = close == ')' ? '(' : '[';
            int o = s.LastIndexOf(open, e - 1);
            if (o <= 0) break;   // the whole name is a tag: keep it
            end = o;
        }
        string title = s[..end].TrimEnd();
        if (title.Length == 0) return (s, "");
        return (title, s[end..].Trim());
    }

    /// <summary>Sort key: folded, leading punctuation dropped, leading article moved to the end ("the legend of zelda" -> "legend of zelda, the").</summary>
    public static string SortKey(string title)
    {
        string t = Fold(title);
        int i = 0;
        while (i < t.Length && !char.IsLetterOrDigit(t[i])) i++;
        t = t[i..];
        foreach (var art in new[] { "the ", "a ", "an " })
            if (t.StartsWith(art, StringComparison.Ordinal) && t.Length > art.Length)
            {
                string rest = t[art.Length..];
                int cut = rest.IndexOf(" - ", StringComparison.Ordinal);   // "The Foo - Bar" -> "foo, the - bar" like GoodNES names
                return cut > 0 ? rest[..cut] + ", " + art.TrimEnd() + rest[cut..] : rest + ", " + art.TrimEnd();
            }
        return t;
    }

    static readonly HashSet<string> EuropeCodes = new(StringComparer.OrdinalIgnoreCase) { "E", "PAL", "A", "F", "G", "S", "Sw", "I", "NL", "UK", "Gr", "FN", "Fn", "D", "Nl", "No", "Dk" };
    /// <summary>No-Intro region names ("(USA, Europe)", "(Japan)", "(Germany)"): the European countries and Australia count as
    /// Europe, as the GoodNES codes do.</summary>
    static readonly HashSet<string> NoIntroEurope = new(StringComparer.OrdinalIgnoreCase)
    {
        "Europe", "Australia", "Germany", "France", "Spain", "Italy", "Sweden", "Netherlands", "Scandinavia", "UK", "United Kingdom",
        "Denmark", "Norway", "Finland", "Portugal", "Greece", "Austria", "Switzerland", "Belgium", "Ireland", "Poland", "New Zealand",
    };
    static readonly HashSet<string> NoIntroOther = new(StringComparer.OrdinalIgnoreCase)
    {
        "Asia", "Korea", "China", "Taiwan", "Hong Kong", "Brazil", "Canada", "Russia", "Latin America", "Mexico", "Argentina", "India", "Unknown",
    };
    static bool IsNoIntroRegion(string s) => s.Equals("USA", StringComparison.OrdinalIgnoreCase) || s.Equals("Japan", StringComparison.OrdinalIgnoreCase)
        || s.Equals("World", StringComparison.OrdinalIgnoreCase) || NoIntroEurope.Contains(s) || NoIntroOther.Contains(s);
    static readonly HashSet<string> RegionishCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "U", "E", "J", "W", "JU", "UE", "JE", "JUE", "PD", "Unl", "Ch", "PAL", "A", "F", "G", "S", "Sw", "I", "NL", "UK", "K", "R", "B", "HK", "C",
        "Tw", "Gr", "FN", "VS", "HES", "AVE", "Chi", "ChS", "Unk",
    };

    /// <summary>Maps GoodNES region codes ("U", "JU", "R,PD", "PD,PAL", ...) and No-Intro region names ("USA,Europe", "Japan",
    /// "Germany") to filter groups; unknown / empty -> Other.</summary>
    public static RegionGroup ParseRegion(string region)
    {
        ArgumentNullException.ThrowIfNull(region);
        var g = RegionGroup.None;
        foreach (var part in region.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Equals("USA", StringComparison.OrdinalIgnoreCase)) g |= RegionGroup.Usa;
            else if (part.Equals("Japan", StringComparison.OrdinalIgnoreCase)) g |= RegionGroup.Japan;
            else if (part.Equals("World", StringComparison.OrdinalIgnoreCase)) g |= RegionGroup.World;
            else if (NoIntroEurope.Contains(part) && part.Length > 3) g |= RegionGroup.Europe;
        }
        foreach (var raw in region.Split(new[] { ',', ' ', '+' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string c = raw.Trim();
            if (c.Length is > 0 and <= 3 && c.All(ch => ch is 'J' or 'U' or 'E'))
            {
                foreach (char ch in c) g |= ch switch { 'J' => RegionGroup.Japan, 'U' => RegionGroup.Usa, _ => RegionGroup.Europe };
            }
            else if (c == "W") g |= RegionGroup.World;
            else if (EuropeCodes.Contains(c)) g |= RegionGroup.Europe;
        }
        return g == RegionGroup.None ? RegionGroup.Other : g;
    }

    /// <summary>Region code(s) from GoodNES tags or No-Intro region names in a file name: "Foo (JU) [!].nes" -> "JU", "Bar (R) (PD).nes"
    /// -> "R,PD", "Baz (USA, Europe) (Rev 1).zip" -> "USA,Europe"; "" if none.</summary>
    public static string RegionFromFileName(string fileName)
    {
        string s = Path.GetFileNameWithoutExtension(fileName);
        var found = new List<string>();
        int i = 0;
        while ((i = s.IndexOf('(', i)) >= 0)
        {
            int j = s.IndexOf(')', i + 1);
            if (j < 0) break;
            var parts = s[(i + 1)..j].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && (parts.All(RegionishCodes.Contains) || parts.All(IsNoIntroRegion))) found.AddRange(parts);
            i = j + 1;
        }
        return string.Join(",", found.Distinct());
    }

    public static string RegionLabel(RegionGroup g) => g switch
    {
        RegionGroup.Usa => "USA", RegionGroup.Europe => "Europe", RegionGroup.Japan => "Japan", RegionGroup.World => "World", RegionGroup.Other => "Other",
        _ => "All regions",
    };

    public static string CrcKey(uint crc) => "crc:" + crc.ToString("X8", CultureInfo.InvariantCulture);
    public static string PathKey(string fullPathOrUri) => "path:" + fullPathOrUri.Replace('\\', '/').ToLowerInvariant();

    /// <summary>CRC32 of a ROM image the way index.csv's crc32_no_header is computed: iNES files without the 16-byte header (and trainer), others whole.</summary>
    public static uint BodyCrc(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 16 && data[0] == 'N' && data[1] == 'E' && data[2] == 'S' && data[3] == 0x1A)
        {
            int skip = 16 + ((data[6] & 4) != 0 ? 512 : 0);
            return RomPatcher.Crc32(data[Math.Min(skip, data.Length)..]);
        }
        return RomPatcher.Crc32(data);
    }

    /// <summary>Favourite / history key of a loaded ROM image.</summary>
    public static string KeyForRom(ReadOnlySpan<byte> data) => CrcKey(BodyCrc(data));

    /// <summary>Key of a ROM file on disk (zip archives and unreadable files fall back to the path key).</summary>
    public static string KeyForFile(string path)
    {
        try
        {
            if (!Systems.RomFiles.IsArchiveName(path) && new FileInfo(path).Length <= 16 << 20)
                return KeyForRom(System.IO.File.ReadAllBytes(path));
        }
        catch { }
        return PathKey(Path.GetFullPath(path));
    }

    /// <summary>iNES mapper from the file header; -1 if not an iNES file.</summary>
    public static int ReadMapper(string path)
    {
        if (!Path.GetExtension(path).Equals(".nes", StringComparison.OrdinalIgnoreCase)) return -1;
        try
        {
            Span<byte> h = stackalloc byte[16];
            using var f = System.IO.File.OpenRead(path);
            if (f.ReadAtLeast(h, 16, false) < 16 || h[0] != 'N' || h[1] != 'E' || h[2] != 'S' || h[3] != 0x1A) return -1;
            int m = (h[6] >> 4) | (h[7] & 0xF0);
            if ((h[7] & 0x0C) == 0x08) m |= (h[8] & 0x0F) << 8;   // NES 2.0 mapper bits 8-11
            return m;
        }
        catch { return -1; }
    }

    // ------------------------------------------------------------------ search
    /// <summary>Lower case, diacritics removed ("Pokémon" -> "pokemon").</summary>
    public static string Fold(string s)
    {
        bool ascii = true;
        foreach (char c in s) if (c > 0x7F) { ascii = false; break; }
        if (ascii) return s.ToLowerInvariant();
        string d;
        try { d = s.Normalize(NormalizationForm.FormD); } catch { d = s; }
        var sb = new StringBuilder(d.Length);
        foreach (char c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    static string Squash(string folded)
    {
        var sb = new StringBuilder(folded.Length);
        foreach (char c in folded) if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>Splits a query into folded words (all must match).</summary>
    public static string[] SearchWords(string query) => Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>True if every word is a substring of the title (case / diacritic-insensitive; punctuation and spaces optional: "megaman" finds "Mega Man").</summary>
    public static bool Matches(RomEntry e, string[] words)
    {
        foreach (var w in words)
        {
            if (e.Search.Contains(w, StringComparison.Ordinal)) continue;
            var sq = Squash(w);
            if (sq.Length == 0 || !e.Squashed.Contains(sq, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    /// <summary>Same test for any text (e.g. a plain file name).</summary>
    public static bool MatchesText(string text, string[] words)
    {
        if (words.Length == 0) return true;
        string f = Fold(text), sqf = Squash(f);
        foreach (var w in words)
        {
            if (f.Contains(w, StringComparison.Ordinal)) continue;
            var sq = Squash(w);
            if (sq.Length == 0 || !sqf.Contains(sq, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ query
    /// <summary>True when the entry is listed under <paramref name="system"/>: its own console, and every music file and playlist
    /// under <see cref="Systems.ConsoleSystem.Music"/> (the "Music" filter).</summary>
    public static bool ShowsUnder(RomEntry e, Systems.ConsoleSystem system)
    {
        ArgumentNullException.ThrowIfNull(e);
        return e.System == system || (system == Systems.ConsoleSystem.Music && e.IsMusic);
    }

    /// <summary>The systems an entry counts under in the system tiles: its own, and "Music" for a music file.</summary>
    public static IEnumerable<Systems.ConsoleSystem> TileSystems(RomEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        yield return e.System;
        if (e.IsMusic && e.System != Systems.ConsoleSystem.Music) yield return Systems.ConsoleSystem.Music;
    }

    /// <summary>Filters and sorts the entries. <paramref name="state"/> supplies favourites / play history (may be null);
    /// <paramref name="extra"/> entries (e.g. <see cref="PatchedGame.Entries"/>) are filtered and sorted along with the index's own.</summary>
    public List<RomEntry> Query(LibraryQuery q, LibraryState? state = null, IReadOnlyCollection<RomEntry>? extra = null)
    {
        var words = SearchWords(q.Text);
        var res = new List<RomEntry>(Entries.Count + (extra?.Count ?? 0));
        foreach (var e in extra == null ? Entries : Entries.Concat(extra))
        {
            if (q.Category != null && !string.Equals(e.Category, q.Category, StringComparison.OrdinalIgnoreCase)) continue;
            if (q.Regions != RegionGroup.None && (e.Regions & q.Regions) == 0) continue;
            if (q.Mapper is int m && e.Mapper != m) continue;
            if (q.System is { } sys && !ShowsUnder(e, sys)) continue;
            if (q.FavouritesOnly && (state == null || !state.IsFavourite(e))) continue;
            if (q.PlayedOnly && (state == null || state.LastPlayed(e) == 0)) continue;
            if (words.Length > 0 && !Matches(e, words)) continue;
            res.Add(e);
        }
        Sort(res, q.Sort, q.Descending, state);
        if (words.Length > 0 && q.RankMatches && q.Sort == LibrarySort.Title && !q.Descending)
        {
            var rank = new Dictionary<RomEntry, int>(res.Count);
            foreach (var e in res)
            {
                int cat = Array.IndexOf(KnownCategories, e.Category);
                rank[e] = (words.All(w => WordStart(e.Search, w)) ? 0 : 100) + (cat < 0 ? KnownCategories.Length : cat);
            }
            var ranked = res.Select((e, i) => (e, i)).OrderBy(t => rank[t.e]).ThenBy(t => t.i).Select(t => t.e).ToList();
            res = ranked;
        }
        return res;
    }

    // true if w occurs in s at the start of a word
    static bool WordStart(string s, string w)
    {
        for (int i = s.IndexOf(w, StringComparison.Ordinal); i >= 0; i = s.IndexOf(w, i + 1, StringComparison.Ordinal))
            if (i == 0 || !char.IsLetterOrDigit(s[i - 1])) return true;
        return false;
    }

    public static void Sort(List<RomEntry> list, LibrarySort sort, bool descending, LibraryState? state)
    {
        static int ByTitle(RomEntry a, RomEntry b)
        {
            int c = string.CompareOrdinal(a.SortTitle, b.SortTitle);
            return c != 0 ? c : string.CompareOrdinal(a.File, b.File);
        }
        Comparison<RomEntry> cmp = sort switch
        {
            // most recent first; never played last (by title)
            LibrarySort.LastPlayed when state != null => (a, b) =>
            {
                int c = state.LastPlayed(b).CompareTo(state.LastPlayed(a));
                return c != 0 ? c : ByTitle(a, b);
            },
            LibrarySort.Region => (a, b) =>
            {
                int c = RegionRank(a.Regions).CompareTo(RegionRank(b.Regions));
                return c != 0 ? c : ByTitle(a, b);
            },
            LibrarySort.Mapper => (a, b) =>
            {
                int c = (a.Mapper < 0 ? int.MaxValue : a.Mapper).CompareTo(b.Mapper < 0 ? int.MaxValue : b.Mapper);
                return c != 0 ? c : ByTitle(a, b);
            },
            _ => ByTitle,
        };
        list.Sort(descending ? (a, b) => cmp(b, a) : cmp);
    }

    // U, E, J, W, other: the lowest set bit decides
    static int RegionRank(RegionGroup g) => g == RegionGroup.None ? 99 : System.Numerics.BitOperations.TrailingZeroCount((int)g);
}
