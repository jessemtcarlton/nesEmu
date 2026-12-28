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
    static readonly FilterMode[] Filters = DisplaySettingsModel.Filters;
    static DisplaySettingsModel.Row M(string key) => DisplaySettingsModel.Find(key);
    readonly TrackBar _hue = new() { Minimum = -45, Maximum = 45, TickFrequency = 15, Width = 280, Margin = new Padding(0, 3, 3, 3) };
    readonly Label _hueLabel = new() { AutoSize = true };
    readonly TrackBar _sat = new() { Minimum = 0, Maximum = 200, TickFrequency = 25, Width = 280, Margin = new Padding(0, 3, 3, 3) };
    readonly Label _satLabel = new() { AutoSize = true };
    readonly TrackBar _sharp = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 280, Margin = new Padding(0, 3, 3, 3) };
    readonly Label _sharpLabel = new() { AutoSize = true };
    readonly CheckBox _merge = new() { Text = M("merge").Text, AutoSize = true };
    readonly ComboBox _gbPalette = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    // one tooltip for the dialog: made with it, disposed with it
    readonly ToolTip _tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 });
    /// <summary>The tip of the aspect ratio drop-down (selftest: the dialog's tooltips are there).</summary>
    internal string? AspectTip => _tips.GetToolTip(_aspect);
    readonly CheckBox _integer = new() { Text = M("integer").Text, AutoSize = true };
    readonly ComboBox _tvFrame = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _rotation = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _tube = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CheckBox _glass = new() { Text = M("glass").Text, AutoSize = true };
    readonly ComboBox _handheld = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _shell = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CheckBox _backlight = new() { Text = M("backlight").Text, AutoSize = true };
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
        Text = DisplaySettingsModel.Title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(10);

        _aspect.Items.AddRange(M("aspect").Choices!);
        _filter.Items.AddRange(M("filter").Choices!);
        _signal.Items.AddRange(M("signal").Choices!);
        _tvFrame.Items.AddRange(M("tvframe").Choices!);
        _rotation.Items.AddRange(M("rotation").Choices!);
        _tube.Items.AddRange(M("tube").Choices!);
        _handheld.Items.AddRange(M("handheld").Choices!);
        _shell.Items.AddRange(M("shell").Choices!);
        _aspect.Width = _filter.Width = _signal.Width = _tvFrame.Width = _gbPalette.Width = _rotation.Width = _tube.Width = _handheld.Width = _shell.Width = 280;
        _gbPalette.Items.AddRange(M("gbpalette").Choices!);

        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        void Row(string label, Control c) { t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) }); t.Controls.Add(c); }
        Row(M("aspect").Label, _aspect);
        Row(M("signal").Label, _signal);
        Row(M("filter").Label, _filter);
        t.Controls.Add(new Label()); t.Controls.Add(_integer);
        Row(M("rotation").Label, _rotation);
        Row(M("tube").Label, _tube);
        Row(M("tvframe").Label, _tvFrame);
        t.Controls.Add(new Label()); t.Controls.Add(_glass);
        Row(M("handheld").Label, _handheld);
        Row(M("shell").Label, _shell);
        t.Controls.Add(new Label()); t.Controls.Add(_backlight);
        // two pairs a line, within the drop-downs' column: a slider's track and a drop-down end at the same right edge
        var crop = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(286, 0), Margin = new Padding(3, 0, 0, 0) };
        foreach (var (n, c) in new[] { (M("top").Label, _top), (M("bottom").Label, _bottom), (M("left").Label, _left), (M("right").Label, _right) })
        {
            crop.Controls.Add(new Label { Text = n, AutoSize = false, Width = 64, Height = 23, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 3, 0, 3) });
            c.Margin = new Padding(0, 3, 15, 3);
            crop.Controls.Add(c);
        }
        Row(DisplaySettingsModel.CropLabel, crop);
        var presets = new FlowLayoutPanel { AutoSize = true };
        var pre = DisplaySettingsModel.CropPresets;
        var none = new Button { Text = pre[0].Name, AutoSize = true };
        none.Click += (_, _) => SetCrop(pre[0].Top, pre[0].Bottom, pre[0].Left, pre[0].Right);
        var tv = new Button { Text = pre[1].Name, AutoSize = true };
        tv.Click += (_, _) => SetCrop(pre[1].Top, pre[1].Bottom, pre[1].Left, pre[1].Right);
        var tv2 = new Button { Text = pre[2].Name, AutoSize = true };
        tv2.Click += (_, _) => SetCrop(pre[2].Top, pre[2].Bottom, pre[2].Left, pre[2].Right);
        presets.Controls.AddRange(new Control[] { none, tv, tv2 });
        t.Controls.Add(new Label()); t.Controls.Add(presets);
        var scan = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 0, 0, 0) };
        scan.Controls.Add(_scan); scan.Controls.Add(_scanLabel);
        Row(M("scanlines").Label, scan);
        var bloom = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 0, 0, 0) };
        bloom.Controls.Add(_bloom); bloom.Controls.Add(_bloomLabel);
        Row(M("bloom").Label, bloom);
        var mask = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 0, 0, 0) };
        mask.Controls.Add(_mask); mask.Controls.Add(_maskLabel);
        Row(M("mask").Label, mask);
        _maskType.Items.AddRange(M("masktype").Choices!);
        _maskType.Width = 280;
        Row(M("masktype").Label, _maskType);
        Row(M("hue").Label, Slider(_hue, _hueLabel));
        Row(M("saturation").Label, Slider(_sat, _satLabel));
        Row(M("sharpness").Label, Slider(_sharp, _sharpLabel));
        t.Controls.Add(new Label()); t.Controls.Add(_merge);
        Row(M("gbpalette").Label, _gbPalette);
        if (_applyInput != null)
        {
            _idMode.Items.AddRange(M("idmode").Choices!);
            _idCorner.Items.AddRange(M("idcorner").Choices!);
            _idSize.Items.AddRange(M("idsize").Choices!);
            _idMode.Width = _idCorner.Width = _idSize.Width = 280;
            Row(M("idmode").Label, _idMode);
            Row(M("idcorner").Label, _idCorner);
            Row(M("idsize").Label, _idSize);
            var op = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 0, 0, 0) };
            op.Controls.Add(_idOpacity); op.Controls.Add(_idOpacityLabel);
            Row(M("idopacity").Label, op);
        }

        Disposed += (_, _) => _tips.Dispose();
        foreach (var (key, c) in new (string, Control)[]
        {
            ("aspect", _aspect), ("filter", _filter), ("signal", _signal), ("hue", _hue), ("saturation", _sat), ("sharpness", _sharp), ("merge", _merge),
            ("tube", _tube), ("tvframe", _tvFrame), ("glass", _glass), ("handheld", _handheld), ("shell", _shell), ("backlight", _backlight),
            ("top", _top), ("bottom", _bottom), ("left", _left), ("right", _right), ("scanlines", _scan), ("bloom", _bloom), ("mask", _mask),
            ("masktype", _maskType), ("gbpalette", _gbPalette), ("integer", _integer), ("rotation", _rotation),
        }) _tips.SetToolTip(c, M(key).Tip);
        if (_applyInput != null)
            foreach (var c in new Control[] { _idMode, _idCorner, _idSize, _idOpacity }) _tips.SetToolTip(c, DisplaySettingsModel.InputTip);
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        _tips.SetToolTip(none, pre[0].Tip);
        _tips.SetToolTip(tv, pre[1].Tip);
        _tips.SetToolTip(tv2, pre[2].Tip);
        _tips.SetToolTip(ok, DisplaySettingsModel.OkTip);
        _tips.SetToolTip(cancel, DisplaySettingsModel.CancelTip);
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
        _scanLabel.Text = M("scanlines").ValueText(_scan.Value);
        _bloomLabel.Text = M("bloom").ValueText(_bloom.Value);
        _maskLabel.Text = M("mask").ValueText(_mask.Value);
        _hueLabel.Text = M("hue").ValueText(_hue.Value);
        _satLabel.Text = M("saturation").ValueText(_sat.Value);
        _sharpLabel.Text = M("sharpness").ValueText(_sharp.Value);
        _idOpacityLabel.Text = M("idopacity").ValueText(_idOpacity.Value);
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
