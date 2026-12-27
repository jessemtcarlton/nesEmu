using System.Text.RegularExpressions;

namespace NesCore.Media;

/// <summary>
/// One track of a KryoFlux stream dump ("NN.S.raw": track NN, side S): the time between flux transitions in sample clock ticks
/// and where the index holes passed, as the KryoFlux stream file documentation describes the format. Blocks: Flux1 (0Eh-FFh, the
/// value itself), Flux2 (00h-07h and a byte: the high and low bits), Flux3 (0Ch and a big-endian word), Nop1 / Nop2 / Nop3 (08h,
/// 09h, 0Ah: one, two or three bytes skipped), Ovl16 (0Bh: 10000h added to the next value) and OOB (0Dh, type, a little-endian
/// length, data): type 2 is an index (the stream position of the flux it falls in, the sample counter, the index counter), type 3
/// the end of the stream, type 4 key = value text (the sample clock "sck"), type 0Dh the end of the file. Only the flux values and
/// the indexes are kept; nothing is interpreted beyond them.
/// </summary>
public sealed class KryoFluxStream
{
    /// <summary>The sample clock when the stream does not name one (the documentation's ((18432000 * 73) / 14) / 2).</summary>
    public const double DefaultSampleClock = 18432000.0 * 73 / 14 / 2;

    /// <summary>Flux intervals, in sample clock ticks.</summary>
    public int[] Flux { get; }
    /// <summary>For each index hole, the number of the flux interval it falls in.</summary>
    public int[] Index { get; }
    public double SampleClock { get; }

    KryoFluxStream(int[] flux, int[] index, double sck) { Flux = flux; Index = index; SampleClock = sck; }

    static readonly Regex TrackName = new(@"(?:^|[\\/])(\d{2})\.(\d)\.raw$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A KryoFlux track file's name ("00.0.raw"): its track and side.</summary>
    public static bool IsTrackName(string name, out int track, out int side)
    {
        ArgumentNullException.ThrowIfNull(name);
        var m = TrackName.Match(name);
        track = side = 0;
        if (!m.Success) return false;
        track = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        side = m.Groups[2].Value[0] - '0';
        return true;
    }

    /// <summary>Reads a track file; a damaged tail ends the track where it breaks (what was read stands).</summary>
    public static KryoFluxStream Parse(ReadOnlySpan<byte> d)
    {
        var flux = new List<int>(d.Length);
        // the stream position (bytes of the stream, the OOB blocks not counted) at which each flux interval starts
        var starts = new List<int>(d.Length);
        var indexPos = new List<long>();
        double sck = DefaultSampleClock;
        int i = 0, pos = 0;
        long overflow = 0;
        void Add(long v, int at)
        {
            flux.Add((int)Math.Min(int.MaxValue, v + overflow));
            starts.Add(at);
            overflow = 0;
        }
        while (i < d.Length)
        {
            byte b = d[i];
            if (b <= 0x07)
            {
                if (i + 2 > d.Length) break;
                Add(b << 8 | d[i + 1], pos); i += 2; pos += 2;
            }
            else if (b == 0x08) { i += 1; pos += 1; }
            else if (b == 0x09) { i += 2; pos += 2; }
            else if (b == 0x0A) { i += 3; pos += 3; }
            else if (b == 0x0B) { overflow = Math.Min(overflow + 0x10000, int.MaxValue); i += 1; pos += 1; }
            else if (b == 0x0C)
            {
                if (i + 3 > d.Length) break;
                Add(d[i + 1] << 8 | d[i + 2], pos); i += 3; pos += 3;
            }
            else if (b == 0x0D)
            {
                if (i + 4 > d.Length) break;
                int type = d[i + 1], len = d[i + 2] | d[i + 3] << 8;
                if (type == 0x0D) break;
                if (i + 4 + len > d.Length) break;
                var data = d.Slice(i + 4, len);
                if (type == 2 && len >= 4) indexPos.Add((long)((uint)data[0] | (uint)data[1] << 8 | (uint)data[2] << 16 | (uint)data[3] << 24));
                else if (type == 4) sck = ClockOf(data, sck);
                i += 4 + len;
            }
            else { Add(b, pos); i += 1; pos += 1; }
        }
        // an index belongs to the flux interval that holds its stream position: the first that starts at or after it
        var index = new int[indexPos.Count];
        for (int k = 0; k < index.Length; k++)
        {
            int at = starts.BinarySearch((int)Math.Min(indexPos[k], int.MaxValue));
            index[k] = Math.Min(at < 0 ? ~at : at, Math.Max(0, flux.Count - 1));
        }
        return new KryoFluxStream([.. flux], index, sck);
    }

    static double ClockOf(ReadOnlySpan<byte> text, double fallback)
    {
        string s = System.Text.Encoding.ASCII.GetString(text).TrimEnd('\0');
        foreach (var part in s.Split(','))
        {
            var kv = part.Trim().Split('=');
            if (kv.Length == 2 && kv[0] == "sck" && double.TryParse(kv[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && v > 1e6 && v < 1e9)
                return v;
        }
        return fallback;
    }
}
