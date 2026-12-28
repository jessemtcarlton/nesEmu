using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NesCore.Systems;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>The tool and debug windows (Tools and Debug menus), one of each open at a time.</summary>
enum ToolWindow { Cheats, RamSearch, Memory, Tiles, Layers, Tas, Debugger, Cdl, Status, Audio, ChipDebugger, ChipStudio, Strict, Lua }

/// <summary>
/// Base of the tool windows that show the running console live, as the Windows app's ViewerForm: a refresh after every
/// presented frame (the emulation thread only raises a flag; the refresh runs on the UI thread from a timer, so a slow window
/// skips frames and never holds up the game), a slower one while paused, every read of the core under the emulation lock,
/// and the window closes itself when another system starts (its reads would mean nothing there).
/// </summary>
abstract class ViewerWindow : Window
{
    protected readonly EmulatorHost Host;
    readonly ConsoleSystem _system;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(15) };
    int _frame;
    long _last;

    protected ViewerWindow(EmulatorHost host, string title, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(host);
        Host = host;
        _system = host.RunningSystem;
        Title = title;
        Width = width;
        Height = height;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        host.FrameReady += OnFrame;
        _timer.Tick += (_, _) => { if (Interlocked.Exchange(ref _frame, 0) != 0 || Environment.TickCount64 - _last >= 200) SafeRefresh(); };
        Opened += (_, _) => { SafeRefresh(); _timer.Start(); };
        Closed += (_, _) => { _timer.Stop(); host.FrameReady -= OnFrame; };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }

    void OnFrame() => Volatile.Write(ref _frame, 1); // emulation thread: only the flag

    /// <summary>Refreshes that threw (a racy read of live state can; the selftest expects none).</summary>
    public int RefreshFailures { get; private set; }

    /// <summary>Refreshes now (also the selftest's way).</summary>
    public void SafeRefresh()
    {
        _last = Environment.TickCount64;
        if (Host.RunningSystem != _system) { Close(); return; }
        if (WindowState == WindowState.Minimized) return;
        try { lock (Host.EmuLock) RefreshView(); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException or InvalidOperationException) { RefreshFailures++; }
    }

    /// <summary>Reads the console and draws (under the emulation lock).</summary>
    protected abstract void RefreshView();

    // ---- small builders the windows share

    /// <summary>A button with its tip.</summary>
    protected static Button Btn(string text, string tip, Action click)
    {
        var b = new Button { Content = text, Margin = new Avalonia.Thickness(0, 0, 6, 0) };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>A label for the control after it.</summary>
    protected static TextBlock Lbl(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Avalonia.Thickness(8, 0, 4, 0) };

    /// <summary>A row of controls.</summary>
    protected static StackPanel Row(params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Avalonia.Thickness(6, 4), Spacing = 2 };
        foreach (var c in items) p.Children.Add(c);
        return p;
    }

    /// <summary>A box with its tip.</summary>
    protected static TextBox Box(double width, string tip, string? hint = null)
    {
        var t = new TextBox { Width = width, Watermark = hint };
        ToolTip.SetTip(t, tip);
        return t;
    }

    /// <summary>A tick box with its tip.</summary>
    protected static CheckBox Tick(string text, string tip)
    {
        var c = new CheckBox { Content = text, Margin = new Avalonia.Thickness(6, 0) };
        ToolTip.SetTip(c, tip);
        return c;
    }

    /// <summary>A drop-down list with its tip.</summary>
    protected static ComboBox Choice(IEnumerable<string> items, string tip, double width)
    {
        var c = new ComboBox { ItemsSource = items.ToList(), SelectedIndex = 0, Width = width };
        ToolTip.SetTip(c, tip);
        return c;
    }
}
