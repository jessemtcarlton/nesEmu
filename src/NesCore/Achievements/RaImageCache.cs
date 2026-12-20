using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace NesCore.Achievements;

/// <summary>
/// Achievement badges and user pictures from media.retroachievements.org, kept in a folder so each is fetched once. Both
/// apps (the achievement lists, the user header, Windows toasts) load images through this. Failures are tolerated: offline,
/// a 404, a timeout or a response that is not a PNG/JPEG/GIF gives null, and that URL is not asked for again for a few
/// minutes. Responses are capped at <see cref="MaxBytes"/>. Only http(s) URLs are fetched; the file name comes from the
/// URL's folder and name when those are plain ("12345.png" for a badge, as earlier builds cached them; "UserPic-Name.png"),
/// otherwise from the URL's hash, so a name from the server never leaves the folder.
/// </summary>
public sealed partial class RaImageCache : IDisposable
{
    /// <summary>The largest image accepted (badges are 64x64 PNGs of a few KB, user pictures 128x128).</summary>
    public const int MaxBytes = 512 * 1024;
    /// <summary>How long a failed URL is left alone before it is tried again.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    readonly string _dir;
    readonly HttpClient _http;
    readonly TimeSpan? _maxAge;
    readonly object _lock = new();
    readonly Dictionary<string, Task<string?>> _inFlight = new();
    readonly Dictionary<string, DateTime> _failedUntil = new();
    int _downloads;

    /// <param name="dir">Cache folder (created on the first download).</param>
    /// <param name="userAgent">The app's RetroAchievements User-Agent.</param>
    /// <param name="maxAge">Re-download files older than this (user pictures change; badges never do: null).</param>
    /// <param name="handler">Optional HTTP handler (tests and the desktop selftest serve images from memory).</param>
    public RaImageCache(string dir, string userAgent, TimeSpan? maxAge = null, HttpMessageHandler? handler = null)
    {
        _dir = dir;
        _maxAge = maxAge;
        _http = handler != null ? new HttpClient(handler, disposeHandler: false) : new HttpClient();
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
    }

    public void Dispose() => _http.Dispose();

    /// <summary>Downloads so far (tests: a remembered failure must not be fetched again).</summary>
    public int Downloads => Volatile.Read(ref _downloads);

    /// <summary>The cache file for <paramref name="url"/> (whether or not it exists yet); null for a URL that is not http(s).</summary>
    public string? FileFor(string? url)
    {
        if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
            return null;
        // "Badge/12345.png" -> "12345.png" (the name earlier builds cached badges under); other folders keep theirs as a prefix
        // ("UserPic/Name.png" -> "UserPic-Name.png", "Images/000001.png" -> "Images-000001.png") so they never collide with a badge
        string last = u.Segments.Length > 0 ? u.Segments[^1] : "", parent = u.Segments.Length > 1 ? u.Segments[^2].TrimEnd('/') : "";
        string name = PlainName().IsMatch(last) && (parent == "Badge" || PlainFolder().IsMatch(parent))
            ? (parent == "Badge" ? last : parent + "-" + last)
            : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32] + ".img";
        return Path.Combine(_dir, name);
    }

    /// <summary>The cached file for <paramref name="url"/> if it is on disk and fresh, without any network access.</summary>
    public string? Cached(string? url) => FileFor(url) is { } f && IsFresh(f) ? f : null;

    /// <summary>The image's bytes (from disk or downloaded), or null when it can't be had.</summary>
    public async Task<byte[]?> GetBytesAsync(string? url, CancellationToken ct = default)
    {
        if (await GetFileAsync(url, ct).ConfigureAwait(false) is not { } f) return null;
        try { return await File.ReadAllBytesAsync(f, ct).ConfigureAwait(false); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>The path of the cached image (downloaded first when needed), or null when it can't be had.</summary>
    public Task<string?> GetFileAsync(string? url, CancellationToken ct = default)
    {
        if (FileFor(url) is not { } file) return Task.FromResult<string?>(null);
        if (IsFresh(file)) return Task.FromResult<string?>(file);
        lock (_lock)
        {
            if (_failedUntil.TryGetValue(url!, out var until) && DateTime.UtcNow < until) return Task.FromResult<string?>(null);
            if (_inFlight.TryGetValue(url!, out var running)) return running;
            var t = DownloadAsync(url!, file, ct);
            _inFlight[url!] = t;
            return t;
        }
    }

    bool IsFresh(string file)
    {
        try
        {
            var fi = new FileInfo(file);
            return fi.Exists && fi.Length > 0 && (_maxAge is not { } age || DateTime.UtcNow - fi.LastWriteTimeUtc < age);
        }
        catch (IOException) { return false; }
    }

    async Task<string?> DownloadAsync(string url, string file, CancellationToken ct)
    {
        await Task.Yield(); // never run the request inside the caller's lock
        bool ok = false;
        try
        {
            Interlocked.Increment(ref _downloads);
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            if (resp.Content.Headers.ContentLength is > MaxBytes) return null;
            using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buf = new byte[16384];
            int n;
            while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                if (ms.Length + n > MaxBytes) return null;
                await ms.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            }
            var data = ms.ToArray();
            if (!IsImage(data)) return null; // an HTML error page with status 200 is not cached
            Directory.CreateDirectory(_dir);
            string tmp = file + "." + Environment.ProcessId + ".tmp";
            await File.WriteAllBytesAsync(tmp, data, ct).ConfigureAwait(false);
            File.Move(tmp, file, overwrite: true);
            ok = true;
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            return null; // offline, timed out, disk trouble: no picture
        }
        finally
        {
            lock (_lock)
            {
                _inFlight.Remove(url);
                if (ok) _failedUntil.Remove(url);
                else if (!ct.IsCancellationRequested) _failedUntil[url] = DateTime.UtcNow + RetryAfter;
            }
        }
    }

    /// <summary>PNG, JPEG or GIF by their signatures.</summary>
    public static bool IsImage(ReadOnlySpan<byte> d) =>
        (d.Length >= 8 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G') ||
        (d.Length >= 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) ||
        (d.Length >= 6 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F' && d[3] == '8');

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}\\.(png|jpg|gif)$")]
    private static partial Regex PlainName();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,32}$")]
    private static partial Regex PlainFolder();
}
