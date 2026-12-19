using NesCore.Display;

namespace NesEmu;

/// <summary>View > Display settings: aspect, filter, integer scaling, overscan crop, scanline strength and the monochrome Game Boy
/// colours. Applies live; Cancel reverts.</summary>
public sealed class DisplayDialog : Form
{
    readonly DisplayOptions _o;
    readonly Action<DisplayOptions> _apply;
    readonly ComboBox _aspect = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _filter = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox _gbPalette = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CheckBox _integer = new() { Text = "Integer scaling (largest whole multiple, black bars)", AutoSize = true };
    readonly NumericUpDown _top = Crop(), _bottom = Crop(), _left = Crop(), _right = Crop();
    readonly TrackBar _scan = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 220 };
    readonly Label _scanLabel = new() { AutoSize = true };
    bool _loading = true;

    static NumericUpDown Crop() => new() { Minimum = 0, Maximum = DisplayOptions.MaxCrop, Width = 60 };

    public DisplayDialog(DisplayOptions start, Action<DisplayOptions> apply)
    {
        _o = start.Clone();
        _apply = apply;
        Text = "Display settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(10);

        _aspect.Items.AddRange(new object[] { "Square pixels (1:1)", "NTSC pixel aspect (8:7)", "4:3 stretch" });
        _filter.Items.AddRange(new object[] { "Nearest (sharp)", "Smooth (bilinear)", "Scanlines", "CRT (scanlines + bloom + aperture grille)", "NTSC composite (artifacts / dot crawl)", "Sharp bilinear (clean, even pixels)" });
        _gbPalette.Items.AddRange(new object[] { "Greyscale", "Classic green (the original screen)" });
        _aspect.Width = _filter.Width = _gbPalette.Width = 280;

        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        void Row(string label, Control c) { t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) }); t.Controls.Add(c); }
        Row("Aspect ratio", _aspect);
        Row("Filter", _filter);
        t.Controls.Add(new Label()); t.Controls.Add(_integer);
        var crop = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        foreach (var (n, c) in new[] { ("Top", _top), ("Bottom", _bottom), ("Left", _left), ("Right", _right) })
        {
            crop.Controls.Add(new Label { Text = n, AutoSize = true, Margin = new Padding(0, 6, 2, 0) });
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
        var scan = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        scan.Controls.Add(_scan); scan.Controls.Add(_scanLabel);
        Row("Scanline darkness", scan);
        Row("Game Boy colours", _gbPalette);

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
        buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
        t.Controls.Add(new Label()); t.Controls.Add(buttons);
        Controls.Add(t);
        AcceptButton = ok; CancelButton = cancel;

        _aspect.SelectedIndex = (int)_o.Aspect;
        _filter.SelectedIndex = (int)_o.Filter;
        _integer.Checked = _o.IntegerScaling;
        _top.Value = _o.CropTop; _bottom.Value = _o.CropBottom; _left.Value = _o.CropLeft; _right.Value = _o.CropRight;
        _scan.Value = _o.ScanlineStrength;
        _gbPalette.SelectedIndex = (int)_o.GameBoyPalette;
        _loading = false;
        UpdateLabel();

        _aspect.SelectedIndexChanged += (_, _) => Changed();
        _filter.SelectedIndexChanged += (_, _) => Changed();
        _integer.CheckedChanged += (_, _) => Changed();
        foreach (var c in new[] { _top, _bottom, _left, _right }) c.ValueChanged += (_, _) => Changed();
        _scan.ValueChanged += (_, _) => Changed();
        _gbPalette.SelectedIndexChanged += (_, _) => Changed();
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

    void UpdateLabel() => _scanLabel.Text = _scan.Value + "%";

    void Changed()
    {
        if (_loading) return;
        _o.Aspect = (AspectMode)Math.Max(0, _aspect.SelectedIndex);
        _o.Filter = (FilterMode)Math.Max(0, _filter.SelectedIndex);
        _o.IntegerScaling = _integer.Checked;
        _o.CropTop = (int)_top.Value; _o.CropBottom = (int)_bottom.Value; _o.CropLeft = (int)_left.Value; _o.CropRight = (int)_right.Value;
        _o.ScanlineStrength = _scan.Value;
        _o.GameBoyPalette = (GameBoyPalette)Math.Max(0, _gbPalette.SelectedIndex);
        UpdateLabel();
        _apply(_o.Clone().Normalize());
    }
}
