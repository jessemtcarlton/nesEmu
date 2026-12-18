namespace NesCore.Nsf;

/// <summary>
/// Background pass over one NSF track on a private console, started when the track starts: it plays the track at full speed
/// (same song, region and chip revisions as the live console, no mutes) and keeps
/// <list type="bullet">
/// <item>a raw state snapshot every <see cref="SnapshotMs"/> of track time, so <see cref="NsfPlayer.Seek"/> can jump anywhere and
///   emulate at most one interval forward;</item>
/// <item>the output peak and the number of clipped samples per <see cref="BucketMs"/> (the scrub bar's level outline and
///   clip marks);</item>
/// <item>where the track really ends (time + fade, or silence for tracks of unknown length).</item>
/// </list>
/// The NSF driver is deterministic from power-on, so a snapshot taken here is the live console's state at that track time.
/// Thread-safe: the scan runs on a pool thread; readers take <see cref="_lock"/> through the accessors.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "the CancellationTokenSource has no timer or wait handle to release; the scan thread may still read it after the owner lets go")]
public sealed class NsfTrackScan
{
    public const int SnapshotMs = 1000, BucketMs = 100;

    readonly object _lock = new();
    readonly List<(long Cycles, byte[] State)> _snaps = new();
    readonly List<float> _peak = new();
    readonly List<int> _clips = new();
    readonly CancellationTokenSource _cts = new();

    public readonly int Song;
    /// <summary>Track time scanned so far (ms).</summary>
    public double ScannedMs { get; private set; }
    /// <summary>The scan reached the end of the track (or failed / was cancelled: see <see cref="Error"/>).</summary>
    public bool Done { get; private set; }
    /// <summary>Where the track ends (ms), once <see cref="Done"/>; -1 before.</summary>
    public double EndMs { get; private set; } = -1;
    /// <summary>Snapshots are usable by the live console (same region and revisions). False: outline only.</summary>
    public bool SnapshotsUsable { get; private set; } = true;
    public string? Error { get; private set; }
    /// <summary>Clipped output samples in the whole scanned part.</summary>
    public int TotalClips { get; private set; }

    NsfTrackScan(int song) { Song = song; }

    /// <summary>Starts scanning <paramref name="song"/> of the NSF loaded on <paramref name="live"/> (up to <paramref name="maxMs"/> of track time).</summary>
    public static NsfTrackScan Start(Nes live, NsfFile file, int song, int maxMs)
    {
        var s = new NsfTrackScan(song);
        var region = live.Region;
        var (cpu, ppu) = (live.CpuRevision, live.PpuRevision);
        var data = file.Raw;
        int rate = live.Apu.SampleRate; // the same rate: snapshots carry the APU's resampler and filter state
        var t = new Thread(() => s.Run(data, song, region, cpu, ppu, maxMs, rate)) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "NSF track scan" };
        t.Start();
        return s;
    }

    public void Cancel() => _cts.Cancel();

    void Run(byte[] data, int song, Region region, CpuRevision cpu, PpuRevision ppu, int maxMs, int rate)
    {
        try
        {
            var nes = new Nes();
            nes.Apu.SampleRate = rate;
            nes.SetRevisions(cpu, ppu, false);
            var cart = Cartridge.FromNsf(nes, data);
            cart.Region = region;
            cart.Nsf!.StartSong = Math.Clamp(song, 0, cart.Nsf.SongCount - 1);
            nes.LoadCartridge(cart);
            SnapshotsUsable = nes.Region == region;
            var p = new NsfPlayer(nes) { AutoAdvance = false };
            if (p.Song != song) p.PlaySongDirect(song); // a song outside the NSFe playlist
            double hz = NsfPlayer.CpuHzOf(nes.Region);
            var buf = new float[8192];
            var ms = new MemoryStream();
            long start = nes.CycleCount;
            double nextSnap = 0, bucketEnd = BucketMs;
            float peak = 0; int clips = 0;
            while (!_cts.IsCancellationRequested)
            {
                double t = (nes.CycleCount - start) * 1000.0 / hz;
                if (t >= nextSnap)
                {
                    nes.SaveStateRaw(ms);
                    lock (_lock) _snaps.Add((nes.CycleCount - start, ms.ToArray()));
                    nextSnap += SnapshotMs;
                }
                if (p.TrackFinished || t >= maxMs) break;
                nes.RunFrame();
                int before = p.ClipCount;
                p.Update(); // fade + end detection; consumes the APU's peak and clip count (so: samples for the peak, ClipCount for clips)
                clips += Math.Max(0, p.ClipCount - before);
                int n;
                while ((n = nes.Apu.ReadSamples(buf)) > 0)
                    for (int i = 0; i < n; i++) { float v = Math.Abs(buf[i]); if (v > peak) peak = v; }
                t = (nes.CycleCount - start) * 1000.0 / hz;
                while (t >= bucketEnd)
                {
                    lock (_lock) { _peak.Add(peak); _clips.Add(clips); TotalClips += clips; ScannedMs = bucketEnd; }
                    peak = 0; clips = 0;
                    bucketEnd += BucketMs;
                }
            }
            lock (_lock)
            {
                ScannedMs = Math.Max(ScannedMs, p.ElapsedMs);
                EndMs = p.TrackFinished ? p.ElapsedMs : ScannedMs;
            }
        }
        catch (Exception e) { Error = e.Message; SnapshotsUsable = false; }
        finally { Done = true; }
    }

    /// <summary>
    /// The latest snapshot at or before <paramref name="cycles"/> of track time (cycles since the track's power-on), allowing
    /// <paramref name="slack"/> cycles past it: snapshots are taken at the first frame boundary after each whole second, so
    /// a seek to "1:00" should use the 1:00 snapshot (a few hundred cycles late), not emulate a whole second from 0:59.
    /// </summary>
    public bool TryGetSnapshot(long cycles, out long snapCycles, out byte[] state, long slack = 0)
    {
        lock (_lock)
        {
            for (int i = _snaps.Count - 1; i >= 0; i--)
                if (_snaps[i].Cycles <= cycles + slack) { (snapCycles, state) = _snaps[i]; return SnapshotsUsable; }
        }
        snapCycles = 0; state = Array.Empty<byte>();
        return false;
    }

    /// <summary>Copies the outline: peak (0..1) and clipped-sample count per <see cref="BucketMs"/>, as far as scanned.</summary>
    public int CopyOutline(List<float> peaks, List<int> clips)
    {
        lock (_lock)
        {
            peaks.Clear(); peaks.AddRange(_peak);
            clips.Clear(); clips.AddRange(_clips);
            return _peak.Count;
        }
    }
}
