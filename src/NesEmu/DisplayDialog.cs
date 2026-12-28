using NesCore.Display;

namespace NesEmu;

/// <summary>View > Display settings: aspect, the video signal (RGB, S-Video, composite, RF) and its TV knobs, the filter (the screen), integer scaling, rotation and the tube's mounting, TV frame and its glass, the handheld games' frame, overscan crop, CRT layers and the
/// monochrome Game Boy colours, and the input display's look (mode, corner, size, opacity; View > On-screen display turns it on).
/// Applies live; Cancel reverts.</summary>
public sealed class DisplayDialog : Form
{
    readonly DisplayOptions _o;
    readonly Action<DisplayOptions> _apply;
    readonly ComboBox _aspect = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _filter = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _signal = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    /// <summary>The filter drop-down's choices in order (the screen stage; the old composite filter is the signal now).</summary>
    static readonly FilterMode[] Filters = { FilterMode.Nearest, FilterMode.Smooth, FilterMode.Scanlines, FilterMode.Crt, FilterMode.SharpBilinear };
    readonly TrackBar _hue = new() { Minimum = -45, Maximum = 45, TickFrequency = 15, Width = 280, Margin = new Padding(0, 3, 3, 3) };
    readonly Label _hueLabel = new() { AutoSize = true };
    readonly TrackBar _sat = new() { Minimum = 0, Maximum = 200, TickFrequency = 25, Width = 280, Margin = new Padding(0, 3, 3, 3) };
    readonly Label _satLabel = new() { AutoSize = true };
    readonly TrackBar _sharp = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 280, Margin = new Padding(0, 3, 3, 3) };
    readonly Label _sharpLabel = new() { AutoSize = true };
    readonly CheckBox _merge = new() { Text = "Blend alternate fields (as seen on a CRT; off = stronger dot crawl)", AutoSize = true };
    readonly ComboBox _gbPalette = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    // one tooltip for the dialog: made with it, disposed with it
    readonly ToolTip _tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 });
    /// <summary>The tip of the aspect ratio drop-down (selftest: the dialog's tooltips are there).</summary>
    internal string? AspectTip => _tips.GetToolTip(_aspect);
    readonly CheckBox _integer = new() { Text = "Integer scaling (largest whole multiple, black bars)", AutoSize = true };
    readonly ComboBox _tvFrame = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _rotation = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _tube = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CheckBox _glass = new() { Text = "Glass over the picture (reflections, LCD grid; off = pure pixels)", AutoSize = true };
    readonly ComboBox _handheld = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _shell = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CheckBox _backlight = new() { Text = "Backlit screen (pocket and wide handhelds)", AutoSize = true };
    readonly NumericUpDown _top = Crop(), _bottom = Crop(), _left = Crop(), _right = Crop();
    readonly TrackBar _scan = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 280, Margin = new Padding(0, 3, 3, 3) };
    readonly Label _scanLabel = new() { AutoSize = true };
    readonly TrackBar _bloom = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 280, Margin = new Padding(0, 3, 3, 3) };
    readonly Label _bloomLabel = new() { AutoSize = true };
    readonly TrackBar _mask = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 280, Margin = new Padding(0, 3, 3, 3) };
    readonly Label _maskLabel = new() { AutoSize = true };
    readonly ComboBox _maskType = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _idMode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _idCorner = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _idSize = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TrackBar _idOpacity = new() { Minimum = 10, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Width = 280, Margin = new Padding(0, 3, 3, 3) };
    readonly Label _idOpacityLabel = new() { AutoSize = true };
    NesCore.InputDisplayOptions _input;
    readonly Action<NesCore.InputDisplayOptions>? _applyInput;
    bool _loading = true;

    static FlowLayoutPanel Slider(TrackBar bar, Label label)
    {
        var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 0, 0, 0) };
        p.Controls.Add(bar); p.Controls.Add(label);
        return p;
    }

    static NumericUpDown Crop() => new() { Minimum = 0, Maximum = DisplayOptions.MaxCrop, Width = 60 };

    /// <param name="start">The display options to edit; <paramref name="apply"/> gets every change.</param>
    /// <param name="input">The input display's look, or null to leave its rows out; <paramref name="applyInput"/> gets every change.</param>
    public DisplayDialog(DisplayOptions start, Action<DisplayOptions> apply, NesCore.InputDisplayOptions? input = null, Action<NesCore.InputDisplayOptions>? applyInput = null)
    {
        _o = start.Clone();
        _apply = apply;
        _input = input ?? NesCore.InputDisplayOptions.Default;
        _applyInput = input != null ? applyInput : null;
        Text = "Display settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(10);

        _aspect.Items.AddRange(new object[] { "Square pixels (1:1)", "NTSC pixel aspect (8:7)", "4:3 stretch" });
        _filter.Items.AddRange(new object[] { "Nearest (sharp)", "Smooth (bilinear)", "Scanlines", "CRT (scanlines + bloom + phosphor mask)", "Sharp bilinear (clean, even pixels)" });
        _signal.Items.AddRange(new object[] { "RGB (the console's pixels)", "S-Video (soft colour)", "Composite (colour bleed, dot crawl)", "RF (composite with aerial noise)" });
        foreach (var s in Enum.GetValues<TvFrameStyle>()) _tvFrame.Items.Add(TvFrame.Name(s));
        _rotation.Items.AddRange(new object[] { "None", "90\u00b0 clockwise (vertical arcade games)", "180\u00b0 (upside down)", "270\u00b0 clockwise (90\u00b0 anticlockwise)" });
        _tube.Items.AddRange(new object[] { "Standing (scanlines across the screen)", "On its side (scanlines down the screen)" });
        _handheld.Items.AddRange(SystemFrames.ChoiceNames);
        _shell.Items.AddRange(SystemFrames.ShellNames);
        _aspect.Width = _filter.Width = _signal.Width = _tvFrame.Width = _gbPalette.Width = _rotation.Width = _tube.Width = _handheld.Width = _shell.Width = 280;
        _gbPalette.Items.AddRange(new object[] { "Greyscale", "Classic green (the original screen)" });

        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        void Row(string label, Control c) { t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) }); t.Controls.Add(c); }
        Row("Aspect ratio", _aspect);
        Row("Video signal", _signal);
        Row("Filter", _filter);
        t.Controls.Add(new Label()); t.Controls.Add(_integer);
        Row("Rotation", _rotation);
        Row("CRT mounting", _tube);
        Row("TV frame", _tvFrame);
        t.Controls.Add(new Label()); t.Controls.Add(_glass);
        Row("Handheld games' frame", _handheld);
        Row("Handheld shell", _shell);
        t.Controls.Add(new Label()); t.Controls.Add(_backlight);
        // two pairs a line, within the drop-downs' column: a slider's track and a drop-down end at the same right edge
        var crop = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(286, 0), Margin = new Padding(3, 0, 0, 0) };
        foreach (var (n, c) in new[] { ("Top", _top), ("Bottom", _bottom), ("Left", _left), ("Right", _right) })
        {
            crop.Controls.Add(new Label { Text = n, AutoSize = false, Width = 64, Height = 23, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 3, 0, 3) });
            c.Margin = new Padding(0, 3, 15, 3);
            crop.Controls.Add(c);
        }
        Row("Overscan crop (px)", crop);
        var presets = new FlowLayoutPanel { AutoSize = true };
        var none = new Button { Text = "No crop", AutoSize = true };
        none.Click += (_, _) => SetCrop(0, 0, 0, 0);
        var tv = new Button { Text = "TV-like (8 top/bottom)", AutoSize = true };
        tv.Click += (_, _) => SetCrop(8, 8, 0, 0);
        var tv2 = new Button { Text = "8 on all sides", AutoSize = true };
        tv2.Click += (_, _) => SetCrop(8, 8, 8, 8);
        presets.Controls.AddRange(new Control[] { none, tv, tv2 });
        t.Controls.Add(new Label()); t.Controls.Add(presets);
        var scan = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 0, 0, 0) };
        scan.Controls.Add(_scan); scan.Controls.Add(_scanLabel);
        Row("Scanline darkness", scan);
        var bloom = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 0, 0, 0) };
        bloom.Controls.Add(_bloom); bloom.Controls.Add(_bloomLabel);
        Row("CRT glow (bloom)", bloom);
        var mask = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 0, 0, 0) };
        mask.Controls.Add(_mask); mask.Controls.Add(_maskLabel);
        Row("CRT mask strength", mask);
        _maskType.Items.AddRange(new object[] { "Auto (the TV frame's era)", "Aperture grille", "Slot mask", "Dot (shadow mask)", "None" });
        _maskType.Width = 280;
        Row("CRT phosphor mask", _maskType);
        Row("TV tint", Slider(_hue, _hueLabel));
        Row("TV colour", Slider(_sat, _satLabel));
        Row("TV sharpness", Slider(_sharp, _sharpLabel));
        t.Controls.Add(new Label()); t.Controls.Add(_merge);
        Row("Game Boy colours", _gbPalette);
        if (_applyInput != null)
        {
            _idMode.Items.AddRange(new object[] { "Text (button names in a line)", "Diagram (a drawing of each controller)" });
            _idCorner.Items.AddRange(new object[] { "Top left", "Top right", "Bottom left", "Bottom right" });
            _idSize.Items.AddRange(new object[] { "Small", "Medium", "Large" });
            _idMode.Width = _idCorner.Width = _idSize.Width = 280;
            Row("Input display", _idMode);
            Row("Input display corner", _idCorner);
            Row("Input display size", _idSize);
            var op = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 0, 0, 0) };
            op.Controls.Add(_idOpacity); op.Controls.Add(_idOpacityLabel);
            Row("Input display opacity", op);
        }

        Disposed += (_, _) => _tips.Dispose();
        _tips.SetToolTip(_aspect, "8:7: the NES's own pixel shape. 4:3: fill a TV-shaped picture.");
        _tips.SetToolTip(_filter, "How the screen draws the picture; the same choice as View > Filter. Works with any video signal.");
        _tips.SetToolTip(_signal, "The cable between the console and the TV; the same choice as View > Video signal. Works with any filter.");
        foreach (var c in new Control[] { _hue, _sat, _sharp }) _tips.SetToolTip(c, "S-Video, composite and RF only: the TV's knob.");
        _tips.SetToolTip(_merge, "Composite and RF only.");
        _tips.SetToolTip(_tube, "Scanlines and CRT filters only: the tube on its side, for vertical arcade games.");
        _tips.SetToolTip(_tvFrame, "A TV around the picture; works with any filter.");
        _tips.SetToolTip(_glass, "Reflections and the LCD grid over the picture. Off: pure pixels.");
        _tips.SetToolTip(_handheld, "Which handheld frames Game Boy, Color and Advance games.");
        _tips.SetToolTip(_shell, "Pocket and wide handhelds only.");
        _tips.SetToolTip(_backlight, "Pocket and wide handhelds: a lit screen. The brick and tiny handhelds are never lit.");
        foreach (var edge in new[] { _top, _bottom, _left, _right }) _tips.SetToolTip(edge, "Hide this edge of the picture, where many games draw garbage (pixels).");
        _tips.SetToolTip(_scan, "Scanlines and CRT filters only.");
        _tips.SetToolTip(_bloom, "CRT filter only.");
        _tips.SetToolTip(_mask, "CRT filter only.");
        _tips.SetToolTip(_maskType, "CRT filter only. Auto follows the TV frame's era.");
        _tips.SetToolTip(_gbPalette, "Original Game Boy games: grey or the green of its screen.");
        if (_applyInput != null)
            foreach (var c in new Control[] { _idMode, _idCorner, _idSize, _idOpacity }) _tips.SetToolTip(c, "Shown when View > On-screen display > Input display is on.");
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        _tips.SetToolTip(_integer, "Scale the picture by the largest whole number that fits; black bars fill the rest.");
        _tips.SetToolTip(_rotation, "Turn the picture a quarter, half or three quarters round, for games made for a screen on its side.");
        _tips.SetToolTip(none, "Show every edge of the picture.");
        _tips.SetToolTip(tv, "Hide 8 pixels at the top and the bottom, as most TVs did.");
        _tips.SetToolTip(tv2, "Hide 8 pixels on every side.");
        _tips.SetToolTip(ok, "Keep these settings.");
        _tips.SetToolTip(cancel, "Put the settings back as they were when the window opened.");
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
        buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
        t.Controls.Add(new Label()); t.Controls.Add(buttons);
        Controls.Add(t);
        AcceptButton = ok; CancelButton = cancel;

        _aspect.SelectedIndex = (int)_o.Aspect;
        _filter.SelectedIndex = Math.Max(0, Array.IndexOf(Filters, _o.Filter));
        _signal.SelectedIndex = (int)_o.Signal;
        _hue.Value = _o.SignalHue; _sat.Value = _o.SignalSaturation; _sharp.Value = _o.SignalSharpness;
        _merge.Checked = _o.NtscMergeFields;
        _integer.Checked = _o.IntegerScaling;
        _tvFrame.SelectedIndex = (int)_o.TvFrame;
        _rotation.SelectedIndex = (int)_o.Rotation;
        _tube.SelectedIndex = (int)_o.Tube;
        _glass.Checked = _o.TvGlass;
        _handheld.SelectedIndex = (int)_o.HandheldFrame;
        _shell.SelectedIndex = (int)_o.HandheldShell;
        _backlight.Checked = _o.HandheldBacklight;
        _top.Value = _o.CropTop; _bottom.Value = _o.CropBottom; _left.Value = _o.CropLeft; _right.Value = _o.CropRight;
        _scan.Value = _o.ScanlineStrength;
        _bloom.Value = _o.CrtBloom;
        _mask.Value = _o.CrtMaskStrength;
        _maskType.SelectedIndex = (int)_o.CrtMaskType;
        _gbPalette.SelectedIndex = (int)_o.GameBoyPalette;
        if (_applyInput != null)
        {
            _idMode.SelectedIndex = (int)_input.Mode;
            _idCorner.SelectedIndex = (int)_input.Corner;
            _idSize.SelectedIndex = (int)_input.Size;
            _idOpacity.Value = Math.Clamp(_input.Opacity, 10, 100);
        }
        _loading = false;
        UpdateLabel();

        _aspect.SelectedIndexChanged += (_, _) => Changed();
        _filter.SelectedIndexChanged += (_, _) => Changed();
        _signal.SelectedIndexChanged += (_, _) => Changed();
        foreach (var bar in new[] { _hue, _sat, _sharp }) bar.ValueChanged += (_, _) => Changed();
        _merge.CheckedChanged += (_, _) => Changed();
        _integer.CheckedChanged += (_, _) => Changed();
        _tvFrame.SelectedIndexChanged += (_, _) => Changed();
        _rotation.SelectedIndexChanged += (_, _) => Changed();
        _tube.SelectedIndexChanged += (_, _) => Changed();
        _glass.CheckedChanged += (_, _) => Changed();
        _handheld.SelectedIndexChanged += (_, _) => Changed();
        _shell.SelectedIndexChanged += (_, _) => Changed();
        _backlight.CheckedChanged += (_, _) => Changed();
        foreach (var c in new[] { _top, _bottom, _left, _right }) c.ValueChanged += (_, _) => Changed();
        _scan.ValueChanged += (_, _) => Changed();
        _bloom.ValueChanged += (_, _) => Changed();
        _mask.ValueChanged += (_, _) => Changed();
        _maskType.SelectedIndexChanged += (_, _) => Changed();
        _gbPalette.SelectedIndexChanged += (_, _) => Changed();
        _idMode.SelectedIndexChanged += (_, _) => InputChanged();
        _idCorner.SelectedIndexChanged += (_, _) => InputChanged();
        _idSize.SelectedIndexChanged += (_, _) => InputChanged();
        _idOpacity.ValueChanged += (_, _) => InputChanged();
        Theme.Apply(this);
        this.AutoScale96();
    }

    void SetCrop(int t, int b, int l, int r)
    {
        _loading = true;
        _top.Value = t; _bottom.Value = b; _left.Value = l; _right.Value = r;
        _loading = false;
        Changed();
    }

    void UpdateLabel()
    {
        _scanLabel.Text = _scan.Value + "%";
        _bloomLabel.Text = _bloom.Value + "%";
        _maskLabel.Text = _mask.Value + "%";
        _hueLabel.Text = (_hue.Value > 0 ? "+" : "") + _hue.Value + "\u00b0";
        _satLabel.Text = _sat.Value + "%";
        _sharpLabel.Text = _sharp.Value + "%";
        _idOpacityLabel.Text = _idOpacity.Value + "%";
    }

    void InputChanged()
    {
        if (_loading || _applyInput == null) return;
        _input = _input with
        {
            Mode = (NesCore.InputDisplayMode)Math.Max(0, _idMode.SelectedIndex), Corner = (NesCore.InputDisplayCorner)Math.Max(0, _idCorner.SelectedIndex),
            Size = (NesCore.InputDisplaySize)Math.Max(0, _idSize.SelectedIndex), Opacity = _idOpacity.Value,
        };
        UpdateLabel();
        _applyInput(_input);
    }

    void Changed()
    {
        if (_loading) return;
        _o.Aspect = (AspectMode)Math.Max(0, _aspect.SelectedIndex);
        _o.Filter = Filters[Math.Clamp(_filter.SelectedIndex, 0, Filters.Length - 1)];
        _o.Signal = (SignalMode)Math.Max(0, _signal.SelectedIndex);
        _o.SignalHue = _hue.Value; _o.SignalSaturation = _sat.Value; _o.SignalSharpness = _sharp.Value;
        _o.NtscMergeFields = _merge.Checked;
        _o.IntegerScaling = _integer.Checked;
        _o.TvFrame = (TvFrameStyle)Math.Max(0, _tvFrame.SelectedIndex);
        _o.Rotation = (PictureRotation)Math.Max(0, _rotation.SelectedIndex);
        _o.Tube = (TubeOrientation)Math.Max(0, _tube.SelectedIndex);
        _o.TvGlass = _glass.Checked;
        _o.HandheldFrame = (HandheldFrameChoice)Math.Max(0, _handheld.SelectedIndex);
        _o.HandheldShell = (HandheldShell)Math.Max(0, _shell.SelectedIndex);
        _o.HandheldBacklight = _backlight.Checked;
        _o.CropTop = (int)_top.Value; _o.CropBottom = (int)_bottom.Value; _o.CropLeft = (int)_left.Value; _o.CropRight = (int)_right.Value;
        _o.ScanlineStrength = _scan.Value;
        _o.CrtBloom = _bloom.Value;
        _o.CrtMaskStrength = _mask.Value;
        _o.CrtMaskType = (CrtMaskChoice)Math.Max(0, _maskType.SelectedIndex);
        _o.GameBoyPalette = (GameBoyPalette)Math.Max(0, _gbPalette.SelectedIndex);
        UpdateLabel();
        _apply(_o.Clone().Normalize());
    }
}
