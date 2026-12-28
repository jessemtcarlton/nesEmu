using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NesCore;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Input &gt; Datach barcode, as the Windows app's BarcodeForm: type a 13- or 8-digit barcode number (or pick one swiped before,
/// or make one up) and swipe it through the Datach reader (EmulatorHost.SwipeBarcode). Modeless: the game keeps running.
/// </summary>
sealed class BarcodeWindow : Window
{
    readonly TextBox _code = new() { MinWidth = 220, MaxLength = 20, Watermark = "13 or 8 digits" };
    readonly ListBox _recent = new() { MaxHeight = 160 };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 340 };
    readonly AppSession _session;
    readonly Random _rng = new();

    public BarcodeWindow(AppSession session)
    {
        _session = session;
        Title = "Datach barcode";
        SizeToContent = SizeToContent.WidthAndHeight; CanResize = false; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        var swipe = new Button { Content = "Swipe", IsDefault = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        var random = new Button { Content = "Made-up number", HorizontalContentAlignment = HorizontalAlignment.Center };
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(_code, "The number printed under the bars: 13 or 8 digits (12 or 7 get their check digit).");
        ToolTip.SetTip(_recent, "Numbers swiped before: pick one to swipe it again.");
        ToolTip.SetTip(swipe, "Pass the barcode through the reader, as the game asks for it.");
        ToolTip.SetTip(random, "A made-up 13-digit number, for games that take any barcode.");
        ToolTip.SetTip(close, "Close this window.");
        swipe.Click += (_, _) => Swipe();
        random.Click += (_, _) => { _code.Text = DatachSwipe.Random(_rng); _code.Focus(); };
        close.Click += (_, _) => Close();
        _recent.SelectionChanged += (_, _) => { if (_recent.SelectedItem is string s) _code.Text = s; };
        Fill();
        Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Barcode number" },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _code, swipe } },
                new TextBlock { Text = "Swiped before", Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)) },
                _recent,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { random, close } },
                _status,
            },
        };
        Opened += (_, _) => _code.Focus();
    }

    void Fill()
    {
        _recent.ItemsSource = _session.Settings.RecentBarcodes.ToList();
        if (string.IsNullOrEmpty(_code.Text) && _session.Settings.RecentBarcodes.Count > 0) _code.Text = _session.Settings.RecentBarcodes[0];
    }

    void Swipe()
    {
        string msg = _session.Host.SwipeBarcode(_code.Text, _session.Settings, out bool ok);
        _status.Foreground = new SolidColorBrush(Color.FromUInt32(ok ? Brand.Ink : Brand.Amber));
        _status.Text = msg;
        if (!ok) return;
        _session.Settings.Save();
        string code = _session.Settings.RecentBarcodes[0];
        Fill();
        _code.Text = code;
    }

    /// <summary>Selftest: types a number and swipes it; the status text.</summary>
    internal string TestSwipe(string code) { _code.Text = code; Swipe(); return _status.Text ?? ""; }
}
