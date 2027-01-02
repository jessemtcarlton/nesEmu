using System.Globalization;
using NesCore.Vr;
using NesEmu.Vr;

namespace NesEmu;

// Stereo 3-D: the window's shape for 3-D glasses games (Emulation > 3-D glasses is the shared SystemMenusModel's) and View > VR
// headset (OpenXR).
public sealed partial class MainForm
{
    VrSession? _vr;
    ToolStripMenuItem? _vrItem;
    (int, int) _glassesSizedFor;

    /// <summary>The window's shape follows a glasses game starting or stopping its glasses (called by the title timer).</summary>
    void CheckGlassesSize()
    {
        if (!(Host.NesActive || Host.SmsActive) || Host.GlassesViewSetting == null) return;
        var src = Host.FrameSource;
        if (src == _glassesSizedFor) return;
        _glassesSizedFor = src;
        UpdateSystemUi();
    }

    /// <summary>View &gt; VR headset and Recenter VR view (VR settings… is a button of the Settings window's VR page).</summary>
    void BuildVrMenu(ToolStripMenuItem view)
    {
        view.DropDownItems.Add(new ToolStripSeparator());
        _vrItem = new ToolStripMenuItem(VrSettingsModel.HeadsetText, null, (_, _) => ToggleVr()) { ToolTipText = VrSettingsModel.HeadsetTip };
        view.DropDownItems.Add(_vrItem);
        view.DropDownItems.Add(new ToolStripMenuItem(VrSettingsModel.RecenterText, null, (_, _) => _vr?.Recenter()) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.R });
        view.DropDownOpening += (_, _) => _vrItem.Checked = _vr != null;
    }

    VrSettings VrSettingsFromSettings() => VrSettingsModel.FromSettings(_settings);

    void ToggleVr()
    {
        if (_vr != null)
        {
            _vr.Stop();
            _statusLabel.Text = VrSettingsModel.Leaving;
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
        _statusLabel.Text = VrSettingsModel.Starting;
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
            Text = VrSettingsModel.Title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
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
        var numbers = VrSettingsModel.Numbers.Select(n => Num(n.Label, n.Get(_settings), n.Min, n.Max, n.Tip)).ToArray();
        var checks = VrSettingsModel.Switches.Select(c => { var box = Check(c.Label, c.Get(_settings)); tips.SetToolTip(box, c.Tip); return box; }).ToArray();
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        tips.SetToolTip(ok, VrSettingsModel.OkTip);
        tips.SetToolTip(cancel, VrSettingsModel.CancelTip);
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
        for (int i = 0; i < numbers.Length; i++) VrSettingsModel.Numbers[i].Set(_settings, (double)numbers[i].Value);
        for (int i = 0; i < checks.Length; i++) VrSettingsModel.Switches[i].Set(_settings, checks[i].Checked);
        _settings.Save();
        if (_vr != null)
        {
            _vr.Settings = VrSettingsFromSettings();
            _statusLabel.Text = "VR settings applied (" + _vr.Settings.ScreenWidth.ToString("0.0", CultureInfo.CurrentCulture) + " m screen)";
        }
    }
}
