using System.Diagnostics;
using System.Globalization;

namespace NesAndroid;

/// <summary>
/// Frame timing readout (shown under the FPS counter): how long each frame spent emulating (the game, run-ahead, rewind,
/// audio), drawing (the GL calls, or the Canvas path) and in the swap (waiting for the GPU and the display to take the
/// frame). Averages and worsts over the last two seconds, so a red slowdown mark can be traced to its cause.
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
        string _text = "";

        /// <summary>Two-line summary of the last full window, e.g. "emulate 4.1 (worst 6.3) ms ...".</summary>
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
            if (end - _windowStart < 2 * Stopwatch.Frequency) return;
            var c = CultureInfo.InvariantCulture;
            int p = Math.Max(1, _presents);
            string t = string.Format(c, "emulate {0:0.0} (worst {1:0.0}) ms, draw {2:0.0} ({3:0.0}), swap {4:0.0} ({5:0.0}); worst frame {6:0.0} ms",
                _emuSum / _frames, _emuMax, _drawSum / p, _drawMax, _swapSum / p, _swapMax, _totalMax);
            lock (_lock) _text = t;
            _windowStart = end;
            _emuSum = _emuMax = _drawSum = _drawMax = _swapSum = _swapMax = _totalMax = 0;
            _frames = _presents = 0;
        }
    }

    /// <summary>The timing readout for the FPS display.</summary>
    public string FrameTimingText => Timing.Text;
}
