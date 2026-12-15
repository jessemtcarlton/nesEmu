using NesCore;

namespace NesEmu;

// Movie (input recording) and Netplay menus, dialogs and status text.
public sealed partial class MainForm
{
    readonly ToolStripStatusLabel _infoLabel = new() { Text = "", ForeColor = Color.DarkRed };
    readonly ToolStripMenuItem _movieReadOnly = new("&Read-only") { CheckOnClick = true, Checked = true };
    ToolStripMenuItem? _movieStop, _movieExport, _npDisconnect, _npHost, _npJoin;
    string _lastNetplayAddress = "";

    void InitMovieNetplayUi()
    {
        Host.Notice += msg => BeginInvokeSafe(() => { _statusLabel.Text = msg; UpdatePauseText(); });
        Host.NetplayEnded += () => BeginInvokeSafe(() =>
        {
            // forget the host's device/sprite settings, go back to our own
            SetInputConfig(_manualConfig, false);
            Host.RemoveSpriteLimit = _settings.RemoveSpriteLimit;
            Host.EmulateOamCorruption = _settings.EmulateOamCorruption;
            UpdatePauseText();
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
        m.DropDownItems.Add(new ToolStripMenuItem("Record from &power on...", null, (_, _) => RecordMovie(true)));
        m.DropDownItems.Add(new ToolStripMenuItem("Record from &now...", null, (_, _) => RecordMovie(false)));
        m.DropDownItems.Add(new ToolStripMenuItem("&Play (.nesmov / FCEUX .fm2 / BizHawk .bk2)...", null, (_, _) => PlayMovie()));
        _moviePlayStart = new ToolStripMenuItem("Play from s&tart", null, (_, _) => RunTasHotkey(Hotkey.PlayMovieFromStart));
        m.DropDownItems.Add(_moviePlayStart);
        _movieStop = new ToolStripMenuItem("&Stop", null, (_, _) => { Host.StopMovie(); _display.Invalidate(); });
        m.DropDownItems.Add(_movieStop);
        m.DropDownItems.Add(new ToolStripSeparator());
        _movieReadOnly.Click += (_, _) => { lock (Host.EmuLock) Host.Movies.ReadOnly = _movieReadOnly.Checked; };
        m.DropDownItems.Add(_movieReadOnly);
        _movieExport = new ToolStripMenuItem("&Export last movie as FCEUX .fm2...", null, (_, _) => ExportFm2());
        m.DropDownItems.Add(_movieExport);
        var exportBk2 = new ToolStripMenuItem("Export last movie as &BizHawk .bk2...", null, (_, _) => ExportBk2());
        m.DropDownItems.Add(exportBk2);
        m.DropDownItems.Add(new ToolStripSeparator());
        m.DropDownItems.Add(new ToolStripMenuItem("&TAS Editor...", null, (_, _) => { if (!HardcoreBlocked("The TAS editor")) ShowTasEditor(); }));
        m.DropDownOpening += (_, _) =>
        {
            _movieStop.Enabled = Host.Movies.Active;
            _movieExport.Enabled = Host.Movies.Movie != null && !Host.Movies.Active;
            exportBk2.Enabled = Host.Tas != null || (Host.Movies.Movie != null && !Host.Movies.Active);
            _moviePlayStart.Enabled = Host.Tas != null || Host.Movies.Movie != null;
            _movieReadOnly.Checked = Host.Movies.ReadOnly;
        };
        return m;
    }

    void RecordMovie(bool fromPowerOn)
    {
        if (NetBlocked() || !Host.IsLoaded) return;
        using var dlg = new SaveFileDialog { Filter = "NesEmu movie (*.nesmov)|*.nesmov", Title = fromPowerOn ? "Record movie from power on" : "Record movie from the current state", FileName = Host.RomName + ".nesmov" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { Host.StartMovieRecording(dlg.FileName, fromPowerOn); _statusLabel.Text = "Recording movie (Movie > Stop to finish)"; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "NesEmu", MessageBoxButtons.OK, MessageBoxIcon.Error); }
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
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "NesEmu", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    void ExportFm2()
    {
        var mv = Host.Movies.Movie;
        if (mv == null) return;
        using var dlg = new SaveFileDialog { Filter = "FCEUX movie (*.fm2)|*.fm2", Title = "Export movie", FileName = Host.RomName + ".fm2" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllText(dlg.FileName, mv.ToFm2()); _statusLabel.Text = "Exported " + Path.GetFileName(dlg.FileName); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "NesEmu", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // ------------------------------------------------------------------ status text
    void UpdateInfo()
    {
        string t = "";
        var np = Host.Netplay;
        if (np != null)
            t = $"Netplay {(np.Role == NetplayRole.Host ? "P1 (host)" : "P2")} vs {np.PeerName} | ping {np.RttMs:0} ms | delay {np.Delay} | frame {np.Frame}";
        else if (Host.Movies.Active)
        {
            var ms = Host.Movies;
            var li = ms.LastInput;
            t = ms.Describe() + "   P1 " + MovieSession.Buttons(li.Pad1) + "  P2 " + MovieSession.Buttons(li.Pad2);
        }
        if (_infoLabel.Text != t) _infoLabel.Text = t;
    }

    // ------------------------------------------------------------------ netplay
    ToolStripMenuItem BuildNetplayMenu()
    {
        var m = new ToolStripMenuItem("&Netplay");
        _npHost = new ToolStripMenuItem("&Host game...", null, (_, _) => ShowNetplayDialog(true));
        _npJoin = new ToolStripMenuItem("&Join game...", null, (_, _) => ShowNetplayDialog(false));
        _npDisconnect = new ToolStripMenuItem("&Disconnect", null, (_, _) => Host.DisconnectNetplay());
        m.DropDownItems.AddRange(new ToolStripItem[] { _npHost, _npJoin, _npDisconnect });
        m.DropDownOpening += (_, _) =>
        {
            bool on = Host.NetplayActive;
            _npHost.Enabled = _npJoin.Enabled = !on && Host.IsLoaded;
            _npDisconnect.Enabled = on;
        };
        return m;
    }

    void ShowNetplayDialog(bool host)
    {
        if (!Host.IsLoaded) { MessageBox.Show(this, "Load a ROM first" + (host ? "." : " (the same ROM file as the host)."), "NesEmu"); return; }
        var f = new Form
        {
            Text = host ? "Host netplay game" : "Join netplay game", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(420, 230), ShowInTaskbar = false,
        };
        var info = new Label { Left = 12, Top = 10, Width = 396, Height = 54 };
        var addr = new TextBox { Left = 120, Top = 70, Width = 200, Text = _lastNetplayAddress, Visible = !host };
        var addrLbl = new Label { Left = 12, Top = 73, Width = 100, Text = "Host address:", Visible = !host };
        var port = new NumericUpDown { Left = 120, Top = 100, Width = 80, Minimum = 1, Maximum = 65535, Value = NetplaySession.DefaultPort, Visible = host };
        var portLbl = new Label { Left = 12, Top = 103, Width = 100, Text = "Port:", Visible = host };
        var delay = new ComboBox { Left = 120, Top = 130, Width = 120, DropDownStyle = ComboBoxStyle.DropDownList, Visible = host };
        delay.Items.Add("Auto (from ping)"); for (int i = 1; i <= 8; i++) delay.Items.Add(i + " frame" + (i > 1 ? "s" : "")); delay.SelectedIndex = 0;
        var delayLbl = new Label { Left = 12, Top = 133, Width = 100, Text = "Input delay:", Visible = host };
        var status = new Label { Left = 12, Top = 162, Width = 396, Height = 32, ForeColor = Color.DarkBlue };
        var go = new Button { Left = 232, Top = 195, Width = 85, Text = host ? "Start" : "Connect" };
        var cancel = new Button { Left = 323, Top = 195, Width = 85, Text = "Cancel" };
        f.Controls.AddRange(new Control[] { info, addr, addrLbl, port, portLbl, delay, delayLbl, status, go, cancel });
        f.AcceptButton = go; f.CancelButton = cancel;
        f.AutoScale96();
        info.Text = host
            ? "Your IP addresses (LAN): " + (NetplayListener.LocalAddresses() is { Count: > 0 } l ? string.Join(", ", l) : "unknown") + "\nFor internet play forward the TCP port on your router and give your public IP to player 2. Player 2 needs the same ROM file."
            : "Enter the host's IP address (optionally host:port). You must have loaded the same ROM file as the host. Your controller 1 becomes player 2.";
        CancellationTokenSource? cts = null;
        bool busy = false;
        cancel.Click += (_, _) => { cts?.Cancel(); };
        f.FormClosing += (_, e) => { if (busy) { cts?.Cancel(); } };
        go.Click += async (_, _) =>
        {
            if (busy) return;
            busy = true; go.Enabled = false; addr.Enabled = port.Enabled = delay.Enabled = false;
            cts = new CancellationTokenSource();
            void Say(string s) { if (!f.IsDisposed) f.BeginInvoke(() => status.Text = s); }
            try
            {
                if (host) await Host.StartNetplayHostAsync((int)port.Value, delay.SelectedIndex, "Host", Say, cts.Token);
                else { _lastNetplayAddress = addr.Text; await Host.StartNetplayJoinAsync(addr.Text, "Guest", Say, cts.Token); }
                busy = false;
                f.DialogResult = DialogResult.OK;
                f.Close();
            }
            catch (OperationCanceledException) { busy = false; if (!f.IsDisposed) f.Close(); }
            catch (Exception ex)
            {
                busy = false; go.Enabled = true; addr.Enabled = port.Enabled = delay.Enabled = true;
                status.Text = ex.Message;
            }
        };
        f.ShowDialog(this);
        f.Dispose();
    }

    /// <summary>Command-line hooks (--netplay-host / --netplay-join): connect without UI interaction.</summary>
    public Task StartNetplayFromCommandLine(bool host, string arg, Action<string> status) =>
        host ? Host.StartNetplayHostAsync(int.Parse(arg), 0, "Host", status, CancellationToken.None)
             : Host.StartNetplayJoinAsync(arg, "Guest", status, CancellationToken.None);

    public void SaveScreenshotTo(string path)
    {
        using var bmp = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
