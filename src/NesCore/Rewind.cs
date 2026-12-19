using NesCore.Systems;

namespace NesCore;

/// <summary>
/// Rewind support for any <see cref="IConsoleCore"/>: a ring buffer of raw (uncompressed, framebuffer-less) snapshots taken every
/// <see cref="Interval"/> frames, with each frame's live controller buttons so a rewound frame re-renders as it was shown. Capture costs ~0.05 ms (desktop); a snapshot is ~15 KB for a typical cart, so 30 s at every frame is ~27 MB.
/// Not thread-safe: call from the emulation thread (or under the host's emulation lock).
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "owns only a MemoryStream, which holds no OS resource")]
public sealed class RewindBuffer
{
    /// <summary>Capture every Nth frame (1 = every frame, gives real-time reverse playback).</summary>
    public int Interval { get; }
    /// <summary>Requested history length in seconds (at 60 fps).</summary>
    public int Seconds { get; }
    public long MemoryBudget { get; }

    byte[]?[] _slots = Array.Empty<byte[]>();
    int[] _lens = Array.Empty<int>();
    uint[] _pads = Array.Empty<uint>(); // controller buttons (per port) used during the frame that ended at each snapshot
    int _ports;
    int _capacity;       // max snapshots (known after first capture)
    int _head;           // index of the oldest snapshot
    int _count;
    int _frameCounter;
    readonly MemoryStream _tmp = new();
    long _bytes;

    public RewindBuffer(int seconds = 30, int interval = 1, long memoryBudgetBytes = 64L * 1024 * 1024)
    {
        Seconds = Math.Max(1, seconds);
        Interval = Math.Max(1, interval);
        MemoryBudget = memoryBudgetBytes;
    }

    /// <summary>Number of snapshots currently held.</summary>
    public int Count => _count;
    /// <summary>Approximate seconds of history available (at 60 fps).</summary>
    public double SecondsAvailable => _count * Interval / 60.0;
    /// <summary>Bytes currently allocated for snapshots.</summary>
    public long MemoryUsed => _bytes;

    /// <summary>Drops all history (call when a ROM is loaded/reset or a save state is loaded). Memory is released.</summary>
    public void Clear()
    {
        _head = 0; _count = 0; _frameCounter = 0; _capacity = 0; _bytes = 0;
        _slots = Array.Empty<byte[]>(); _lens = Array.Empty<int>(); _pads = Array.Empty<uint>(); _ports = 0;
    }

    /// <summary>Call once after every emulated frame (between frames); takes a snapshot every Interval frames.</summary>
    public void Capture(IConsoleCore nes)
    {
        ArgumentNullException.ThrowIfNull(nes);
        if (++_frameCounter < Interval) return;
        _frameCounter = 0;
        nes.SaveStateRaw(_tmp);
        int len = (int)_tmp.Length;
        if (_capacity == 0)
        {
            long per = Math.Max(1, len);
            _capacity = (int)Math.Clamp(Math.Min((long)Seconds * 60 / Interval, MemoryBudget / per), 2, int.MaxValue);
            _slots = new byte[_capacity][];
            _lens = new int[_capacity];
            _ports = nes.Input.Ports.Count;
            _pads = new uint[_capacity * _ports];
            _head = _count = 0;
        }
        int idx;
        if (_count < _capacity) idx = (_head + _count++) % _capacity;
        else { idx = _head; _head = (_head + 1) % _capacity; }
        var slot = _slots[idx];
        if (slot == null || slot.Length < len)
        {
            int size = len + len / 8;
            _bytes += size - (slot?.Length ?? 0);
            // on the pinned heap: the snapshots live for the whole history, and as ordinary arrays (one per frame for the first
            // 30 s) each would be copied from the young generation to the old by the collector; its pauses showed on phones
            slot = _slots[idx] = GC.AllocateUninitializedArray<byte>(size, pinned: true);
        }
        Buffer.BlockCopy(_tmp.GetBuffer(), 0, slot, 0, len);
        _lens[idx] = len;
        for (int p = 0; p < _ports; p++) _pads[idx * _ports + p] = nes.GetPortButtons(p);
    }

    /// <summary>
    /// Steps back one snapshot: drops the newest snapshot, restores the one before it and renders it (runs one frame,
    /// then restores again so the emulation state equals the buffer top). Returns false if there is nothing older to go
    /// back to. Afterwards the frame buffer holds a picture to show. The audio buffer is cleared, or with
    /// <paramref name="keepAudio"/> holds the sound of the re-rendered frame: played reversed, one frame per step, that is the
    /// game's sound running backwards (the hosts' rewind sound).
    /// </summary>
    public bool StepBack(IConsoleCore nes, bool keepAudio = false)
    {
        ArgumentNullException.ThrowIfNull(nes);
        if (_count < 2) return false;
        _count--;  // discard newest (== present)
        int padsAt = (_head + _count) % _capacity * _ports; // input of the frame between the restored snapshot and the dropped one
        int idx = (_head + _count - 1) % _capacity;
        var mem = new ReadOnlyMemory<byte>(_slots[idx]!, 0, _lens[idx]);
        nes.LoadStateRaw(mem);
        // Re-render (snapshots do not contain the frame buffer) with the input that frame originally had, so the
        // picture matches what was shown when it was first played.
        for (int p = 0; p < _ports; p++) nes.SetPortButtons(p, _pads[padsAt + p]);
        nes.RunFrame();
        nes.LoadStateRaw(mem, keepAudio);
        _frameCounter = 0;
        return true;
    }

    /// <summary>Goes back about <paramref name="seconds"/> seconds at once (Mesen's emu.rewind): drops the newer snapshots and
    /// restores the one that far back (or the oldest), rendering it like <see cref="StepBack"/>. False when there is no history.</summary>
    public bool RewindSeconds(IConsoleCore nes, double seconds)
    {
        ArgumentNullException.ThrowIfNull(nes);
        if (_count < 2) return false;
        int snaps = Math.Max(1, (int)Math.Round(seconds * nes.FrameRate / Interval));
        int drop = Math.Min(snaps - 1, _count - 2);
        _count -= drop;
        return StepBack(nes);
    }
}
