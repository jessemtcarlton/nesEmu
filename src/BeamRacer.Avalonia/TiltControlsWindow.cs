using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Emulation &gt; Game Boy &gt; Tilt controls, as the Windows app's dialog: four keys, the mouse key, the stick, how strong a
/// full tilt is and how far the mouse moves for one. Click a binding, then press a key (Esc cancels, Delete clears; the mouse
/// key also takes the right, middle and side buttons). OK hands the choices to <see cref="GbSensorsModel.SetTilt"/>.
/// </summary>
sealed class TiltControlsWindow : Window
{
    readonly Bind[] _binds;
    readonly Button[] _buttons;
    readonly ComboBox _stick = new() { ItemsSource = GbSensorsModel.StickChoices, HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly NumericUpDown _maxG = new() { Minimum = 0.1m, Maximum = 2m, Increment = 0.1m, FormatString = "0.0" };
    readonly NumericUpDown _pixels = new() { Minimum = 20, Maximum = 2000, Increment = 10, FormatString = "0" };
    int _waiting = -1;
    readonly GbSensorsModel _model;

    public TiltControlsWindow(GbSensorsModel model, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(settings);
        Title = GbSensorsModel.TiltTitle;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        _binds = model.TiltBinds();
        _buttons = new Button[_binds.Length];
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("190,250"), Margin = new Thickness(12), RowSpacing = 6, ColumnSpacing = 10 };
        int row = 0;
        void Add(string label, Control c)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(l, row);
            Grid.SetRow(c, row);
            Grid.SetColumn(c, 1);
            grid.Children.Add(l);
            grid.Children.Add(c);
            row++;
        }
        for (int i = 0; i < _binds.Length; i++)
        {
            int r = i;
            var b = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            ToolTip.SetTip(b, GbSensorsModel.TiltTipFor(r));
            b.Click += (_, _) => Wait(r);
            b.AddHandler(PointerPressedEvent, (_, e) => MouseButton(r, e.GetCurrentPoint(b).Properties), Avalonia.Interactivity.RoutingStrategies.Tunnel);
            _buttons[r] = b;
            Show(r);
            Add(GbSensorsModel.TiltRows[r], b);
        }
        var s = settings.GameBoySensors;
        _stick.SelectedIndex = model.StickIndex;
        _maxG.Value = (decimal)Math.Clamp(s.TiltMaxG, 0.1, 2.0);
        _pixels.Value = Math.Clamp(s.TiltMousePixels, 20, 2000);
        ToolTip.SetTip(_stick, GbSensorsModel.StickTip);
        ToolTip.SetTip(_maxG, GbSensorsModel.MaxGTip);
        ToolTip.SetTip(_pixels, GbSensorsModel.PixelsTip);
        Add(GbSensorsModel.StickLabel, _stick);
        Add(GbSensorsModel.MaxGLabel, _maxG);
        Add(GbSensorsModel.PixelsLabel, _pixels);
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 90 };
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        ToolTip.SetTip(ok, GbSensorsModel.TiltOkTip);
        ToolTip.SetTip(cancel, GbSensorsModel.TiltCancelTip);
        _model = model;
        ok.Click += (_, _) => TestOk();
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Grid.SetRow(buttons, row);
        Grid.SetColumnSpan(buttons, 2);
        grid.Children.Add(buttons);
        Content = grid;
        AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>OK was pressed.</summary>
    internal bool Accepted { get; private set; }

    void Show(int r)
    {
        _buttons[r].Content = GbSensorsModel.BindText(_binds[r]);
        _buttons[r].Foreground = new SolidColorBrush(Color.FromUInt32(_binds[r].IsNone ? Brand.Dim : Brand.Ink));
    }

    void Wait(int r)
    {
        if (_waiting >= 0) Show(_waiting);
        _waiting = r;
        _buttons[r].Content = GbSensorsModel.TiltWaitTextFor(r);
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (_waiting < 0) { if (e.Key == Key.Escape) { Close(); e.Handled = true; } return; }
        e.Handled = true;
        Press(e.Key, AvaloniaKeys.ToVk(e.Key, e.PhysicalKey));
    }

    /// <summary>A key for the waiting row: Esc cancels (the binding stays), Delete clears, any other key binds.</summary>
    internal void Press(Key key, int vk)
    {
        if (_waiting < 0) return;
        int r = _waiting;
        _waiting = -1;
        if (key == Key.Delete) _binds[r] = default;
        else if (key != Key.Escape && NesEmu.Bind.Key(vk) is { IsNone: false } b) _binds[r] = b;
        Show(r);
    }

    void MouseButton(int r, PointerPointProperties p)
    {
        if (_waiting != r || r != 4 || p.IsLeftButtonPressed) return;
        int vk = p.IsRightButtonPressed ? Vk.RButton : p.IsMiddleButtonPressed ? Vk.MButton : p.IsXButton1Pressed ? Vk.XButton1 : Vk.XButton2;
        _binds[r] = NesEmu.Bind.Key(vk);
        _waiting = -1;
        Show(r);
    }

    /// <summary>OK: the choices go to the settings and the host.</summary>
    internal void TestOk()
    {
        _model.SetTilt(_binds, _stick.SelectedIndex, (double)(_maxG.Value ?? 1m), (int)(_pixels.Value ?? 200));
        Accepted = true;
        Close();
    }

    // ---- the selftest's handles
    internal void TestWait(int r) => Wait(r);
    internal string TestText(int r) => _buttons[r].Content as string ?? "";
    internal ComboBox Stick => _stick;
    internal NumericUpDown MaxG => _maxG;
}
