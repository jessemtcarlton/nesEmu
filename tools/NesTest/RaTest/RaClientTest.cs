// ratest "client" and "nesmemory" suites: the RetroAchievements web client, offline queue and session against an
// in-process fake dorequest.php on 127.0.0.1 (nothing is sent anywhere else), and the NES memory map.
#nullable disable
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NesCore;
using NesCore.Achievements;
using static NesTest.RaTestFramework;

namespace NesTest;

/// <summary>Minimal HTTP/1.1 server (TcpListener, loopback only) standing in for dorequest.php.</summary>
sealed class FakeRaServer : IDisposable
{
    public sealed record Request(Dictionary<string, string> Form, string UserAgent, string Method = "POST", string Path = "");

    readonly TcpListener _listener;
    readonly CancellationTokenSource _cts = new();
    public readonly ConcurrentQueue<Request> Requests = new();
    public Func<Dictionary<string, string>, (int status, string body)> Handler = _ => (200, "{\"Success\":true}");
    /// <summary>GET requests (images): path -> status and body bytes.</summary>
    public Func<string, (int status, byte[] body)> GetHandler = _ => (404, Encoding.ASCII.GetBytes("not found"));
    public string Url { get; }
    /// <summary>http://127.0.0.1:port (for GET paths).</summary>
    public string Root => Url[..Url.LastIndexOf('/')];

    public FakeRaServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/dorequest.php";
        _ = Task.Run(AcceptLoop);
    }

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch { return; }
            _ = Task.Run(() => Serve(c));
        }
    }

    async Task Serve(TcpClient c)
    {
        using var _ = c;
        var s = c.GetStream();
        try
        {
            while (true)
            {
                // headers
                var head = new StringBuilder();
                int b;
                while ((b = s.ReadByte()) >= 0)
                {
                    head.Append((char)b);
                    if (head.Length >= 4 && head.ToString(head.Length - 4, 4) == "\r\n\r\n") break;
                }
                if (b < 0) return;
                var lines = head.ToString().Split("\r\n");
                var requestLine = lines[0].Split(' ');
                string method = requestLine[0], path = requestLine.Length > 1 ? requestLine[1] : "";
                int len = 0;
                string ua = "";
                foreach (var l in lines)
                {
                    int i = l.IndexOf(':');
                    if (i < 0) continue;
                    string k = l[..i].Trim().ToLowerInvariant(), v = l[(i + 1)..].Trim();
                    if (k == "content-length") len = int.Parse(v);
                    if (k == "user-agent") ua = v;
                }
                var body = new byte[len];
                int got = 0;
                while (got < len) { int n = await s.ReadAsync(body.AsMemory(got, len - got)); if (n <= 0) return; got += n; }
                var form = new Dictionary<string, string>();
                foreach (var kv in Encoding.UTF8.GetString(body).Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int i = kv.IndexOf('=');
                    form[WebUtility.UrlDecode(i < 0 ? kv : kv[..i])] = i < 0 ? "" : WebUtility.UrlDecode(kv[(i + 1)..]);
                }
                Requests.Enqueue(new Request(form, ua, method, path));
                byte[] payload;
                int status;
                if (method == "GET") (status, payload) = GetHandler(path);
                else { (status, var text) = Handler(form); payload = Encoding.UTF8.GetBytes(text); }
                var resp = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} X\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\n\r\n");
                await s.WriteAsync(resp);
                await s.WriteAsync(payload);
            }
        }
        catch { }
    }

    public List<Request> Take(string r)
    {
        var all = Requests.ToArray();
        return all.Where(q => q.Form.GetValueOrDefault("r") == r).ToList();
    }

    public void Dispose() { _cts.Cancel(); _listener.Stop(); }
}

static class RaNesMemoryTest
{
    public static void Run()
    {
        var rom = CheatTest.SyntheticRom();
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, rom));
        nes.Ram[0x123] = 0x5A;
        TEST("ram", () => ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0x0123), 0x5A));
        TEST("ram_mirrors", () =>
        {
            ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0x0923), 0x5A);
            ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0x1123), 0x5A);
            ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0x1923), 0x5A);
        });
        TEST("registers_read_zero", () =>
        {
            for (uint a = 0x2000; a < 0x4020; a += 7) ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, a), 0);
        });
        TEST("prg_rom", () =>
        {
            // NROM-128: $8000 and $C000 both show the 16 KB bank
            ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0x8123), rom[16 + 0x123]);
            ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0xC123), rom[16 + 0x123]);
        });
        TEST("prg_ram", () =>
        {
            nes.Poke(0x6010, 0x77);
            ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0x6010), 0x77);
        });
        TEST("bounds", () =>
        {
            ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0x10000), 0);
            Span<byte> buf = stackalloc byte[4];
            ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0xFFFE, buf, 4), 2);
            ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0x10000, buf, 4), 0);
        });
        TEST("multibyte_read", () =>
        {
            nes.Ram[0x10] = 0x34; nes.Ram[0x11] = 0x12;
            Span<byte> buf = stackalloc byte[2];
            ASSERT_NUM_EQUALS(RaNesMemory.Read(nes, 0x10, buf, 2), 2);
            ASSERT_NUM_EQUALS(buf[0] | buf[1] << 8, 0x1234);
        });
        TEST("rcheevos_region_table", () =>
        {
            var r = NesCore.Achievements.Rcheevos.rc_console_nes.regions;
            ASSERT_NUM_EQUALS(r[0].start_address, 0);
            ASSERT_NUM_EQUALS(r[^1].end_address, 0xFFFF);
            for (int i = 1; i < r.Length; i++) ASSERT_NUM_EQUALS(r[i].start_address, r[i - 1].end_address + 1);
        });
    }
}

static class RaClientTest
{
    internal const string UA = "BeamRacer/1.0 (Windows 11) rcheevos/12.5.0";

    static string GameJson(uint gameId, string rp = "Display:\\nLives @Number(0xH0013)") => $$"""
        {"Success":true,"GameId":{{gameId}},"Title":"Test Game","ConsoleId":7,"ImageIconUrl":"","RichPresenceGameId":{{gameId}},
         "RichPresencePatch":"{{rp}}",
         "Sets":[{"AchievementSetId":1,"GameId":{{gameId}},"Title":null,"Type":"core","ImageIconUrl":"",
           "Achievements":[
             {"ID":101,"Title":"Five","Description":"Set $10 to 5","Flags":3,"Points":5,"MemAddr":"0xH0010=5","BadgeName":"00001","Type":""},
             {"ID":102,"Title":"Done before","Description":"already unlocked","Flags":3,"Points":10,"MemAddr":"0xH0010=6","BadgeName":"00002","Type":""},
             {"ID":103,"Title":"Unofficial","Description":"not active","Flags":5,"Points":1,"MemAddr":"0xH0010=5","BadgeName":"00003","Type":""},
             {"ID":104,"Title":"Bad","Description":"reads past $FFFF","Flags":3,"Points":1,"MemAddr":"0xH12345=1","BadgeName":"00004","Type":""}
           ],
           "Leaderboards":[
             {"ID":201,"Title":"Score","Description":"best score","Mem":"STA:0xH0011=1::CAN:0xH0011=2::SUB:0xH0011=3::VAL:0xH0012","Format":"VALUE","LowerIsBetter":false,"Hidden":false}
           ]}]}
        """;

    internal static (int, string) DefaultHandler(Dictionary<string, string> f) => f.GetValueOrDefault("r") switch
    {
        "login2" when f.GetValueOrDefault("p") == "hunter2" || f.GetValueOrDefault("t") == "TOKEN123"
            => (200, """{"Success":true,"User":"Tester","Token":"TOKEN123","Score":100,"SoftcoreScore":7,"Messages":0}"""),
        "login2" when f.GetValueOrDefault("p") == "pw2" || f.GetValueOrDefault("t") == "TOKEN456"
            => (200, """{"Success":true,"User":"Other","Token":"TOKEN456","Score":5,"SoftcoreScore":0,"Messages":0}"""),
        "login2" => (401, """{"Success":false,"Error":"Invalid user/password combination. Please try again.","Code":"invalid_credentials"}"""),
        "achievementsets" when f.GetValueOrDefault("m") == "00000000000000000000000000000000" => (200, """{"Success":true,"GameId":0,"Sets":[]}"""),
        "achievementsets" => (200, GameJson(1234)),
        "startsession" => (200, """{"Success":true,"Unlocks":[{"ID":102,"When":1700000000}],"HardcoreUnlocks":[{"ID":102,"When":1700000000}],"ServerNow":1700000100}"""),
        "awardachievement" => (200, """{"Success":true,"Score":105,"SoftcoreScore":7,"AchievementID":101,"AchievementsRemaining":1}"""),
        "submitlbentry" => (200, """{"Success":true,"Response":{"Score":3}}"""),
        "ping" => (200, """{"Success":true}"""),
        "gameid" => (200, """{"Success":true,"GameID":1234}"""),
        _ => (400, """{"Success":false,"Error":"bad request"}"""),
    };

    static bool WaitFor(Func<bool> cond, int ms = 10000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond()) { if (sw.ElapsedMilliseconds > ms) return false; Thread.Sleep(20); }
        return true;
    }

    static List<RaNotification> Drain(AchievementSession s)
    {
        var l = new List<RaNotification>();
        while (s.TryDequeueNotification(out var n)) l.Add(n);
        return l;
    }

    public static void Run()
    {
        TEST("signatures", () =>
        {
            // values computed independently: md5("101Tester1"), md5("101Tester0101" + "42"), md5("201Tester-5"), md5("201Tester-57")
            ASSERT_STR_EQUALS(RaApi.AwardSignature(101, "Tester", true, 0), Md5("101Tester1"));
            ASSERT_STR_EQUALS(RaApi.AwardSignature(101, "Tester", false, 42), Md5("101Tester010142"));
            ASSERT_STR_EQUALS(RaApi.LeaderboardSignature(201, "Tester", -5, 0), Md5("201Tester-5"));
            ASSERT_STR_EQUALS(RaApi.LeaderboardSignature(201, "Tester", -5, 7), Md5("201Tester-57"));
        });

        TEST("user_agent", () =>
        {
            ASSERT_STR_EQUALS(RaApi.BuildUserAgent("BeamRacer", "1.0", "Windows 11"), UA);
        });

        TEST("login", () =>
        {
            using var srv = new FakeRaServer { Handler = DefaultHandler };
            using var api = new RaApi(srv.Url, UA);
            var r = api.LoginWithPasswordAsync("tester", "hunter2").Result;
            ASSERT_STR_EQUALS(r.User, "Tester");
            ASSERT_STR_EQUALS(r.Token, "TOKEN123");
            ASSERT_NUM_EQUALS(r.Score, 100);
            var q = srv.Take("login2").Single();
            ASSERT_STR_EQUALS(q.UserAgent, UA);
            ASSERT_STR_EQUALS(q.Form["u"], "tester");
            ASSERT_STR_EQUALS(q.Form["p"], "hunter2");
            ASSERT_FALSE(q.Form.ContainsKey("t"));

            var r2 = api.LoginWithTokenAsync("tester", "TOKEN123").Result;
            ASSERT_STR_EQUALS(r2.Token, "TOKEN123");
            ASSERT_FALSE(srv.Take("login2").Last().Form.ContainsKey("p"));
        });

        TEST("login_rejected", () =>
        {
            using var srv = new FakeRaServer { Handler = DefaultHandler };
            using var api = new RaApi(srv.Url, UA);
            try
            {
                api.LoginWithPasswordAsync("tester", "wrong").GetAwaiter().GetResult();
                ASSERT_FAIL("expected an exception");
            }
            catch (RaApiException e)
            {
                ASSERT_FALSE(e.Retryable);
                ASSERT_STR_EQUALS(e.Code, "invalid_credentials");
                ASSERT_TRUE(e.Message.Contains("Invalid user/password"));
            }
        });

        TEST("no_server_is_retryable", () =>
        {
            // a port nothing listens on: grab one, then close it
            var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
            using var api = new RaApi($"http://127.0.0.1:{port}/dorequest.php", UA);
            try { api.GetGameIdAsync("abc").GetAwaiter().GetResult(); ASSERT_FAIL("expected an exception"); }
            catch (RaApiException e) { ASSERT_TRUE(e.Retryable); }
        });

        TEST("server_busy_is_retryable", () =>
        {
            using var srv = new FakeRaServer { Handler = _ => (503, "<html>busy</html>") };
            using var api = new RaApi(srv.Url, UA);
            try { api.GetGameIdAsync("abc").GetAwaiter().GetResult(); ASSERT_FAIL("expected an exception"); }
            catch (RaApiException e) { ASSERT_TRUE(e.Retryable); }
        });

        TEST("game_data_parse", () =>
        {
            using var doc = System.Text.Json.JsonDocument.Parse(GameJson(1234));
            var g = RaApi.ParseGameData(doc.RootElement);
            ASSERT_NUM_EQUALS(g.GameId, 1234);
            ASSERT_NUM_EQUALS(g.Achievements.Count, 4);
            ASSERT_STR_EQUALS(g.Achievements[0].MemAddr, "0xH0010=5");
            ASSERT_STR_EQUALS(g.Achievements[0].BadgeUrl, "https://media.retroachievements.org/Badge/00001.png");
            ASSERT_STR_EQUALS(g.Achievements[0].BadgeLockedUrl, "https://media.retroachievements.org/Badge/00001_lock.png");
            ASSERT_NUM_EQUALS(g.Leaderboards.Count, 1);
            ASSERT_STR_EQUALS(g.RichPresencePatch, "Display:\nLives @Number(0xH0013)");
        });

        TEST("ping_form", () =>
        {
            using var srv = new FakeRaServer { Handler = DefaultHandler };
            using var api = new RaApi(srv.Url, UA);
            api.PingAsync("Tester", "TOKEN123", 1234, "Lives 3", true, "abcd").Wait();
            var f = srv.Take("ping").Single().Form;
            ASSERT_STR_EQUALS(f["g"], "1234");
            ASSERT_STR_EQUALS(f["m"], "Lives 3");
            ASSERT_STR_EQUALS(f["h"], "1");
            ASSERT_STR_EQUALS(f["x"], "abcd");
            ASSERT_STR_EQUALS(f["t"], "TOKEN123");
        });

        TEST("session_softcore", () => Session(hardcore: false));
        TEST("session_hardcore", () => Session(hardcore: true));
        TEST("unknown_game", UnknownGame);
        TEST("offline_queue", OfflineQueue);
        TEST("state_load_reset", StateLoadReset);
        TEST("links", Links);
        TEST("logout", Logout);
        TEST("logout_stops_submissions", LogoutStopsSubmissions);
        TEST("queue_keyed_by_user", QueueKeyedByUser);
        TEST("image_cache", ImageCache);
    }

    static void Links()
    {
        ASSERT_STR_EQUALS(RaLinks.Game(1234), "https://retroachievements.org/game/1234");
        ASSERT_STR_EQUALS(RaLinks.Achievement(101), "https://retroachievements.org/achievement/101");
        ASSERT_STR_EQUALS(RaLinks.Leaderboard(201), "https://retroachievements.org/leaderboardinfo.php?i=201");
        ASSERT_STR_EQUALS(RaLinks.User("Tester"), "https://retroachievements.org/user/Tester");
        ASSERT_STR_EQUALS(RaLinks.UserPic("Tester"), "https://media.retroachievements.org/UserPic/Tester.png");
        ASSERT_STR_EQUALS(RaLinks.Game(uint.MaxValue), "https://retroachievements.org/game/4294967295");
        ASSERT_TRUE(RaLinks.Game(0) == null && RaLinks.Achievement(0) == null && RaLinks.Leaderboard(0) == null);
        // hostile names stay one path segment: nothing that ends the path, starts a query or fragment, or climbs up
        ASSERT_STR_EQUALS(RaLinks.User("../x?y#z"), "https://retroachievements.org/user/%2E%2E%2Fx%3Fy%23z");
        ASSERT_STR_EQUALS(RaLinks.UserPic("../x?y#z"), "https://media.retroachievements.org/UserPic/%2E%2E%2Fx%3Fy%23z.png");
        ASSERT_STR_EQUALS(RaLinks.User("a b%20c\\d"), "https://retroachievements.org/user/a%20b%2520c%5Cd");
        ASSERT_STR_EQUALS(RaLinks.User("Jos\u00e9"), "https://retroachievements.org/user/Jos%C3%A9");
        ASSERT_STR_EQUALS(RaLinks.User("x\r\nLocation: y"), "https://retroachievements.org/user/x%0D%0ALocation%3A%20y");
        foreach (var bad in new[] { null, "", ".", "..", "....", new string('a', 65) })
        {
            ASSERT_TRUE(RaLinks.User(bad) == null);
            ASSERT_TRUE(RaLinks.UserPic(bad) == null);
        }
        foreach (var name in new[] { "Tester", "../x?y#z", "a/b", "@evil.com", "javascript:alert(1)", "x/../../admin", "%2e%2e", "\u0000" })
        {
            var u = RaLinks.User(name);
            ASSERT_TRUE(u != null && RaLinks.IsSiteLink(u));
            var uri = new Uri(u);
            ASSERT_STR_EQUALS(uri.Host, "retroachievements.org");
            ASSERT_STR_EQUALS(uri.Scheme, "https");
            ASSERT_TRUE(uri.Query.Length == 0 && uri.Fragment.Length == 0);
            ASSERT_NUM_EQUALS(uri.Segments.Length, 3); // "/", "user/", name
            ASSERT_STR_EQUALS(Uri.UnescapeDataString(uri.Segments[2]), name);
        }
        foreach (var url in new[] { RaLinks.Game(7), RaLinks.Achievement(8), RaLinks.Leaderboard(9) })
            ASSERT_TRUE(RaLinks.IsSiteLink(url));
        foreach (var url in new[] { null, "", "https://retroachievements.org/game/", "https://retroachievements.org/game/12a",
                     "https://retroachievements.org/game/012", "https://retroachievements.org/game/1?x=1", "http://retroachievements.org/game/1",
                     "https://retroachievements.org.evil.com/game/1", "https://retroachievements.org/user/a/b", "https://retroachievements.org/user/%2E%2E",
                     "https://retroachievements.org/user/a?b", "https://evil.com/", "file:///c:/windows", "https://retroachievements.org/achievement/99999999999" })
            ASSERT_FALSE(RaLinks.IsSiteLink(url));
        // notifications carry only these forms
        using var srv = new FakeRaServer { Handler = DefaultHandler };
        using var s = new AchievementSession(new RaApi(srv.Url, UA), null);
        s.LoginAsync("tester", "hunter2").Wait();
        s.HardcoreEnabled = true;
        var nes = NewNes(out var rom);
        s.LoadGameAsync(rom).Wait();
        nes.Ram[0x10] = 4; s.DoFrame(nes);
        nes.Ram[0x10] = 5; s.DoFrame(nes);
        var notes = Drain(s);
        ASSERT_STR_EQUALS(notes.Single(n => n.Kind == RaNotificationKind.GameLoaded).Link, "https://retroachievements.org/game/1234");
        var un = notes.Single(n => n.Kind == RaNotificationKind.Unlocked);
        ASSERT_STR_EQUALS(un.Link, "https://retroachievements.org/achievement/101");
        ASSERT_TRUE(un.Hardcore);
        ASSERT_STR_EQUALS(s.ProfileUrl, "https://retroachievements.org/user/Tester");
        ASSERT_STR_EQUALS(s.AvatarUrl, "https://media.retroachievements.org/UserPic/Tester.png");
    }

    static void Logout()
    {
        using var srv = new FakeRaServer { Handler = DefaultHandler };
        using var s = new AchievementSession(new RaApi(srv.Url, UA), null);
        string loggedOut = null;
        int events = 0;
        s.LoggedOut += u => { loggedOut = u; events++; };
        s.LoginAsync("tester", "hunter2").Wait();
        ASSERT_NUM_EQUALS(s.Score, 100);
        var nes = NewNes(out var rom);
        s.HardcoreEnabled = true;
        s.LoadGameAsync(rom).Wait();
        ASSERT_TRUE(s.HardcoreActive);
        nes.Ram[0x10] = 4; s.DoFrame(nes);
        s.Logout();
        ASSERT_FALSE(s.IsLoggedIn);
        ASSERT_TRUE(s.Token == null && s.User == null);
        ASSERT_STR_EQUALS(loggedOut, "Tester");
        ASSERT_NUM_EQUALS(s.Score, 0);
        ASSERT_NUM_EQUALS(s.GameId, 0); // the game's achievements ended with the login
        ASSERT_FALSE(s.HardcoreActive);
        ASSERT_NUM_EQUALS(s.GetAchievements().Count, 0);
        ASSERT_TRUE(s.AvatarUrl == null && s.ProfileUrl == null);
        // the trigger condition comes true after the logout: nothing unlocks, nothing is sent
        nes.Ram[0x10] = 5;
        for (int i = 0; i < 5; i++) s.DoFrame(nes);
        Thread.Sleep(200);
        ASSERT_NUM_EQUALS(srv.Take("awardachievement").Count, 0);
        ASSERT_FALSE(Drain(s).Exists(n => n.Kind == RaNotificationKind.Unlocked));
        // a second logout is a no-op (no second event)
        s.Logout();
        ASSERT_NUM_EQUALS(events, 1);
        // a refused token logs out on its own and says so (the front end then deletes the stored token)
        using var srv2 = new FakeRaServer();
        srv2.Handler = f => f.GetValueOrDefault("r") == "achievementsets"
            ? (401, """{"Success":false,"Error":"The access token has expired.","Code":"expired_token"}""") : DefaultHandler(f);
        using var s2 = new AchievementSession(new RaApi(srv2.Url, UA), null);
        string loggedOut2 = null;
        s2.LoggedOut += u => loggedOut2 = u;
        s2.LoginWithTokenAsync("Tester", "TOKEN123").Wait();
        s2.LoadGameAsync(rom).Wait();
        ASSERT_FALSE(s2.IsLoggedIn);
        ASSERT_STR_EQUALS(loggedOut2, "Tester");
    }

    static void EarnOffline(FakeRaServer srv, string path, string user, string pw)
    {
        using var s = new AchievementSession(new RaApi(srv.Url, UA), path);
        s.LoginAsync(user, pw).Wait();
        var nes = NewNes(out var rom);
        s.LoadGameAsync(rom).Wait();
        nes.Ram[0x10] = 4; s.DoFrame(nes);
        nes.Ram[0x10] = 5; s.DoFrame(nes);
        ASSERT_TRUE(WaitFor(() => srv.Take("awardachievement").Count >= 1));
        ASSERT_NUM_EQUALS(s.PendingSubmissions, 1);
    }

    static void LogoutStopsSubmissions()
    {
        string path = Path.Combine(Path.GetTempPath(), $"nestest-ra-logout-{Environment.ProcessId}.json");
        File.Delete(path);
        try
        {
            bool online = false;
            using var srv = new FakeRaServer();
            srv.Handler = f => f.GetValueOrDefault("r") == "awardachievement" && !online ? (503, "busy") : DefaultHandler(f);
            using var s = new AchievementSession(new RaApi(srv.Url, UA), path);
            s.LoginAsync("tester", "hunter2").Wait();
            var nes = NewNes(out var rom);
            s.LoadGameAsync(rom).Wait();
            nes.Ram[0x10] = 4; s.DoFrame(nes);
            nes.Ram[0x10] = 5; s.DoFrame(nes);
            ASSERT_TRUE(WaitFor(() => srv.Take("awardachievement").Count >= 1));
            // logged out while the unlock waits for the server: the server comes back, but nothing goes out without the user
            s.Logout();
            online = true;
            int before = srv.Take("awardachievement").Count;
            Thread.Sleep(2500); // the retry backoff is 1-2 s at this point
            ASSERT_NUM_EQUALS(srv.Take("awardachievement").Count, before);
            ASSERT_NUM_EQUALS(s.PendingSubmissionsAllUsers, 1);
            ASSERT_NUM_EQUALS(s.PendingSubmissions, 0);
            // the same user logs in again: their unlock is sent (late, with their token)
            s.LoginWithTokenAsync("Tester", "TOKEN123").Wait();
            ASSERT_TRUE(WaitFor(() => s.PendingSubmissionsAllUsers == 0));
            var aw = srv.Take("awardachievement").Last().Form;
            ASSERT_STR_EQUALS(aw["u"], "Tester");
            ASSERT_STR_EQUALS(aw["t"], "TOKEN123");
        }
        finally { File.Delete(path); }
    }

    static void QueueKeyedByUser()
    {
        string path = Path.Combine(Path.GetTempPath(), $"nestest-ra-users-{Environment.ProcessId}.json");
        File.Delete(path);
        try
        {
            bool online = false;
            using var srv = new FakeRaServer();
            srv.Handler = f => f.GetValueOrDefault("r") == "awardachievement" && !online ? (503, "busy") : DefaultHandler(f);
            EarnOffline(srv, path, "tester", "hunter2"); // Tester's unlock waits on disk
            online = true;
            using var s = new AchievementSession(new RaApi(srv.Url, UA), path);
            // another user on the same machine: Tester's unlock must not be sent with Other's token
            s.LoginAsync("other", "pw2").Wait();
            ASSERT_STR_EQUALS(s.User, "Other");
            ASSERT_NUM_EQUALS(s.PendingSubmissions, 0);
            ASSERT_NUM_EQUALS(s.PendingSubmissionsAllUsers, 1);
            int before = srv.Take("awardachievement").Count;
            Thread.Sleep(500);
            ASSERT_NUM_EQUALS(srv.Take("awardachievement").Count, before);
            ASSERT_FALSE(srv.Take("awardachievement").Exists(q => q.Form.GetValueOrDefault("t") == "TOKEN456"));
            ASSERT_NUM_EQUALS(new RaSubmitQueue(path).Count, 1);
            // Other earns one too: queued under Other and sent with Other's token
            var nes = NewNes(out var rom);
            s.LoadGameAsync(rom).Wait();
            nes.Ram[0x10] = 4; s.DoFrame(nes);
            nes.Ram[0x10] = 5; s.DoFrame(nes);
            ASSERT_TRUE(WaitFor(() => srv.Take("awardachievement").Exists(q => q.Form.GetValueOrDefault("u") == "Other")));
            var mine = srv.Take("awardachievement").Single(q => q.Form.GetValueOrDefault("u") == "Other").Form;
            ASSERT_STR_EQUALS(mine["t"], "TOKEN456");
            ASSERT_TRUE(WaitFor(() => s.PendingSubmissions == 0));
            ASSERT_NUM_EQUALS(s.PendingSubmissionsAllUsers, 1);
            // switch back: Tester's unlock goes out with Tester's token
            s.Logout();
            s.LoginWithTokenAsync("Tester", "TOKEN123").Wait();
            ASSERT_TRUE(WaitFor(() => s.PendingSubmissionsAllUsers == 0));
            var theirs = srv.Take("awardachievement").Last().Form;
            ASSERT_STR_EQUALS(theirs["u"], "Tester");
            ASSERT_STR_EQUALS(theirs["t"], "TOKEN123");
            ASSERT_TRUE(theirs.ContainsKey("o"));
            ASSERT_TRUE(srv.Take("awardachievement").All(q => (q.Form["u"] == "Tester") == (q.Form["t"] == "TOKEN123")));
        }
        finally { File.Delete(path); }
    }

    static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    static void ImageCache()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"nestest-ra-images-{Environment.ProcessId}");
        try
        {
            using var srv = new FakeRaServer();
            srv.GetHandler = p => p switch
            {
                "/UserPic/Tester.png" => (200, TinyPng),
                "/UserPic/Html.png" => (200, Encoding.ASCII.GetBytes("<html>oops</html>")),
                "/UserPic/Huge.png" => (200, TinyPng.Concat(new byte[RaImageCache.MaxBytes]).ToArray()),
                _ => (404, Encoding.ASCII.GetBytes("not found")),
            };
            using var cache = new RaImageCache(dir, UA);
            // a missing avatar (404), an error page served as 200, an oversized response: no picture, no exception, nothing cached
            foreach (var name in new[] { "Missing", "Html", "Huge" })
            {
                string url = srv.Root + "/UserPic/" + name + ".png";
                ASSERT_TRUE(cache.GetFileAsync(url).Result == null);
                ASSERT_TRUE(cache.GetBytesAsync(url).Result == null);
                ASSERT_FALSE(File.Exists(cache.FileFor(url)));
            }
            // a failure is remembered: no second request for a while
            int downloads = cache.Downloads;
            ASSERT_TRUE(cache.GetFileAsync(srv.Root + "/UserPic/Missing.png").Result == null);
            ASSERT_NUM_EQUALS(cache.Downloads, downloads);
            // the server is gone entirely
            var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
            ASSERT_TRUE(cache.GetFileAsync($"http://127.0.0.1:{port}/UserPic/Tester.png").Result == null);
            // not http(s), or nothing at all
            ASSERT_TRUE(cache.GetFileAsync("file:///c:/windows/win.ini").Result == null);
            ASSERT_TRUE(cache.GetFileAsync(null).Result == null);
            ASSERT_TRUE(cache.FileFor("ftp://x/y.png") == null);
            // a good picture: fetched once, then read from disk
            string good = srv.Root + "/UserPic/Tester.png";
            var file = cache.GetFileAsync(good).Result;
            ASSERT_TRUE(file != null && File.ReadAllBytes(file).AsSpan().SequenceEqual(TinyPng));
            ASSERT_STR_EQUALS(Path.GetFileName(file), "UserPic-Tester.png");
            ASSERT_STR_EQUALS(Path.GetFileName(cache.FileFor("https://media.retroachievements.org/Badge/12345_lock.png")), "12345_lock.png");
            ASSERT_STR_EQUALS(Path.GetFileName(cache.FileFor("https://media.retroachievements.org/Images/000001.png")), "Images-000001.png");
            downloads = cache.Downloads;
            ASSERT_TRUE(cache.GetBytesAsync(good).Result.AsSpan().SequenceEqual(TinyPng));
            ASSERT_NUM_EQUALS(cache.Downloads, downloads);
            ASSERT_STR_EQUALS(cache.Cached(good), file);
            // a hostile name never leaves the cache folder
            var hostile = cache.FileFor(srv.Root + "/UserPic/" + RaLinks.EncodeName("../../x") + ".png");
            ASSERT_STR_EQUALS(Path.GetDirectoryName(hostile), dir);
            ASSERT_TRUE(hostile.EndsWith(".img", StringComparison.Ordinal));
            // a session's avatar URL that fails (offline) is simply no picture
            ASSERT_TRUE(cache.GetFileAsync(RaLinks.UserPic("Nobody")!.Replace("https://media.retroachievements.org", $"http://127.0.0.1:{port}")).Result == null);
            ASSERT_TRUE(RaImageCache.IsImage(TinyPng) && !RaImageCache.IsImage(Encoding.ASCII.GetBytes("GIF")) && !RaImageCache.IsImage([]));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    static string Md5(string s) => Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(s)));

    static Nes NewNes(out byte[] rom)
    {
        rom = CheatTest.SyntheticRom();
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, rom));
        return nes;
    }

    static void Session(bool hardcore)
    {
        using var srv = new FakeRaServer { Handler = DefaultHandler };
        using var s = new AchievementSession(new RaApi(srv.Url, UA), null);
        s.LoginAsync("tester", "hunter2").Wait();
        s.HardcoreEnabled = hardcore;
        var nes = NewNes(out var rom);
        s.LoadGameAsync(rom).Wait();
        ASSERT_NUM_EQUALS(s.GameId, 1234);
        ASSERT_STR_EQUALS(s.RomHash, NesCore.Achievements.Rcheevos.rc.rc_hash_nes(rom));
        ASSERT_NUM_EQUALS(s.HardcoreActive, hardcore);
        var ss = srv.Take("startsession").Single().Form;
        ASSERT_STR_EQUALS(ss["h"], hardcore ? "1" : "0");
        ASSERT_STR_EQUALS(ss["m"], s.RomHash);
        var notes = Drain(s);
        ASSERT_TRUE(notes.Exists(n => n.Kind == RaNotificationKind.GameLoaded && n.Text.Contains("1 of 3") && n.Text.Contains(hardcore ? "HARDCORE" : "softcore")));

        var list = s.GetAchievements();
        ASSERT_NUM_EQUALS(list.Count, 3); // unofficial hidden
        ASSERT_TRUE(list.Single(a => a.Info.Id == 102).Unlocked);
        ASSERT_FALSE(list.Single(a => a.Info.Id == 101).Unlocked);
        ASSERT_TRUE(list.Single(a => a.Info.Id == 104).Unsupported);

        // not yet
        nes.Ram[0x10] = 4;
        s.DoFrame(nes);
        s.DoFrame(nes);
        ASSERT_NUM_EQUALS(srv.Take("awardachievement").Count, 0);
        // trigger
        nes.Ram[0x10] = 5;
        s.DoFrame(nes);
        ASSERT_TRUE(WaitFor(() => srv.Take("awardachievement").Count == 1));
        var aw = srv.Take("awardachievement")[0].Form;
        ASSERT_STR_EQUALS(aw["a"], "101");
        ASSERT_STR_EQUALS(aw["h"], hardcore ? "1" : "0");
        ASSERT_STR_EQUALS(aw["m"], s.RomHash);
        ASSERT_STR_EQUALS(aw["u"], "Tester");
        ASSERT_STR_EQUALS(aw["v"], RaApi.AwardSignature(101, "Tester", hardcore, 0));
        ASSERT_FALSE(aw.ContainsKey("o"));
        notes = Drain(s);
        ASSERT_TRUE(notes.Exists(n => n.Kind == RaNotificationKind.Unlocked && n.Title.Contains("Five")));
        ASSERT_TRUE(notes.Exists(n => n.Kind == RaNotificationKind.Mastered) == false); // 104 is unsupported, set not complete
        ASSERT_TRUE(s.GetAchievements().Single(a => a.Info.Id == 101).Unlocked);
        // stays unlocked, never re-sent
        for (int i = 0; i < 5; i++) s.DoFrame(nes);
        Thread.Sleep(100);
        ASSERT_NUM_EQUALS(srv.Take("awardachievement").Count, 1);

        // leaderboards only run in hardcore (as rc_client)
        nes.Ram[0x12] = 42;
        nes.Ram[0x11] = 1; s.DoFrame(nes);
        nes.Ram[0x11] = 0; s.DoFrame(nes);
        if (hardcore)
        {
            ASSERT_NUM_EQUALS(s.GetActiveTrackers().Count, 1);
            ASSERT_STR_EQUALS(s.GetActiveTrackers()[0], "42");
        }
        else
            ASSERT_NUM_EQUALS(s.GetActiveTrackers().Count, 0);
        nes.Ram[0x11] = 3; nes.Ram[0x12] = 77; s.DoFrame(nes);
        if (hardcore)
        {
            ASSERT_TRUE(WaitFor(() => srv.Take("submitlbentry").Count == 1));
            var lb = srv.Take("submitlbentry")[0].Form;
            ASSERT_STR_EQUALS(lb["i"], "201");
            ASSERT_STR_EQUALS(lb["s"], "77");
            ASSERT_STR_EQUALS(lb["v"], RaApi.LeaderboardSignature(201, "Tester", 77, 0));
            ASSERT_NUM_EQUALS(s.GetActiveTrackers().Count, 0);
        }
        else
        {
            Thread.Sleep(100);
            ASSERT_NUM_EQUALS(srv.Take("submitlbentry").Count, 0);
        }

        // rich presence (evaluated at most once a second on the emulation thread)
        nes.Ram[0x13] = 3;
        Thread.Sleep(1050);
        s.DoFrame(nes);
        ASSERT_STR_EQUALS(s.RichPresence, "Lives 3");

        // password never sent after login
        ASSERT_FALSE(srv.Requests.Any(q => q.Form.GetValueOrDefault("r") != "login2" && q.Form.ContainsKey("p")));
        ASSERT_TRUE(srv.Requests.All(q => q.UserAgent == UA));
    }

    static void UnknownGame()
    {
        using var srv = new FakeRaServer { Handler = f => f.GetValueOrDefault("r") == "achievementsets"
            ? (200, """{"Success":true,"GameId":0,"Sets":[]}""") : DefaultHandler(f) };
        using var s = new AchievementSession(new RaApi(srv.Url, UA), null);
        s.LoginAsync("tester", "hunter2").Wait();
        s.HardcoreEnabled = true;
        var nes = NewNes(out var rom);
        s.LoadGameAsync(rom).Wait();
        ASSERT_NUM_EQUALS(s.GameId, 0);
        ASSERT_FALSE(s.HardcoreActive); // nothing to protect: hardcore restrictions lifted
        ASSERT_NUM_EQUALS(srv.Take("startsession").Count, 0);
        s.DoFrame(nes);
    }

    static void OfflineQueue()
    {
        string path = Path.Combine(Path.GetTempPath(), $"nestest-ra-queue-{Environment.ProcessId}.json");
        File.Delete(path);
        try
        {
            bool online = false;
            using var srv = new FakeRaServer();
            srv.Handler = f => f.GetValueOrDefault("r") == "awardachievement" && !online ? (503, "busy") : DefaultHandler(f);
            using (var s = new AchievementSession(new RaApi(srv.Url, UA), path))
            {
                s.LoginAsync("tester", "hunter2").Wait();
                var nes = NewNes(out var rom);
                s.LoadGameAsync(rom).Wait();
                nes.Ram[0x10] = 4; // triggers must be false once before they can fire (rcheevos WAITING state)
                s.DoFrame(nes);
                nes.Ram[0x10] = 5;
                s.DoFrame(nes);
                ASSERT_TRUE(WaitFor(() => srv.Take("awardachievement").Count >= 1));
                ASSERT_NUM_EQUALS(s.PendingSubmissions, 1);
                // written to disk at once
                ASSERT_TRUE(File.Exists(path));
                var text = File.ReadAllText(path);
                ASSERT_TRUE(text.Contains("\"id\": 101"));
                ASSERT_FALSE(text.Contains("TOKEN123"));
                ASSERT_FALSE(text.Contains("hunter2"));
            }
            // a new session (app restart) picks the queue up and submits it as a late unlock once the server is back
            ASSERT_NUM_EQUALS(new RaSubmitQueue(path).Count, 1);
            online = true;
            int before = srv.Take("awardachievement").Count;
            using (var s2 = new AchievementSession(new RaApi(srv.Url, UA), path))
            {
                s2.LoginWithTokenAsync("Tester", "TOKEN123").Wait();
                ASSERT_TRUE(WaitFor(() => s2.PendingSubmissions == 0));
                var aw = srv.Take("awardachievement").Last().Form;
                ASSERT_TRUE(srv.Take("awardachievement").Count > before);
                ASSERT_STR_EQUALS(aw["a"], "101");
                ASSERT_TRUE(aw.ContainsKey("o"));
                ASSERT_STR_EQUALS(aw["v"], RaApi.AwardSignature(101, "Tester", false, uint.Parse(aw["o"])));
            }
            ASSERT_NUM_EQUALS(new RaSubmitQueue(path).Count, 0);
        }
        finally { File.Delete(path); }
    }

    static void StateLoadReset()
    {
        // a hit-count achievement: 0xH0010=5 for 3 frames. A state load (softcore) restarts the count.
        using var srv = new FakeRaServer();
        srv.Handler = f => f.GetValueOrDefault("r") == "achievementsets"
            ? (200, GameJson(1234).Replace("\"MemAddr\":\"0xH0010=5\",\"BadgeName\":\"00001\"", "\"MemAddr\":\"0xH0010=5.3.\",\"BadgeName\":\"00001\""))
            : DefaultHandler(f);
        using var s = new AchievementSession(new RaApi(srv.Url, UA), null);
        s.LoginAsync("tester", "hunter2").Wait();
        var nes = NewNes(out var rom);
        s.LoadGameAsync(rom).Wait();
        nes.Ram[0x10] = 4;
        s.DoFrame(nes);
        nes.Ram[0x10] = 5;
        s.DoFrame(nes);
        s.DoFrame(nes);
        // 2 of 3 hits; without the reset the next frame would unlock it
        s.OnStateLoaded();
        s.DoFrame(nes);
        s.DoFrame(nes);
        Thread.Sleep(100);
        ASSERT_NUM_EQUALS(srv.Take("awardachievement").Count, 0);
        s.DoFrame(nes);
        ASSERT_TRUE(WaitFor(() => srv.Take("awardachievement").Count == 1));
    }
}
