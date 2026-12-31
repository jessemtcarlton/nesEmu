namespace Ps1Core;

/// <summary>
/// Helper threads that draw the rows of one large primitive into the enhanced VRAM beside the emulation thread (Gpu.Hd.cs, at a
/// higher internal resolution): row y goes to band (y - first row) mod (helpers + 1), the calling thread drawing band 0, and
/// <see cref="Run"/> returns when every band is done, so the primitives are still drawn one after another in the console's
/// order. The pixels of a primitive do not depend on each other, so the picture is the same however the rows are shared.
/// One set of helpers serves every machine in the process (a quarter of the processors, at most 3, none on a machine with fewer
/// than 4); a second machine drawing at the same moment draws on its own thread. Only the picture uses them: the console's
/// VRAM, its state and its timing never wait for them.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "one shared set of helpers that lives as long as the process (Shared); its threads are background threads and never end")]
sealed class HdBands
{
    internal static readonly HdBands Shared = new();

    readonly int _helpers = Math.Clamp(Environment.ProcessorCount / 4, 0, 3);
    readonly object _gate = new();
    readonly SemaphoreSlim _go = new(0);
    readonly ManualResetEventSlim _done = new(false);
    Action<int, int>? _job;
    int _nextBand, _left;
    Exception? _error;
    bool _started;

    /// <summary>Runs <paramref name="job"/>(band, bands) for every band; false (nothing run) without helpers or while another
    /// machine's primitive has them.</summary>
    internal bool Run(Action<int, int> job)
    {
        if (_helpers == 0 || !Monitor.TryEnter(_gate)) return false;
        try
        {
            if (!_started) Start();
            _job = job;
            _nextBand = 0;
            _left = _helpers;
            _error = null;
            _done.Reset();
            _go.Release(_helpers);
            job(0, _helpers + 1);
            _done.Wait();
            _job = null;
            if (_error is { } e) throw new InvalidOperationException("Drawing the enhanced picture failed on a helper thread.", e);
        }
        finally
        {
            Monitor.Exit(_gate);
        }
        return true;
    }

    void Start()
    {
        _started = true;
        for (int i = 0; i < _helpers; i++) new Thread(Loop) { IsBackground = true, Name = "PlayStation enhanced picture" }.Start();
    }

    void Loop()
    {
        while (true)
        {
            _go.Wait();
            int band = Interlocked.Increment(ref _nextBand);
            try
            {
                _job!(band, _helpers + 1);
            }
            catch (Exception e)
            {
                _error = e;
            }
            if (Interlocked.Decrement(ref _left) == 0) _done.Set();
        }
    }
}
