using System.Buffers.Binary;
using System.Globalization;
using NesCore;

namespace SnesCore;

/// <summary>The PCM tracks: opened when selected (never all at once), read a window at a time, resampled to the sound module's
/// host rate by <see cref="Mix"/>, which the sound module calls once per host sample.</summary>
public sealed partial class SnesMsu1
{
    /// <summary>The sound module's sample rate (32 kHz): the rate of the position clock.</summary>
    public const int DspRate = 32000;

    /// <summary>The track rate: 44.1 kHz, 16-bit stereo.</summary>
    public const int PcmRate = 44100;

    /// <summary>The "MSU1" signature and the 32-bit loop point (in samples) that open a .pcm file.</summary>
    const int PcmHeader = 8, PcmWindowFrames = 1024;

    [NonState] Stream? _pcm;
    [NonState] int _pcmTrack = -1;
    [NonState] long _frames, _loop;
    [NonState] readonly byte[] _pcmWin = new byte[PcmWindowFrames * 4];
    [NonState] long _pcmWinStart = -1;
    [NonState] int _pcmWinCount;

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
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException)
        {
            _error = true;
            ClosePcm();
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
        if (_pcmWinCount == 0) { left = right = 0; return; }
        int o = (int)(index - _pcmWinStart) * 4;
        left = (short)BinaryPrimitives.ReadUInt16LittleEndian(_pcmWin.AsSpan(o));
        right = (short)BinaryPrimitives.ReadUInt16LittleEndian(_pcmWin.AsSpan(o + 2));
    }

    void FillPcmWindow(long index)
    {
        _pcmWinCount = 0;
        _pcmWinStart = index;
        if (_pcm == null) return;
        int want = (int)Math.Min(PcmWindowFrames, _frames - index) * 4;
        int got = 0;
        try
        {
            _pcm.Position = PcmHeader + index * 4;
            while (got < want)
            {
                int n = _pcm.Read(_pcmWin, got, want - got);
                if (n <= 0) break;
                got += n;
            }
        }
        catch (IOException)
        {
            // a track that stops being readable stops sounding (the error bit says so); nothing is thrown into the sound module
            _error = true;
            ClosePcm();
            return;
        }
        _pcmWinCount = got / 4;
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
    /// volume register (0-255, linear: the curve is not verified, see the cleanroom file).</summary>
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
        double gain = _volume / 255.0 / 32768.0;
        left += (float)((l0 + (l1 - l0) * t) * gain);
        right += (float)((r0 + (r1 - r0) * t) * gain);
    }
}
