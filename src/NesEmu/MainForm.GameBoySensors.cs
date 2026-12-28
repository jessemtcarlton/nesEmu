using System.Runtime.InteropServices;

namespace NesEmu;

// Emulation > Game Boy > Camera and Tilt controls: where the Game Boy Camera's pictures come from (webcam, a picture file or the
// test pattern; which webcam; mirrored or not; closed while minimised), the "Camera in use" mark in the status bar, and the keys,
// stick and mouse that tilt MBC7 cartridges.
public sealed partial class MainForm
{
    readonly ToolStripStatusLabel _cameraLabel = new(GbSensorsModel.InUseText) { Visible = false, ToolTipText = GbSensorsModel.InUseTip };
    readonly System.Windows.Forms.Timer _cameraTimer = new() { Interval = 500 };

    GbSensorSettings Sensors => _settings.GameBoySensors;
    GbSensorsModel? _sensorsModel;
    GbSensorsModel SensorsModel => _sensorsModel ??= new GbSensorsModel(Host, _settings);

    /// <summary>Applies the sensor settings to the host and returns the Camera and Tilt menu items (added to the Game Boy menu).</summary>
    ToolStripItem[] BuildSensorItems()
    {
        SensorsModel.Apply(LoadStill);
        _cameraLabel.ForeColor = Theme.Amber;
        _cameraTimer.Tick += (_, _) =>
        {
            if (!_statusBar.Items.Contains(_cameraLabel)) _statusBar.Items.Insert(1, _cameraLabel);
            bool on = Host.CameraInUse;
            if (_cameraLabel.Visible != on) _cameraLabel.Visible = on;
        };
        _cameraTimer.Start();
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized && Sensors.ReleaseCameraWhenMinimised) Host.ReleaseCamera(); };
        FormClosed += (_, _) => _cameraTimer.Stop();

        var camera = new ToolStripMenuItem(GbSensorsModel.CameraMenu) { ToolTipText = GbSensorsModel.CameraTip };
        var useWebcam = new ToolStripMenuItem(GbSensorsModel.WebcamItem, null, (_, _) => SetCameraSource("camera"));
        var useImage = new ToolStripMenuItem("&Picture file…", null, (_, _) => PickCameraImage());
        var usePattern = new ToolStripMenuItem(GbSensorsModel.PatternItem, null, (_, _) => SetCameraSource("pattern"));
        var devices = new ToolStripMenuItem("Webcam &device");
        var mirror = new ToolStripMenuItem(GbSensorsModel.MirrorItem, null, (_, _) => { Sensors.CameraMirror = !Sensors.CameraMirror; SensorsChanged(); });
        var release = new ToolStripMenuItem(GbSensorsModel.ReleaseItem, null, (_, _) => { Sensors.ReleaseCameraWhenMinimised = !Sensors.ReleaseCameraWhenMinimised; SensorsChanged(); });
        camera.DropDownItems.AddRange(new ToolStripItem[] { useWebcam, useImage, usePattern, new ToolStripSeparator(), devices, mirror, release });
        camera.DropDownOpening += (_, _) =>
        {
            useWebcam.Checked = Sensors.CameraSource == "camera";
            useImage.Checked = Sensors.CameraSource == "image";
            useImage.Text = SensorsModel.PictureItem;
            usePattern.Checked = Sensors.CameraSource == "pattern";
            mirror.Checked = Sensors.CameraMirror;
            release.Checked = Sensors.ReleaseCameraWhenMinimised;
            // the list of webcams: enumerating does not switch any of them on
            devices.DropDownItems.Clear();
            var list = GbSensorsModel.Webcams();
            devices.Enabled = list.Count > 1;
            devices.Text = GbSensorsModel.DevicesText(list);
            foreach (var d in list)
            {
                var dev = d;
                devices.DropDownItems.Add(new ToolStripMenuItem(dev.Name, null, (_, _) => { Sensors.CameraDevice = dev.Id; SensorsChanged(); })
                {
                    Checked = SensorsModel.IsDevice(dev, list),
                });
            }
        };
        var tilt = new ToolStripMenuItem(GbSensorsModel.TiltItem, null, (_, _) => ShowTiltControls()) { ToolTipText = GbSensorsModel.TiltTip };
        var motion = new ToolStripMenuItem(GbSensorsModel.MotionItem) { Checked = Sensors.TiltControllerMotion, ToolTipText = GbSensorsModel.MotionTip };
        motion.Click += (_, _) =>
        {
            Sensors.TiltControllerMotion = !Sensors.TiltControllerMotion;
            motion.Checked = Sensors.TiltControllerMotion;
            SensorsChanged();
        };
        var level = new ToolStripMenuItem(GbSensorsModel.LevelItem, null, (_, _) => Host.PadMotion.RequestLevel()) { ToolTipText = GbSensorsModel.LevelTip };
        return [new ToolStripSeparator(), camera, tilt, motion, level];
    }

    void SetCameraSource(string source)
    {
        Sensors.CameraSource = source;
        SensorsChanged();
    }

    void PickCameraImage()
    {
        string pats = string.Join(";", GbSensorsModel.PicturePatterns);
        using var dlg = new OpenFileDialog { Title = GbSensorsModel.PickTitle, Filter = $"Pictures ({pats})|{pats}|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Sensors.CameraImage = dlg.FileName;
        Sensors.CameraSource = "image";
        SensorsChanged();
        if (Host.CameraFeed.Still == null) Warn("This picture could not be read:\n\n" + dlg.FileName, "BeamRacer");
    }

    void SensorsChanged() => SensorsModel.Changed(LoadStill);

    /// <summary>A picture file as the camera's 128 x 112 greyscale picture, or null when there is none or it cannot be read.</summary>
    static byte[]? LoadStill(string path)
    {
        if (path.Length == 0 || !File.Exists(path)) return null;
        try
        {
            using var bmp = new Bitmap(path);
            int w = bmp.Width, h = bmp.Height;
            if (w <= 0 || h <= 0 || (long)w * h > 64L << 20) return null;
            var argb = new int[w * h];
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, argb, y * w, w);
            }
            finally { bmp.UnlockBits(data); }
            return GbSensorsModel.Still(argb, w, h);
        }
        catch (Exception e) when (e is ArgumentException or IOException or OutOfMemoryException or ExternalException) { return null; } // GDI+ reports a bad file as ArgumentException / OutOfMemoryException
    }

    internal const string TiltWaitText = GbSensorsModel.TiltWaitText;
    internal const string TiltKeyWaitText = GbSensorsModel.TiltKeyWaitText;
    internal const string TiltKeyTip = GbSensorsModel.TiltKeyTip;
    internal const string TiltMouseTip = GbSensorsModel.TiltMouseTip;
    internal static string TiltWaitTextFor(int row) => GbSensorsModel.TiltWaitTextFor(row);
    internal static string TiltTipFor(int row) => GbSensorsModel.TiltTipFor(row);
    /// <summary>The dialog's width and the label column; the binding buttons get what is left (TiltBindColumn).</summary>
    internal const int TiltDialogWidth = 500, TiltLabelColumn = 190, TiltGridPadding = 12;
    internal static int TiltBindColumn => TiltDialogWidth - 2 * TiltGridPadding - TiltLabelColumn;

    /// <summary>What a key does to a waiting binding: Esc cancels (null, the binding stays), Delete clears, any other key binds.</summary>
    internal static Bind? TiltPick(Keys key) => key switch
    {
        Keys.Escape => null,
        Keys.Delete => default(Bind),
        _ => Bind.Key((int)key),
    };

    /// <summary>The tilt controls dialog: four keys, the stick, the mouse key and how far a full tilt goes.</summary>
    internal void ShowTiltControls()
    {
        using var f = new Form
        {
            Text = GbSensorsModel.TiltTitle, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, ClientSize = new Size(TiltDialogWidth, 330),
        };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(TiltGridPadding), AutoSize = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, TiltLabelColumn));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var picked = SensorsModel.TiltBinds();
        for (int i = 0; i < picked.Length; i++)
        {
            int row = i;
            grid.Controls.Add(new Label { Text = GbSensorsModel.TiltRows[i], AutoSize = true, Anchor = AnchorStyles.Left });
            var b = new Button { Anchor = AnchorStyles.Left | AnchorStyles.Right };
            ShowBind(b, picked[i]);
            b.Click += (_, _) => { b.Text = TiltWaitTextFor(row); b.Tag = "wait"; };
            b.KeyDown += (_, e) =>
            {
                if (b.Tag is not "wait") return;
                e.Handled = e.SuppressKeyPress = true;
                // Esc cancels (the binding stays), Delete clears, as in Controllers
                if (TiltPick(e.KeyCode) is { } bound) picked[row] = bound;
                ShowBind(b, picked[row]); b.Tag = null;
            };
            b.PreviewKeyDown += (_, e) => { if (b.Tag is "wait") e.IsInputKey = true; };
            b.MouseDown += (_, e) =>
            {
                if (b.Tag is not "wait" || row != 4 || e.Button == MouseButtons.Left) return;
                picked[row] = Bind.Key(e.Button switch { MouseButtons.Right => Vk.RButton, MouseButtons.Middle => Vk.MButton, MouseButtons.XButton1 => Vk.XButton1, _ => Vk.XButton2 });
                ShowBind(b, picked[row]); b.Tag = null;
            };
            grid.Controls.Add(b);
        }
        grid.Controls.Add(new Label { Text = GbSensorsModel.StickLabel, AutoSize = true, Anchor = AnchorStyles.Left });
        var stick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        stick.Items.AddRange(GbSensorsModel.StickChoices);
        stick.SelectedIndex = SensorsModel.StickIndex;
        grid.Controls.Add(stick);
        grid.Controls.Add(new Label { Text = GbSensorsModel.MaxGLabel, AutoSize = true, Anchor = AnchorStyles.Left });
        var maxG = new NumericUpDown { Minimum = 0.1m, Maximum = 2m, DecimalPlaces = 1, Increment = 0.1m, Value = (decimal)Math.Clamp(Sensors.TiltMaxG, 0.1, 2.0), Anchor = AnchorStyles.Left | AnchorStyles.Right };
        grid.Controls.Add(maxG);
        grid.Controls.Add(new Label { Text = GbSensorsModel.PixelsLabel, AutoSize = true, Anchor = AnchorStyles.Left });
        var px = new NumericUpDown { Minimum = 20, Maximum = 2000, Increment = 10, Value = Math.Clamp(Sensors.TiltMousePixels, 20, 2000), Anchor = AnchorStyles.Left | AnchorStyles.Right };
        grid.Controls.Add(px);
        // every row as high as its controls (the table's default rows share the height out), its controls centred in it
        for (int i = 0; i < grid.RowCount; i++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 44, Padding = new Padding(8) };
        bar.Controls.Add(cancel); bar.Controls.Add(ok);
        // one tooltip for the dialog, disposed with it
        var tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 });
        f.Disposed += (_, _) => tips.Dispose();
        tips.SetToolTip(ok, GbSensorsModel.TiltOkTip);
        tips.SetToolTip(cancel, GbSensorsModel.TiltCancelTip);
        var binds = grid.Controls.OfType<Button>().ToArray();
        for (int i = 0; i < binds.Length; i++)
            tips.SetToolTip(binds[i], TiltTipFor(i));
        tips.SetToolTip(stick, GbSensorsModel.StickTip);
        tips.SetToolTip(maxG, GbSensorsModel.MaxGTip);
        tips.SetToolTip(px, GbSensorsModel.PixelsTip);
        f.Controls.Add(grid);
        f.Controls.Add(bar);
        f.AcceptButton = ok; f.CancelButton = cancel;
        Theme.Apply(f);
        f.AutoScale96();
        if (f.ShowDialog(this) != DialogResult.OK) return;
        SensorsModel.SetTilt(picked, stick.SelectedIndex, (double)maxG.Value, (int)px.Value);
    }

    static string BindText(Bind b) => GbSensorsModel.BindText(b);

    /// <summary>A binding on its button: "(none)" in Dim when empty, as in the Controllers window.</summary>
    static void ShowBind(Button b, Bind bind) { b.Text = BindText(bind); b.ForeColor = bind.IsNone ? Theme.Dim : Theme.Ink; }
}
