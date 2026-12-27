using System.Diagnostics;
using System.Globalization;
using NesCore;
using NesCore.Display;
using NesCore.Video;

namespace NesEmu;

/// <summary>
/// File > Render movie to video: renders on a below-normal worker thread (EmulatorHost.RenderMovie, a console of its own, as
/// fast as the machine allows) with a progress bar, the speed and a Cancel button. The game on screen keeps its state.
/// </summary>
sealed class VideoRenderForm : Form
{
    readonly ProgressBar _bar = new() { Dock = DockStyle.Top, Height = 22, Maximum = 1000 };
    readonly Label _text = new() { Dock = DockStyle.Top, Height = 44, TextAlign = ContentAlignment.MiddleLeft };
    readonly Button _cancel = new() { Text = "Cancel", Dock = DockStyle.Bottom, Height = 32 };
    readonly CancellationTokenSource _cts = new();
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 200 };
    volatile int _done, _total;
    volatile bool _finished;
    readonly Stopwatch _sw = new();

    /// <summary>The status line when the window has closed (saved, cancelled or failed).</summary>
    public string Result { get; private set; } = "";
    /// <summary>Why the render failed or that it was cancelled; null when the file was written.</summary>
    public string? Error { get; private set; }

    public VideoRenderForm(EmulatorHost host, Movie movie, string path, string movieName, VideoOptions options, DisplayOptions display)
    {
        Text = "Render movie to video";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(460, 120);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        Padding = new Padding(10);
        _text.Text = $"{movieName}: {movie.Length} frames ({VideoTiming.Clock(movie.Seconds)}) to {Path.GetFileName(path)}";
        Tips.Of(this).SetToolTip(_cancel, "Stop rendering; the unfinished file is deleted.");
        Controls.Add(_bar);
        Controls.Add(_text);
        Controls.Add(_cancel);
        CancelButton = _cancel;
        _cancel.Click += (_, _) => { _cts.Cancel(); _cancel.Enabled = false; _cancel.Text = "Cancelling…"; };
        FormClosing += (_, e) => { if (!_finished) { e.Cancel = true; _cts.Cancel(); } }; // closes once the worker has let go of the file
        _timer.Tick += (_, _) => Tick();
        Shown += (_, _) =>
        {
            _sw.Start();
            _timer.Start();
            var t = new Thread(() => Work(host, movie, path, movieName, options, display)) { IsBackground = true, Name = "Movie render", Priority = ThreadPriority.BelowNormal };
            t.Start();
        };
        Theme.Apply(this);
        this.AutoScale96();
    }

    void Work(EmulatorHost host, Movie movie, string path, string movieName, VideoOptions options, DisplayOptions display)
    {
        string result;
        try
        {
            host.RenderMovie(movie, path, options, display, (f, n) => { _done = f; _total = n; }, _cts.Token);
            result = string.Create(CultureInfo.InvariantCulture, $"Movie rendered: {path} ({movie.Length} frames in {_sw.Elapsed.TotalSeconds:0.0} s)");
        }
        catch (OperationCanceledException) { Error = "cancelled"; result = "Movie render cancelled (the partial file was deleted)"; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
        { Error = ex.Message; result = "Movie render failed: " + ex.Message + (ex is InvalidDataException ? "" : $" ({movieName})"); }
        Result = result;
        _finished = true;
        try { BeginInvoke(Close); } catch (InvalidOperationException) { } // the window is already gone
    }

    void Tick()
    {
        int n = _total, f = _done;
        if (n <= 0) return;
        _bar.Value = (int)Math.Clamp(f * 1000L / n, 0, 1000);
        double fps = f / Math.Max(0.001, _sw.Elapsed.TotalSeconds);
        _text.Text = string.Create(CultureInfo.InvariantCulture, $"Frame {f} of {n} ({f * 100.0 / n:0}%), {fps:0} frames a second; about {VideoTiming.Clock((n - f) / Math.Max(1, fps))} left");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _cts.Dispose(); }
        base.Dispose(disposing);
    }
}
