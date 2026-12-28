using NesCore.ChipStudio;

namespace MusicCore.Studio.Export;

/// <summary>
/// A song out of the studio: once through its order (and a loop marker where the order loops), as a register log per chip, a WAV,
/// a VGM of the chips that have VGM commands, or an NSF of its 2A03.
/// </summary>
public static class SongExport
{
    /// <summary>The longest song exported (20 minutes).</summary>
    public const double MaxSeconds = 20 * 60;

    /// <summary>The song's writes, one log per chip, timed in samples at <see cref="SoundChip.Rate"/>, and the length once through
    /// the order; <paramref name="loopSample"/> is where its loop point falls (-1 when the order never reaches it).</summary>
    public static List<RegisterLog> Logs(Song song, out long loopSample, double maxSeconds = MaxSeconds)
    {
        ArgumentNullException.ThrowIfNull(song);
        var p = new SongPlayer(song);
        var logs = new List<RegisterLog>();
        for (int c = 0; c < p.Chips.Count; c++)
            logs.Add(new RegisterLog { Chip = p.Chips[c].Kind, Variant = song.Chips[c].Variant, ClockHz = p.Chips[c].ClockHz, TickHz = SoundChip.Rate });
        long now = 0;
        p.Tap = (c, r, v) => logs[c].Writes.Add(new RegisterWrite(now, r, v));
        p.Restart(0, 0); // again, with the tap: the drivers' set-up writes at time 0
        double perTick = SoundChip.Rate / Math.Clamp(song.TickHz, 1, 1000);
        double t = 0;
        loopSample = -1;
        long limit = (long)(maxSeconds * song.TickHz);
        for (long tick = 0; tick < limit && p.Loops == 0; tick++)
        {
            now = (long)Math.Round(t);
            if (loopSample < 0 && p.OrderIndex == song.LoopOrder && p.Row == 0 && p.RowTick == 0) loopSample = now;
            p.Tick();
            t += perTick;
        }
        now = (long)Math.Round(t);
        foreach (var log in logs) log.Length = now;
        return logs;
    }

    /// <summary>The song rendered once through its order, plus <paramref name="tailSeconds"/> for the last notes to ring out.</summary>
    public static float[] Render(Song song, double tailSeconds = 1, double maxSeconds = MaxSeconds)
    {
        ArgumentNullException.ThrowIfNull(song);
        long ticks = Math.Min(song.LengthTicks(), (long)(maxSeconds * song.TickHz));
        long frames = (long)Math.Ceiling(ticks * SoundChip.Rate / song.TickHz + tailSeconds * SoundChip.Rate);
        var p = new SongPlayer(song);
        var buf = new float[frames * 2];
        p.Render(buf);
        return buf;
    }

    /// <summary>The song as a WAV file.</summary>
    public static byte[] Wav(Song song) => WavFile.Write(Render(song));

    /// <summary>The song as a VGM file; <paramref name="skipped"/> gets the chips and parts it could not hold.</summary>
    public static byte[] Vgm(Song song, List<string>? skipped = null)
    {
        var logs = Logs(song, out long loop);
        return VgmFile.Write(logs, song.Title, song.Author, "", loop, skipped);
    }

    /// <summary>The song's 2A03 as an NSF (the song's first 2A03 chip; its tick rate is the NSF's play rate).</summary>
    public static byte[] Nsf(Song song)
    {
        ArgumentNullException.ThrowIfNull(song);
        int chip = song.Chips.FindIndex(c => c.Kind == ChipKind.Apu2A03);
        if (chip < 0) throw new InvalidOperationException("The song has no 2A03 to put in an NSF.");
        var logs = Logs(song, out long loop);
        var log = logs[chip].Retimed(song.TickHz);
        return NsfExport.Build(log, song.TickHz, song.Title, song.Author, "", loop < 0 ? -1 : (long)Math.Round(loop * song.TickHz / SoundChip.Rate));
    }
}
