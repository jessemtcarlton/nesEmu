using NesCore.Systems;

namespace NesCore.Media;

/// <summary>
/// The host's media requests on their way into the input: the Media menu and hotkeys queue commands (any thread), the emulation
/// thread puts one per frame into the frame (<see cref="Fill"/>), so the change is recorded and sent like input.
/// </summary>
public sealed class MediaQueue
{
    readonly object _lock = new();
    readonly Queue<MediaCommand> _queue = new();

    /// <summary>Queues a command (at most 16 wait; more are dropped: a user cannot click faster than frames run).</summary>
    public void Post(MediaCommand c)
    {
        if (c.IsNone) return;
        lock (_lock) if (_queue.Count < 16) _queue.Enqueue(c);
    }

    /// <summary>Drops waiting commands (a game was closed).</summary>
    public void Clear() { lock (_lock) _queue.Clear(); }

    /// <summary>Emulation thread, once per frame: the next command into the frame's media bytes (cleared when none waits).</summary>
    public void Fill(ref InputFrame frame)
    {
        MediaCommand c = default;
        lock (_lock) if (_queue.Count > 0) c = _queue.Dequeue();
        c.WriteTo(ref frame);
    }
}
