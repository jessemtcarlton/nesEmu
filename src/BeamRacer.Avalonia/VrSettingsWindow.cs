using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Settings &gt; VR &gt; VR settings, as the Windows app's dialog and from the same rows (the shared <see cref="VrSettingsModel"/>): the
/// virtual screen's width, distance and height in metres, and the switches (head-locked, dim room, TV frame, CRT-lite). OK keeps
/// them (and a running headset session takes them at once), Cancel or Esc leaves them.
/// </summary>
sealed class VrSettingsWindow : Window
{
    readonly Settings _settings;
    readonly Action _applied;
    readonly NumericUpDown[] _numbers;
    readonly CheckBox[] _switches;

    public VrSettingsWindow(Settings settings, Action applied)
    {
        _settings = settings;
        _applied = applied;
        Title = VrSettingsModel.Title;
        SizeToContent = SizeToContent.WidthAndHeight; CanResize = false; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), RowSpacing = 6, ColumnSpacing = 12 };
        _numbers = new NumericUpDown[VrSettingsModel.Numbers.Count];
        for (int i = 0; i < _numbers.Length; i++)
        {
            var n = VrSettingsModel.Numbers[i];
            var label = new TextBlock { Text = n.Label, VerticalAlignment = VerticalAlignment.Center };
            var box = new NumericUpDown
            {
                Minimum = (decimal)n.Min, Maximum = (decimal)n.Max, Increment = 0.1m, FormatString = "0.00", MinWidth = 120,
                Value = (decimal)Math.Clamp(n.Get(settings), n.Min, n.Max), NumberFormat = CultureInfo.CurrentCulture.NumberFormat,
            };
            ToolTip.SetTip(label, n.Tip);
            ToolTip.SetTip(box, n.Tip);
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(label, i);
            Grid.SetRow(box, i);
            Grid.SetColumn(box, 1);
            grid.Children.Add(label);
            grid.Children.Add(box);
            _numbers[i] = box;
        }
        _switches = new CheckBox[VrSettingsModel.Switches.Count];
        for (int i = 0; i < _switches.Length; i++)
        {
            var c = VrSettingsModel.Switches[i];
            var box = new CheckBox { Content = c.Label, IsChecked = c.Get(settings) };
            ToolTip.SetTip(box, c.Tip);
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(box, _numbers.Length + i);
            Grid.SetColumnSpan(box, 2);
            grid.Children.Add(box);
            _switches[i] = box;
        }
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(ok, VrSettingsModel.OkTip);
        ToolTip.SetTip(cancel, VrSettingsModel.CancelTip);
        ok.Click += (_, _) => { Keep(); Close(); };
        cancel.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children = { grid, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } } },
        };
    }

    /// <summary>OK: the values into the settings (saved), then the running session follows.</summary>
    void Keep()
    {
        for (int i = 0; i < _numbers.Length; i++) VrSettingsModel.Numbers[i].Set(_settings, (double)(_numbers[i].Value ?? 0));
        for (int i = 0; i < _switches.Length; i++) VrSettingsModel.Switches[i].Set(_settings, _switches[i].IsChecked == true);
        _settings.Save();
        _applied();
    }

    /// <summary>Selftest: sets the first number and flips the first switch, then OK.</summary>
    internal void TestOk(double first, bool firstSwitch)
    {
        _numbers[0].Value = (decimal)first;
        _switches[0].IsChecked = firstSwitch;
        Keep();
        Close();
    }

    /// <summary>The controls' tips (selftest: every control has one).</summary>
    internal IEnumerable<object?> Tips => _numbers.Select(ToolTip.GetTip).Concat(_switches.Select(ToolTip.GetTip));
}
