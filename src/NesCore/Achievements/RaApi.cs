using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NesCore.Achievements;

/// <summary>An error from the RetroAchievements server or the network. <see cref="Retryable"/> errors (no response,
/// HTTP 429/5xx) are worth retrying later; the rest (bad credentials, unknown achievement, ...) are final.</summary>
public sealed class RaApiException(string message, bool retryable, string? code = null) : Exception(message)
{
    public bool Retryable { get; } = retryable;
    /// <summary>The server's machine-readable error code ("invalid_credentials", "expired_token", ...), if any.</summary>
    public string? Code { get; } = code;
}

public sealed record RaLoginResult(string User, string Token, int Score, int SoftcoreScore);

public sealed class RaAchievementInfo
{
    public uint Id;
    public string Title = "", Description = "", MemAddr = "", BadgeName = "", BadgeUrl = "", BadgeLockedUrl = "";
    public int Points;
    /// <summary>3 = core (official), 5 = unofficial.</summary>
    public int Flags;
    /// <summary>"progression", "win_condition", "missable" or "".</summary>
    public string Type = "";
}

public sealed class RaLeaderboardInfo
{
    public uint Id;
    public string Title = "", Description = "", Mem = "", Format = "";
    public bool LowerIsBetter, Hidden;
}

public sealed class RaGameData
{
    public uint GameId;
    public string Title = "", ImageIconUrl = "", RichPresencePatch = "";
    public readonly List<RaAchievementInfo> Achievements = new();
    public readonly List<RaLeaderboardInfo> Leaderboards = new();
}

public sealed class RaSessionInfo
{
    public readonly HashSet<uint> Unlocks = new(), HardcoreUnlocks = new();
}

public sealed record RaAwardResult(bool AlreadyUnlocked, int Score, int SoftcoreScore, int AchievementsRemaining);

/// <summary>
/// Client for RetroAchievements' dorequest.php (the API rcheevos' rc_api_* builds requests for, see
/// src/api/rc_api_runtime.c and rc_api_user.c). Requests are form-encoded POSTs; every one carries the emulator's
/// User-Agent. Only the login request carries the password; afterwards the API token is used.
/// </summary>
public sealed class RaApi : IDisposable
{
    public const string DefaultUrl = "https://retroachievements.org/dorequest.php";
    /// <summary>rcheevos version whose runtime behaviour the C# port mirrors (reported in the User-Agent and startsession).</summary>
    public const string RcheevosVersion = "12.5.0";

    readonly HttpClient _http;
    readonly string _url;
    public string UserAgent { get; }

    /// <param name="url">dorequest.php URL (tests point this at a local fake server).</param>
    /// <param name="userAgent">See <see cref="BuildUserAgent"/>.</param>
    /// <param name="handler">Optional HTTP handler (tests).</param>
    public RaApi(string url, string userAgent, HttpMessageHandler? handler = null)
    {
        _url = url;
        UserAgent = userAgent;
        _http = handler != null ? new HttpClient(handler, disposeHandler: false) : new HttpClient();
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
    }

    /// <summary>RA's required User-Agent shape: "Product/Version (OS) Integration/Version". The version must be numeric and
    /// increase with every release, so the server can tell builds apart.</summary>
    public static string BuildUserAgent(string product, string version, string os) =>
        $"{product}/{version} ({os}) rcheevos/{RcheevosVersion}";

    public void Dispose() => _http.Dispose();

    // ------------------------------------------------------------------ requests

    public async Task<RaLoginResult> LoginWithPasswordAsync(string user, string password, CancellationToken ct = default)
    {
        var json = await PostAsync(new() { ["r"] = "login2", ["u"] = user, ["p"] = password }, ct).ConfigureAwait(false);
        return ParseLogin(json, user);
    }

    public async Task<RaLoginResult> LoginWithTokenAsync(string user, string token, CancellationToken ct = default)
    {
        var json = await PostAsync(new() { ["r"] = "login2", ["u"] = user, ["t"] = token }, ct).ConfigureAwait(false);
        return ParseLogin(json, user);
    }

    static RaLoginResult ParseLogin(JsonElement json, string user) =>
        new(Str(json, "User") is { Length: > 0 } u ? u : user,
            Str(json, "Token") is { Length: > 0 } t ? t : throw new RaApiException("Login response has no token", false),
            Int(json, "Score"), Int(json, "SoftcoreScore"));

    /// <summary>Game ID for a ROM hash; 0 when RetroAchievements does not know the hash.</summary>
    public async Task<uint> GetGameIdAsync(string hash, CancellationToken ct = default)
    {
        var json = await PostAsync(new() { ["r"] = "gameid", ["m"] = hash }, ct).ConfigureAwait(false);
        return (uint)Int(json, "GameID");
    }

    /// <summary>The achievement set, leaderboards and rich presence script for a ROM hash (r=achievementsets, v=2).</summary>
    public async Task<RaGameData> GetGameDataAsync(string user, string token, string hash, CancellationToken ct = default)
    {
        var json = await PostAsync(new() { ["r"] = "achievementsets", ["u"] = user, ["t"] = token, ["m"] = hash, ["v"] = "2" }, ct)
            .ConfigureAwait(false);
        return ParseGameData(json);
    }

    public static RaGameData ParseGameData(JsonElement json)
    {
        var g = new RaGameData
        {
            GameId = (uint)Int(json, "GameId"),
            Title = Str(json, "Title"),
            ImageIconUrl = Str(json, "ImageIconUrl"),
            RichPresencePatch = Str(json, "RichPresencePatch"),
        };
        if (json.TryGetProperty("Sets", out var sets) && sets.ValueKind == JsonValueKind.Array)
        {
            foreach (var set in sets.EnumerateArray())
            {
                if (set.TryGetProperty("Achievements", out var achs) && achs.ValueKind == JsonValueKind.Array)
                    foreach (var a in achs.EnumerateArray())
                        g.Achievements.Add(new RaAchievementInfo
                        {
                            Id = (uint)Int(a, "ID"), Title = Str(a, "Title"), Description = Str(a, "Description"),
                            MemAddr = Str(a, "MemAddr"), Points = Int(a, "Points"), Flags = Int(a, "Flags"), Type = Str(a, "Type"),
                            BadgeName = Str(a, "BadgeName"), BadgeUrl = Str(a, "BadgeURL"), BadgeLockedUrl = Str(a, "BadgeLockedURL"),
                        });
                if (set.TryGetProperty("Leaderboards", out var lbs) && lbs.ValueKind == JsonValueKind.Array)
                    foreach (var l in lbs.EnumerateArray())
                        g.Leaderboards.Add(new RaLeaderboardInfo
                        {
                            Id = (uint)Int(l, "ID"), Title = Str(l, "Title"), Description = Str(l, "Description"),
                            Mem = Str(l, "Mem"), Format = Str(l, "Format"),
                            LowerIsBetter = Bool(l, "LowerIsBetter"), Hidden = Bool(l, "Hidden"),
                        });
            }
        }
        foreach (var a in g.Achievements)
        {
            if (a.BadgeUrl.Length == 0 && a.BadgeName.Length > 0) a.BadgeUrl = $"https://media.retroachievements.org/Badge/{a.BadgeName}.png";
            if (a.BadgeLockedUrl.Length == 0 && a.BadgeName.Length > 0) a.BadgeLockedUrl = $"https://media.retroachievements.org/Badge/{a.BadgeName}_lock.png";
        }
        return g;
    }

    /// <summary>Starts a play session and returns what the user has already unlocked.</summary>
    public async Task<RaSessionInfo> StartSessionAsync(string user, string token, uint gameId, bool hardcore, string hash, CancellationToken ct = default)
    {
        var json = await PostAsync(new()
        {
            ["r"] = "startsession", ["u"] = user, ["t"] = token, ["g"] = U(gameId), ["h"] = hardcore ? "1" : "0", ["m"] = hash,
            ["l"] = RcheevosVersion,
        }, ct).ConfigureAwait(false);
        var s = new RaSessionInfo();
        ReadUnlocks(json, "Unlocks", s.Unlocks);
        ReadUnlocks(json, "HardcoreUnlocks", s.HardcoreUnlocks);
        return s;
    }

    static void ReadUnlocks(JsonElement json, string name, HashSet<uint> into)
    {
        if (json.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var e in arr.EnumerateArray())
                into.Add((uint)Int(e, "ID"));
    }

    /// <summary>Rich presence heartbeat (r=ping).</summary>
    public Task PingAsync(string user, string token, uint gameId, string richPresence, bool hardcore, string hash, CancellationToken ct = default)
    {
        var form = new Dictionary<string, string> { ["r"] = "ping", ["u"] = user, ["t"] = token, ["g"] = U(gameId) };
        if (!string.IsNullOrEmpty(richPresence)) form["m"] = richPresence;
        form["h"] = hardcore ? "1" : "0";
        form["x"] = hash;
        return PostAsync(form, ct);
    }

    /// <summary>r=awardachievement. <paramref name="secondsSinceUnlock"/> &gt; 0 for an unlock submitted late (offline queue).</summary>
    public async Task<RaAwardResult> AwardAchievementAsync(string user, string token, uint achievementId, bool hardcore, string hash,
        uint secondsSinceUnlock, CancellationToken ct = default)
    {
        var form = new Dictionary<string, string>
        {
            ["r"] = "awardachievement", ["u"] = user, ["t"] = token, ["a"] = U(achievementId), ["h"] = hardcore ? "1" : "0",
        };
        if (!string.IsNullOrEmpty(hash)) form["m"] = hash;
        if (secondsSinceUnlock != 0) form["o"] = U(secondsSinceUnlock);
        form["v"] = AwardSignature(achievementId, user, hardcore, secondsSinceUnlock);

        try
        {
            var json = await PostAsync(form, ct).ConfigureAwait(false);
            return new RaAwardResult(false, Int(json, "Score"), Int(json, "SoftcoreScore"), Int(json, "AchievementsRemaining"));
        }
        catch (RaApiException e) when (!e.Retryable && e.Message.Contains("already has", StringComparison.OrdinalIgnoreCase))
        {
            // rc_client treats "User already has this achievement unlocked" as success
            return new RaAwardResult(true, 0, 0, -1);
        }
    }

    /// <summary>r=submitlbentry (hardcore only).</summary>
    public Task SubmitLeaderboardAsync(string user, string token, uint leaderboardId, int score, string hash,
        uint secondsSinceCompletion, CancellationToken ct = default)
    {
        var form = new Dictionary<string, string>
        {
            ["r"] = "submitlbentry", ["u"] = user, ["t"] = token, ["i"] = U(leaderboardId), ["s"] = score.ToString(CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrEmpty(hash)) form["m"] = hash;
        if (secondsSinceCompletion != 0) form["o"] = U(secondsSinceCompletion);
        form["v"] = LeaderboardSignature(leaderboardId, user, score, secondsSinceCompletion);
        return PostAsync(form, ct);
    }

    /// <summary>md5("{id}{user}{h}") or, for a delayed unlock, md5("{id}{user}{h}{id}{o}") (rc_api_init_award_achievement_request).</summary>
    public static string AwardSignature(uint id, string user, bool hardcore, uint secondsSinceUnlock)
    {
        string s = U(id) + user + (hardcore ? "1" : "0");
        if (secondsSinceUnlock != 0) s += U(id) + U(secondsSinceUnlock);
        return Md5(s);
    }

    /// <summary>md5("{id}{user}{score}") or md5("{id}{user}{score}{o}") (rc_api_init_submit_lboard_entry_request).</summary>
    public static string LeaderboardSignature(uint id, string user, int score, uint secondsSinceCompletion)
    {
        string s = U(id) + user + score.ToString(CultureInfo.InvariantCulture);
        if (secondsSinceCompletion != 0) s += U(secondsSinceCompletion);
        return Md5(s);
    }

    static string Md5(string s) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(s)));
    static string U(uint v) => v.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ transport

    async Task<JsonElement> PostAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try
        {
            using var content = new FormUrlEncodedContent(form);
            resp = await _http.PostAsync(_url, content, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            throw new RaApiException("No response from RetroAchievements: " + e.Message, true);
        }

        using (resp)
        {
            int status = (int)resp.StatusCode;
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            bool retryableStatus = status == 429 || status == 502 || status == 503 || status == 504 || status == 521 || status == 522
                || status >= 500;

            JsonElement json;
            try
            {
                using var doc = JsonDocument.Parse(body);
                json = doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                throw new RaApiException(status == 200 ? "Malformed response from RetroAchievements"
                    : $"RetroAchievements returned HTTP {status}", retryableStatus || status == 200);
            }

            if (json.ValueKind != JsonValueKind.Object)
                throw new RaApiException("Malformed response from RetroAchievements", retryableStatus);

            bool success = !json.TryGetProperty("Success", out var s) || s.ValueKind != JsonValueKind.False;
            if (!success || (status != 200 && status != (int)HttpStatusCode.NoContent))
            {
                string err = Str(json, "Error");
                if (err.Length == 0) err = $"RetroAchievements returned HTTP {status}";
                throw new RaApiException(err, retryableStatus, Str(json, "Code") is { Length: > 0 } c ? c : null);
            }
            return json;
        }
    }

    static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        } : "";

    static int Int(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number)
        {
            if (v.TryGetInt32(out int i)) return i;
            if (v.TryGetInt64(out long l)) return unchecked((int)l);
            return (int)v.GetDouble();
        }
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long p))
            return unchecked((int)p);
        return 0;
    }

    static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.GetRawText() != "0")
            || (v.ValueKind == JsonValueKind.String && v.GetString() is "1" or "true"));
}
