using System.Globalization;
using NesCore.Nsf;

namespace NesEmu;

/// <summary>
/// The NSF player view of both desktop apps (the Windows app's NsfPlayerView, the cross-platform app's NsfPlayerPanel): the
/// file's header lines, the track list, the channel switches, the time and A-B lines, the clip light's text, Add to playlist
/// and WAV export, and every tip. The playing itself is <see cref="NsfPlayer"/> through the host (EmulatorHost.Nsf.cs).
/// </summary>
public sealed class NsfPlayerModel(EmulatorHost host)
{
    // ---- texts
    public const string PrevTip = "Play the previous song of the file.";
    public const string PlayTip = "Pause or resume the song.";
    public const string NextTip = "Play the next song of the file.";
    public const string RepeatTip = "After a song: stop at the end of the file, play the file again, or play the same song again.";
    public const string ExportTip = "Write the song that is playing to a WAV file.";
    public const string ViewerTip = "Open the audio viewer: each sound channel's wave and level.";
    public const string AddTip = "Add the song that is playing to a playlist file (.m3u): an existing one or a new one.";
    public const string AbTip = "A–B loop: the first click sets A here, the second sets B, the third clears. Right-click the bar to set A or B anywhere.";
    public const string ClipExportTip = "Save the A–B part of the track as a WAV file.";
    public const string TimelineTip = "Click or drag to seek; right-click for loop points; arrow keys move 5 s. Red marks: the output clips there.";
    public const string ChannelTip = "Untick to mute this sound channel.";
    public const string AddTitle = "Add the track to a playlist (choose an existing list or name a new one)";
    public static readonly (string Header, double Width, string Tip)[] Columns =
    [
        ("#", 36, "The song's number in the file."), ("Title", 300, "The song's title, when the file names it."), ("Length", 64, "How long the song plays, when the file says."),
    ];
    static readonly string[] ApuNames = ["Pulse 1", "Pulse 2", "Triangle", "Noise", "DMC"];

    /// <summary>One channel switch: the APU's mute bit, or an expansion chip's; whether it has a level meter (the APU channels,
    /// and the first chip row for the expansion sum); the tap channel the meter reads.</summary>
    public sealed record Channel(string Name, int ApuBit, NsfChips Chip, bool Meter, int TapChannel);

    public NsfPlayer? Player => host.Nsf;

    public static string ChipName(NsfChips c) => c switch
    {
        NsfChips.Vrc6 => "VRC6", NsfChips.Vrc7 => "VRC7", NsfChips.Fds => "FDS", NsfChips.Mmc5 => "MMC5",
        NsfChips.N163 => "Namco 163", NsfChips.Sunsoft5B => "Sunsoft 5B", _ => c.ToString(),
    };

    static IEnumerable<NsfChips> Chips(NsfFile f) => Enum.GetValues<NsfChips>().Where(c => c != NsfChips.None && c != NsfChips.Vt02 && (f.Chips & c) != 0);

    /// <summary>The header: title, artist, copyright line, the format line, and the file's notes (the title's tip).</summary>
    public (string Title, string Artist, string Copyright, string Info, string Notes) Header(NsfPlayer p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var f = p.File;
        var chips = Chips(f).Select(ChipName).ToList();
        string info = $"{(f.IsNsfe ? "NSFe" : f.Version >= 2 ? "NSF2" : "NSF")} · {f.SongCount} song{(f.SongCount == 1 ? "" : "s")} · "
            + $"{(host.Nes.Region == NesCore.Region.Pal ? "PAL" : "NTSC")}{(f.Dual ? " (dual)" : "")} · play {(1_000_000.0 / f.SpeedFor(host.Nes.Region)).ToString("0.##", CultureInfo.InvariantCulture)} Hz"
            + (chips.Count > 0 ? " · " + string.Join(" + ", chips) : " · 2A03 only");
        return (f.Title.Length > 0 ? f.Title : Path.GetFileNameWithoutExtension(host.RomPath ?? "NSF"), f.Artist.Length > 0 ? f.Artist : "Unknown artist",
            f.Copyright + (f.Ripper.Length > 0 ? $"   (ripped by {f.Ripper})" : ""), info, f.Text);
    }

    /// <summary>The track list in play order: number, title (with the author and "(SFX)"), length.</summary>
    public static List<string[]> Tracks(NsfPlayer p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var f = p.File;
        var rows = new List<string[]>();
        for (int i = 0; i < p.Order.Length; i++)
        {
            int song = p.Order[i];
            string label = f.TrackLabel(song);
            string? author = song < f.TrackAuthors.Length ? f.TrackAuthors[song] : null;
            if (!string.IsNullOrWhiteSpace(author)) label += " — " + author;
            if (f.SoundEffects?.Contains(song) == true) label += " (SFX)";
            rows.Add([(i + 1).ToString(CultureInfo.InvariantCulture), label, p.HasKnownLength(song) ? NsfPlayer.FormatTime(p.LengthMs(song)) : ""]);
        }
        return rows;
    }

    /// <summary>The channel switches: the five APU channels, then the file's expansion chips.</summary>
    public static List<Channel> Channels(NsfFile f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var l = new List<Channel>();
        for (int i = 0; i < ApuNames.Length; i++) l.Add(new Channel(ApuNames[i], i, NsfChips.None, true, i));
        bool first = true;
        foreach (var c in Chips(f)) { l.Add(new Channel(ChipName(c), -1, c, first, 5)); first = false; }
        return l;
    }

    /// <summary>Whether a channel plays now (the audio viewer can switch them too).</summary>
    public bool IsOn(Channel c)
    {
        ArgumentNullException.ThrowIfNull(c);
        lock (host.EmuLock) return c.ApuBit >= 0 ? (host.Nes.Apu.MuteMask & (1 << c.ApuBit)) == 0 : (host.Nsf?.Mapper.ChipMuteMask & (int)c.Chip) is null or 0;
    }

    /// <summary>Mutes the channels that are off (the rest of the APU's mute bits are kept).</summary>
    public void SetMutes(IEnumerable<(Channel Channel, bool On)> switches)
    {
        ArgumentNullException.ThrowIfNull(switches);
        int apu = 0, chips = 0;
        foreach (var (c, on) in switches) if (!on) { if (c.ApuBit >= 0) apu |= 1 << c.ApuBit; else chips |= (int)c.Chip; }
        lock (host.EmuLock)
        {
            host.Nes.Apu.MuteMask = (host.Nes.Apu.MuteMask & 0x20) | apu;
            if (host.Nsf != null) host.Nsf.Mapper.ChipMuteMask = chips;
        }
    }

    /// <summary>The time line: "1:23 / 2:30" (or "/ ∞" when the track repeats), at <paramref name="atMs"/> while dragging.</summary>
    public static string TimeText(NsfPlayer p, double? atMs, double total)
    {
        ArgumentNullException.ThrowIfNull(p);
        return NsfPlayer.FormatTime(atMs ?? p.ElapsedMs) + (p.Repeat == NsfRepeat.One ? " / ∞" : " / " + NsfPlayer.FormatTime(total));
    }

    /// <summary>The track's length for the bar: the known length, or where the background scan found the end.</summary>
    public static double TotalMs(NsfPlayer p)
    {
        ArgumentNullException.ThrowIfNull(p);
        double total = p.TotalMs(p.Song);
        return p.Scan is { Done: true, EndMs: > 0 } scan ? Math.Max(total, scan.EndMs) : total;
    }

    public static string AbText(NsfPlayer p) => p is { Looping: true } ? "Clear A–B" : p?.LoopA != null ? "Set B" : "A–B";

    public string PlayText(NsfPlayer p) => host.Paused || p is { Stopped: true } ? "▶ Play" : "⏸ Pause";

    /// <summary>The clip light's tip: how often the output clipped in this track and where.</summary>
    public static string ClipTip(NsfPlayer p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return p.ClipCount == 0 ? "Lights when the output goes past full scale (no clipping in this track so far)."
            : string.Create(CultureInfo.InvariantCulture, $"{p.ClipCount:N0} clipped sample{(p.ClipCount == 1 ? "" : "s")} in this track, the last at {NsfPlayer.FormatTime(p.LastClipMs)}.")
              + (p.Scan is { TotalClips: > 0 } s ? string.Create(CultureInfo.InvariantCulture, $" Whole track: {s.TotalClips:N0} (red marks).") : "");
    }

    // ---- actions
    /// <summary>Play: a stopped list starts again (from the start after its last track); otherwise pause or resume.</summary>
    public void PlayPause(Action togglePause)
    {
        ArgumentNullException.ThrowIfNull(togglePause);
        if (host.Nsf is { Stopped: true } p) host.NsfPlay(p.Index == p.Order.Length - 1 ? 0 : p.Index);
        else togglePause();
    }

    /// <summary>The A–B button: sets A, then B, then clears. A status line when B would come before A, else null.</summary>
    public string? CycleAb()
    {
        bool refused = false;
        host.NsfDoQuiet(p =>
        {
            if (p.Looping) p.ClearLoop();
            else if (p.LoopA == null) p.SetLoopA(p.ElapsedMs);
            else { p.SetLoopB(p.ElapsedMs); refused = p.LoopB == null; } // B at or before A is not set
        });
        return refused ? "Loop point B must be after A" : null;
    }

    /// <summary>Where Add to playlist starts: the NSF's folder.</summary>
    public string? PlaylistFolder => Path.GetDirectoryName(host.RomPath ?? "");

    /// <summary>Adds the playing track (its song, title, length and fade) to the playlist <paramref name="listPath"/>, new or
    /// existing, in the music player's extended format. The status line; throws <see cref="InvalidDataException"/>,
    /// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> with the reason.</summary>
    public string AddToPlaylist(string listPath)
    {
        var p = host.Nsf ?? throw new InvalidOperationException("No NSF is playing");
        string rom = host.RomPath ?? throw new InvalidOperationException("No NSF is playing");
        int song = p.Song;
        host.AddToPlaylist(listPath, rom, song, p.File.TrackLabel(song), p.HasKnownLength(song) ? p.LengthMs(song) : -1, p.File.TrackFade(song));
        return $"Added \"{p.File.TrackLabel(song)}\" to {Path.GetFileName(listPath)}";
    }

    /// <summary>What an export writes: the file's data, the song, its label, the mutes in effect and a file name (with the clip's times).</summary>
    public readonly record struct ExportJob(byte[] Data, int Song, string Label, int ApuMute, int ChipMute, double? FromMs, double? ToMs, string FileName);

    /// <summary>The export of the playing track, or of its A–B part when <paramref name="clip"/> (null when none plays or no loop is set).</summary>
    public ExportJob? Export(bool clip)
    {
        var p = host.Nsf;
        if (p == null || (clip && !p.Looping)) return null;
        double? from = clip ? p.LoopA : null, to = clip ? p.LoopB : null;
        int song = p.Song, pos = p.Index;
        string label = p.File.TrackLabel(song);
        string name = $"{(p.File.Title.Length > 0 ? p.File.Title : Path.GetFileNameWithoutExtension(host.RomPath ?? "nsf"))} - {pos + 1:00} {label}";
        if (clip) name += $" ({NsfPlayer.FormatTime(from!.Value).Replace(':', '.')}-{NsfPlayer.FormatTime(to!.Value).Replace(':', '.')})";
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        int apu, chip;
        lock (host.EmuLock) { apu = host.Nes.Apu.MuteMask & 0x1F; chip = p.Mapper.ChipMuteMask; }
        return new ExportJob(p.File.Raw, song, label, apu, chip, from, to, name + ".wav");
    }

    /// <summary>Renders an export to <paramref name="path"/> (a worker thread): the status line. <paramref name="progress"/> gets
    /// the percentage; cancelling returns "Export cancelled".</summary>
    public static string RunExport(ExportJob job, string path, Action<int> progress, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(progress);
        const int Rate = 44100;
        int last = -1;
        var samples = NsfPlayer.Render(job.Data, job.Song, Rate, muteMask: job.ApuMute, chipMute: job.ChipMute, progress: f =>
        {
            int pct = (int)(f * 100);
            if (pct != last) { last = pct; progress(pct); }
            return !cancel.IsCancellationRequested;
        }, fromMs: job.FromMs ?? -1, toMs: job.ToMs ?? -1);
        if (cancel.IsCancellationRequested) return "Export cancelled";
        using (var fs = File.Create(path)) NsfPlayer.WriteWav(fs, samples, Rate);
        return $"Exported {NsfPlayer.FormatTime(samples.Length * 1000.0 / Rate)} to {Path.GetFileName(path)}";
    }

    public static string ExportingText(ExportJob job, int pct) => $"Exporting \"{job.Label}\"… {pct}%";
}
