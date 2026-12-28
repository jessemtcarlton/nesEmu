using NesCore.Achievements;
using NesCore;
using System.Globalization;

namespace NesEmu;

// Movie (input recording) and Netplay menus, dialogs and status text.
public sealed partial class MainForm
{
    readonly ToolStripStatusLabel _infoLabel = new() { Text = "", ForeColor = Theme.Amber };
    readonly ToolStripMenuItem _movieReadOnly = new("&Read-only") { CheckOnClick = true, Checked = true };
    ToolStripMenuItem? _movieStop, _movieExport, _npDisconnect, _npHost, _npJoin, _npStats;
    string _lastNetplayAddress = "";
    int _lastNetplayDelay = 0, _lastNetplayMode = 0, _lastNetplayPlayers = 0; // combo indices: auto / rollback / 2 players
    string _lastNetplaySpeed = "100%";
    Form? _npStatsForm;

    void InitMovieNetplayUi()
    {
        Host.Notice += msg => BeginInvokeSafe(() => { _statusLabel.Text = msg; UpdatePauseText(); });
        Host.NetplayEnded += () => BeginInvokeSafe(() =>
        {
            // forget the host's device/sprite settings, go back to our own
            SetInputConfig(_manualConfig, false);
            Host.RemoveSpriteLimit = _settings.RemoveSpriteLimit;
            Host.EmulateOamCorruption = _settings.EmulateOamCorruption;
            AfterNetplayGameChanged(); // a game from the host was closed (MainForm.NetplayGame.cs)
        });
    }

    bool NetBlocked()
    {
        if (!Host.NetplayActive) return false;
        _statusLabel.Text = "Not available during netplay";
        return true;
    }

    // ------------------------------------------------------------------ movie
    ToolStripMenuItem BuildMovieMenu()
    {
        var m = new ToolStripMenuItem("&Movie");
        m.DropDownItems.Add(new ToolStripMenuItem("Record from &power on…", null, (_, _) => RecordMovie(true)));
        m.DropDownItems.Add(new ToolStripMenuItem("Record from &now…", null, (_, _) => RecordMovie(false)));
        var play = new ToolStripMenuItem("&Play (.nesmov / FCEUX .fm2 / BizHawk .bk2)…", null, (_, _) => PlayMovie());
        MarkHardcoreOff(play);
        m.DropDownItems.Add(play);
        _moviePlayStart = new ToolStripMenuItem("Play from s&tart", null, (_, _) => RunTasHotkey(Hotkey.PlayMovieFromStart));
        MarkHardcoreOff(_moviePlayStart);
        m.DropDownItems.Add(_moviePlayStart);
        _movieStop = new ToolStripMenuItem("&Stop", null, (_, _) => { Host.StopMovie(); _display.Invalidate(); });
        m.DropDownItems.Add(_movieStop);
        m.DropDownItems.Add(new ToolStripSeparator());
        _movieReadOnly.Click += (_, _) => { lock (Host.EmuLock) Host.Movies.ReadOnly = _movieReadOnly.Checked; };
        m.DropDownItems.Add(_movieReadOnly);
        _movieExport = new ToolStripMenuItem("&Export last movie as FCEUX .fm2…", null, (_, _) => ExportFm2());
        m.DropDownItems.Add(_movieExport);
        var exportBk2 = new ToolStripMenuItem("Export last movie as &BizHawk .bk2…", null, (_, _) => ExportBk2());
        m.DropDownItems.Add(exportBk2);
        m.DropDownItems.Add(new ToolStripSeparator());
        var tasFromMovie = new ToolStripMenuItem("&TAS Editor…", null, (_, _) => { if (!HardcoreBlocked("The TAS editor")) ShowTasEditor(); });
        MarkHardcoreOff(tasFromMovie);
        m.DropDownItems.Add(NesOnly(tasFromMovie));
        m.DropDownOpening += (_, _) =>
        {
            _movieStop.Enabled = Host.Movies.Active;
            _movieStop.Text = "&Stop" + (Host.Movies.Active ? "" : " - no movie is playing or recording");
            string noMovie = Host.Movies.Active ? " - stop the movie first" : Host.Movies.Movie == null ? " - no movie recorded yet" : "";
            _movieExport.Enabled = Host.Movies.Movie != null && !Host.Movies.Active;
            _movieExport.Text = "&Export last movie as FCEUX .fm2…" + (_movieExport.Enabled ? "" : noMovie);
            exportBk2.Enabled = Host.Tas != null || (Host.Movies.Movie != null && !Host.Movies.Active);
            exportBk2.Text = "Export last movie as &BizHawk .bk2…" + (exportBk2.Enabled ? "" : noMovie);
            bool hasMovie = Host.Tas != null || Host.Movies.Movie != null;
            _moviePlayStart.Enabled = hasMovie && !HardcoreRulesOn;
            _moviePlayStart.Text = "Play from s&tart" + PlayFromStartSuffix(hasMovie, HardcoreRulesOn);
            _movieReadOnly.Checked = Host.Movies.ReadOnly;
        };
        return m;
    }

    void RecordMovie(bool fromPowerOn)
    {
        if (NetBlocked() || !Host.IsLoaded) return;
        using var dlg = new SaveFileDialog { Filter = "BeamRacer movie (*.nesmov)|*.nesmov", Title = fromPowerOn ? "Record movie from power on" : "Record movie from the current state", FileName = Host.RomName + ".nesmov" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { Host.StartMovieRecording(dlg.FileName, fromPowerOn); _statusLabel.Text = "Recording movie (Movie > Stop to finish)"; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    void PlayMovie()
    {
        if (NetBlocked() || !Host.IsLoaded) return;
        using var dlg = new OpenFileDialog { Filter = "Movies (*.nesmov;*.fm2;*.bk2)|*.nesmov;*.fm2;*.bk2|All files (*.*)|*.*", Title = "Play movie" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        PlayMovieFile(dlg.FileName);
    }

    public void PlayMovieFile(string path)
    {
        try
        {
            var warnings = new List<string>();
            bool native = path.EndsWith(Movie.Extension, StringComparison.OrdinalIgnoreCase);
            var movie = NesEmu.Viewers.TasEditorForm.LoadMovieFile(path, warnings);
            if (_tas != null && !_tas.IsDisposed) _tas.Close(); // the movie session and the TAS editor do not run together
            Host.StartMoviePlayback(movie, native ? path : null, _movieReadOnly.Checked);
            _statusLabel.Text = $"Playing {Path.GetFileName(path)}: {movie.Length} frames" + (warnings.Count > 0 ? " - " + string.Join("; ", warnings) : "");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    void ExportFm2()
    {
        var mv = Host.Movies.Movie;
        if (mv == null) return;
        using var dlg = new SaveFileDialog { Filter = "FCEUX movie (*.fm2)|*.fm2", Title = "Export movie", FileName = Host.RomName + ".fm2" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllText(dlg.FileName, mv.ToFm2()); _statusLabel.Text = "Exported " + Path.GetFileName(dlg.FileName); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // ------------------------------------------------------------------ status text
    void UpdateInfo()
    {
        string t = "";
        var np = Host.Netplay;
        if (np != null)
            t = $"Netplay P{np.PlayerIndex + 1}{(np.Role == NetplayRole.Host ? " (host)" : "")} vs {np.PeerName} | {np.StatsText}";
        else if (Host.Movies.Active)
        {
            var ms = Host.Movies;
            var li = ms.LastInput;
            t = ms.Describe() + "   P1 " + MovieSession.Buttons(li.Pad1) + "  P2 " + MovieSession.Buttons(li.Pad2);
        }
        string fb = KeyboardModeHint(), tape = Host.IsLoaded ? Host.TapeStatus() : ""; // MainForm.FamilyBasic.cs
        foreach (var extra in new[] { tape, fb }) if (extra.Length > 0) t = t.Length > 0 ? t + " | " + extra : extra;
        if (_infoLabel.Text != t) _infoLabel.Text = t;
    }

    // ------------------------------------------------------------------ netplay
    ToolStripMenuItem BuildNetplayMenu()
    {
        var m = new ToolStripMenuItem("&Netplay");
        _npHost = new ToolStripMenuItem("&Host game…", null, (_, _) => ShowNetplayDialog(true));
        _npJoin = new ToolStripMenuItem("&Join game…", null, (_, _) => ShowNetplayDialog(false));
        _npDisconnect = new ToolStripMenuItem("&Disconnect", null, (_, _) => Host.DisconnectNetplay());
        _npStats = new ToolStripMenuItem("&Statistics…", null, (_, _) => ShowNetplayStats());
        var speed = BuildSessionSpeedMenu(); // MainForm.Pal60.cs
        m.DropDownItems.AddRange(new ToolStripItem[] { _npHost, _npJoin, _npDisconnect, new ToolStripSeparator(), speed, _npStats, new ToolStripSeparator() });
        m.DropDownItems.AddRange(BuildNetplayGameItems()); // MainForm.NetplayGame.cs
        m.DropDownOpening += (_, _) =>
        {
            bool on = Host.NetplayActive;
            _npHost.Enabled = !on && Host.IsLoaded;
            _npHost.Text = "&Host game…" + (on ? " - a session is running" : Host.IsLoaded ? "" : " - open a game first");
            _npJoin.Enabled = !on; // the host's game is found in the library (or sent by the host)
            _npDisconnect.Enabled = on;
        };
        return m;
    }

    /// <summary>The suffix of Play from start's label: the hardcore suffix while hardcore mode is on, else the reason when no movie is recorded.</summary>
    internal static string PlayFromStartSuffix(bool hasMovie, bool hardcore) => hardcore ? HardcoreRules.MenuSuffix : hasMovie ? "" : " - no movie recorded yet";

    /// <summary>The netplay dialog's intro label. Its height is set once the dialog is themed and scaled (FitNetplayIntro).</summary>
    internal static Label NetplayInfoLabel(bool host, int top)
    {
        // no font of its own: it takes the dialog's (themed, scaled) font, so the height is measured in that font
        return new Label { Name = "netplayIntro", Left = 12, Top = top, Width = 416, Height = 40, Text = NetplayIntro(host) };
    }

    /// <summary>Sizes the intro to its text in the dialog's font, after the dialog is themed and scaled, and moves the rows below
    /// it and the dialog's height by the difference.</summary>
    internal static void FitNetplayIntro(Form f)
    {
        if (f.Controls.Find("netplayIntro", false).FirstOrDefault() is not Label info) return;
        int oldBottom = info.Bottom;
        int want = info.GetPreferredSize(new Size(info.Width, 0)).Height + 4;
        int delta = want - info.Height;
        if (delta == 0) return;
        info.Height = want;
        foreach (Control c in f.Controls) if (c != info && c.Top >= oldBottom) c.Top += delta;
        f.ClientSize = new Size(f.ClientSize.Width, f.ClientSize.Height + delta);
    }

    /// <summary>The intro of the netplay dialog: the host's addresses and what players need, or what a joiner enters.</summary>
    internal static string NetplayIntro(bool host) => host
        ? "Your IP addresses (LAN): " + (NetplayAddress.LocalAddresses() is { Count: > 0 } l ? string.Join(", ", l) : "unknown") + "\nFor internet play, forward the UDP port on your router and give your public IP to the players. They need the same game (any dump). Sending the game can be offered to players who lack it. You are player 1."
        : "Enter the host's IP (host:port optional). Any dump of the host's game works, from your library or recent files. The host's patch, if it plays with one, is sent to you. Controller 1 becomes the player number the host gives you (2-4).";

    internal void ShowNetplayDialog(bool host)
    {
        if (host && !Host.IsLoaded) { MessageBox.Show(this, "Load a ROM first.", "BeamRacer"); return; }
        bool canSend = host && _settings.NetplayRomSending && !Host.EphemeralGame;
        var info = NetplayInfoLabel(host, 10); // the rows below move down with the text
        var f = new Form
        {
            Text = host ? "Host netplay game" : "Join netplay game", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(440, info.Bottom + 6 + (host ? (canSend ? 298 : 248) : 168)), ShowInTaskbar = false,
        };
        int y = info.Bottom + 6;
        var addrLbl = new Label { Left = 12, Top = y + 3, Width = 110, Text = "Host address", Visible = !host };
        var addr = new TextBox { Left = 130, Top = y, Width = 200, Text = _lastNetplayAddress, Visible = !host };
        var portLbl = new Label { Left = 12, Top = y + 3, Width = 110, Text = "UDP port", Visible = host };
        var port = new NumericUpDown { Left = 130, Top = y, Width = 80, Minimum = 1, Maximum = 65535, Value = NetplaySession.DefaultPort, Visible = host };
        int addrRowY = y; // a joiner's status and buttons sit under this row
        y += 30;
        var playersLbl = new Label { Left = 12, Top = y + 3, Width = 110, Text = "Players", Visible = host };
        var players = new ComboBox { Left = 130, Top = y, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList, Visible = host };
        players.Items.AddRange(new object[] { "2 players", "3 players (needs Four Score / multitap)", "4 players (needs Four Score / multitap)", "5 players (PC Engine multitap)" });
        players.SelectedIndex = Math.Clamp(_lastNetplayPlayers, 0, 3);
        y += 30;
        var modeLbl = new Label { Left = 12, Top = y + 3, Width = 110, Text = "Netcode", Visible = host };
        var mode = new ComboBox { Left = 130, Top = y, Width = 290, DropDownStyle = ComboBoxStyle.DropDownList, Visible = host };
        mode.Items.AddRange(new object[] { $"Rollback (up to {NetplaySession.DefaultMaxRollback} frames, recommended)", "Rollback, deep (up to 15 frames, slow PCs stutter)", "Delay-based lockstep (no rollback)" });
        mode.SelectedIndex = Math.Clamp(_lastNetplayMode, 0, 2);
        y += 30;
        var delayLbl = new Label { Left = 12, Top = y + 3, Width = 110, Text = "Input delay", Visible = host };
        var delay = new ComboBox { Left = 130, Top = y, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList, Visible = host };
        delay.Items.Add("Auto (from ping)"); for (int i = 0; i <= NetplaySession.MaxDelay; i++) delay.Items.Add(i + " frame" + (i != 1 ? "s" : ""));
        delay.SelectedIndex = Math.Clamp(_lastNetplayDelay, 0, delay.Items.Count - 1);
        y += 30;
        // session speed: every player runs at this speed (pitch kept); the host can change it later (Netplay > Session speed)
        var speedLbl = new Label { Left = 12, Top = y + 3, Width = 110, Text = "Speed", Visible = host };
        var speed = new ComboBox { Left = 130, Top = y, Width = 200, DropDownStyle = ComboBoxStyle.DropDown, Visible = host, Text = _lastNetplaySpeed };
        foreach (int s in NetplaySession.SpeedPresets) speed.Items.Add(s + "%");
        // sending the game: off by default, confirmed per session (MainForm.NetplayGame.cs; Netplay > Allow sending games hides it)
        var share = new CheckBox { Left = 12, Top = y + 30, Width = 416, Height = 44, Visible = canSend, Checked = false,
            Text = "Send the game to players who don't have it. I have the right to share this file (e.g. homebrew or my own work)." };
        y = host ? y + (canSend ? 84 : 34) : addrRowY + 30;
        var status = new Label { Left = 12, Top = y, Width = 416, Height = host ? 46 : 86, ForeColor = Theme.Cyan }; // a joiner's messages name the game it needs
        if (!host) y += 40;
        var go = new Button { Left = 252, Top = y + 52, Width = 85, Text = host ? "Start" : "Connect" };
        var cancel = new Button { Left = 343, Top = y + 52, Width = 85, Text = "Cancel" };
        // host lobby: players who joined but are not ready yet can be turned away (their place is freed)
        var turnAway = new Button { Left = 12, Top = y + 52, Width = 200, Text = "Turn away waiting players", Visible = host, Enabled = false };
        NetplaySession? lobby = null;
        turnAway.Click += (_, _) => lobby?.TurnAwayWaiting();
        // one tooltip for the dialog, disposed with it
        var tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 });
        f.Disposed += (_, _) => tips.Dispose();
        tips.SetToolTip(addr, "The host's IP address, optionally with a port (host:port).");
        tips.SetToolTip(port, "The port players connect to (default 7845).");
        tips.SetToolTip(players, "3 or more need a game that supports a Four Score or multitap.");
        tips.SetToolTip(mode, "Rollback hides lag by re-running frames; delay-based waits for every player's input.");
        tips.SetToolTip(delay, "Frames of delay before your input counts. Auto picks it from the ping.");
        tips.SetToolTip(speed, "Every player runs at this speed (50-300%); below 100% is off in hardcore mode.");
        tips.SetToolTip(share, "Offer the game to players who lack it; you confirm each time that you may share it.");
        tips.SetToolTip(turnAway, "Free the places of players who joined but are not ready.");
        tips.SetToolTip(go, host ? "Start the session and wait for players." : "Connect to the host.");
        tips.SetToolTip(cancel, host ? "Stop waiting, or close the window." : "Stop connecting, or close the window.");
        f.Controls.AddRange(new Control[] { info, addr, addrLbl, port, portLbl, players, playersLbl, mode, modeLbl, delay, delayLbl, speed, speedLbl, share, status, go, cancel, turnAway });
        f.AcceptButton = go; f.CancelButton = cancel;
        Theme.Apply(f);
        f.AutoScale96();
        FitNetplayIntro(f); // measured in the themed, scaled font
        CancellationTokenSource? cts = null;
        bool busy = false;
        cancel.Click += (_, _) => { cts?.Cancel(); };
        f.FormClosing += (_, e) => { if (busy) { cts?.Cancel(); } };
        go.Click += async (_, _) =>
        {
            if (busy) return;
            int pct = 100;
            if (host && (!int.TryParse(speed.Text.Trim().TrimEnd('%'), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out pct)
                         || NetplaySession.SpeedError(pct, Host.Hardcore) is not null))
            {
                status.Text = NetplaySession.SpeedError(pct, Host.Hardcore) ?? $"Speed: a percentage, {NetplaySession.MinSpeed}-{NetplaySession.MaxSpeed}";
                return;
            }
            busy = true; go.Enabled = false; addr.Enabled = port.Enabled = delay.Enabled = mode.Enabled = players.Enabled = speed.Enabled = share.Enabled = false;
            cts = new CancellationTokenSource();
            void Say(string s)
            {
                // the host also sees who is waiting and what for (NetplaySession.LobbyPlayers)
                var waiting = lobby?.LobbyPlayers is { Count: > 0 } lp ? "\n" + string.Join("; ", lp) : "";
                if (!f.IsDisposed) f.BeginInvoke(() => { status.Text = s + waiting; turnAway.Enabled = waiting.Length > 0; });
            }
            try
            {
                if (host)
                {
                    _lastNetplayDelay = delay.SelectedIndex; _lastNetplayMode = mode.SelectedIndex; _lastNetplayPlayers = players.SelectedIndex; _lastNetplaySpeed = pct + "%";
                    int window = mode.SelectedIndex switch { 0 => NetplaySession.DefaultMaxRollback, 1 => NetplaySession.MaxRollbackLimit, _ => 0 };
                    var game = Host.CreateHostGame(canSend && share.Checked, Dat);
                    Say("Announcing " + game.Offer.Describe() + (game.Offer.Patch != null ? " with the patch \"" + game.Offer.Patch.Name + "\"" : "") + (game.Offer.RomOffered ? ", game offered" : ""));
                    await Host.StartNetplayHostAsync((int)port.Value, delay.SelectedIndex - 1, window, players.SelectedIndex + 2, "Host", Say, cts.Token, pct, game, s => lobby = s);
                }
                else
                {
                    _lastNetplayAddress = addr.Text;
                    await Host.StartNetplayJoinAsync(addr.Text, "Guest", Say, cts.Token, new JoinProvider(this, () => f));
                }
                busy = false;
                f.DialogResult = DialogResult.OK;
                f.Close();
            }
            catch (OperationCanceledException) { busy = false; AfterNetplayGameChanged(); if (!f.IsDisposed) f.Close(); }
            catch (Exception ex)
            {
                AfterNetplayGameChanged(); // a game loaded for the session may have been closed again
                busy = false; go.Enabled = true; addr.Enabled = port.Enabled = delay.Enabled = mode.Enabled = players.Enabled = speed.Enabled = share.Enabled = true;
                status.Text = ex.Message;
            }
        };
        f.ShowDialog(this);
        f.Dispose();
    }

    /// <summary>Live netplay statistics (non-modal): ping, input delay, rollback depth and cost, time sync, desync state.</summary>
    void ShowNetplayStats()
    {
        if (_npStatsForm is { IsDisposed: false }) { _npStatsForm.Activate(); return; }
        var f = new Form
        {
            Text = "Netplay statistics", FormBorderStyle = FormBorderStyle.FixedToolWindow, StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(360, 250), ShowInTaskbar = false, Owner = this,
        };
        var lbl = new Label { Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericMonospace, 9f), Padding = new Padding(8) };
        f.Controls.Add(lbl);
        Theme.Apply(f);
        f.AutoScale96();
        var timer = new System.Windows.Forms.Timer { Interval = 250 };
        void Update()
        {
            var np = Host.Netplay;
            lbl.Text = np == null ? "Not connected." : string.Join("\n", new[]
            {
                $"Player          {np.PlayerIndex + 1} of {np.PlayerCount}{(np.Role == NetplayRole.Host ? " (host)" : "")}",
                $"Playing with    {np.PeerName}",
                $"Ping            {np.RttMs:0} ms",
                $"Input delay     {np.Delay} frame{(np.Delay != 1 ? "s" : "")}",
                $"Netcode         " + (np.MaxRollback > 0 ? $"rollback, window {np.MaxRollback} frames" : "delay-based lockstep"),
                $"Session speed   {np.SpeedPercent}%{(np.Pal60 && Host.Nes.Region != NesCore.Region.Ntsc ? ", PAL at 60 Hz" : "")} ({np.SessionFps:0.00} fps)" + (np.PendingSpeed is { } ps ? $", {ps.Speed}% from frame {ps.Frame}" : ""),
                $"Rollback now    {np.RecentRollbackFrames:0.00} frames/frame (last {np.LastRollbackFrames})",
                $"Rollbacks       {np.Rollbacks} ({np.ResimulatedFrames} frames re-run, deepest {np.MaxRollbackFramesSeen})",
                $"Rollback cost   {np.AvgRollbackMs:0.0} ms avg, {np.MaxRollbackMs:0.0} ms worst",
                $"Frame advantage {np.FrameAdvantage:+0.0;-0.0}" + (np.FrameTimeScale > 1.001 ? $" (slowing {(np.FrameTimeScale - 1) * 100:0.0}%)" : ""),
                $"Stalls          {np.StallCount}",
                $"Frame           {np.Frame} (confirmed {np.ConfirmedFrame})",
                $"Packets         {np.PacketsSent} sent, {np.PacketsReceived} received",
                np.DesyncFrame >= 0 ? $"DESYNC at frame {np.DesyncFrame}!" : $"In sync ({np.HashesCompared} checks)",
            });
        }
        timer.Tick += (_, _) => Update();
        f.FormClosed += (_, _) => { timer.Dispose(); _npStatsForm = null; };
        Update();
        timer.Start();
        _npStatsForm = f;
        f.Show(this);
    }

    /// <summary>Command-line hooks (--netplay-host / --netplay-join): connect without UI interaction.</summary>
    public Task StartNetplayFromCommandLine(bool host, string arg, Action<string> status) =>
        host ? Host.StartNetplayHostAsync(int.Parse(arg, CultureInfo.InvariantCulture), -1, NetplaySession.DefaultMaxRollback, 2, "Host", status, CancellationToken.None)
             : Host.StartNetplayJoinAsync(arg, "Guest", status, CancellationToken.None);

    public void SaveScreenshotTo(string path)
    {
        using var bmp = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
