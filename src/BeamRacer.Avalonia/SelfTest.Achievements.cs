using Avalonia.Interactivity;
using NesCore.Achievements;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Tools > RetroAchievements (headless, with the shared in-process stand-in for retroachievements.org: nothing goes on the
// network): the menu logged out, the login window, the token kept, the game's set fetched for the running game and its popup in
// the game window, the Achievements window (user line, game line, picture, badges, links, tooltips, theme, shots), hardcore mode
// asked and turned on and off, and a logout from the window.
static partial class SelfTest
{
    static bool _raChecked;

    static bool PumpUntil(Func<bool> done, int ms = 5000)
    {
        long until = Environment.TickCount64 + ms;
        while (!done() && Environment.TickCount64 < until) { Pump(); Thread.Sleep(10); }
        return done();
    }

    /// <summary>Runs the UI thread until <paramref name="t"/> has finished.</summary>
    static void Finish(Task t) => PumpUntil(() => t.IsCompleted);

    static void AchievementChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus)
    {
        _raChecked = true;
        var h = session.Host;
        commands.InitAchievements(new RaStandIn());
        var s = h.Achievements!;
        var ra = menus.SelectMany(m => m.All()).First(n => n.Text == "Retro_Achievements");
        var sw = ra.Items.First(n => n.Text == "_Switch user…");
        Check(ra.LiveText!() == "Retro_Achievements" && ra.Items[0].LiveText!() == "Not logged in" && sw.Enabled?.Invoke() == false && sw.DisabledReason!() == " - not logged in",
            "achievements: the menu says not logged in, and Switch user why it is off");
        var userItem = ra.Items.First(n => n.Text == "_Log in…");
        userItem.Click!();
        Check(ui.RaLogins == 1, "achievements: Log in opens the login window");

        var login = new RaLoginWindow(s, "");
        login.Show();
        Pump();
        using (var shot = Shot(login, "avalonia-ra-login")) Check(shot != null && DarkCorner(shot), "achievements: the login window is drawn in the dark theme");
        TipsAudit(login, "achievements login");
        Finish(login.LogIn());
        bool emptyRefused = login.StatusText == "Enter your username and password.";
        login.UserBox.Text = "Tester";
        login.PasswordBox.Text = "not-a-real-password";
        Finish(login.LogIn());
        login.Close();
        commands.RaLoggedIn();
        Check(emptyRefused && s.IsLoggedIn && session.Settings.RaUser == "Tester" && session.Settings.RaToken == "SELFTEST",
            $"achievements: the login window logs in and only the token is kept ({session.Settings.RaUser}, {session.Settings.RaToken.Length} characters)");
        bool loaded = PumpUntil(() => s.GameId == 4321);
        bool popup = PumpUntil(() => { h.PumpAchievementNotifications(); return h.AchievementOsdLines().Count > 0; });
        Check(loaded && popup, $"achievements: the running game's set is fetched and its popup shows in the game window ({s.GameTitle}; {string.Join(" | ", h.AchievementOsdLines().Select(l => l.Text))})");
        var notify = ra.Items.First(n => n.Text == "_Notifications");
        var unlock = new NesCore.Achievements.RaNotification(NesCore.Achievements.RaNotificationKind.Unlocked, "t", "x");
        int before = session.Settings.RaNotify;
        notify.Items[2].Click!();
        bool both = commands.Toasts.Mode == NesEmu.Settings.RaNotifyBoth && notify.Items[2].Checked!() && !notify.Items[0].Checked!();
        notify.Items[before].Click!();
        var remove = notify.Items[^1];
        Check(notify.Items.Count == 5 && both && notify.Items[0].Enabled!() == OperatingSystem.IsWindows() && !commands.Toasts.WantsToast(unlock) && h.ShowAchievementOnScreen?.Invoke(unlock) == true
            && (remove.Enabled!() || remove.DisabledReason!().Length > 3),
            $"achievements: Notifications offers Windows, the game window and Both (Both checked when chosen; a test run never shows a toast, so the game window shows it; Remove says why it is off: {remove.DisabledReason!()})");
        Check(ra.LiveText!() == "Retro_Achievements: Tester" && ra.Items[0].LiveText!().StartsWith("Tester - softcore - ", StringComparison.Ordinal), $"achievements: the menu shows the user ({ra.Items[0].LiveText!()})");

        var opened = new List<string>();
        AchievementsWindow.OpenOverride = u => { opened.Add(u); return true; };
        int logouts = 0;
        try
        {
            var w = new AchievementsWindow(s, session.RaBadges!, session.RaAvatars!, () => { }, () => { logouts++; commands.RaLogout(); }, () => { });
            commands.AchievementsChanged += w.RefreshLists;
            w.Show();
            PumpUntil(() => w.HasAvatar && w.BadgesShown >= 3);
            using (var shot = Shot(w, "avalonia-achievements")) Check(shot != null && DarkCorner(shot), "achievements: the window is drawn in the dark theme");
            TipsAudit(w, "achievements");
            Check(w.UserText.StartsWith("Tester - softcore - ", StringComparison.Ordinal) && w.UserText.Contains("points", StringComparison.Ordinal) && w.UserText.EndsWith("softcore)", StringComparison.Ordinal),
                $"achievements: the user line ({w.UserText})");
            Check(w.GameText.StartsWith("Selftest Quest - 1 of 3 unlocked", StringComparison.Ordinal), $"achievements: the game line ({w.GameText})");
            Check(w.HasAvatar && w.BadgesShown >= 3 && w.ProfileShown && w.GamePageShown && w.LogInOutText == "Log out",
                $"achievements: the picture, {w.BadgesShown} badges, Profile, Game page and Log out");
            w.AchievementList.SelectedIndex = 0;
            var first = (RaAchievementView)((Avalonia.Controls.Control)w.AchievementList.SelectedItem!).Tag!;
            bool row = w.OpenSelected(w.AchievementList);
            w.Tabs.SelectedIndex = 1;
            Pump();
            w.LeaderboardList.SelectedIndex = 0;
            bool lb = w.OpenSelected(w.LeaderboardList);
            w.OpenLink(s.ProfileUrl);
            w.OpenLink(RaLinks.Game(s.GameId));
            bool refused = !w.OpenLink("https://evil.example/") && !w.OpenLink("https://media.retroachievements.org/Badge/90001.png");
            string[] want =
            [
                "https://retroachievements.org/achievement/" + first.Info.Id, "https://retroachievements.org/leaderboardinfo.php?i=7001",
                "https://retroachievements.org/user/Tester", "https://retroachievements.org/game/4321",
            ];
            Check(row && lb && refused && opened.SequenceEqual(want), $"achievements: rows and links open their pages, others are refused ({string.Join(", ", opened)})");

            ui.Answer = true;
            ui.Questions.Clear();
            commands.RaToggleHardcore();
            PumpUntil(() => h.Hardcore);
            bool on = session.Settings.RaHardcore && s.HardcoreEnabled && h.Hardcore && ui.Questions.Count == 1 && w.UserText.Contains("hardcore", StringComparison.Ordinal);
            commands.RaToggleHardcore();
            Check(on && !session.Settings.RaHardcore && !h.Hardcore, $"achievements: hardcore mode is asked, turned on (the window says so) and off ({w.UserText})");

            w.LogInOutButton.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Pump();
            Check(logouts == 1 && !s.IsLoggedIn && session.Settings.RaToken.Length == 0 && w.LogInOutText == "Log in…" && !w.ProfileShown && w.AchievementList.ItemCount == 0 && !w.HasAvatar,
                $"achievements: Log out in the window forgets the login ({w.UserText}, {w.LogInOutText}, {w.AchievementList.ItemCount} rows)");
            using (Shot(w, "avalonia-achievements-logged-out")) { }
            commands.AchievementsChanged -= w.RefreshLists;
            w.Close();
        }
        finally { AchievementsWindow.OpenOverride = null; }
        session.Settings.RaUser = "";
    }
}
