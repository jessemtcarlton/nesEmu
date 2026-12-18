using System.Diagnostics;
using Android.Media;

namespace NesAndroid;

// Low-latency audio: native output rate (no mixer resampling, FAST track eligible), AudioTrack PerformanceMode.LowLatency
// (EnsureAudio) and an Oboe-style latency tuner: start with a small fill target and raise it whenever the track reports
// underruns during continuous playback.
public sealed partial class EmulatorHost
{
    int _burst = 256, _maxTarget;
    long _lastWriteTs;
    int _underrunBase, _tuneCount;

    /// <summary>Current audio configuration (rate, hardware burst, fill target / latency), for diagnostics.</summary>
    public string AudioInfo { get; private set; } = "";

    /// <summary>The device's native output sample rate and frames per hardware burst (AudioManager properties).</summary>
    static (int rate, int burst) NativeAudioConfig()
    {
        int rate = 0, burst = 0;
        try
        {
            var am = Android.App.Application.Context.GetSystemService(Android.Content.Context.AudioService) as AudioManager;
            _ = int.TryParse(am?.GetProperty(AudioManager.PropertyOutputSampleRate), out rate); // 0 when missing: default below
            _ = int.TryParse(am?.GetProperty(AudioManager.PropertyOutputFramesPerBuffer), out burst);
        }
        catch { }
        return (rate is >= 22050 and <= 96000 ? rate : 48000, burst is >= 16 and <= 4096 ? burst : 256);
    }

    /// <summary>After each (continuous) write: every ~0.25 s compare the track's underrun counter; on new underruns grow the
    /// fill target by one burst (>= 4 ms), up to 100 ms. The emulation loop's pacing then holds the queue at the new level.</summary>
    void TuneLatency()
    {
        var t = _track;
        if (t == null) return;
        long now = Stopwatch.GetTimestamp();
        bool continuous = _lastWriteTs != 0 && now - _lastWriteTs < Stopwatch.Frequency / 20;
        _lastWriteTs = now;
        try
        {
            if (!continuous) { _underrunBase = t.UnderrunCount; _tuneCount = 0; return; }
            if (++_tuneCount < 15) return;
            _tuneCount = 0;
            int u = t.UnderrunCount;
            Slowdown.AudioGap(u - _underrunBase, now); // an audible gap lights the slowdown indicator too (EmulatorHost.Slowdown.cs)
            if (u > _underrunBase && _targetSamples < _maxTarget)
            {
                _targetSamples = Math.Min(_maxTarget, _targetSamples + Math.Max(_burst, Nes.Apu.SampleRate / 250));
                LogAudioConfig("underrun x" + (u - _underrunBase));
            }
            _underrunBase = u;
        }
        catch { }
    }

    void LogAudioConfig(string why)
    {
        int sr = Nes.Apu.SampleRate;
        int cap = 0;
        try { cap = _track?.BufferSizeInFrames ?? 0; } catch { }
        AudioInfo = $"{sr} Hz, burst {_burst}, target {_targetSamples} frames = {_targetSamples * 1000.0 / sr:F1} ms (avg queue ~{(_targetSamples - sr / 120) * 1000.0 / sr:F1} ms), track buffer {cap}";
        Android.Util.Log.Info("BeamRacer", "audio " + why + ": " + AudioInfo);
    }
}
