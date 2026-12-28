using System.Globalization;
using NesCore.Display;
using NesCore.Vr;
using NesEmu.Vr;

namespace NesEmu;

// Stereo 3-D: Emulation > 3-D glasses (Famicom 3D System, Master System 3-D glasses) and View > VR headset (OpenXR).
public sealed partial class MainForm
{
    VrSession? _vr;
    ToolStripMenuItem? _vrItem;
    (int, int) _glassesSizedFor;

    /// <summary>The view of a settings key for glasses games (null: "off").</summary>
    internal static StereoView? ParseGlassesView(string? key) => key is null or "off" ? null : ParseVbDisplay(key);

    /// <summary>Emulation &gt; 3-D glasses: how a game that drives the Famicom 3D System or the Master System 3-D glasses shows.
    /// Off (the default) shows the console's frames as they come (each eye's picture on alternate frames, which flickers).</summary>
    ToolStripMenuItem BuildGlassesMenu()
    {
        Host.SetGlassesView(ParseGlassesView(_settings.GlassesView));
        var menu = new ToolStripMenuItem("3-D &glasses")
        {
            ToolTipText = "Famicom 3D System and Master System 3-D games: how both eyes' pictures are shown.",
        };
        var items = new List<(string Key, ToolStripMenuItem Item)>();
        void Add(string key, string name)
        {
            var it = new ToolStripMenuItem(name, null, (_, _) =>
            {
                _settings.GlassesView = key;
                _settings.Save();
                Host.SetGlassesView(ParseGlassesView(key));
                UpdateSystemUi(); // the picture's width changes with the two-picture views
            });
            items.Add((key, it));
            menu.DropDownItems.Add(it);
        }
        Add("off", "&Off (frames as the console sends them)");
        foreach (var (_, key, name) in VbModes) Add(key, name.Replace(" (red on black)", "", StringComparison.Ordinal));
        menu.DropDownOpening += (_, _) => { foreach (var (k, it) in items) it.Checked = (_settings.GlassesView ?? "off") == k; };
        return menu;
    }

    /// <summary>The window's shape follows a glasses game starting or stopping its glasses (called by the title timer).</summary>
    void CheckGlassesSize()
    {
        if (!(Host.NesActive || Host.SmsActive) || Host.GlassesViewSetting == null) return;
        var src = Host.FrameSource;
        if (src == _glassesSizedFor) return;
        _glassesSizedFor = src;
        UpdateSystemUi();
    }

    /// <summary>View &gt; VR headset, VR settings, Recenter VR view.</summary>
    void BuildVrMenu(ToolStripMenuItem view)
    {
        view.DropDownItems.Add(new ToolStripSeparator());
        _vrItem = new ToolStripMenuItem("&VR headset", null, (_, _) => ToggleVr())
        {
            ToolTipText = "Play on a big screen in a VR headset (SteamVR, Windows Mixed Reality, Oculus).",
        };
        view.DropDownItems.Add(_vrItem);
        view.DropDownItems.Add(new ToolStripMenuItem("VR &settings…", null, (_, _) => ShowVrSettings()));
        view.DropDownItems.Add(new ToolStripMenuItem("&Recenter VR view", null, (_, _) => _vr?.Recenter()) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.R });
        view.DropDownOpening += (_, _) => _vrItem.Checked = _vr != null;
    }

    VrSettings VrSettingsFromSettings() => new VrSettings
    {
        ScreenWidth = _settings.VrScreenWidth, Distance = _settings.VrDistance, Height = _settings.VrHeight,
        HeadLocked = _settings.VrHeadLocked, DimRoom = _settings.VrDimRoom, CrtLite = _settings.VrCrtLite, ShowFrame = _settings.VrShowFrame,
    }.Clamped();

    void ToggleVr()
    {
        if (_vr != null)
        {
            _vr.Stop();
            _statusLabel.Text = "Leaving VR…";
            return;
        }
        var vr = new VrSession(Host, VrSettingsFromSettings(),
            paused => BeginInvokeSafe(() => { Host.Netplay?.SendPause(paused); UpdatePauseText(); }),
            msg => BeginInvokeSafe(() => _statusLabel.Text = msg));
        vr.Ended += msg => BeginInvokeSafe(() =>
        {
            if (_vr != vr) return;
            _vr = null;
            vr.Dispose();
            if (msg.Length > 0) _statusLabel.Text = msg;
            if (msg.StartsWith(XrSessionMachine.NoRuntimeMessage, StringComparison.Ordinal))
                MessageBox.Show(this, msg + ".", "VR headset", MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
        _vr = vr;
        vr.SetDisplay(_display.DrawnOptions.Clone());
        _statusLabel.Text = "Starting VR…";
        vr.Start();
    }

    /// <summary>Hands the drawn display options to a running VR session (title timer, UI thread).</summary>
    void FeedVrDisplay() => _vr?.SetDisplay(_display.DrawnOptions.Clone());

    /// <summary>Ends a VR session when the window closes (waits a moment for the runtime to let go).</summary>
    void CloseVr()
    {
        var vr = _vr;
        _vr = null;
        vr?.Dispose();
    }

    internal void ShowVrSettings()
    {
        using var f = new Form
        {
            Text = "VR settings", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ShowInTaskbar = false,
        };
        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(10), Dock = DockStyle.Fill };
        var tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 }); // one for the dialog, disposed with it
        f.Disposed += (_, _) => tips.Dispose();
        NumericUpDown Num(string label, double value, double min, double max, string tip)
        {
            var n = new NumericUpDown
            {
                DecimalPlaces = 2, Increment = 0.1m, Minimum = (decimal)min, Maximum = (decimal)max, Width = 80,
                Value = (decimal)Math.Clamp(value, min, max),
            };
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left };
            tips.SetToolTip(l, tip);
            t.Controls.Add(l);
            t.Controls.Add(n);
            return n;
        }
        CheckBox Check(string label, bool value)
        {
            var c = new CheckBox { Text = label, Checked = value, AutoSize = true };
            t.Controls.Add(c);
            t.SetColumnSpan(c, 2);
            return c;
        }
        var width = Num("Screen width (metres)", _settings.VrScreenWidth, VrSettings.MinScreenWidth, VrSettings.MaxScreenWidth, "How wide the virtual screen is.");
        var dist = Num("Distance (metres)", _settings.VrDistance, VrSettings.MinDistance, VrSettings.MaxDistance, "How far away the virtual screen is.");
        var height = Num("Height (metres)", _settings.VrHeight, -VrSettings.MaxHeight, VrSettings.MaxHeight, "How far above (below: negative) eye level the screen's centre is.");
        var head = Check("Screen follows the head (head-locked)", _settings.VrHeadLocked);
        var dim = Check("Dim room behind the screen (else black)", _settings.VrDimRoom);
        var frame = Check("TV / handheld frame around the screen", _settings.VrShowFrame);
        var crt = Check("Light scanlines (CRT-lite)", _settings.VrCrtLite);
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        tips.SetToolTip(head, "The screen moves with your head; off: it stays in place in the room.");
        tips.SetToolTip(dim, "A dim room behind the screen; off: black.");
        tips.SetToolTip(frame, "The TV or handheld frame around the virtual screen.");
        tips.SetToolTip(crt, "Faint scanlines across the virtual screen.");
        tips.SetToolTip(ok, "Keep these settings.");
        tips.SetToolTip(cancel, "Close without changing anything.");
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        t.Controls.Add(buttons);
        t.SetColumnSpan(buttons, 2);
        f.Controls.Add(t);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        Theme.Apply(f); // it was the one dialog left in Windows' light look
        f.AutoScale96();
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _settings.VrScreenWidth = (double)width.Value;
        _settings.VrDistance = (double)dist.Value;
        _settings.VrHeight = (double)height.Value;
        _settings.VrHeadLocked = head.Checked;
        _settings.VrDimRoom = dim.Checked;
        _settings.VrShowFrame = frame.Checked;
        _settings.VrCrtLite = crt.Checked;
        _settings.Save();
        if (_vr != null)
        {
            _vr.Settings = VrSettingsFromSettings();
            _statusLabel.Text = "VR settings applied (" + _vr.Settings.ScreenWidth.ToString("0.0", CultureInfo.CurrentCulture) + " m screen)";
        }
    }
}
