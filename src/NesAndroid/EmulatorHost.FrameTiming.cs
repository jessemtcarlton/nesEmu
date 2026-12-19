using System.Diagnostics;
using System.Globalization;

namespace NesAndroid;

/// <summary>
/// Frame timing readout (shown under the FPS counter): how long each frame spent emulating (the game, run-ahead, rewind,
/// audio), drawing (the GL calls, or the Canvas path) and in the swap (waiting for the GPU and the display to take the
/// frame). Averages and worsts over the last two seconds, so a red slowdown mark can be traced to its cause. Further lines
/// give the garbage collections with their total pause, in the window and since the app started (a pause can fall in the vsync
/// wait, which no frame time covers), the emulation thread's allocations per frame (rewind's history counts while it fills, but
/// lives on the pinned heap, which ordinary collections skip); then the mark's causes since the game started
/// (EmulatorHost.Slowdown.cs).
/// </summary>
public sealed partial class EmulatorHost
{
    long _swapStart, _swapEnd;

    /// <summary>The emulation thread's frame times.</summary>
    internal readonly FrameTimes Timing = new();

    internal sealed class FrameTimes
    {
        readonly object _lock = new();
        long _windowStart = Stopwatch.GetTimestamp();
        double _emuSum, _emuMax, _drawSum, _drawMax, _swapSum, _swapMax, _totalMax;
        int _frames, _presents;
        long _allocStart = -1, _pauseStart, _gcStart, _gcFirst, _pauseFirst;
        string _text = "";

        /// <summary>Two-line summary of the last full window, e.g. "ms avg/worst: emulate 4.1/6.3, ...".</summary>
        public string Text { get { lock (_lock) return _text; } }

        /// <summary>One frame: <paramref name="emuTicks"/> spent emulating; presented or not; the Present call ran from
        /// <paramref name="presentStart"/> to <paramref name="end"/>, its swap (GL only, else 0) from swapStart to swapEnd.</summary>
        public void Add(long emuTicks, bool presented, long presentStart, long swapStart, long swapEnd, long end)
        {
            double f = 1000.0 / Stopwatch.Frequency;
            double emu = emuTicks * f, draw = 0, swap = 0;
            if (presented)
            {
                if (swapStart > 0) { draw = (swapStart - presentStart) * f; swap = (swapEnd - swapStart) * f; }
                else draw = (end - presentStart) * f;
            }
            _frames++;
            _emuSum += emu; _emuMax = Math.Max(_emuMax, emu);
            if (presented)
            {
                _presents++;
                _drawSum += draw; _drawMax = Math.Max(_drawMax, draw);
                _swapSum += swap; _swapMax = Math.Max(_swapMax, swap);
            }
            _totalMax = Math.Max(_totalMax, emu + draw + swap);
            if (_allocStart < 0)
            {
                _allocStart = GC.GetAllocatedBytesForCurrentThread();
                _pauseFirst = _pauseStart = GC.GetTotalPauseDuration().Ticks;
                _gcFirst = _gcStart = GcCount();
            }
            if (end - _windowStart < 2 * Stopwatch.Frequency) return;
            var c = CultureInfo.InvariantCulture;
            long alloc = GC.GetAllocatedBytesForCurrentThread(), pause = GC.GetTotalPauseDuration().Ticks, gcs = GcCount();
            int p = Math.Max(1, _presents);
            string t = string.Format(c, "ms avg/worst: emulate {0:0.0}/{1:0.0}, draw {2:0.0}/{3:0.0}, swap {4:0.0}/{5:0.0}, frame {6:0.0}",
                _emuSum / _frames, _emuMax, _drawSum / p, _drawMax, _swapSum / p, _swapMax, _totalMax)
                + string.Format(c, "\nGC {0}x ({1:0.0} ms), since start {2}x ({3:0} ms); {4:0.0} KB/frame allocated",
                    gcs - _gcStart, TimeSpan.FromTicks(pause - _pauseStart).TotalMilliseconds,
                    gcs - _gcFirst, TimeSpan.FromTicks(pause - _pauseFirst).TotalMilliseconds, (alloc - _allocStart) / 1024.0 / _frames);
            _allocStart = alloc; _pauseStart = pause; _gcStart = gcs;
            lock (_lock) _text = t;
            _windowStart = end;
            _emuSum = _emuMax = _drawSum = _drawMax = _swapSum = _swapMax = _totalMax = 0;
            _frames = _presents = 0;
        }

        static long GcCount() => GC.CollectionCount(0); // gen 0 counts every collection (gen 1 and 2 include it)
    }

    /// <summary>The timing readout for the FPS display: the window's times, then the red mark's causes so far.</summary>
    public string FrameTimingText => Timing.Text + "\nred mark: " + Slowdown.Summary;
}
