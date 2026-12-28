using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NesCore;
using NesCore.Display;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// View &gt; Display settings, as the Windows app's DisplayDialog: every row of the shared <see cref="DisplaySettingsModel"/>
/// (aspect, video signal, filter, integer scaling, rotation, tube, TV frame and glass, the handhelds' frame, shell and
/// backlight, overscan crop with its presets, the CRT and TV knobs, Game Boy colours, the input display's look). Every change
/// applies at once; Cancel (or closing the window) puts the settings back as they were.
/// </summary>
sealed class DisplaySettingsWindow : Window
{
    readonly DisplayOptions _o;
    readonly DisplayOptions _before;
    InputDisplayOptions _input;
    readonly InputDisplayOptions _inputBefore;
    readonly Action<DisplayOptions> _apply;
    readonly Action<InputDisplayOptions> _applyInput;
    readonly Dictionary<string, Control> _controls = [];
    readonly Dictionary<string, TextBlock> _values = [];
    bool _loading = true;

    public DisplaySettingsWindow(DisplayOptions start, Action<DisplayOptions> apply, InputDisplayOptions input, Action<InputDisplayOptions> applyInput)
    {
        ArgumentNullException.ThrowIfNull(start);
        _o = start.Clone();
        _before = start.Clone();
        _input = _inputBefore = input;
        _apply = apply;
        _applyInput = applyInput;
        Title = DisplaySettingsModel.Title;
        SizeToContent = SizeToContent.Width;
        Height = 720;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,340"), Margin = new Thickness(12), RowSpacing = 6, ColumnSpacing = 12 };
        int row = 0;
        void Add(string? label, Control c)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            if (label != null)
            {
                var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(l, row);
                grid.Children.Add(l);
            }
            Grid.SetRow(c, row);
            Grid.SetColumn(c, 1);
            grid.Children.Add(c);
            row++;
        }
        WrapPanel? crop = null;
        foreach (var r in DisplaySettingsModel.Rows)
        {
            int v = DisplaySettingsModel.Value(r, _o, _input);
            switch (r.Kind)
            {
                case DisplaySettingsModel.Kind.Choice:
                    var combo = new ComboBox { ItemsSource = r.Choices, SelectedIndex = Math.Clamp(v, 0, r.Choices!.Length - 1), HorizontalAlignment = HorizontalAlignment.Stretch };
                    combo.SelectionChanged += (_, _) => Changed(r, combo.SelectedIndex);
                    Tip(r, combo);
                    Add(r.Label, combo);
                    break;
                case DisplaySettingsModel.Kind.Check:
                    var check = new CheckBox { Content = r.Text, IsChecked = v != 0 };
                    check.IsCheckedChanged += (_, _) => Changed(r, check.IsChecked == true ? 1 : 0);
                    Tip(r, check);
                    Add(null, check);
                    break;
                case DisplaySettingsModel.Kind.Slider:
                    var slider = new Slider { Minimum = r.Min, Maximum = r.Max, Value = v, Width = 270, IsSnapToTickEnabled = true, TickFrequency = 1 };
                    var value = new TextBlock { Text = r.ValueText(v), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                    _values[r.Key] = value;
                    slider.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) Changed(r, (int)Math.Round(slider.Value)); };
                    Tip(r, slider);
                    var line = new StackPanel { Orientation = Orientation.Horizontal };
                    line.Children.Add(slider);
                    line.Children.Add(value);
                    _controls[r.Key] = slider;
                    Add(r.Label, line);
                    break;
                case DisplaySettingsModel.Kind.Crop:
                    if (crop == null)
                    {
                        crop = new WrapPanel { ItemWidth = 170 };
                        Add(DisplaySettingsModel.CropLabel, crop);
                        var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                        foreach (var p in DisplaySettingsModel.CropPresets)
                        {
                            var b = new Button { Content = p.Name };
                            ToolTip.SetTip(b, p.Tip);
                            var preset = p;
                            b.Click += (_, _) => SetCrop(preset.Top, preset.Bottom, preset.Left, preset.Right);
                            presets.Children.Add(b);
                        }
                        Add(null, presets);
                    }
                    var edge = new NumericUpDown { Minimum = 0, Maximum = r.Max, Value = v, Increment = 1, FormatString = "0", Width = 110 };
                    edge.ValueChanged += (_, _) => Changed(r, (int)(edge.Value ?? 0));
                    Tip(r, edge);
                    var pair = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                    pair.Children.Add(new TextBlock { Text = r.Label, Width = 56, VerticalAlignment = VerticalAlignment.Center });
                    pair.Children.Add(edge);
                    crop.Children.Add(pair);
                    _controls[r.Key] = edge;
                    continue;
            }
            if (r.Kind != DisplaySettingsModel.Kind.Slider) _controls[r.Key] = (Control)grid.Children[^1];
        }
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        ToolTip.SetTip(ok, DisplaySettingsModel.OkTip);
        ToolTip.SetTip(cancel, DisplaySettingsModel.CancelTip);
        ok.Click += (_, _) => { Accepted = true; Close(); };
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        Add(null, buttons);
        Content = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Closed += (_, _) => { if (!Accepted) { _apply(_before.Clone()); _applyInput(_inputBefore); } };
        _loading = false;
    }

    static void Tip(DisplaySettingsModel.Row r, Control c) => ToolTip.SetTip(c, r.Tip);

    /// <summary>OK was pressed (the changes stay).</summary>
    internal bool Accepted { get; private set; }

    void Changed(DisplaySettingsModel.Row r, int v)
    {
        if (_loading || v < 0) return;
        if (_values.TryGetValue(r.Key, out var label)) label.Text = r.ValueText(v);
        if (r.Input) { _input = r.SetInput!(_input, v); _applyInput(_input); return; }
        r.Set!(_o, v);
        _apply(_o.Clone().Normalize());
    }

    void SetCrop(int top, int bottom, int left, int right)
    {
        _loading = true;
        foreach (var (key, v) in new[] { ("top", top), ("bottom", bottom), ("left", left), ("right", right) })
        {
            ((NumericUpDown)_controls[key]).Value = v;
            DisplaySettingsModel.Find(key).Set!(_o, v);
        }
        _loading = false;
        _apply(_o.Clone().Normalize());
    }

    // ---- the selftest's handles
    internal Control ControlOf(string key) => _controls[key];
    internal void Accept() { Accepted = true; Close(); }
    internal string ValueTextOf(string key) => _values[key].Text ?? "";
    internal void PressCropPreset(int i) { var p = DisplaySettingsModel.CropPresets[i]; SetCrop(p.Top, p.Bottom, p.Left, p.Right); }
}
