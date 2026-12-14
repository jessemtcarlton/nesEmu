using System;

namespace NesCore;

/// <summary>
/// Debug tap on the APU mix: per-channel output level per audio sample (at the output rate) in small ring buffers.
/// Channels 0-4 = pulse1, pulse2, triangle, noise, DMC; 5 = expansion audio; 6 = master (post-filter output).
/// Attached via <see cref="Apu.Tap"/>; when null the APU takes its normal fast mixing path.
/// </summary>
public sealed class AudioTap
{
    public const int Size = 2048;
    public const int ChannelCount = 7, Master = 6;
    public static readonly string[] Names = { "Pulse 1", "Pulse 2", "Triangle", "Noise", "DMC", "Expansion", "Master" };
    /// <summary>Nominal full-scale level per channel (for display scaling).</summary>
    public static readonly float[] FullScale = { 0.26f, 0.26f, 0.25f, 0.17f, 0.56f, 0.5f, 0.6f };

    readonly float[][] _ring = new float[ChannelCount][];
    readonly object _lock = new();
    long _written;
    internal readonly double[] Acc = new double[ChannelCount - 1];

    public AudioTap() { for (int i = 0; i < ChannelCount; i++) _ring[i] = new float[Size]; }

    public long Written { get { lock (_lock) return _written; } }

    internal void Commit(int n, float master)
    {
        if (n <= 0) n = 1;
        lock (_lock)
        {
            int pos = (int)(_written & (Size - 1));
            for (int c = 0; c < Acc.Length; c++) { _ring[c][pos] = (float)(Acc[c] / n); Acc[c] = 0; }
            _ring[Master][pos] = master;
            _written++;
        }
    }

    /// <summary>Copies the most recent Size samples of a channel (oldest first) into dest (length >= Size).</summary>
    public void Copy(int channel, float[] dest)
    {
        lock (_lock)
        {
            var r = _ring[channel];
            int start = (int)(_written & (Size - 1)); // oldest sample
            for (int i = 0; i < Size; i++) dest[i] = r[(start + i) & (Size - 1)];
        }
    }

    /// <summary>
    /// Fills dest (window samples) from raw (Size samples): DC removed, aligned to the latest rising zero crossing
    /// that leaves a full window, so periodic waveforms hold still on screen.
    /// </summary>
    public static void Trigger(float[] raw, float[] dest, int window)
    {
        int span = Size - window;
        double mean = 0;
        for (int i = 0; i < Size; i++) mean += raw[i];
        mean /= Size;
        int start = span;
        for (int i = span - 1; i > 0; i--)
            if (raw[i - 1] - mean < 0 && raw[i] - mean >= 0) { start = i; break; }
        for (int i = 0; i < window; i++) dest[i] = (float)(raw[start + i] - mean);
    }
}
