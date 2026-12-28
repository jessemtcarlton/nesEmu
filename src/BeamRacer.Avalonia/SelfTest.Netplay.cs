using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Netplay menu and windows (headless): the menu's disabled items say why; the Host and Join windows are shot in the theme
// with their tooltips audited, and the host's speed box refuses what it must; then a real session on the loopback: this app's
// host window starts it and a second host in the process joins with the shared NetplayJoinProvider (its game found in its
// recent files), the statistics and the session speed follow, and Disconnect ends it on both sides.
static partial class SelfTest
{
    static bool _netplayChecked;

    static void NetplayChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string rom)
    {
        _netplayChecked = true;
        var h = session.Host;
        var np = menus.First(m => m.Text == "_Netplay");
        var hostItem = np.Items.First(n => n.Text == "_Host game…");
        var disc = np.Items.First(n => n.Text == "_Disconnect");
        var s125 = np.Items.First(n => n.Text == "Session s_peed").Items.First(n => n.Text == "125%");
        Check(hostItem.Enabled!() && !disc.Enabled!() && disc.DisabledReason!() == " - not in netplay" && !s125.Enabled!() && s125.DisabledReason!() == " - not in netplay",
            "netplay: Host game is on with a game open; Disconnect and the session speeds say why they are off");
        hostItem.Click!();
        Check(ui.NetplayShown.SequenceEqual([true]), "netplay: Host game opens the host window");

        var join = new NetplayWindow(commands, false, false);
        join.Show();
        using (var shot = Shot(join, "avalonia-netplay-join")) Check(shot != null && DarkCorner(shot), "netplay: the Join window is drawn in the dark theme");
        TipsAudit(join, "netplay join");
        join.Close();

        int port = 40000 + Environment.ProcessId % 20000;
        var w = new NetplayWindow(commands, true, true);
        w.Show();
        using (var shot = Shot(w, "avalonia-netplay-host")) Check(shot != null && DarkCorner(shot), "netplay: the Host window is drawn in the dark theme");
        TipsAudit(w, "netplay host");
        w.SpeedBox.Text = "fast";
        Finish(w.Go());
        string notNumber = w.StatusText;
        w.SpeedBox.Text = "400%";
        Finish(w.Go());
        string tooFast = w.StatusText;
        Check(notNumber.StartsWith("Speed: a percentage", StringComparison.Ordinal) && tooFast.Length > 0 && tooFast != notNumber && !w.Busy,
            $"netplay: the speed box refuses words and speeds out of range ({notNumber}; {tooFast})");
        w.SpeedBox.Text = "100%";
        w.PortBox.Value = port;

        // the other player: a second host in this process, the same game in its recent files
        var guestSettings = new Settings { NoSave = true };
        guestSettings.RecentFiles.Add(Path.GetFullPath(rom));
        string emptyLibrary = Path.Combine(Settings.TestDir ?? Path.GetTempPath(), "netplay-guest-library"); // only the recent files can offer the game
        Directory.CreateDirectory(emptyLibrary);
        guestSettings.Library.Folder = emptyLibrary;
        using var guestPlatform = new AvaloniaPlatform(allowDeviceOutput: false, null);
        using var guest = new EmulatorHost(guestPlatform);
        guest.Start();
        var hosting = w.Go();
        PumpUntil(() => w.StatusText.StartsWith("Announcing", StringComparison.Ordinal) || w.StatusText.Contains("Waiting", StringComparison.Ordinal), 3000);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var provider = new NetplayJoinProvider(guest, guestSettings, null, (_, _) => Task.FromResult(false), (_, _) => { });
        var joining = Task.Run(() => guest.StartNetplayJoinAsync("127.0.0.1:" + port, "Guest", _ => { }, cts.Token, provider));
        PumpUntil(() => hosting.IsCompleted && joining.IsCompleted, 20000);
        string joinError = joining.IsFaulted ? joining.Exception!.InnerException!.Message : joining.IsCompleted ? "" : "not finished";
        Check(hosting.IsCompleted && joining.IsCompletedSuccessfully && h.NetplayActive && guest.NetplayActive && guest.IsLoaded && guest.RomName == h.RomName,
            $"netplay: a session on the loopback starts from the Host window and a second host joins it, its game found in its recent files ({guest.RomName}; {joinError})");
        if (h.NetplayActive && guest.NetplayActive)
        {
            long f0 = h.Netplay!.Frame;
            PumpUntil(() => h.Netplay is { } n && n.Frame > f0 + 30, 8000);
            var stats = new NetplayStatsWindow(h);
            stats.Show();
            Pump();
            using (var shot = Shot(stats, "avalonia-netplay-stats")) { }
            Check(stats.Text.StartsWith("Player          1 of 2 (host)", StringComparison.Ordinal) && stats.Text.Contains("Playing with    Guest", StringComparison.Ordinal)
                  && h.Netplay!.Frame > f0 + 30, $"netplay: the session runs and the statistics show it (frame {h.Netplay?.Frame}; {stats.Text.Split('\n')[^1]})");
            stats.Close();
            Check(s125.Enabled!() && disc.Enabled!() && !hostItem.Enabled!() && hostItem.DisabledReason!() == " - a session is running",
                "netplay: during the session the host may set its speed, Disconnect is on and Host game says why it is off");
            s125.Click!();
            PumpUntil(() => h.Netplay is { SpeedPercent: 125 } && guest.Netplay is { SpeedPercent: 125 }, 5000);
            Check(h.Netplay?.SpeedPercent == 125 && guest.Netplay?.SpeedPercent == 125, $"netplay: Session speed 125% reaches both players ({ui.Last})");
            disc.Click!();
            PumpUntil(() => !h.NetplayActive && !guest.NetplayActive, 8000);
            Check(!h.NetplayActive && !guest.NetplayActive, "netplay: Disconnect ends the session on both sides");
        }
        else
        {
            h.DisconnectNetplay();
            guest.DisconnectNetplay();
        }
        if (w.IsVisible) w.Close();
        Pump();
    }
}
