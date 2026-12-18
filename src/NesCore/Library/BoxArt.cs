using System.Net;

namespace NesCore.Library;

public enum BoxArtKind { Boxart, Title }

/// <summary>
/// Optional cover / title-screen pictures from libretro-thumbnails (see <see cref="BaseUrl"/>), the set RetroArch uses:
/// "&lt;base&gt;/Named_Boxarts/&lt;No-Intro name&gt;.png" (Named_Titles for title screens),
/// with the characters <c>&amp;*/:`&lt;&gt;?\|"</c> of the name replaced by '_'. Off unless the user turns it on in either app.
/// Only game names are ever sent (the URL path); no identifiers, no cookies, a generic user agent.
/// The library files are mostly GoodNES-named ("Legend of Zelda, The (U) (PRG1) [!]"): <see cref="Candidates"/> turns a library
/// title + region into the No-Intro names to try ("Legend of Zelda, The (USA)", ...); No-Intro-named files are tried as they are.
/// </summary>
public static class BoxArt
{
    /// <summary>
    /// Root of the NES set: the libretro-thumbnails GitHub repository served raw. (thumbnails.libretro.com answered 404 for every
    /// NES picture when checked on 2026-12-15, including "Super Mario Bros. (World)"; the same files are in the repository.)
    /// Overridable for a mirror; tests never fetch, they inject the fetcher.
    /// </summary>
    public static string BaseUrl = "https://raw.githubusercontent.com/libretro-thumbnails/Nintendo_-_Nintendo_Entertainment_System/master/";
    public const string SystemName = "Nintendo - Nintendo Entertainment System";
    /// <summary>Most names tried per game (each miss is one small request).</summary>
    public const int MaxCandidates = 4;

    public static string Folder(BoxArtKind k) => k == BoxArtKind.Title ? "Named_Titles" : "Named_Boxarts";

    /// <summary>libretro-thumbnails file naming: &amp;*/:`&lt;&gt;?\|" become '_'.</summary>
    public static string Sanitize(string name)
    {
        var c = name.ToCharArray();
        for (int i = 0; i < c.Length; i++) if ("&*/:`<>?\\|\"".Contains(c[i])) c[i] = '_';
        return new string(c);
    }

    public static Uri Url(string name, BoxArtKind kind) =>
        new(BaseUrl.TrimEnd('/') + "/" + Folder(kind) + "/" + Uri.EscapeDataString(Sanitize(name)) + ".png");

    static readonly string[] NoIntroRegions = { "USA", "Europe", "Japan", "World", "Asia", "Korea", "Germany", "France", "Spain", "Italy", "Sweden", "Australia", "Brazil", "Canada", "China", "Netherlands" };

    /// <summary>
    /// No-Intro names to try for a ROM, best guess first (at most <see cref="MaxCandidates"/>). <paramref name="fileName"/>: the ROM
    /// file name; <paramref name="title"/> / <paramref name="region"/>: the library's title and GoodNES region code when known
    /// (index.csv), else derived from the file name. <paramref name="category"/>: library category; only "Games" (or unknown) has
    /// covers upstream, translations / hacks / prototypes give no candidates.
    /// </summary>
    public static List<string> Candidates(string fileName, string? title = null, string? region = null, string? category = null)
    {
        var list = new List<string>();
        if (category != null && category.Length > 0 && !category.Equals("Games", StringComparison.OrdinalIgnoreCase)) return list;
        var (t, tags) = RomIndex.SplitTitle(fileName);
        if (!string.IsNullOrWhiteSpace(title)) t = title.Trim();
        if (t.Length == 0) return list;
        void Add(string s) { if (list.Count < MaxCandidates && !list.Contains(s, StringComparer.OrdinalIgnoreCase)) list.Add(s); }

        // already No-Intro named ("Super Mario Bros. (World)", "Zelda II - The Adventure of Link (USA) (Rev 1)"): try it as it is
        var parens = ParenGroups(tags);
        if (parens.Count > 0 && parens[0].Split(',').Select(p => p.Trim()).All(p => NoIntroRegions.Contains(p, StringComparer.OrdinalIgnoreCase)))
        {
            Add(t + " " + string.Join(" ", parens.Select(p => "(" + p + ")")));
            Add(t + " (" + parens[0] + ")");
        }

        var g = RomIndex.ParseRegion(region ?? RomIndex.RegionFromFileName(fileName));
        if ((g & RegionGroup.World) != 0) Add(t + " (World)");
        if ((g & (RegionGroup.Usa | RegionGroup.Japan)) == (RegionGroup.Usa | RegionGroup.Japan)) Add(t + " (Japan, USA)");
        if ((g & (RegionGroup.Usa | RegionGroup.Europe)) == (RegionGroup.Usa | RegionGroup.Europe)) Add(t + " (USA, Europe)");
        if ((g & RegionGroup.Usa) != 0) Add(t + " (USA)");
        if ((g & RegionGroup.Europe) != 0) Add(t + " (Europe)");
        if ((g & RegionGroup.Japan) != 0) Add(t + " (Japan)");
        if (g is RegionGroup.Other or RegionGroup.None or RegionGroup.World) { Add(t + " (USA)"); Add(t + " (World)"); Add(t + " (Europe)"); Add(t + " (Japan)"); }
        if ((g & RegionGroup.World) == 0) Add(t + " (World)"); // many single releases are filed as World
        return list;
    }

    static List<string> ParenGroups(string tags)
    {
        var l = new List<string>();
        int i = 0;
        while ((i = tags.IndexOf('(', i)) >= 0)
        {
            int j = tags.IndexOf(')', i + 1);
            if (j < 0) break;
            l.Add(tags[(i + 1)..j].Trim());
            i = j + 1;
        }
        return l;
    }
}

/// <summary>
/// Local cache of downloaded box art: "&lt;dir&gt;/&lt;first candidate name&gt;[.title].png"; a game with no picture upstream gets a
/// ".none" marker so it is not asked for again for <see cref="RetryMissingAfter"/>. Network failures leave no marker (retried
/// next time). The fetcher is injectable (tests mock it; the default is a plain HttpClient GET).
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "the SemaphoreSlim is only awaited (no wait handle is ever created), and the cache lives as long as the library screen")]
public sealed class BoxArtCache
{
    public readonly string Dir;
    public TimeSpan RetryMissingAfter = TimeSpan.FromDays(30);
    readonly Func<Uri, CancellationToken, Task<byte[]?>> _fetch;
    readonly SemaphoreSlim _parallel = new(2); // be gentle with the service: at most two downloads at a time

    /// <param name="fetch">Returns the body of a 200 response, null for 404 (no picture); throws on network errors.</param>
    public BoxArtCache(string dir, Func<Uri, CancellationToken, Task<byte[]?>>? fetch = null)
    {
        Dir = dir;
        _fetch = fetch ?? HttpFetch;
    }

    static string Key(IReadOnlyList<string> candidates, BoxArtKind kind) =>
        BoxArt.Sanitize(candidates[0]).Replace('\t', ' ') + (kind == BoxArtKind.Title ? ".title" : "");

    /// <summary>Path of the cached picture, or null if it has not been downloaded.</summary>
    public string? CachedPath(IReadOnlyList<string> candidates, BoxArtKind kind = BoxArtKind.Boxart)
    {
        if (candidates.Count == 0) return null;
        var p = Path.Combine(Dir, Key(candidates, kind) + ".png");
        return File.Exists(p) ? p : null;
    }

    /// <summary>The service had no picture for these names recently (no need to ask again).</summary>
    public bool KnownMissing(IReadOnlyList<string> candidates, BoxArtKind kind = BoxArtKind.Boxart)
    {
        if (candidates.Count == 0) return true;
        var p = Path.Combine(Dir, Key(candidates, kind) + ".none");
        try { return File.Exists(p) && DateTime.UtcNow - File.GetLastWriteTimeUtc(p) < RetryMissingAfter; } catch { return false; }
    }

    /// <summary>Cached picture, else downloads the first candidate the service has. Null = none upstream or offline.</summary>
    public async Task<string?> GetAsync(IReadOnlyList<string> candidates, BoxArtKind kind = BoxArtKind.Boxart, CancellationToken ct = default)
    {
        if (candidates.Count == 0) return null;
        if (CachedPath(candidates, kind) is { } hit) return hit;
        if (KnownMissing(candidates, kind)) return null;
        await _parallel.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (CachedPath(candidates, kind) is { } hit2) return hit2; // fetched meanwhile
            string key = Key(candidates, kind);
            foreach (var name in candidates)
            {
                byte[]? data;
                try { data = await _fetch(BoxArt.Url(name, kind), ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch { return null; } // offline / server trouble: no marker, try again another time
                if (data == null || !IsImage(data)) continue;
                Directory.CreateDirectory(Dir);
                string path = Path.Combine(Dir, key + ".png");
                await File.WriteAllBytesAsync(path + ".tmp", data, ct).ConfigureAwait(false);
                File.Move(path + ".tmp", path, true);
                return path;
            }
            Directory.CreateDirectory(Dir);
            await File.WriteAllTextAsync(Path.Combine(Dir, key + ".none"), string.Join("\n", candidates), ct).ConfigureAwait(false);
            return null;
        }
        finally { _parallel.Release(); }
    }

    /// <summary>PNG or JPEG signature.</summary>
    public static bool IsImage(ReadOnlySpan<byte> d) =>
        (d.Length > 8 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G') || (d.Length > 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF);

    static HttpClient? _http;
    static async Task<byte[]?> HttpFetch(Uri url, CancellationToken ct)
    {
        _http ??= CreateClient();
        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("BeamRacer-BoxArt/1.0"); // generic: nothing about the user or the device
        return c;
    }
}
