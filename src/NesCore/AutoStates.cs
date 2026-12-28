using System.Globalization;

namespace NesCore;

/// <summary>
/// Automatic save states, shared by both apps. They sit next to the numbered slots ("Game.ss0" .. "Game.ss9") under names of
/// their own, so they never take a slot the user chose: "Game.ssauto" is written when the game is closed (Close game, opening
/// another game, quitting the app), "Game.ssauto1" .. "Game.ssauto3" by the periodic autosave, which writes the empty or the
/// oldest of the three. They are ordinary states (the same format, versioned the same way, with the same thumbnail sidecar),
/// written atomically (temporary file, then replace), so a failed write leaves the previous one as it was.
/// </summary>
public static class AutoStates
{
    /// <summary>File suffix of the state written when the game is closed.</summary>
    public const string CloseSuffix = ".ssauto";
    /// <summary>How many rotating periodic auto states a game keeps.</summary>
    public const int PeriodicCount = 3;
    /// <summary>The periodic autosave's choices in minutes (0 = off) and the default.</summary>
    public static readonly int[] IntervalChoices = [0, 1, 2, 5, 10];
    public const int DefaultIntervalMinutes = 5;

    /// <summary>Index 0 is the "on close" state, 1..<see cref="PeriodicCount"/> the periodic ones.</summary>
    public static string Suffix(int index) => index == 0 ? CloseSuffix : CloseSuffix + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>The auto state file of a game identity (the save folder's path without suffix, as the numbered slots use).</summary>
    public static string PathFor(string saveBasePath, int index)
    {
        ArgumentNullException.ThrowIfNull(saveBasePath);
        if (index is < 0 or > PeriodicCount) throw new ArgumentOutOfRangeException(nameof(index));
        return saveBasePath + Suffix(index);
    }

    /// <summary>A state file suffix ("ss3", "ssauto", "ssauto2", with or without a ".mv" movie marker) that belongs to a game's
    /// saves (copying or renaming a game's files takes these along).</summary>
    public static bool IsStateSuffix(string suffix)
    {
        ArgumentNullException.ThrowIfNull(suffix);
        if (!suffix.StartsWith(".ss", StringComparison.Ordinal)) return false;
        var rest = suffix[3..];
        if (rest.EndsWith(".mv", StringComparison.Ordinal)) rest = rest[..^3];
        if (rest.StartsWith("auto", StringComparison.Ordinal))
        {
            rest = rest[4..];
            return rest.Length == 0 || (rest.Length == 1 && rest[0] >= '1' && rest[0] <= '0' + PeriodicCount);
        }
        return rest.Length > 0 && rest.All(char.IsAsciiDigit);
    }

    /// <summary>Which periodic auto state to write next: the first that does not exist, else the oldest.</summary>
    public static int NextPeriodic(Func<int, DateTime?> timeOf)
    {
        ArgumentNullException.ThrowIfNull(timeOf);
        int best = 1;
        DateTime oldest = DateTime.MaxValue;
        for (int i = 1; i <= PeriodicCount; i++)
        {
            if (timeOf(i) is not { } t) return i;
            if (t < oldest) { oldest = t; best = i; }
        }
        return best;
    }

    /// <summary>The time an auto state was written, or null when there is none.</summary>
    public static DateTime? TimeOf(string saveBasePath, int index)
    {
        try { var p = PathFor(saveBasePath, index); return File.Exists(p) ? File.GetLastWriteTime(p) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>The existing auto states of a game, newest first: (index, file, time).</summary>
    public static List<(int Index, string Path, DateTime Time)> List(string saveBasePath)
    {
        var list = new List<(int, string, DateTime)>();
        for (int i = 0; i <= PeriodicCount; i++)
            if (TimeOf(saveBasePath, i) is { } t) list.Add((i, PathFor(saveBasePath, i), t));
        list.Sort((a, b) => b.Item3.CompareTo(a.Item3));
        return list;
    }

    /// <summary>A menu label: "Auto (on close)" or "Autosave 2", with the time it was written.</summary>
    public static string Label(int index, DateTime? time)
    {
        string name = index == 0 ? "Auto (on close)" : "Autosave " + index.ToString(CultureInfo.InvariantCulture);
        return time is { } t ? name + " - " + t.ToString("g", CultureInfo.CurrentCulture) : name + " (empty)";
    }

    /// <summary>Why no auto state is written for the running game now, or null when one may be: states are not allowed in
    /// RetroAchievements hardcore mode, a netplay client's state is the host's game, a movie being played back and the NSF player
    /// have nothing of the user's to keep, and a game held in memory only (from a netplay host) has no save identity. A music file in the
    /// music player has states like any other game: its close and periodic auto states resume its track and position.</summary>
    public static string? SkipReason(bool loaded, bool hasSaveIdentity, bool hardcore, bool netplayClient, bool moviePlaying, bool nsf)
    {
        if (!loaded) return "no game is loaded";
        if (nsf) return "NSF files play in the NSF player, which keeps no states";
        if (!hasSaveIdentity) return "this game is kept in memory only";
        if (hardcore) return "RetroAchievements hardcore mode allows no states";
        if (netplayClient) return "a netplay client keeps no states of the host's game";
        if (moviePlaying) return "a movie is playing";
        return null;
    }

    /// <summary>Writes an auto state and its thumbnail: the state through a temporary file that then replaces the old one, so a
    /// failed or cut-short write keeps the previous auto state. A stale movie marker of the slot is removed (auto states carry
    /// none). Throws <see cref="IOException"/> / <see cref="UnauthorizedAccessException"/> when the state cannot be written.</summary>
    public static void Write(string path, byte[] state, ReadOnlySpan<uint> frame, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(state);
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        Sync.SaveSync.WriteAtomic(path, state);
        try { if (File.Exists(path + ".mv")) File.Delete(path + ".mv"); }
        catch (IOException) { } // a marker that stays is checked against the movie when loaded, as for a slot
        StateThumbnail.Write(path, frame, width, height);
    }
}

/// <summary>
/// The periodic autosave's clock: counts the time the game actually runs (not while paused, in a menu or without a game) and says
/// when the next autosave is due. Fed by the emulation thread once per frame with the time since the last call; virtual time in
/// tests.
/// </summary>
public sealed class AutoSaveClock
{
    double _ran;

    /// <summary>Minutes between autosaves; 0 = off. Written by the UI thread.</summary>
    public volatile int IntervalMinutes = AutoStates.DefaultIntervalMinutes;

    /// <summary>Seconds of running time since the last autosave (or since the game started).</summary>
    public double RunningSeconds => _ran;

    /// <summary>Adds <paramref name="seconds"/> of running time (capped at one second per call, so a stall or a debugger stop
    /// does not count) and returns true when an autosave is due; the count then starts over.</summary>
    public bool Tick(double seconds, bool running)
    {
        if (running && _force) { _force = false; _ran = 0; return true; }
        int minutes = IntervalMinutes;
        if (minutes <= 0) { _ran = 0; return false; }
        if (!running || seconds <= 0) return false;
        _ran += Math.Min(seconds, 1.0);
        if (_ran < minutes * 60.0) return false;
        _ran = 0;
        return true;
    }

    /// <summary>Starts the count over (a game was opened or closed).</summary>
    public void Restart() { _ran = 0; _force = false; }

    /// <summary>Makes the next running tick due at once (tests: the periodic autosave without waiting minutes).</summary>
    public void DueNow() => _force = true;
    volatile bool _force;
}
