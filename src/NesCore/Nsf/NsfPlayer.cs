namespace NesCore.Nsf;

/// <summary>What happens when a track ends.</summary>
public enum NsfRepeat
{
    /// <summary>Auto-advance through the playlist and stop after the last track.</summary>
    Off,
    /// <summary>Auto-advance and wrap around to the first track.</summary>
    All,
    /// <summary>Keep playing the current track forever (no fade).</summary>
    One,
}

/// <summary>
/// Playlist / timing logic of the NSF player, shared by the desktop and Android hosts. Wraps a <see cref="Nes"/> that has
/// an NSF loaded: the host keeps calling <see cref="Nes.RunFrame"/> (video frames drive time as usual) and calls
/// <see cref="Update"/> after each frame. Track time comes from the CPU cycle counter, so it is exact and independent
/// of host pacing. A track ends at its NSFe "time" (default <see cref="DefaultLengthMs"/>) followed by its "fade" (default
/// <see cref="DefaultFadeMs"/>, applied through <see cref="Apu.OutputGain"/>); tracks of unknown length also end after
/// <see cref="SilenceMs"/> of silence.
/// </summary>
public sealed class NsfPlayer
{
    public const int DefaultLengthMs = 150_000, DefaultFadeMs = 8_000, SilenceMs = 5_000;
    /// <summary>Output magnitude below which a frame counts as silent (after the APU's DC-blocking filters).</summary>
    public const float SilenceLevel = 0.0015f;

    readonly Nes _nes;
    public readonly NsfFile File;
    public readonly NsfMapper Mapper;
    /// <summary>Song numbers (0-based) in play order.</summary>
    public readonly int[] Order;
    /// <summary>Position in <see cref="Order"/> of the current track.</summary>
    public int Index { get; private set; }
    public int Song => Order[Index];
    public NsfRepeat Repeat = NsfRepeat.Off;
    /// <summary>When false, a finished track only sets <see cref="TrackFinished"/> (WAV export, tests).</summary>
    public bool AutoAdvance = true;
    /// <summary>The current track reached its end (time + fade, or silence).</summary>
    public bool TrackFinished { get; private set; }
    /// <summary>The playlist ran out (Repeat = Off): playback is stopped and silent until a track is started.</summary>
    public bool Stopped { get; private set; }
    /// <summary>Raised (on the emulation thread) after a different track started.</summary>
    public event Action? TrackChanged;

    long _startCycle, _lastCycle;
    double _silentMs;
    readonly bool _scanTracks;

    /// <summary>Background scan of the current track (seek snapshots, level outline, clip marks); null when scanning is off.</summary>
    public NsfTrackScan? Scan { get; private set; }

    /// <summary>A-B loop points in track time (ms); the loop is active when both are set and B &gt; A. Cleared on track change.</summary>
    public double? LoopA { get; private set; }
    public double? LoopB { get; private set; }
    public bool Looping => LoopA is double a && LoopB is double b && b > a;

    /// <summary>Output samples clipped (went past full scale) in the current track, and the track time of the last one (-1 = none).</summary>
    public int ClipCount { get; private set; }
    public double LastClipMs { get; private set; } = -1;

    /// <param name="scanTracks">Scan each track in the background as it starts (<see cref="Scan"/>): fast seeking and the
    /// scrub bar outline. The players' hosts turn it on; offline rendering and the scan itself leave it off.</param>
    public NsfPlayer(Nes nes, bool scanTracks = false)
    {
        _scanTracks = scanTracks;
        _nes = nes;
        File = nes.Cart?.Nsf ?? throw new InvalidOperationException("No NSF loaded");
        Mapper = (NsfMapper)nes.Mapper;
        Order = File.PlayOrder();
        int start = Array.IndexOf(Order, File.StartSong);
        Index = start < 0 ? 0 : start;
        // LoadCartridge already powered on with Mapper.Song = StartSong; align the bookkeeping with that
        if (Mapper.Song != Song) Start(Index);
        else { ResetClock(); StartScan(); }
    }

    public static double CpuHzOf(Region r) => r switch { Region.Pal => 1662607.0, Region.Dendy => 1773448.0, _ => 1789773.0 };
    double CpuHz => CpuHzOf(_nes.Region);

    /// <summary>Milliseconds played in the current track.</summary>
    public double ElapsedMs => (_nes.CycleCount - _startCycle) * 1000.0 / CpuHz;

    public bool HasKnownLength(int song) => File.TrackTime(song) >= 0;
    public int LengthMs(int song) { int t = File.TrackTime(song); return t >= 0 ? t : DefaultLengthMs; }
    public int FadeMs(int song) { int f = File.TrackFade(song); return f >= 0 ? f : DefaultFadeMs; }
    /// <summary>Total play time of a track including its fade.</summary>
    public int TotalMs(int song) => LengthMs(song) + FadeMs(song);

    /// <summary>Starts the track at playlist position <paramref name="index"/> (power-on with the new song number).</summary>
    public void Start(int index)
    {
        Index = Math.Clamp(index, 0, Order.Length - 1);
        Mapper.Song = Song;
        _nes.PowerOn();
        ResetClock();
        LoopA = LoopB = null;
        StartScan();
        TrackChanged?.Invoke();
    }

    /// <summary>Plays a song number directly (one outside the NSFe playlist), without the playlist bookkeeping. Offline use.</summary>
    internal void PlaySongDirect(int song)
    {
        Mapper.Song = song;
        _nes.PowerOn();
        ResetClock();
    }

    void StartScan()
    {
        Scan?.Cancel();
        Scan = _scanTracks ? NsfTrackScan.Start(_nes, File, Song, Math.Max(TotalMs(Song), 1000) + 1000) : null;
    }

    /// <summary>Stops the background scan (the NSF is being unloaded).</summary>
    public void StopScan() { Scan?.Cancel(); Scan = null; }

    /// <summary>
    /// Moves the current track to <paramref name="ms"/> (clamped to the track): loads the nearest scan snapshot at or before
    /// it (or restarts the track when there is none and the target is behind), then emulates silently up to the target.
    /// Call under the host's emulation lock; flush the host's queued audio afterwards. <paramref name="flushAudio"/>: drop the
    /// APU's queued samples (a jump); false for the A-B loop, whose audio runs on without a gap.
    /// </summary>
    public void Seek(double ms, bool flushAudio = true)
    {
        double total = Scan is { Done: true, EndMs: > 0 } sc ? Math.Max(sc.EndMs, TotalMs(Song)) : TotalMs(Song);
        ms = Math.Clamp(ms, 0, Math.Max(0, total - 1));
        long target = (long)(ms * CpuHz / 1000.0);
        long cur = _nes.CycleCount - _startCycle;
        int apuMute = _nes.Apu.MuteMask, chipMute = Mapper.ChipMuteMask;
        long frame = (long)(CpuHz / 50); // one frame of slack (see TryGetSnapshot)
        if (Scan != null && Scan.TryGetSnapshot(target, out long snapCyc, out var state, frame) && (snapCyc > cur || target < cur))
        {
            _nes.LoadStateRaw(state, keepAudio: !flushAudio);
            _startCycle = _nes.CycleCount - snapCyc;
        }
        else if (target < cur)
        {
            Mapper.Song = Song;
            _nes.PowerOn();
            _startCycle = _nes.CycleCount;
        }
        _nes.Apu.MuteMask = apuMute; Mapper.ChipMuteMask = chipMute;
        _nes.Apu.DiscardOutput = true;
        try
        {
            while (_nes.CycleCount - _startCycle < target)
                if (!_nes.RunFrame()) break; // the debugger stopped it
        }
        finally { _nes.Apu.DiscardOutput = false; }
        _lastCycle = _nes.CycleCount;
        _silentMs = 0;
        TrackFinished = Stopped = false;
        _nes.Apu.TakePeak();
        _nes.Apu.TakeClips();
        _nes.Apu.OutputGain = GainAt(ElapsedMs);
        if (flushAudio) _nes.Apu.ClearAudioBuffer();
    }

    /// <summary>Sets loop point A (start) at <paramref name="ms"/>; drops B when it is not after A.</summary>
    public void SetLoopA(double ms) { LoopA = Math.Max(0, ms); if (LoopB is double b && b <= LoopA) LoopB = null; }
    /// <summary>Sets loop point B (end) at <paramref name="ms"/>; A defaults to the track start.</summary>
    public void SetLoopB(double ms) { LoopA ??= 0; LoopB = ms > LoopA ? ms : null; }
    public void ClearLoop() { LoopA = LoopB = null; }

    /// <summary>Fade gain at track time <paramref name="t"/> (1 inside an A-B loop and in repeat-track mode).</summary>
    float GainAt(double t)
    {
        if (Repeat == NsfRepeat.One || Looping) return 1f;
        int len = LengthMs(Song), fade = FadeMs(Song);
        if (t < len) return 1f;
        return fade <= 0 ? 0f : (float)Math.Clamp(1.0 - (t - len) / fade, 0.0, 1.0);
    }

    void ResetClock()
    {
        _startCycle = _lastCycle = _nes.CycleCount;
        _silentMs = 0;
        TrackFinished = Stopped = false;
        _nes.Apu.OutputGain = 1f;
        _nes.Apu.TakePeak();
        _nes.Apu.TakeClips();
        ClipCount = 0; LastClipMs = -1;
    }

    /// <summary>Restarts the current track.</summary>
    public void Restart() => Start(Index);

    /// <summary>Next track (wraps around).</summary>
    public void Next() => Start(Index + 1 < Order.Length ? Index + 1 : 0);

    /// <summary>Previous track; restarts the current one when more than 3 s have played (like most players).</summary>
    public void Previous()
    {
        if (ElapsedMs > 3000 || Order.Length == 1) Restart();
        else Start(Index > 0 ? Index - 1 : Order.Length - 1);
    }

    /// <summary>Call after each emulated frame: applies the fade, detects the end of the track and advances.</summary>
    public void Update()
    {
        long now = _nes.CycleCount;
        double frameMs = (now - _lastCycle) * 1000.0 / CpuHz;
        _lastCycle = now;
        if (Stopped) { _nes.Apu.OutputGain = 0f; _nes.Apu.TakePeak(); return; }
        if (TrackFinished) { _nes.Apu.OutputGain = 0f; return; }

        float peak = _nes.Apu.TakePeak();
        int clips = _nes.Apu.TakeClips();
        if (clips > 0) { ClipCount += clips; LastClipMs = ElapsedMs; }
        if (Looping && ElapsedMs >= LoopB!.Value) { Seek(LoopA!.Value, flushAudio: false); return; }
        if (Repeat == NsfRepeat.One || Looping) { _nes.Apu.OutputGain = 1f; return; }

        int song = Song;
        double t = ElapsedMs;
        int len = LengthMs(song), fade = FadeMs(song);
        bool end = false;
        if (t >= len)
        {
            if (fade <= 0 || t >= len + fade) end = true;
            else _nes.Apu.OutputGain = (float)(1.0 - (t - len) / fade);
        }
        else _nes.Apu.OutputGain = 1f;

        if (!HasKnownLength(song))
        {
            _silentMs = peak < SilenceLevel ? _silentMs + frameMs : 0;
            if (_silentMs >= SilenceMs) end = true;
        }
        if (!end) return;

        TrackFinished = true;
        _nes.Apu.OutputGain = 0f;
        if (!AutoAdvance) return;
        if (Index + 1 < Order.Length) Start(Index + 1);
        else if (Repeat == NsfRepeat.All) Start(0);
        else Stopped = true;
    }

    public static string FormatTime(double ms)
    {
        if (ms < 0) ms = 0;
        int s = (int)(ms / 1000);
        return $"{s / 60}:{s % 60:00}";
    }

    // =====================================================================================
    //  Offline rendering (WAV export, tests)
    // =====================================================================================

    /// <summary>
    /// Renders one song (0-based song number) of an NSF/NSFe image offline on a private console until it ends (time + fade
    /// or silence; at most <paramref name="maxMs"/>), returning mono float samples at <paramref name="sampleRate"/>.
    /// <paramref name="muteMask"/>: APU channel mute bits (<see cref="Apu.MuteMask"/>); <paramref name="chipMute"/>:
    /// expansion chip bits (<see cref="NsfMapper.ChipMuteMask"/>).
    /// </summary>
    /// <param name="fromMs">With <paramref name="toMs"/>: render only this part of the track (an A-B clip), as heard while
    /// looping it (no fade), with 5 ms ramps at both ends against clicks.</param>
    public static float[] Render(byte[] nsfData, int song, int sampleRate = 44100, int maxMs = 15 * 60_000,
        int muteMask = 0, int chipMute = 0, Func<double, bool>? progress = null, double fromMs = -1, double toMs = -1)
    {
        bool clip = fromMs >= 0 && toMs > fromMs;
        if (clip) maxMs = (int)Math.Ceiling(toMs) + 50;
        var nes = new Nes();
        nes.Apu.SampleRate = sampleRate;
        var cart = Cartridge.FromNsf(nes, nsfData);
        cart.Nsf!.StartSong = Math.Clamp(song, 0, cart.Nsf.SongCount - 1);
        nes.LoadCartridge(cart);
        nes.Apu.MuteMask = muteMask;
        var p = new NsfPlayer(nes) { AutoAdvance = false };
        p.Mapper.ChipMuteMask = chipMute;
        if (p.Song != song) p.PlaySongDirect(song); // song not in the playlist: play it anyway
        if (clip) p.Repeat = NsfRepeat.One; // no fade or end of track inside the clip
        var outp = new List<float>(sampleRate * 60);
        var buf = new float[16384];
        int total = clip ? maxMs : Math.Min(maxMs, p.TotalMs(song));
        int frames = 0;
        while (!p.TrackFinished && p.ElapsedMs < maxMs)
        {
            nes.RunFrame();
            p.Update();
            int n;
            while ((n = nes.Apu.ReadSamples(buf)) > 0) for (int i = 0; i < n; i++) outp.Add(buf[i]);
            if (progress != null && (++frames & 31) == 0 && !progress(Math.Min(1.0, p.ElapsedMs / total))) break;
        }
        if (!clip) return outp.ToArray();
        int a = (int)Math.Min(outp.Count, Math.Round(fromMs * sampleRate / 1000.0));
        int b = (int)Math.Min(outp.Count, Math.Round(toMs * sampleRate / 1000.0));
        var res = outp.GetRange(a, Math.Max(0, b - a)).ToArray();
        int ramp = Math.Min(res.Length / 2, sampleRate / 200);
        for (int i = 0; i < ramp; i++) { float g = (float)i / ramp; res[i] *= g; res[^(i + 1)] *= g; }
        return res;
    }

    /// <summary>Writes mono float samples as a 16-bit PCM WAV file.</summary>
    public static void WriteWav(Stream s, float[] samples, int sampleRate)
    {
        using var w = new BinaryWriter(s, System.Text.Encoding.ASCII, leaveOpen: true);
        int dataLen = samples.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sampleRate); w.Write(sampleRate * 2);
        w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dataLen);
        foreach (float f in samples)
        {
            float c = f > 1f ? 1f : f < -1f ? -1f : f;
            w.Write((short)Math.Round(c * 32767f));
        }
    }
}
