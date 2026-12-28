using NesCore.Systems;

namespace NesCore.Music;

/// <summary>What a music file says about itself (empty strings where it says nothing).</summary>
public sealed class MusicTags
{
    /// <summary>Format name shown to users ("NSF", "GBS", "VGM", "SPC", "PSID", ...).</summary>
    public string Format = "";
    /// <summary>The console the music is from.</summary>
    public ConsoleSystem System;
    public string Title = "", Artist = "", Game = "", Copyright = "", Ripper = "", Comment = "";
    /// <summary>The sound chips the rip plays on, for the header line ("YM2612 + SN76489").</summary>
    public string Chips = "";
}

/// <summary>One track as the file describes it. Times in ms, -1 when the file does not say.</summary>
public readonly record struct MusicTrackInfo(string Title, int LengthMs, int FadeMs);

/// <summary>
/// A music rip being played: a driver program running on the console's own sound hardware (NSF, GBS, SPC, SID, HES, KSS, SAP, GSF)
/// or a log of chip writes (VGM). The player (<see cref="MusicPlayer"/>) starts a track and pulls interleaved stereo samples;
/// time, fades, track ends and playlists are the player's business. Engines are deterministic and run by emulated cycles, so a
/// driver that never returns still makes (silent) audio and never hangs the caller.
/// </summary>
public interface IMusicEngine
{
    /// <summary>The file's tags.</summary>
    MusicTags Tags { get; }
    /// <summary>Number of tracks (song numbers 0 .. TrackCount - 1).</summary>
    int TrackCount { get; }
    /// <summary>The track to start with (0-based).</summary>
    int DefaultTrack { get; }
    /// <summary>Tracks in the file's own play order (a file's playlist, e.g. NSFe "plst"); every track when it has none.</summary>
    IReadOnlyList<int> PlayOrder { get; }
    /// <summary>A track's title and times.</summary>
    MusicTrackInfo Track(int track);
    /// <summary>Starts a track from its beginning, producing samples at <paramref name="sampleRate"/>.</summary>
    void Start(int track, int sampleRate);
    /// <summary>Fills <paramref name="stereo"/> (left, right, left, ...) with the next samples of the track.</summary>
    void Render(Span<float> stereo);
}

/// <summary>
/// Base of the engines: a ring of output samples filled by <see cref="Generate"/>, which emulates a slice of time and hands its
/// samples to <see cref="Emit"/> at <see cref="InputRate"/>; they are averaged down (or interpolated up) to the output rate.
/// </summary>
public abstract class MusicEngine : IMusicEngine
{
    float[] _ring = new float[8192 * 2];
    int _ringHead, _ringCount;
    double _phase, _t;
    double _accL, _accR;
    int _accN;
    float _prevL, _prevR, _curL, _curR;
    int _emitted;
    int[]? _order;

    /// <summary>Output sample rate of the current track.</summary>
    protected int OutputRate { get; private set; } = 48000;
    /// <summary>Rate of the samples <see cref="Emit"/> takes (set before or in <see cref="StartTrack"/>).</summary>
    protected double InputRate { get; set; } = 48000;

    public MusicTags Tags { get; } = new();
    public abstract int TrackCount { get; }
    public virtual int DefaultTrack => 0;
    public virtual IReadOnlyList<int> PlayOrder => _order ??= Enumerable.Range(0, TrackCount).ToArray();
    public virtual MusicTrackInfo Track(int track) => new("", -1, -1);

    public void Start(int track, int sampleRate)
    {
        OutputRate = sampleRate is >= 8000 and <= 192000 ? sampleRate : 48000;
        _ringHead = _ringCount = 0;
        _phase = _t = 0; _accL = _accR = 0; _accN = 0;
        _prevL = _prevR = _curL = _curR = 0;
        StartTrack(Math.Clamp(track, 0, Math.Max(0, TrackCount - 1)));
    }

    /// <summary>Resets the hardware and the driver for a track (0-based, in range).</summary>
    protected abstract void StartTrack(int track);

    /// <summary>Emulates a slice of time (a millisecond or a play period), passing its samples to <see cref="Emit"/>.</summary>
    protected abstract void Generate();

    public void Render(Span<float> stereo)
    {
        int frames = stereo.Length / 2;
        int idle = 0;
        while (_ringCount < frames)
        {
            _emitted = 0;
            Generate();
            if (_emitted > 0) { idle = 0; continue; }
            // a slice that made no samples (a broken file): pad with silence rather than loop forever
            if (++idle > 4) { for (int i = 0; i < 64; i++) Push(0, 0); }
        }
        for (int i = 0; i < frames; i++)
        {
            int k = (_ringHead + i) % (_ring.Length / 2);
            stereo[i * 2] = _ring[k * 2];
            stereo[i * 2 + 1] = _ring[k * 2 + 1];
        }
        _ringHead = (_ringHead + frames) % (_ring.Length / 2);
        _ringCount -= frames;
    }

    /// <summary>One input sample (about -1..1 per side).</summary>
    protected void Emit(float l, float r)
    {
        _emitted++;
        double inRate = InputRate, outRate = OutputRate;
        if (inRate >= outRate)
        {
            // box filter: the mean of the input samples that fall into each output sample
            _accL += l; _accR += r; _accN++;
            _phase += outRate;
            if (_phase >= inRate)
            {
                _phase -= inRate;
                Push((float)(_accL / _accN), (float)(_accR / _accN));
                _accL = _accR = 0; _accN = 0;
            }
            return;
        }
        // fewer input samples than output ones: linear interpolation between the last two
        _prevL = _curL; _prevR = _curR; _curL = l; _curR = r;
        double step = inRate / outRate;
        while (_t < 1)
        {
            float f = (float)_t;
            Push(_prevL + (_curL - _prevL) * f, _prevR + (_curR - _prevR) * f);
            _t += step;
        }
        _t -= 1;
    }

    /// <summary>Samples already at the output rate (engines built on a whole console that resamples itself).</summary>
    protected void EmitOutput(float l, float r) { _emitted++; Push(l, r); }

    void Push(float l, float r)
    {
        int cap = _ring.Length / 2;
        if (_ringCount == cap)
        {
            // grow (a slice longer than the ring); bounded: slices are at most a few frames of audio
            if (cap >= 1 << 20) return;
            var bigger = new float[_ring.Length * 2];
            for (int i = 0; i < _ringCount; i++)
            {
                int k = (_ringHead + i) % cap;
                bigger[i * 2] = _ring[k * 2]; bigger[i * 2 + 1] = _ring[k * 2 + 1];
            }
            _ring = bigger; _ringHead = 0; cap *= 2;
        }
        int tail = (_ringHead + _ringCount) % cap;
        _ring[tail * 2] = l;
        _ring[tail * 2 + 1] = r;
        _ringCount++;
    }

    /// <summary>Text of a fixed-size, zero-padded field (ASCII / Latin-1), trimmed and bounded.</summary>
    protected static string FixedText(ReadOnlySpan<byte> field)
    {
        int n = field.IndexOf((byte)0);
        if (n < 0) n = field.Length;
        n = Math.Min(n, MusicLimits.MaxTextChars);
        return System.Text.Encoding.Latin1.GetString(field[..n]).Trim();
    }
}
