using System.Runtime.InteropServices;
using NesCore.Sensors;
using NesEmu.Video;

namespace NesEmu;

// Emulation > Game Boy > Camera and Tilt controls: where the Game Boy Camera's pictures come from (webcam, a picture file or the
// test pattern; which webcam; mirrored or not; closed while minimised), the "Camera in use" mark in the status bar, and the keys,
// stick and mouse that tilt MBC7 cartridges.
public sealed partial class MainForm
{
    readonly ToolStripStatusLabel _cameraLabel = new("Camera in use") { Visible = false, ToolTipText = "A camera game is using the webcam. Pictures stay in the game's save memory."};
    readonly System.Windows.Forms.Timer _cameraTimer = new() { Interval = 500 };

    GbSensorSettings Sensors => _settings.GameBoySensors;

    /// <summary>Applies the sensor settings to the host and returns the Camera and Tilt menu items (added to the Game Boy menu).</summary>
    ToolStripItem[] BuildSensorItems()
    {
        ApplyCameraSettings();
        ApplyTiltSettings();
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

        var camera = new ToolStripMenuItem("Ca&mera")
        {
            ToolTipText = "What the Game Boy Camera sees; the webcam is on only while a camera game takes pictures.",
        };
        var useWebcam = new ToolStripMenuItem("&Webcam", null, (_, _) => SetCameraSource("camera"));
        var useImage = new ToolStripMenuItem("&Picture file…", null, (_, _) => PickCameraImage());
        var usePattern = new ToolStripMenuItem("&Test pattern", null, (_, _) => SetCameraSource("pattern"));
        var devices = new ToolStripMenuItem("Webcam &device");
        var mirror = new ToolStripMenuItem("&Mirror the webcam picture", null, (_, _) => { Sensors.CameraMirror = !Sensors.CameraMirror; SensorsChanged(); });
        var release = new ToolStripMenuItem("&Switch the webcam off while minimised", null, (_, _) => { Sensors.ReleaseCameraWhenMinimised = !Sensors.ReleaseCameraWhenMinimised; SensorsChanged(); });
        camera.DropDownItems.AddRange(new ToolStripItem[] { useWebcam, useImage, usePattern, new ToolStripSeparator(), devices, mirror, release });
        camera.DropDownOpening += (_, _) =>
        {
            useWebcam.Checked = Sensors.CameraSource == "camera";
            useImage.Checked = Sensors.CameraSource == "image";
            useImage.Text = "&Picture file" + (Sensors.CameraImage.Length > 0 ? ": " + Path.GetFileName(Sensors.CameraImage) : "") + "…";
            usePattern.Checked = Sensors.CameraSource == "pattern";
            mirror.Checked = Sensors.CameraMirror;
            release.Checked = Sensors.ReleaseCameraWhenMinimised;
            // the list of webcams: enumerating does not switch any of them on
            devices.DropDownItems.Clear();
            List<CameraDevice> list;
            try { list = MfCamera.Devices(); }
            catch (IOException) { list = []; }
            devices.Enabled = list.Count > 1;
            devices.Text = list.Count switch { 0 => "Webcam device (none found)", 1 => "Webcam device: " + list[0].Name, _ => "Webcam &device" };
            foreach (var d in list)
            {
                var dev = d;
                devices.DropDownItems.Add(new ToolStripMenuItem(dev.Name, null, (_, _) => { Sensors.CameraDevice = dev.Id; SensorsChanged(); })
                {
                    Checked = Sensors.CameraDevice == dev.Id || (Sensors.CameraDevice.Length == 0 && ReferenceEquals(dev, list[0])),
                });
            }
        };
        var tilt = new ToolStripMenuItem("&Tilt controls…", null, (_, _) => ShowTiltControls())
        {
            ToolTipText = "Keys, a stick or the mouse tilt Kirby Tilt 'n' Tumble and other tilt cartridges.",
        };
        var motion = new ToolStripMenuItem("Tilt with the controller's &motion sensor")
        {
            Checked = Sensors.TiltControllerMotion,
            ToolTipText = "A PlayStation pad driving player 1 tilts the cartridge as you tilt it.",
        };
        motion.Click += (_, _) =>
        {
            Sensors.TiltControllerMotion = !Sensors.TiltControllerMotion;
            motion.Checked = Sensors.TiltControllerMotion;
            SensorsChanged();
        };
        var level = new ToolStripMenuItem("Set controller &level", null, (_, _) => Host.PadMotion.RequestLevel())
        {
            ToolTipText = "Hold the controller the way you want to play, then choose this: that pose becomes level.",
        };
        return [new ToolStripSeparator(), camera, tilt, motion, level];
    }

    void SetCameraSource(string source)
    {
        Sensors.CameraSource = source;
        SensorsChanged();
    }

    void PickCameraImage()
    {
        using var dlg = new OpenFileDialog { Title = "Picture for the Game Boy Camera", Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Sensors.CameraImage = dlg.FileName;
        Sensors.CameraSource = "image";
        SensorsChanged();
        if (Host.CameraFeed.Still == null) Warn("This picture could not be read:\n\n" + dlg.FileName, "BeamRacer");
    }

    void SensorsChanged()
    {
        _settings.Save();
        ApplyCameraSettings();
        ApplyTiltSettings();
    }

    /// <summary>Hands the camera settings to the host (the webcam closes when it is no longer the source).</summary>
    void ApplyCameraSettings()
    {
        var kind = Sensors.CameraSource switch { "image" => CameraSourceKind.ImageFile, "pattern" => CameraSourceKind.TestPattern, _ => CameraSourceKind.Camera };
        byte[]? still = LoadStill(Sensors.CameraImage);
        bool reopen = Host.Webcam.DeviceId != NullIfEmpty(Sensors.CameraDevice);
        lock (Host.EmuLock)
        {
            Host.CameraFeed.Kind = kind;
            Host.CameraFeed.Still = still;
            Host.CameraFeed.StillWidth = PocketCameraSize.Width;
            Host.CameraFeed.StillHeight = PocketCameraSize.Height;
            Host.CameraFeed.ResetNotices();
        }
        Host.Webcam.DeviceId = NullIfEmpty(Sensors.CameraDevice);
        Host.Webcam.Mirror = Sensors.CameraMirror;
        if (kind != CameraSourceKind.Camera || reopen) Host.ReleaseCamera();
    }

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
            var pic = new byte[PocketCameraSize.Width * PocketCameraSize.Height];
            CameraPicture.FromArgb(argb, w, h, false, pic, PocketCameraSize.Width, PocketCameraSize.Height);
            return pic;
        }
        catch (Exception e) when (e is ArgumentException or IOException or OutOfMemoryException or ExternalException) { return null; } // GDI+ reports a bad file as ArgumentException / OutOfMemoryException
    }

    void ApplyTiltSettings()
    {
        var t = Host.Tilt;
        t.Keys = new TiltInput.KeySet(Bind.Parse(Sensors.TiltUp), Bind.Parse(Sensors.TiltDown), Bind.Parse(Sensors.TiltLeft), Bind.Parse(Sensors.TiltRight));
        t.Stick = Sensors.TiltStick switch { "left" => 1, "none" => 0, _ => 2 };
        t.MouseHold = new TiltInput.KeyHold(Bind.Parse(Sensors.TiltMouseHold));
        t.MaxG = (float)Math.Clamp(Sensors.TiltMaxG, 0.1, 2.0);
        t.MousePixels = Math.Clamp(Sensors.TiltMousePixels, 20, 2000);
        Host.PadMotion.Enabled = Sensors.TiltControllerMotion;
        Host.PadMotion.Gain = t.MaxG;
    }

    /// <summary>The text of a binding button waiting for its key (the selftest measures it against the button's column).</summary>
    internal const string TiltWaitText = "Press a key or mouse button…";
    internal const string TiltKeyWaitText = "Press a key…"; // rows 0-3 take keys only; their tip says Esc and Delete
    internal const string TiltKeyTip = "Click, then press a key. Esc cancels, Delete clears.";
    internal const string TiltMouseTip = "The mouse tilts only while this button is held, not the left button. Esc cancels, Delete clears.";
    /// <summary>The wait text of row <paramref name="row"/> of the Tilt dialog (row 4, the mouse key, also takes mouse buttons).</summary>
    internal static string TiltWaitTextFor(int row) => row == 4 ? TiltWaitText : TiltKeyWaitText;
    /// <summary>The tip of row <paramref name="row"/>: the mouse key's says what the mouse does.</summary>
    internal static string TiltTipFor(int row) => row == 4 ? TiltMouseTip : TiltKeyTip;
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
            Text = "Tilt controls", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, ClientSize = new Size(TiltDialogWidth, 330),
        };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(TiltGridPadding), AutoSize = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, TiltLabelColumn));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var keys = new[] { ("Tilt up (top edge down)", Sensors.TiltUp), ("Tilt down", Sensors.TiltDown), ("Tilt left", Sensors.TiltLeft), ("Tilt right", Sensors.TiltRight), ("Mouse tilts while held", Sensors.TiltMouseHold) };
        var picked = keys.Select(k => Bind.Parse(k.Item2)).ToArray();
        for (int i = 0; i < keys.Length; i++)
        {
            int row = i;
            grid.Controls.Add(new Label { Text = keys[i].Item1, AutoSize = true, Anchor = AnchorStyles.Left });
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
        grid.Controls.Add(new Label { Text = "Controller stick", AutoSize = true, Anchor = AnchorStyles.Left });
        var stick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        stick.Items.AddRange(new object[] { "Right stick", "Left stick", "None" });
        stick.SelectedIndex = Sensors.TiltStick switch { "left" => 1, "none" => 2, _ => 0 };
        grid.Controls.Add(stick);
        grid.Controls.Add(new Label { Text = "Full tilt (g)", AutoSize = true, Anchor = AnchorStyles.Left });
        var maxG = new NumericUpDown { Minimum = 0.1m, Maximum = 2m, DecimalPlaces = 1, Increment = 0.1m, Value = (decimal)Math.Clamp(Sensors.TiltMaxG, 0.1, 2.0), Anchor = AnchorStyles.Left | AnchorStyles.Right };
        grid.Controls.Add(maxG);
        grid.Controls.Add(new Label { Text = "Mouse travel for full tilt (px)", AutoSize = true, Anchor = AnchorStyles.Left });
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
        tips.SetToolTip(ok, "Keep these settings.");
        tips.SetToolTip(cancel, "Close without changing anything.");
        var binds = grid.Controls.OfType<Button>().ToArray();
        for (int i = 0; i < binds.Length; i++)
            tips.SetToolTip(binds[i], TiltTipFor(i));
        tips.SetToolTip(stick, "The stick that tilts the cartridge; None: keys and the mouse only.");
        tips.SetToolTip(maxG, "How strong a full key press or stick push tilts (0.1-2.0 g).");
        tips.SetToolTip(px, "How far the mouse moves for a full tilt (20-2000 px).");
        f.Controls.Add(grid);
        f.Controls.Add(bar);
        f.AcceptButton = ok; f.CancelButton = cancel;
        Theme.Apply(f);
        f.AutoScale96();
        if (f.ShowDialog(this) != DialogResult.OK) return;
        Sensors.TiltUp = picked[0].ToString(); Sensors.TiltDown = picked[1].ToString(); Sensors.TiltLeft = picked[2].ToString(); Sensors.TiltRight = picked[3].ToString();
        Sensors.TiltMouseHold = picked[4].ToString();
        Sensors.TiltStick = stick.SelectedIndex switch { 1 => "left", 2 => "none", _ => "right" };
        Sensors.TiltMaxG = (double)maxG.Value;
        Sensors.TiltMousePixels = (int)px.Value;
        SensorsChanged();
    }

    static string BindText(Bind b) => b.IsNone ? "(none)" : b.Display;

    /// <summary>A binding on its button: "(none)" in Dim when empty, as in the Controllers window.</summary>
    static void ShowBind(Button b, Bind bind) { b.Text = BindText(bind); b.ForeColor = bind.IsNone ? Theme.Dim : Theme.Ink; }
}
