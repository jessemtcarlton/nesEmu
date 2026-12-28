namespace NesEmu;

/// <summary>
/// The chip studio's and the chip loop's own sound output (both desktop apps; the device is the app's own, a WASAPI or an SDL
/// output): a thread that asks for 44 100 Hz stereo blocks and plays them at the
/// device's rate (linear resampling), keeping about the host's usual queue. The render callback runs on that thread: callers lock
/// what it reads.
/// </summary>
public sealed class StudioAudio : IDisposable
{
    const int Block = 512;
    readonly IHostAudio _out;
    readonly Action<float[]> _render;
    readonly Thread _thread;
    volatile bool _stop;
    readonly float[] _in = new float[Block * 2];
    float[] _outBuf = new float[Block * 4];
    double _phase;
    float _lastL, _lastR;

    /// <summary>Starts playing what <paramref name="render"/> writes (a block of interleaved stereo at 44 100 Hz each call) on the
    /// output <paramref name="open"/> makes for a rate.</summary>
    public StudioAudio(Func<int, IHostAudio> open, Action<float[]> render)
    {
        ArgumentNullException.ThrowIfNull(open);
        _render = render;
        _out = open(MusicCore.Studio.SoundChip.Rate);
        _thread = new Thread(Run) { IsBackground = true, Name = "Chip studio audio", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    void Run()
    {
        double step = MusicCore.Studio.SoundChip.Rate / (double)_out.SampleRate;
        while (!_stop)
        {
            if (_out.QueuedSamples >= _out.TargetSamples) { _out.Pump(); Thread.Sleep(2); continue; }
            try { _render(_in); }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or IndexOutOfRangeException) { Array.Clear(_in); }
            int need = (int)Math.Ceiling(Block / step) + 2;
            if (_outBuf.Length < need * 2) _outBuf = new float[need * 2];
            int n = 0;
            // linear interpolation from the last sample of the previous block
            while (_phase < Block)
            {
                int i = (int)_phase;
                float f = (float)(_phase - i);
                float l0 = i == 0 ? _lastL : _in[2 * (i - 1)], r0 = i == 0 ? _lastR : _in[2 * (i - 1) + 1];
                float l1 = _in[2 * i], r1 = _in[2 * i + 1];
                _outBuf[2 * n] = l0 + (l1 - l0) * f;
                _outBuf[2 * n + 1] = r0 + (r1 - r0) * f;
                n++;
                _phase += step;
            }
            _phase -= Block;
            _lastL = _in[2 * Block - 2]; _lastR = _in[2 * Block - 1];
            _out.Enqueue(_outBuf, n, 2);
            _out.Pump();
        }
    }

    /// <summary>Stops the thread and closes the output.</summary>
    public void Dispose()
    {
        _stop = true;
        _thread.Join(1000);
        _out.Dispose();
    }
}
