using NesCore.ChipStudio;

namespace MusicCore.Studio;

/// <summary>
/// Plays a <see cref="RegisterLog"/> on its chip alone, with no CPU: the initial writes, then each write at its time (rounded to
/// the output sample), and at the log's end back to its start (the chip is not reset between passes: the stretch plays on as the
/// game would have gone on, only its writes repeat). Deterministic.
/// </summary>
public sealed class ChipLoopPlayer
{
    readonly RegisterLog _log;
    readonly long[] _at;
    readonly long _length;
    int _next;
    long _pos;

    /// <summary>A player for <paramref name="log"/> on a new chip of its kind.</summary>
    public ChipLoopPlayer(RegisterLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
        Chip = SoundChips.For(log);
        double k = SoundChip.Rate / log.TickHz;
        _at = [.. log.Writes.Select(w => (long)Math.Round(w.Time * k))];
        _length = Math.Max(1, (long)Math.Round(log.Length * k));
        if (_at.Length > 0) _length = Math.Max(_length, _at[^1] + 1);
        Restart();
    }

    /// <summary>The chip playing (its scopes and mutes are the chip debugger's).</summary>
    public SoundChip Chip { get; }
    /// <summary>Passes completed.</summary>
    public int Loops { get; private set; }
    /// <summary>The position in the pass, in output samples.</summary>
    public long Position => _pos;
    /// <summary>One pass, in output samples.</summary>
    public long Length => _length;
    /// <summary>When false the log plays once and then holds the chip as it is.</summary>
    public bool Loop { get; set; } = true;

    /// <summary>The chip back to power-on and the log from its start.</summary>
    public void Restart()
    {
        Chip.Reset();
        foreach (var w in _log.Initial) Chip.Write(w.Register, w.Value);
        _next = 0;
        _pos = 0;
        Loops = 0;
    }

    /// <summary>Fills <paramref name="stereo"/> (left, right, ...).</summary>
    public void Render(Span<float> stereo)
    {
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            while (_next < _at.Length && _at[_next] <= _pos) { var w = _log.Writes[_next++]; Chip.Write(w.Register, w.Value); }
            Chip.Sample(out stereo[i], out stereo[i + 1]);
            if (++_pos >= _length && (Loop || Loops == 0))
            {
                if (!Loop) { Loops = 1; continue; }
                _pos = 0;
                _next = 0;
                Loops++;
            }
        }
    }
}
