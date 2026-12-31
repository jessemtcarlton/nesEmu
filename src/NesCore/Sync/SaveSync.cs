using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NesCore.Sync;

/// <summary>A file in a sync store: name (no folders), size and last-modified time (UTC).</summary>
public readonly record struct SyncFileInfo(string Name, long Size, DateTime ModifiedUtc);

/// <summary>
/// A flat folder of save files: the app's own save folder, or the user's sync folder (a plain directory on Windows, e.g. inside
/// Google Drive / OneDrive / Syncthing; a Storage Access Framework tree on Android).
/// </summary>
public interface ISyncStore
{
    /// <summary>Files directly in the folder (only <see cref="SaveSync.IsSyncFile"/> names matter; others may be listed too).</summary>
    IReadOnlyList<SyncFileInfo> List();
    byte[] Read(string name);
    /// <summary>Creates or replaces a file. <paramref name="modifiedUtc"/> is the source's time, applied where the store can set it;
    /// returns the file's info as stored (the time the store actually recorded).</summary>
    SyncFileInfo Write(string name, byte[] data, DateTime modifiedUtc);
    void Delete(string name);
}

/// <summary>A directory on the local file system (the save folder, or a synced folder on Windows).</summary>
public sealed class DirectorySyncStore : ISyncStore
{
    public readonly string Dir;
    public DirectorySyncStore(string dir) { Dir = dir; }

    public IReadOnlyList<SyncFileInfo> List()
    {
        var l = new List<SyncFileInfo>();
        if (!Directory.Exists(Dir)) return l;
        foreach (var f in new DirectoryInfo(Dir).EnumerateFiles())
            if (SaveSync.IsSyncFile(f.Name)) l.Add(new SyncFileInfo(f.Name, f.Length, f.LastWriteTimeUtc));
        return l;
    }

    public byte[] Read(string name) => File.ReadAllBytes(Path.Combine(Dir, name));

    public SyncFileInfo Write(string name, byte[] data, DateTime modifiedUtc)
    {
        Directory.CreateDirectory(Dir);
        string path = Path.Combine(Dir, name), tmp = path + ".synctmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, true); // a reader never sees a half-written save
        try { File.SetLastWriteTimeUtc(path, modifiedUtc); } catch { }
        var fi = new FileInfo(path);
        return new SyncFileInfo(name, fi.Length, fi.LastWriteTimeUtc);
    }

    public void Delete(string name) => File.Delete(Path.Combine(Dir, name));
}

/// <summary>
/// What both sides looked like after the last sync, per file (size + time on each side), so a later run can tell which side
/// changed. Stored as a small text file next to the local saves; it belongs to one sync folder (<see cref="Target"/>).
/// </summary>
public sealed class SyncManifest
{
    public readonly record struct Entry(long LocalSize, long LocalTicks, long RemoteSize, long RemoteTicks);

    public string Target = "";
    public readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Loads the manifest for <paramref name="target"/> (the sync folder's identity); a manifest of another folder or a
    /// missing / unreadable file gives an empty one (the next run then compares contents and times only).</summary>
    public static SyncManifest Load(string path, string target)
    {
        var m = new SyncManifest { Target = target };
        try
        {
            if (!File.Exists(path)) return m;
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length == 0 || lines[0] != "#target\t" + target) return m;
            foreach (var line in lines.Skip(1))
            {
                var f = line.Split('\t');
                if (f.Length != 5) continue;
                if (long.TryParse(f[1], CultureInfo.InvariantCulture, out var ls) && long.TryParse(f[2], CultureInfo.InvariantCulture, out var lt)
                    && long.TryParse(f[3], CultureInfo.InvariantCulture, out var rs) && long.TryParse(f[4], CultureInfo.InvariantCulture, out var rt))
                    m.Entries[f[0]] = new Entry(ls, lt, rs, rt);
            }
        }
        catch { }
        return m;
    }

    public void Save(string path)
    {
        var sb = new StringBuilder();
        sb.Append("#target\t").Append(Target).Append('\n');
        foreach (var (k, e) in Entries.OrderBy(k => k.Key, StringComparer.Ordinal))
            sb.Append(k).Append('\t').Append(e.LocalSize.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(e.LocalTicks.ToString(CultureInfo.InvariantCulture))
              .Append('\t').Append(e.RemoteSize.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(e.RemoteTicks.ToString(CultureInfo.InvariantCulture)).Append('\n');
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path + ".tmp", sb.ToString(), new UTF8Encoding(false));
        File.Move(path + ".tmp", path, true);
    }
}

/// <summary>Outcome of a sync run (names of the main files: "Game.sav", "Game.ss1"; their sidecars travel with them).</summary>
public sealed class SyncReport
{
    public readonly List<string> Pushed = new(), Pulled = new(), Conflicts = new(), Errors = new();
    public int Unchanged;
    public bool Changed => Pushed.Count + Pulled.Count > 0;

    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Pulled.Count > 0) parts.Add(Pulled.Count + " downloaded");
            if (Pushed.Count > 0) parts.Add(Pushed.Count + " uploaded");
            if (Conflicts.Count > 0) parts.Add(Conflicts.Count + " conflict" + (Conflicts.Count == 1 ? "" : "s") + " (newest kept)");
            if (Errors.Count > 0) parts.Add(Errors.Count + " error" + (Errors.Count == 1 ? "" : "s") + ": " + Errors[0]);
            return parts.Count == 0 ? "Saves are in sync (" + Unchanged + " files)" : string.Join(", ", parts);
        }
    }
}

/// <summary>
/// Mirrors battery saves and save states between the app's save folder and a user-chosen sync folder, both ways.
/// File names and formats are the ones both apps already use ("&lt;game&gt;.sav", "&lt;game&gt;.fds.sav", "&lt;game&gt;.ss0".."ss9" with
/// their ".mv" movie marker and ".png" thumbnail), so a folder can be shared by the Windows and the Android app.
/// Rules: a file changed on one side only (since the last sync, see <see cref="SyncManifest"/>) is copied to the other side;
/// changed on both sides (or never synced and different) = a conflict: the newer file wins and the older one is handed to
/// <c>keepLoser</c> (the apps keep it in a "sync-conflicts" folder). Deletions are not mirrored: a file missing on one side
/// is copied back from the other.
/// </summary>
public static class SaveSync
{
    static readonly Regex StateRx = new(@"\.ss\d$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex SidecarRx = new(@"^(.*\.ss\d)\.(mv|png)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly string[] SidecarSuffixes = { ".mv", ".png" };

    /// <summary>Battery save (.sav; .srm for Super NES games; .mcr, a PlayStation game's memory cards, and the shared cards'
    /// file), FDS disk save, save state or a state's sidecar (movie marker / thumbnail).</summary>
    public static bool IsSyncFile(string name) => IsBattery(name) || StateRx.IsMatch(name) || SidecarRx.IsMatch(name);

    static bool IsBattery(string name) => name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".srm", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".mcr", StringComparison.OrdinalIgnoreCase);

    /// <summary>The PlayStation's shared memory cards (<see cref="MemoryCards.Ps1CardChoice.SharedFile"/>): any PlayStation game
    /// may use them, so a sync of one game takes them too.</summary>
    public static bool IsSharedCards(string name) => string.Equals(name, MemoryCards.Ps1CardChoice.SharedFile, StringComparison.OrdinalIgnoreCase);

    /// <summary>The game identity (save base name) a sync file belongs to, or null.</summary>
    public static string? GameOf(string name)
    {
        if (name.EndsWith(".fds.sav", StringComparison.OrdinalIgnoreCase)) return name[..^8];
        if (IsBattery(name)) return name[..^4];
        var sc = SidecarRx.Match(name);
        if (sc.Success) name = sc.Groups[1].Value;
        return StateRx.IsMatch(name) ? name[..^4] : null;
    }

    static string? SidecarMain(string name) { var m = SidecarRx.Match(name); return m.Success ? m.Groups[1].Value : null; }

    /// <summary>Runs one sync. <paramref name="game"/>: only the files of that game identity (null = all). Per-file errors are
    /// reported, not thrown; a failing listing (folder gone, permission revoked) throws.</summary>
    public static SyncReport Run(ISyncStore local, ISyncStore remote, SyncManifest manifest, string? game = null,
                                 Action<string, byte[]>? keepLoser = null, CancellationToken ct = default)
    {
        var rep = new SyncReport();
        bool Want(string n) => IsSyncFile(n) && (game == null || string.Equals(GameOf(n), game, StringComparison.OrdinalIgnoreCase) || IsSharedCards(n));
        var L = Index(local.List(), Want);
        var R = Index(remote.List(), Want);
        var mains = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in L.Keys.Concat(R.Keys)) if (SidecarMain(n) == null) mains.Add(n);
        if (game == null) // forget files gone from both sides
            foreach (var k in manifest.Entries.Keys.ToList()) if (!L.ContainsKey(k) && !R.ContainsKey(k)) manifest.Entries.Remove(k);

        foreach (var name in mains)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                bool hasL = L.TryGetValue(name, out var l), hasR = R.TryGetValue(name, out var r);
                bool hasM = manifest.Entries.TryGetValue(name, out var m);
                bool push;
                byte[]? lData = null, rData = null;
                if (!hasR) push = true;
                else if (!hasL) push = false;
                else
                {
                    bool lCh = !hasM || l.Size != m.LocalSize || l.ModifiedUtc.Ticks != m.LocalTicks;
                    bool rCh = !hasM || r.Size != m.RemoteSize || r.ModifiedUtc.Ticks != m.RemoteTicks;
                    if (!lCh && !rCh) { rep.Unchanged++; continue; }
                    if (lCh != rCh) push = lCh;
                    else
                    {
                        lData = local.Read(name); rData = remote.Read(name);
                        if (lData.AsSpan().SequenceEqual(rData))
                        {
                            manifest.Entries[name] = new SyncManifest.Entry(l.Size, l.ModifiedUtc.Ticks, r.Size, r.ModifiedUtc.Ticks);
                            rep.Unchanged++;
                            continue;
                        }
                        push = l.ModifiedUtc >= r.ModifiedUtc; // newest wins (a tie keeps this device's file)
                        rep.Conflicts.Add(name);
                        try { keepLoser?.Invoke(name, push ? rData : lData); } catch { }
                    }
                }
                var (src, dst, srcIdx, dstIdx, srcInfo) = push ? (local, remote, L, R, l) : (remote, local, R, L, r);
                var data = (push ? lData : rData) ?? src.Read(name);
                var written = dst.Write(name, data, srcInfo.ModifiedUtc);
                foreach (var sfx in SidecarSuffixes) // the state's movie marker and thumbnail follow it (or go, if the source has none)
                {
                    string sc = name + sfx;
                    if (srcIdx.TryGetValue(sc, out var si)) dst.Write(sc, src.Read(sc), si.ModifiedUtc);
                    else if (dstIdx.ContainsKey(sc)) dst.Delete(sc);
                }
                manifest.Entries[name] = push
                    ? new SyncManifest.Entry(l.Size, l.ModifiedUtc.Ticks, written.Size, written.ModifiedUtc.Ticks)
                    : new SyncManifest.Entry(written.Size, written.ModifiedUtc.Ticks, r.Size, r.ModifiedUtc.Ticks);
                (push ? rep.Pushed : rep.Pulled).Add(name);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { rep.Errors.Add(name + ": " + ex.Message); }
        }
        return rep;
    }

    static Dictionary<string, SyncFileInfo> Index(IReadOnlyList<SyncFileInfo> files, Func<string, bool> want)
    {
        var d = new Dictionary<string, SyncFileInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files) if (want(f.Name)) d[f.Name] = f;
        return d;
    }

    /// <summary>A <c>keepLoser</c> that stores the losing side of a conflict as "&lt;dir&gt;/&lt;name&gt;.&lt;UTC time&gt;" (never overwrites).</summary>
    public static Action<string, byte[]> KeepIn(string dir) => (name, data) =>
    {
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + "." + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)), data);
    };

    /// <summary>Writes a save file via a temporary file + rename, so a sync running on another thread never reads (and uploads)
    /// a half-written battery save or state.</summary>
    public static void WriteAtomic(string path, byte[] data)
    {
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, true);
    }

    /// <summary>One sync at a time per process (the apps sync from background threads: on load, after saving, "Sync now").</summary>
    public static readonly object Gate = new();
}
