using System.Globalization;
using NesCore.Systems;

namespace NesCore;

/// <summary>
/// The rewind settings both apps share: how often each console is captured and how much memory the history may take on a
/// desktop and on a phone, what the settings show about it, and the save-state side of "Save states keep rewind history"
/// (<see cref="StateHistoryChunk"/>).
/// </summary>
public static class RewindPlan
{
    /// <summary>Frames between snapshots: 1 (real-time reverse play), except the consoles whose state is near a megabyte: a 32X
    /// state is ~680 KB (SDRAM and both frame buffers), a Sega CD one ~1 MB (program RAM, Word RAM, PCM RAM), an FM Towns one
    /// 0.4-1 MB (its non-zero memory pages), a PlayStation one 1-3 MB (RAM, VRAM, sound RAM), a Nintendo 64 one 3-9 MB (RDRAM's
    /// non-zero pages), a Saturn one up to ~5 MB (the non-zero pages of work RAM, the VRAMs, the frame buffers and sound RAM;
    /// from the memory sizes, unverified in a game). Phones take them less often.</summary>
    public static int Interval(ConsoleSystem system, bool phone) => system switch
    {
        ConsoleSystem.FmTowns => phone ? 4 : 3,
        ConsoleSystem.PlayStation => phone ? 6 : 4,
        ConsoleSystem.Nintendo64 => phone ? 8 : 6,
        ConsoleSystem.Saturn => phone ? 6 : 4,
        ConsoleSystem.Sega32X or ConsoleSystem.SegaCd => phone ? 3 : 2,
        _ => 1,
    };

    /// <summary>The most the compressed history may take: 256 MB on a desktop, 96 MB on a phone. A 10-minute NES history needs
    /// a few tens of megabytes; past the budget the oldest history goes, so a long setting keeps less on a big console.</summary>
    public static long Budget(bool phone) => (phone ? 96L : 256L) * 1024 * 1024;

    /// <summary>"30 s", "2 min".</summary>
    public static string LengthName(int seconds) => seconds < 60 ? seconds.ToString(CultureInfo.InvariantCulture) + " s"
        : (seconds / 60).ToString(CultureInfo.InvariantCulture) + " min";

    /// <summary>"1×" ... "8×".</summary>
    public static string SpeedName(int speed) => speed.ToString(CultureInfo.InvariantCulture) + "×";

    static string Mb(long bytes) => bytes < 10L << 20
        ? (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB"
        : (bytes >> 20).ToString(CultureInfo.InvariantCulture) + " MB";

    /// <summary>
    /// What a history of <paramref name="seconds"/> costs the running game, for the settings: "This game: about 12 MB for 5 min
    /// (snapshot 15 KB, 310 bytes each compressed)", with the cap when the budget cuts it short; how to get a figure when there is
    /// no measurement yet.
    /// </summary>
    public static string MemoryText(RewindBuffer? rb, int seconds, long budget)
    {
        long est = rb?.EstimateBytes(seconds) ?? -1;
        if (rb == null || est < 0) return "Memory: measured once a game has run a few seconds with rewind on (at most " + Mb(budget) + ").";
        double per = (double)rb.HistoryBytes / Math.Max(1, rb.Count - 1);
        string each = per < 1024 ? ((int)per).ToString(CultureInfo.InvariantCulture) + " bytes" : (per / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        string text = "This game: about " + Mb(est) + " for " + LengthName(seconds) + " (snapshot " + (rb.SnapshotBytes / 1024).ToString(CultureInfo.InvariantCulture)
            + " KB, " + each + " each compressed)";
        double full = per * (seconds * 60.0 / rb.Interval);
        if (full > budget) text += "; capped at " + Mb(budget) + ": keeps about " + LengthName(Math.Max(1, (int)(budget / per * rb.Interval / 60)));
        return text + ".";
    }

    /// <summary>What "Save states keep rewind history" adds to a state of the running game now ("Each state of this game adds up to 3.1 MB now").</summary>
    public static string StateText(RewindBuffer? rb) => rb == null || rb.Count < 2
        ? "Each state also stores the rewind history (its size depends on the game and the history length)."
        : "Each state of this game adds up to " + Mb(rb.HistoryBytes) + " now (the history; compressed again in the file).";

    /// <summary>The state file to write: <paramref name="state"/> alone, or with the history when <paramref name="keep"/> is on
    /// and there is one (call between frames, under the emulation lock).</summary>
    public static byte[] StateFile(byte[] state, IConsoleCore core, RewindBuffer? rb, bool keep)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (!keep || rb == null) return state;
        var hist = rb.Export(core);
        return hist == null ? state : StateHistoryChunk.Append(state, hist);
    }

    /// <summary>
    /// After a state file's console state was loaded into <paramref name="core"/>: its history as a new buffer, or null (no
    /// history in the file, or one that does not fit: <paramref name="note"/> then says why, for a notice).
    /// </summary>
    public static RewindBuffer? AfterLoad(IConsoleCore core, ReadOnlyMemory<byte>? history, int version, int seconds, long budget, out string? note)
    {
        ArgumentNullException.ThrowIfNull(core);
        note = null;
        if (version > StateHistoryChunk.Version) { note = "This state's rewind history was made by a newer version: loaded without it"; return null; }
        if (history is not { } h) return null;
        try
        {
            var data = StateHistoryChunk.Inflate(h, budget + (budget >> 2));
            var rb = RewindBuffer.Import(core, data, seconds, budget, out var why);
            if (rb == null) note = "This state's rewind history was not loaded: " + why;
            return rb;
        }
        catch (InvalidDataException e) { note = "This state's rewind history was not loaded: " + e.Message; return null; }
    }
}
