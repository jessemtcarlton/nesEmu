namespace MusicCore.Studio.Export;

/// <summary>16-bit stereo PCM WAV files (the RIFF WAVE format as Microsoft documents it).</summary>
public static class WavFile
{
    /// <summary>A WAV file of interleaved stereo samples (-1..1, clipped) at <paramref name="rate"/>.</summary>
    public static byte[] Write(ReadOnlySpan<float> stereo, int rate = SoundChip.Rate)
    {
        int frames = stereo.Length / 2;
        int dataBytes = frames * 4;
        var d = new byte[44 + dataBytes];
        "RIFF"u8.CopyTo(d);
        BitConverter.TryWriteBytes(d.AsSpan(4), 36 + dataBytes);
        "WAVEfmt "u8.CopyTo(d.AsSpan(8));
        BitConverter.TryWriteBytes(d.AsSpan(16), 16);
        BitConverter.TryWriteBytes(d.AsSpan(20), (short)1);   // PCM
        BitConverter.TryWriteBytes(d.AsSpan(22), (short)2);   // stereo
        BitConverter.TryWriteBytes(d.AsSpan(24), rate);
        BitConverter.TryWriteBytes(d.AsSpan(28), rate * 4);
        BitConverter.TryWriteBytes(d.AsSpan(32), (short)4);
        BitConverter.TryWriteBytes(d.AsSpan(34), (short)16);
        "data"u8.CopyTo(d.AsSpan(36));
        BitConverter.TryWriteBytes(d.AsSpan(40), dataBytes);
        for (int i = 0; i < frames * 2; i++)
            BitConverter.TryWriteBytes(d.AsSpan(44 + i * 2), (short)Math.Round(Math.Clamp(stereo[i], -1f, 1f) * 32767f));
        return d;
    }
}
