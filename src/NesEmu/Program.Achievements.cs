using System.Drawing.Imaging;
using System.Net;
using NesCore.Achievements;
using Brand = NesCore.Branding.Theme;

namespace NesEmu;

static partial class Program
{
    /// <summary>A stand-in for retroachievements.org inside the process (nothing goes on the network): dorequest.php answers for a
    /// login, a small set and a session, and generated PNGs for badges and the user picture (a 404 for "NoPic").</summary>
    sealed class FakeRaHandler : HttpMessageHandler
    {
        public int ImageRequests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                Interlocked.Increment(ref ImageRequests);
                string path = request.RequestUri!.AbsolutePath;
                if (path.Contains("NoPic", StringComparison.Ordinal)) return new HttpResponseMessage(HttpStatusCode.NotFound);
                bool avatar = path.Contains("/UserPic/", StringComparison.Ordinal), locked = path.Contains("_lock", StringComparison.Ordinal);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Png(avatar ? Theme.Magenta : locked ? Theme.Rim : Theme.Amber, avatar)) };
            }
            var form = (await request.Content!.ReadAsStringAsync(cancellationToken)).Split('&')
                .Select(kv => kv.Split('=', 2)).ToDictionary(kv => WebUtility.UrlDecode(kv[0]), kv => kv.Length > 1 ? WebUtility.UrlDecode(kv[1]) : "");
            string json = form.GetValueOrDefault("r") switch
            {
                "login2" => $$"""{"Success":true,"User":"{{form.GetValueOrDefault("u")}}","Token":"SELFTEST","Score":1234,"SoftcoreScore":56}""",
                "achievementsets" => """
                    {"Success":true,"GameId":4321,"Title":"Selftest Quest","ImageIconUrl":"https://media.retroachievements.org/Images/000001.png","RichPresencePatch":"",
                     "Sets":[{"Achievements":[
                       {"ID":9001,"Title":"First steps","Description":"Leave the starting room","Flags":3,"Points":5,"MemAddr":"0xH0010=1","BadgeName":"90001"},
                       {"ID":9002,"Title":"Treasure hunter","Description":"Open every chest in the first dungeon","Flags":3,"Points":10,"MemAddr":"0xH0010=2","BadgeName":"90002"},
                       {"ID":9003,"Title":"No damage","Description":"Beat the first boss without getting hit","Flags":3,"Points":25,"MemAddr":"0xH0010=3","BadgeName":"90003"}],
                      "Leaderboards":[{"ID":7001,"Title":"Speedrun","Description":"Fastest time to the credits","Mem":"STA:0xH0011=1::CAN:0xH0011=2::SUB:0xH0011=3::VAL:0xH0012","Format":"FRAMES"}]}]}
                    """,
                "startsession" => """{"Success":true,"Unlocks":[{"ID":9001}],"HardcoreUnlocks":[{"ID":9001}]}""",
                _ => """{"Success":true}""",
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        }

        static byte[] Png(Color c, bool ring)
        {
            using var b = new Bitmap(64, 64);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(c);
                if (ring) using (var p = new Pen(Theme.Cyan, 6)) g.DrawEllipse(p, 10, 10, 44, 44);
            }
            using var ms = new MemoryStream();
            b.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
    }

    /// <summary>
    /// Selftest: the RetroAchievements window with a fake session (in-process fake server): the user header (picture, name, mode,
    /// points; Profile, Switch user, Log out), the game line with its page link, badges, and the links each row opens (captured,
    /// no browser is started), drawn off screen to ra-window.png; then a logout from the window's button clears the session.
    /// </summary>
    static int AchievementsWindowTest(string outDir)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: achievements window: FAIL " + what); } }
        string cacheDir = Path.Combine(Settings.AchievementsDir, "ra-selftest");
        var handler = new FakeRaHandler();
        var opened = new List<string>();
        AchievementsForm.OpenOverride = u => { opened.Add(u); return true; };
        try
        {
            using var session = new AchievementSession(new RaApi("https://ra.selftest.invalid/dorequest.php", MainForm.RaUserAgent(), handler), null);
            using var badges = new RaImageCache(Path.Combine(cacheDir, "badges"), MainForm.RaUserAgent(), null, handler);
            using var avatars = new RaImageCache(Path.Combine(cacheDir, "avatars"), MainForm.RaUserAgent(), TimeSpan.FromDays(1), handler);
            session.LoginAsync("Tester", "not-a-real-password").GetAwaiter().GetResult();
            session.HardcoreEnabled = true;
            session.LoadGameAsync(new byte[16 + 16384]).GetAwaiter().GetResult();
            Check(session.GameId == 4321, "fake game loaded");
            int logouts = 0, logins = 0;
            using var f = new AchievementsForm(session, badges, avatars, () => logins++, () => { logouts++; session.Logout(); }, () => { })
            {
                StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000), ShowInTaskbar = false,
            };
            session.Changed += f.RefreshLists; // synchronous here: the test runs on the UI thread
            f.Show();
            var until = Environment.TickCount64 + 5000;
            while (Environment.TickCount64 < until && !(f.HasAvatar && f.AchievementList.SmallImageList!.Images.Count >= 3)) Pump(20);
            Pump(100);
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(Path.Combine(outDir, "ra-window.png"), ImageFormat.Png);
                AuditShot(f, "ra-window", bmp);
            }
            Check(f.UserText.StartsWith("Tester - hardcore - ", StringComparison.Ordinal) && f.UserText.Contains("points", StringComparison.Ordinal) && f.UserText.Contains("softcore", StringComparison.Ordinal),
                $"user line \"{f.UserText}\"");
            Check(f.GameText.StartsWith("Selftest Quest - 1 of 3 unlocked", StringComparison.Ordinal), $"game line \"{f.GameText}\"");
            Check(f.HasAvatar, "user picture loaded");
            Check(f.AchievementList.SmallImageList!.Images.Count >= 3, $"badges loaded ({f.AchievementList.SmallImageList.Images.Count})");
            Check(f.ProfileLinkShown && f.GameLinkShown && f.LogInOutText == "Log out", "Profile, Game page and Log out shown");
            // links: rows (double-click / Enter / context menu), profile, game page
            f.AchievementList.Items[0].Selected = true;
            var first = (RaAchievementView)f.AchievementList.Items[0].Tag!;
            Check(AchievementsForm.OpenSelected(f.AchievementList), "achievement row opens");
            f.Tabs.SelectedIndex = 1; // the list gets its window when its tab is shown
            Pump(50);
            f.LeaderboardList.Items[0].Selected = true;
            Check(AchievementsForm.OpenSelected(f.LeaderboardList), "leaderboard row opens");
            AchievementsForm.OpenLink(session.ProfileUrl);
            AchievementsForm.OpenLink(RaLinks.Game(session.GameId));
            Check(!AchievementsForm.OpenLink("https://evil.example/") && !AchievementsForm.OpenLink("https://media.retroachievements.org/Badge/90001.png"),
                "URLs that are not RetroAchievements pages are refused");
            string[] want =
            [
                "https://retroachievements.org/achievement/" + first.Info.Id, "https://retroachievements.org/leaderboardinfo.php?i=7001",
                "https://retroachievements.org/user/Tester", "https://retroachievements.org/game/4321",
            ];
            Check(opened.SequenceEqual(want), "opened " + string.Join(", ", opened));
            // the user line reaches WCAG AA on the window background
            using (var shot = new Bitmap(f.ClientSize.Width, f.ClientSize.Height))
            {
                f.DrawToBitmap(shot, new Rectangle(0, 0, f.ClientSize.Width, f.ClientSize.Height));
                var r = f.RectangleToClient(f.Controls.OfType<TableLayoutPanel>().First().RectangleToScreen(new Rectangle(0, 0, 400, 30)));
                double best = 1;
                uint bg = (uint)Theme.Night.ToArgb();
                for (int y = Math.Max(0, r.Top); y < Math.Min(shot.Height, r.Bottom); y++)
                    for (int x = Math.Max(0, r.Left); x < Math.Min(shot.Width, r.Right); x++)
                        best = Math.Max(best, Brand.Contrast((uint)shot.GetPixel(x, y).ToArgb(), bg));
                Check(best >= 4.5, $"user line contrast {best:0.0}:1");
            }
            // log out from the window: the session forgets the token, the window says so and offers Log in
            f.Controls.OfType<TableLayoutPanel>().First().Controls.OfType<FlowLayoutPanel>().First().Controls.OfType<Button>().Last().PerformClick();
            Pump(50);
            Check(logouts == 1 && !session.IsLoggedIn && session.Token == null, "Log out button logs out");
            Check(f.UserText == "Not logged in" && f.LogInOutText == "Log in…" && !f.ProfileLinkShown && f.AchievementList.Items.Count == 0 && !f.HasAvatar,
                $"window after logout: \"{f.UserText}\", button \"{f.LogInOutText}\", {f.AchievementList.Items.Count} rows");
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(Path.Combine(outDir, "ra-window-logged-out.png"), ImageFormat.Png);
                AuditShot(f, "ra-window-logged-out", bmp);
            }
            f.Close();
            Console.WriteLine($"selftest: achievements window: user header, {want.Length} links, logout " + (fail == 0 ? "ok" : fail + " failures"));
        }
        finally
        {
            AchievementsForm.OpenOverride = null;
            try { Directory.Delete(cacheDir, true); } catch (IOException) { }
        }
        return fail == 0 ? 0 : 42;
    }

    /// <summary>
    /// Selftest: Windows notifications. The toast XML for an unlock (badge as app logo, text, Hardcore tag, click opens the
    /// achievement page; server text escaped; a foreign link dropped) loads as a WinRT XmlDocument; registering a throwaway
    /// AppUserModelID writes exactly DisplayName and IconUri under HKCU\Software\Classes\AppUserModelId; a toast shown with
    /// SuppressPopup (no banner on screen) reaches the notification centre; removing the registration deletes the key and the
    /// toast. The test id is removed even when a check fails. Where Windows has no toasts (policy, Server Core) that part is skipped.
    /// </summary>
    static int ToastTest()
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: toasts: FAIL " + what); } }
        string dir = Path.Combine(Settings.AchievementsDir, "toast-selftest");
        Directory.CreateDirectory(dir);
        string badge = Path.Combine(dir, "90001.png");
        using (var b = new Bitmap(64, 64)) { using (var g = Graphics.FromImage(b)) g.Clear(Theme.Amber); b.Save(badge, ImageFormat.Png); }

        var n = new RaNotification(RaNotificationKind.Unlocked, "Achievement unlocked: <Tre&sure> \"hunter\"", "Open every chest\u0001 (10 points)",
            "https://media.retroachievements.org/Badge/90001.png") { Link = RaLinks.Achievement(9002), Hardcore = true };
        string xml = WindowsToasts.BuildXml(n, badge);
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        var texts = doc.Descendants("text").Select(t => t.Value).ToList();
        Check(texts.Count == 3 && texts[0] == "Achievement unlocked: <Tre&sure> \"hunter\"" && texts[1] == "Open every chest (10 points) - Hardcore" && texts[2] == "RetroAchievements",
            "toast text: " + string.Join(" | ", texts));
        Check(doc.Root!.Attribute("launch")?.Value == "https://retroachievements.org/achievement/9002" && doc.Root.Attribute("activationType")?.Value == "protocol",
            "click opens the achievement page");
        var img = doc.Descendants("image").SingleOrDefault();
        Check(img?.Attribute("placement")?.Value == "appLogoOverride" && img.Attribute("src")?.Value == new Uri(badge).AbsoluteUri, "badge as app logo: " + img);
        Check(doc.Descendants("audio").Single().Attribute("silent")?.Value == "true", "silent (the app plays its own sound)");
        string foreign = WindowsToasts.BuildXml(n with { Link = "https://evil.example/x" }, Path.Combine(dir, "missing.png"));
        Check(!foreign.Contains("launch", StringComparison.Ordinal) && !foreign.Contains("<image", StringComparison.Ordinal), "foreign link and missing picture left out");
        string? xmlError = WindowsToasts.ValidateXml(xml);
        bool winrt = xmlError == null || !xmlError.StartsWith("WinRT", StringComparison.Ordinal);
        Check(xmlError == null || !winrt, "WinRT XmlDocument loads the toast: " + xmlError);

        string id = "BeamRacer.SelfTest." + Environment.ProcessId;
        string shown = "skipped";
        try
        {
            string icon = WindowsToasts.WriteIcon(Path.Combine(dir, "icon.png"));
            Check(File.Exists(icon) && new FileInfo(icon).Length > 0, "app icon written for IconUri");
            WindowsToasts.Register(id, "BeamRacer selftest", icon);
            Check(WindowsToasts.IsRegistered(id), "registered");
            var (name, uri) = WindowsToasts.Registration(id);
            Check(name == "BeamRacer selftest" && uri == icon, $"registry values DisplayName={name} IconUri={uri}");
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\AppUserModelId\" + id))
                Check(k != null && k.GetValueNames().Order(StringComparer.Ordinal).SequenceEqual(["DisplayName", "IconUri"]) && k.SubKeyCount == 0,
                    "only DisplayName and IconUri are written");
            if (winrt)
            {
                string? err = WindowsToasts.Show(id, xml, suppressPopup: true, tag: "selftest");
                if (err == null)
                {
                    int count = -1;
                    var until = Environment.TickCount64 + 3000;
                    while (Environment.TickCount64 < until && (count = WindowsToasts.HistoryCount(id)) < 1) Pump(50);
                    Check(count >= 1, $"toast in the notification centre ({count})");
                    shown = count >= 1 ? "shown (no banner) and found in the notification centre" : "shown but not found";
                }
                else shown = "skipped: " + err;
            }
        }
        finally
        {
            WindowsToasts.Unregister(id);
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
        Check(!WindowsToasts.IsRegistered(id), "registration removed");
        int left = WindowsToasts.HistoryCount(id);
        Check(left <= 0, $"no toast left in the notification centre ({left})");
        Console.WriteLine($"selftest: toasts: xml {(xmlError == null ? "loads" : xmlError)}, registry ok, toast {shown} " + (fail == 0 ? "ok" : fail + " failures"));
        return fail == 0 ? 0 : 43;
    }
}
