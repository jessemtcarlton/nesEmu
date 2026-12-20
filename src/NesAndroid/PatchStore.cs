using Android.Content;
using Android.Provider;
using NesCore.Library;

namespace NesAndroid;

/// <summary>
/// A remembered ROM + patch combination ("patched game") on Android: the shared <see cref="PatchedGame"/> model with SAF document uris
/// as <see cref="PatchedGame.Rom"/> / <see cref="PatchedGame.Patch"/>, plus the display file names (uris carry no usable file name)
/// that give the game its title and its own save files.
/// </summary>
public sealed class PatchRecord
{
    /// <summary>Rom = ROM document uri ("" = not known yet, e.g. migrated from an old version), Patch = patch document uri.</summary>
    public PatchedGame Game = new();
    /// <summary>Display file names of the ROM and the patch ("Zelda (U).nes", "Redux.ips").</summary>
    public string RomFile = "", PatchFile = "";
    /// <summary>RomIndex.KeyForRom of the unpatched ROM (finds its index entry / art, and the ROM opened through another uri).</summary>
    public string? RomKey;

    public string Name => Game.Name.Length > 0 ? Game.Name : PatchedGame.DefaultName(RomFile, PatchFile);
    /// <summary>Base name of the game's own files: "&lt;rom&gt; + &lt;patch&gt;" (see EmulatorHost.SaveBase).</summary>
    public string SaveBase => EmulatorHost.SaveBaseFor(RomFile, PatchFile);
    public bool Is(string romUri, string patchUri) => Game.Rom == romUri && Game.Patch == patchUri;
    public bool OfRom(string romUri, string? romKey) => (Game.Rom.Length > 0 && Game.Rom == romUri) || (romKey != null && RomKey == romKey);
}

/// <summary>
/// Persisted list of patched games (tab separated lines in the app files dir, excluded from backup like library.json since uri grants
/// do not survive a restore). Also migrates the old one-patch-per-ROM preferences ("patch_&lt;rom name&gt;", applied silently on every open).
/// </summary>
public static class PatchStore
{
    const string FileName = "patched.txt";
    static readonly object Gate = new();

    static string PathFor(Context c) => System.IO.Path.Combine(c.FilesDir!.AbsolutePath, FileName);
    static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

    public static List<PatchRecord> Load(Context c)
    {
        var res = new List<PatchRecord>();
        lock (Gate)
        {
            try
            {
                var p = PathFor(c);
                if (File.Exists(p))
                    foreach (var line in File.ReadAllLines(p))
                    {
                        var f = line.Split('\t');
                        if (f.Length < 9 || f[0] != "P" || f[2].Length == 0) continue;
                        res.Add(new PatchRecord
                        {
                            Game = new PatchedGame { Rom = f[1], Patch = f[2], Name = f[5], LastPlayed = long.TryParse(f[6], out var t) ? t : 0, Favourite = f[7] == "1" },
                            RomFile = f[3], PatchFile = f[4], RomKey = f[8].Length > 0 ? f[8] : null,
                        });
                    }
            }
            catch { }
        }
        return res;
    }

    static void Save(Context c, List<PatchRecord> list)
    {
        try
        {
            File.WriteAllLines(PathFor(c), list.Select(r =>
                $"P\t{Clean(r.Game.Rom)}\t{Clean(r.Game.Patch)}\t{Clean(r.RomFile)}\t{Clean(r.PatchFile)}\t{Clean(r.Game.Name)}\t{r.Game.LastPlayed}\t{(r.Game.Favourite ? 1 : 0)}\t{Clean(r.RomKey ?? "")}"));
        }
        catch { }
    }

    static PatchRecord? Find(List<PatchRecord> list, string romUri, string patchUri) => list.FirstOrDefault(r => r.Is(romUri, patchUri));

    /// <summary>The remembered combination, or null.</summary>
    public static PatchRecord? Find(Context c, string romUri, string patchUri) => Find(Load(c), romUri, patchUri);

    /// <summary>Remembered patches of a ROM (same uri, or the same ROM image opened through another uri), most recently played first.</summary>
    public static List<PatchRecord> OfRom(Context c, string romUri, string? romKey) =>
        Load(c).Where(r => r.OfRom(romUri, romKey)).OrderByDescending(r => r.Game.LastPlayed).ToList();

    /// <summary>True if a patched game refers to the uri (its read grant must be kept).</summary>
    public static bool Uses(Context c, string uri) => Load(c).Any(r => r.Game.Rom == uri || r.Game.Patch == uri);

    /// <summary>Records that a patched game was just loaded (adds it the first time). Returns the record.</summary>
    public static PatchRecord Touch(Context c, string romUri, string patchUri, string romFile, string patchFile, string? romKey)
    {
        lock (Gate)
        {
            var list = Load(c);
            var r = Find(list, romUri, patchUri);
            if (r == null) list.Add(r = new PatchRecord { Game = new PatchedGame { Rom = romUri, Patch = patchUri } });
            r.RomFile = romFile; r.PatchFile = patchFile;
            if (romKey != null) r.RomKey = romKey;
            r.Game.LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Save(c, list);
            return r;
        }
    }

    /// <summary>An unpatched ROM was opened: patched games migrated without a known ROM uri adopt it (same file name).</summary>
    public static void AdoptRom(Context c, string romUri, string romFile, string? romKey)
    {
        lock (Gate)
        {
            var list = Load(c);
            bool changed = false;
            foreach (var r in list)
                if (r.Game.Rom.Length == 0 && string.Equals(r.RomFile, romFile, StringComparison.Ordinal)
                    && !list.Any(o => o.Is(romUri, r.Game.Patch)))
                { r.Game.Rom = romUri; r.RomKey ??= romKey; changed = true; }
            if (changed) Save(c, list);
        }
    }

    static void Update(Context c, PatchRecord rec, Action<PatchRecord> change)
    {
        lock (Gate)
        {
            var list = Load(c);
            var r = Find(list, rec.Game.Rom, rec.Game.Patch);
            if (r == null) return;
            change(r);
            change(rec);
            Save(c, list);
        }
    }

    /// <summary>Renames (empty = back to the default "Title [patch]").</summary>
    public static void Rename(Context c, PatchRecord rec, string name) => Update(c, rec, r => r.Game.Name = name.Trim() == PatchedGame.DefaultName(r.RomFile, r.PatchFile) ? "" : name.Trim());
    public static void SetFavourite(Context c, PatchRecord rec, bool on) => Update(c, rec, r => r.Game.Favourite = on);

    /// <summary>Forgets a patched game (its files and saves are kept) and drops uri grants nothing else needs.</summary>
    public static void Remove(Context c, PatchRecord rec)
    {
        lock (Gate)
        {
            var list = Load(c);
            list.RemoveAll(r => r.Is(rec.Game.Rom, rec.Game.Patch));
            Save(c, list);
        }
        // outside our lock: LibraryStore takes its own lock and asks Uses() (lock order LibraryStore -> PatchStore)
        LibraryStore.ReleaseIfUnused(c, rec.Game.Patch);
        if (rec.Game.Rom.Length > 0) LibraryStore.ReleaseIfUnused(c, rec.Game.Rom);
    }

    /// <summary>Display name of a document uri (OpenableColumns.DISPLAY_NAME), else the decoded last path segment.</summary>
    public static string DisplayName(Context c, Android.Net.Uri uri, string fallback)
    {
        try
        {
            using var cur = c.ContentResolver!.Query(uri, new[] { IOpenableColumns.DisplayName }, null, null, null);
            if (cur != null && cur.MoveToFirst())
            {
                int i = cur.GetColumnIndex(IOpenableColumns.DisplayName);
                if (i >= 0) { var n = cur.GetString(i); if (!string.IsNullOrEmpty(n)) return n; }
            }
        }
        catch { }
        var seg = uri.LastPathSegment;
        if (string.IsNullOrEmpty(seg)) return fallback;
        int s = seg.LastIndexOfAny(new[] { '/', ':' });
        return s >= 0 && s < seg.Length - 1 ? seg[(s + 1)..] : seg;
    }

    // ------------------------------------------------------------------ migration of the old per-ROM patch preference
    /// <summary>
    /// Old versions remembered one patch per ROM ("patch_&lt;rom file name&gt;" = patch uri in the main preferences) and applied it silently
    /// whenever that ROM was opened, under the ROM's own save files. Each such preference becomes a patched game (ROM uri taken from the
    /// recently played list by file name; unknown = the entry waits for the ROM to be opened once). The plain-named battery save, states,
    /// cheats, RAM watch and FDS disk save are COPIED to the patched game's names (originals kept, existing targets never overwritten), so
    /// the progress made with the patch follows the patched game. If the ROM opened last was a patched one, the next start reopens it
    /// patched. The old preferences are removed. Returns the number of migrated entries.
    /// </summary>
    public static int MigrateOldPrefs(Context c, ISharedPreferences prefs, string saveDir, string lastUriKey, string lastPatchKey)
    {
        var old = new List<(string key, string rom, string patch)>();
        try
        {
            foreach (var kv in prefs.All ?? new Dictionary<string, object>())
                if (kv.Key.StartsWith("patch_", StringComparison.Ordinal) && kv.Key.Length > 6)
                    old.Add((kv.Key, kv.Key[6..], kv.Value?.ToString() ?? ""));
        }
        catch { return 0; }
        if (old.Count == 0) return 0;
        var recent = LibraryStore.Load(c).recent;
        string? lastUri = prefs.GetString(lastUriKey, null);
        var edit = prefs.Edit()!;
        int n = 0;
        lock (Gate)
        {
            var list = Load(c);
            foreach (var (key, romFile, patchUri) in old)
            {
                edit.Remove(key);
                if (patchUri.Length == 0) continue;
                var r = recent.FirstOrDefault(e => e.Name == romFile);
                string romUri = r?.Uri ?? "";
                string patchFile;
                try { patchFile = DisplayName(c, Android.Net.Uri.Parse(patchUri)!, "patch.ips"); } catch { patchFile = "patch.ips"; }
                if (!list.Any(x => x.Game.Patch == patchUri && (x.Game.Rom == romUri || x.RomFile == romFile)))
                    list.Add(new PatchRecord
                    {
                        Game = new PatchedGame { Rom = romUri, Patch = patchUri, LastPlayed = r?.LastPlayed ?? 0 },
                        RomFile = romFile, PatchFile = patchFile, RomKey = r?.Key,
                    });
                int copied = CopySaves(saveDir, EmulatorHost.SaveBaseFor(romFile, null), EmulatorHost.SaveBaseFor(romFile, patchFile));
                if (romUri.Length > 0 && romUri == lastUri) edit.PutString(lastPatchKey, patchUri);
                Android.Util.Log.Info("NesPatch", $"migrated patch for {romFile}: {patchFile}, rom uri {(romUri.Length > 0 ? "known" : "unknown")}, {copied} save files copied");
                n++;
            }
            Save(c, list);
        }
        edit.Commit();
        return n;
    }

    /// <summary>Copies a game's own files (battery .sav, .fds.sav, .cht, .ramwatch.json, states .ssN and their .mv markers) from one save
    /// base name to another; existing targets are kept. Returns the number of files copied.</summary>
    public static int CopySaves(string dir, string from, string to)
    {
        int n = 0;
        try
        {
            if (!Directory.Exists(dir) || from == to) return 0;
            foreach (var f in Directory.GetFiles(dir))
            {
                string name = System.IO.Path.GetFileName(f);
                if (!name.StartsWith(from + ".", StringComparison.Ordinal)) continue;
                string suffix = name[from.Length..];
                if (!IsGameFileSuffix(suffix)) continue;
                string dest = System.IO.Path.Combine(dir, to + suffix);
                if (File.Exists(dest)) continue;
                try { File.Copy(f, dest); n++; } catch { }
            }
        }
        catch { }
        return n;
    }

    static bool IsGameFileSuffix(string s)
    {
        if (s is ".sav" or ".srm" or ".fds.sav" or ".cht" or ".ramwatch.json") return true;
        if (!s.StartsWith(".ss", StringComparison.Ordinal)) return false;
        var rest = s[3..];
        if (rest.EndsWith(".mv", StringComparison.Ordinal)) rest = rest[..^3];
        return rest.Length > 0 && rest.All(char.IsAsciiDigit);
    }
}
