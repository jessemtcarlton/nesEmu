using NesCore.Systems;

namespace NesCore;

/// <summary>
/// Types text on an emulated keyboard (pasting, the symbolic keyboard mapping, scripts): each character becomes the keys that
/// type it (<see cref="InputKeyboard.Plan"/>), held for a few frames, then released for a few, with a longer pause after a line
/// so the machine can take it in (<see cref="InputKeyboard.TypeHoldFrames"/>...). The keys go into the frame like keys the user
/// holds, so movies record them and netplay sends them. Characters the keyboard cannot type are skipped.
/// <see cref="Type"/> and <see cref="Cancel"/> may be called from any thread; <see cref="Step"/> runs on the emulation thread.
/// </summary>
public sealed class KeyboardTyper
{
    /// <summary>The most characters waiting at once (a larger paste is cut there).</summary>
    public const int MaxQueued = 65536;

    readonly object _lock = new();
    readonly Queue<char> _queue = new();
    readonly int[] _bits = new int[2];
    int _keys, _hold, _gap;

    /// <summary>Characters still to type (including the one being typed).</summary>
    public int Pending { get { lock (_lock) return _queue.Count + (_keys > 0 || _gap > 0 ? 1 : 0); } }

    /// <summary>Text is being typed.</summary>
    public bool Busy => Pending > 0;

    /// <summary>Adds text to type after what is queued. Returns how many characters were queued (fewer than the text's length when
    /// the queue is full).</summary>
    public int Type(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        lock (_lock)
        {
            int n = 0;
            for (int i = 0; i < text.Length && _queue.Count < MaxQueued; i++)
            {
                char c = text[i];
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') continue; // CR LF is one line
                _queue.Enqueue(c); n++;
            }
            return n;
        }
    }

    /// <summary>Stops typing: drops the queue and releases the keys at the next frame.</summary>
    public void Cancel()
    {
        lock (_lock) { _queue.Clear(); _keys = 0; _hold = 0; _gap = 0; }
    }

    /// <summary>Emulation thread, once per frame: presses the keys of the character being typed in <paramref name="frame"/> (added to
    /// what is there) and moves on.</summary>
    public void Step(InputKeyboard keyboard, ref InputFrame frame)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        lock (_lock)
        {
            if (_keys == 0 && _gap > 0) { _gap--; return; }
            while (_keys == 0 && _queue.Count > 0)
            {
                char c = _queue.Dequeue();
                _keys = keyboard.Plan(c, _bits);
                _hold = Math.Max(1, keyboard.TypeHoldFrames);
                if (_keys > 0) _gap = Math.Max(0, c is '\n' or '\r' ? keyboard.TypeLineFrames : keyboard.TypeGapFrames);
            }
            if (_keys == 0) return;
            for (int i = 0; i < _keys; i++) keyboard.Set(ref frame, _bits[i], true);
            if (--_hold == 0) _keys = 0;
        }
    }
}
