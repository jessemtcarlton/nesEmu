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

    public NsfPlayer(Nes nes)
    {
        _nes = nes;
        File = nes.Cart?.Nsf ?? throw new InvalidOperationException("No NSF loaded");
        Mapper = (NsfMapper)nes.Mapper;
        Order = File.PlayOrder();
        int start = Array.IndexOf(Order, File.StartSong);
        Index = start < 0 ? 0 : start;
        // LoadCartridge already powered on with Mapper.Song = StartSong; align the bookkeeping with that
        if (Mapper.Song != Song) Start(Index);
        else ResetClock();
    }

    double CpuHz => _nes.Region == Region.Pal ? 1662607.0 : 1789773.0;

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
        TrackChanged?.Invoke();
    }

    void ResetClock()
    {
        _startCycle = _lastCycle = _nes.CycleCount;
        _silentMs = 0;
        TrackFinished = Stopped = false;
        _nes.Apu.OutputGain = 1f;
        _nes.Apu.TakePeak();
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
        if (Repeat == NsfRepeat.One) { _nes.Apu.OutputGain = 1f; return; }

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
    public static float[] Render(byte[] nsfData, int song, int sampleRate = 44100, int maxMs = 15 * 60_000,
        int muteMask = 0, int chipMute = 0, Func<double, bool>? progress = null)
    {
        var nes = new Nes();
        nes.Apu.SampleRate = sampleRate;
        var cart = Cartridge.FromNsf(nes, nsfData);
        cart.Nsf!.StartSong = Math.Clamp(song, 0, cart.Nsf.SongCount - 1);
        nes.LoadCartridge(cart);
        nes.Apu.MuteMask = muteMask;
        var p = new NsfPlayer(nes) { AutoAdvance = false };
        p.Mapper.ChipMuteMask = chipMute;
        if (p.Song != song) // song not in the playlist: play it anyway
        {
            p.Mapper.Song = song;
            nes.PowerOn();
            p.ResetClock();
        }
        var outp = new List<float>(sampleRate * 60);
        var buf = new float[16384];
        int total = Math.Min(maxMs, p.TotalMs(song));
        int frames = 0;
        while (!p.TrackFinished && p.ElapsedMs < maxMs)
        {
            nes.RunFrame();
            p.Update();
            int n;
            while ((n = nes.Apu.ReadSamples(buf)) > 0) for (int i = 0; i < n; i++) outp.Add(buf[i]);
            if (progress != null && (++frames & 31) == 0 && !progress(Math.Min(1.0, p.ElapsedMs / total))) break;
        }
        return outp.ToArray();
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
