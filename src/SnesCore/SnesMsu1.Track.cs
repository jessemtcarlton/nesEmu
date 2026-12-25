using System.Buffers.Binary;
using System.Globalization;
using NesCore;
using NesCore.Media;

namespace SnesCore;

/// <summary>The PCM tracks: opened when selected (never all at once), read a window at a time, resampled to the sound module's
/// host rate by <see cref="Mix"/>, which the sound module calls once per host sample. The track's format and the loop point are
/// the published "Programming the MSU1" page's (docs/cleanroom/SNESCORE.md); signed 16-bit samples are read where the page says
/// "unsigned" (unverified: see the cleanroom file).</summary>
public sealed partial class SnesMsu1
{
    /// <summary>The sound module's sample rate (32 kHz): the rate of the position clock.</summary>
    public const int DspRate = 32000;

    /// <summary>The track rate: 44.1 kHz, 16-bit stereo.</summary>
    public const int PcmRate = 44100;

    /// <summary>The header of a .pcm file: the "MSU1" signature and the 32-bit loop point (in samples).</summary>
    const int PcmHeader = 8;

    /// <summary>The window is 4096 frames (16 KB): the reads of a track are of that size, so the playback's copies stay few.</summary>
    const int PcmWindowFrames = 4096;

    [NonState] Stream? _pcm;
    [NonState] int _pcmTrack = -1;
    [NonState] long _frames, _loop;
    [NonState] readonly byte[] _pcmWin = new byte[PcmWindowFrames * 4];
    [NonState] long _pcmWinStart = -1;
    [NonState] int _pcmWinCount;
    /// <summary>Above this a deflated file is refused: it is inflated once, when it opens, into one array of this size at most (8 MiB,
    /// about 47 s of 44.1 kHz stereo). Stored files have no limit and are read in place.</summary>
    public const long MaxDeflatedSize = 8 << 20;

    /// <summary>The file name of the selected track: "&lt;base&gt;-&lt;n&gt;.pcm".</summary>
    string TrackFile() => _media.BaseName + "-" + _track.ToString(CultureInfo.InvariantCulture) + ".pcm";

    /// <summary>Opens the selected track's file and reads its header. A missing, unreadable or not-PCM file sets the error bit;
    /// the track then plays as silence.</summary>
    void OpenTrack()
    {
        _openPending = false;
        ClosePcm();
        _pcmTrack = _track;
        try
        {
            _pcm = _media.Open(TrackFile());
            if (_pcm == null) { _error = true; return; }
            if (_pcm is ZipEntryStream { Deflated: true } deflated) _pcm = InflateOnce(deflated);
            Span<byte> head = stackalloc byte[PcmHeader];
            _pcm.Position = 0;
            if (_pcm.ReadAtLeast(head, PcmHeader, throwOnEndOfStream: false) < PcmHeader || !head[..4].SequenceEqual("MSU1"u8))
            {
                _error = true;
                ClosePcm();
                return;
            }
            _loop = BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
            _frames = (_pcm.Length - PcmHeader) / 4;
            if (_frames <= 0) { _error = true; ClosePcm(); return; }
            if (_loop >= _frames) _loop = 0; // a loop point past the end: the track loops from its start
            _trackOpen = true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
        {
            _error = true;
            ClosePcm();
        }
    }

    /// <summary>A deflated track is read from memory after this: a loop back or a rewind then costs a copy, not an inflate of the file from
    /// its first byte (15-18 ms a step before). The array is the track's size, at most <see cref="MaxDeflatedSize"/>, and only the open
    /// track holds one.</summary>
    static MemoryStream InflateOnce(Stream deflated)
    {
        using (deflated)
        {
            long length = deflated.Length;
            if (length > MaxDeflatedSize) throw new InvalidDataException("A deflated track is larger than the cap.");
            var bytes = new byte[length];
            if (deflated.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false) < bytes.Length)
                throw new InvalidDataException("A deflated track ends before its length.");
            return new MemoryStream(bytes, writable: false);
        }
    }

    void ClosePcm()
    {
        _pcm?.Dispose();
        _pcm = null;
        _pcmTrack = -1;
        _pcmWinCount = 0;
        _pcmWinStart = -1;
        _trackOpen = false;
        _frames = 0;
    }

    /// <summary>The frame at <paramref name="index"/> (0 past the track's end).</summary>
    void FrameAt(long index, out int left, out int right)
    {
        if (index < _pcmWinStart || index >= _pcmWinStart + _pcmWinCount) FillPcmWindow(index);
        if (_pcmWinCount == 0 || index < _pcmWinStart || index >= _pcmWinStart + _pcmWinCount) { left = right = 0; return; }
        int o = (int)(index - _pcmWinStart) * 4;
        left = (short)BinaryPrimitives.ReadUInt16LittleEndian(_pcmWin.AsSpan(o));
        right = (short)BinaryPrimitives.ReadUInt16LittleEndian(_pcmWin.AsSpan(o + 2));
    }

    /// <summary>Refills the window for a request at <paramref name="index"/>. The window starts one frame before the request, so the
    /// frame the next host sample needs (the one before a frame that just ran out) is kept, and the rest is read on from where the
    /// stream stands. A deflated track is then read in one pass: only a jump back (a loop) inflates it again from the start.</summary>
    void FillPcmWindow(long index)
    {
        long from = Math.Max(0, index - 1);
        long end = _pcmWinStart + _pcmWinCount;
        int keep = 0;
        if (_pcmWinCount > 0 && from >= _pcmWinStart && from < end)
        {
            keep = (int)(end - from);
            Buffer.BlockCopy(_pcmWin, (int)(from - _pcmWinStart) * 4, _pcmWin, 0, keep * 4);
        }
        _pcmWinStart = from;
        _pcmWinCount = keep;
        if (_pcm == null) return;
        int want = (int)Math.Min((long)PcmWindowFrames, _frames - from) - keep;
        if (want <= 0) return;
        try
        {
            long at = PcmHeader + (from + keep) * 4;
            if (_pcm.Position != at) _pcm.Position = at;
            int bytes = want * 4, got = 0;
            while (got < bytes)
            {
                int n = _pcm.Read(_pcmWin, keep * 4 + got, bytes - got);
                if (n <= 0) break;
                got += n;
            }
            _pcmWinCount = keep + got / 4;
        }
        catch (Exception e) when (e is IOException or InvalidDataException)
        {
            // a track that stops being readable (or a damaged deflated one) stops sounding; the error bit says so, and
            // nothing is thrown into the sound module
            _error = true;
            ClosePcm();
        }
    }

    /// <summary>Where on the track a point of the playback time line lies: before the end it is the point itself; past the end a
    /// repeating track starts again at its loop point (the overshoot carried over), and a track that does not repeat stays at its end.
    /// The time line itself is not wrapped, so a host sample that falls just before a loop is read from the end of the track.</summary>
    long MapUnits(long units)
    {
        long end = _frames * DspRate;
        if (units < end || _frames <= 0) return units;
        if (!_repeat) return end;
        long span = (_frames - _loop) * DspRate; // at least one frame: the loop point is inside the track
        return _loop * DspRate + (units - end) % span;
    }

    /// <summary>Adds the track's sound to one host sample. <paramref name="frac"/> is where the host sample falls between the last
    /// two sound-module samples (1 = at the latest one); the track is interpolated linearly at that moment and scaled by the
    /// volume register's ramped level: linear, as the page's "linear scale" says (the curve's shape beyond that is not verified: see the cleanroom file).</summary>
    public void Mix(double frac, ref float left, ref float right)
    {
        if (!Audible) return;
        double time = _playFixed - (1.0 - frac) * PcmRate; // the host sample's time on the playback time line
        if (time < 0) return;
        double pos = MapUnits((long)time) / (double)DspRate;
        long i = (long)pos;
        if (i >= _frames) return;
        double t = pos - i;
        FrameAt(i, out int l0, out int r0);
        long j = i + 1 < _frames ? i + 1 : _repeat ? _loop : i;
        FrameAt(j, out int l1, out int r1);
        if (!Audible) return; // a read that failed above closed the track
        double gain = _level / 32768.0;
        left = Knee(left + (float)((l0 + (l1 - l0) * t) * gain));
        right = Knee(right + (float)((r0 + (r1 - r0) * t) * gain));
    }

    /// <summary>Holds the summed sample under full scale: linear up to 0.9, then bending smoothly towards 1 (the S-DSP's own samples
    /// are not changed below 0.9, so a quiet mix is untouched). The curve is an estimate (unverified).</summary>
    static float Knee(float x)
    {
        float a = MathF.Abs(x);
        return a <= 0.9f ? x : MathF.CopySign(0.9f + 0.1f * MathF.Tanh((a - 0.9f) / 0.1f), x);
    }
}
