namespace NesCore.Inspect;

/// <summary>
/// The waveform history a core keeps for the audio viewer's scopes (<see cref="ISoundInspector.SetSoundHistory"/>): one ring of
/// <see cref="Size"/> values per channel plus the master mix, filled one output sample at a time. Off by default: a core tests
/// <see cref="On"/> on its sample path and does nothing else, and the rings are allocated only when a viewer turns it on. A core
/// holds it in a <c>[NonState]</c> field: it is never part of a save state.
/// </summary>
public sealed class SoundHistory
{
    /// <summary>Values kept per channel (the audio viewer's window, <see cref="AudioTap.Size"/>).</summary>
    public const int Size = AudioTap.Size;

    readonly int _channels;
    float[][]? _ring;
    int _pos;

    /// <summary>A history for <paramref name="channels"/> channels; the master mix is channel <paramref name="channels"/>.</summary>
    public SoundHistory(int channels) => _channels = channels;

    /// <summary>True while a viewer wants the history (the sample path writes nothing while it is false).</summary>
    public bool On { get; private set; }

    /// <summary>Turns the history on (allocating the rings once) or off.</summary>
    public void Set(bool on)
    {
        On = on;
        if (!on) return;
        if (_ring == null)
        {
            _ring = new float[_channels + 1][];
            for (int c = 0; c <= _channels; c++) _ring[c] = new float[Size];
        }
        _pos = 0;
        foreach (var r in _ring) Array.Clear(r);
    }

    /// <summary>Sets channel <paramref name="channel"/>'s value of the sample being built (-1 to 1; the master is
    /// <c>channels</c>). Call only while <see cref="On"/>.</summary>
    public void Put(int channel, float value) => _ring![channel][_pos] = value;

    /// <summary>Ends the sample: the next <see cref="Put"/> writes the next slot.</summary>
    public void Next() => _pos = (_pos + 1) & (Size - 1);

    /// <summary>Copies the newest values of <paramref name="channel"/>, oldest first, into <paramref name="dest"/>; returns how
    /// many (0 while off).</summary>
    public int Copy(int channel, Span<float> dest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, _channels);
        if (!On || _ring == null || dest.Length == 0) return 0;
        int n = Math.Min(dest.Length, Size);
        var ring = _ring[channel];
        for (int i = 0; i < n; i++) dest[i] = ring[(_pos - n + i + Size) & (Size - 1)];
        return n;
    }
}
