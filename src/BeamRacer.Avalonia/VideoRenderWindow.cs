using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using NesCore;
using NesCore.Display;
using NesCore.Video;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// File &gt; Render movie to video: renders on a below-normal worker thread (EmulatorHost.RenderMovie, a console of its own, as
/// fast as the machine allows) with a progress bar, the speed and a Cancel button, as the Windows app's VideoRenderForm. The game
/// on screen keeps its state. Closes itself when the file is written, cancelled or failed; <see cref="Result"/> says which.
/// </summary>
sealed class VideoRenderWindow : Window
{
    readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 1000, Height = 18 };
    readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap };
    readonly Button _cancel = new() { Content = "Cancel", IsCancel = true, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
    readonly CancellationTokenSource _cts = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly Stopwatch _sw = new();
    volatile int _done, _total;
    bool _finished;

    /// <summary>The status line when the window has closed (written, cancelled or failed).</summary>
    public string Result { get; private set; } = "";
    /// <summary>Why the render failed or that it was cancelled; null when the file was written.</summary>
    public string? Error { get; private set; }

    public VideoRenderWindow(EmulatorHost host, Movie movie, string path, string movieName, VideoOptions options, DisplayOptions display)
    {
        Title = "Render movie to video";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        _text.Text = EmulatorHost.RenderHeadText(movieName, movie, path);
        ToolTip.SetTip(_cancel, EmulatorHost.RenderCancelTip);
        ToolTip.SetTip(_bar, "How much of the movie is rendered.");
        var stack = new StackPanel { Margin = new Thickness(12), Spacing = 10 };
        stack.Children.Add(_bar);
        stack.Children.Add(_text);
        stack.Children.Add(_cancel);
        Content = stack;
        _cancel.Click += (_, _) => { _cts.Cancel(); _cancel.IsEnabled = false; _cancel.Content = "Cancelling…"; };
        Closing += (_, e) => { if (!_finished) { e.Cancel = true; _cts.Cancel(); } }; // closes once the worker has let go of the file
        Closed += (_, _) => { _timer.Stop(); _cts.Dispose(); };
        _timer.Tick += (_, _) => Tick();
        Opened += (_, _) =>
        {
            _sw.Start();
            _timer.Start();
            new Thread(() => Work(host, movie, path, movieName, options, display)) { IsBackground = true, Name = "Movie render", Priority = ThreadPriority.BelowNormal }.Start();
        };
    }

    void Work(EmulatorHost host, Movie movie, string path, string movieName, VideoOptions options, DisplayOptions display)
    {
        Exception? error = null;
        try { host.RenderMovie(movie, path, options, display, (f, n) => { _done = f; _total = n; }, _cts.Token); }
        catch (Exception e) when (EmulatorHost.IsRenderError(e)) { error = e; }
        string result = EmulatorHost.RenderResultText(error, path, movieName, movie.Length, _sw.Elapsed.TotalSeconds);
        Dispatcher.UIThread.Post(() =>
        {
            Error = error == null ? null : error is OperationCanceledException ? "cancelled" : error.Message;
            Result = result;
            _finished = true;
            Close();
        });
    }

    void Tick()
    {
        int n = _total, f = _done;
        if (n <= 0) return;
        _bar.Value = Math.Clamp(f * 1000L / n, 0, 1000);
        _text.Text = EmulatorHost.RenderProgressText(f, n, _sw.Elapsed.TotalSeconds);
    }
}
