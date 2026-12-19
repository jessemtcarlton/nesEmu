namespace NesCore.Systems;

/// <summary>
/// Run-ahead (RetroArch-style input-lag reduction, single instance) and silent re-simulation, for any core.
///
/// One host frame = one REAL frame (its audio is kept, its state is the timeline) followed by N SPECULATIVE frames run with the
/// same input from a raw snapshot; the picture of the last speculative frame is what gets presented, then the snapshot is
/// restored. A game that reacts to input k frames late therefore shows the reaction up to N frames earlier. The timeline never
/// sees the speculative frames: the whole state rolls back (RAM, battery RAM, disk, counters), their audio is dropped at the
/// source and script hooks are detached (<see cref="IConsoleCore.BeginSpeculation"/>). Hosts don't use it in netplay. The
/// frame buffer is not state, so it keeps the speculative picture after the restore.
/// </summary>
public static class RunAhead
{
    /// <summary>
    /// Runs one real frame and then <paramref name="ahead"/> (0-4 sensible) speculative frames with the input already applied,
    /// leaves the last speculative picture in the frame buffer and restores the state right after the real frame, using
    /// <paramref name="snapshot"/> as the reused buffer. The queued audio is exactly the real frame's. Returns like
    /// <see cref="IConsoleCore.RunFrame"/>; falls back to a plain frame when the core can't run ahead now.
    /// </summary>
    public static bool RunFrame(IConsoleCore core, int ahead, MemoryStream snapshot)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (ahead <= 0 || !core.CanRunAhead) return core.RunFrame();
        if (!core.RunFrame()) return false;
        core.SaveStateRaw(snapshot);
        core.BeginSpeculation();
        try
        {
            for (int i = 0; i < ahead; i++) core.RunFrame();
        }
        finally
        {
            core.LoadStateRaw(new ReadOnlyMemory<byte>(snapshot.GetBuffer(), 0, (int)snapshot.Length), keepAudio: true);
            core.EndSpeculation();
        }
        return true;
    }

    /// <summary>
    /// Runs <paramref name="body"/> (rollback netplay re-simulating frames that were already shown) like run-ahead speculation:
    /// audio dropped at the source, script hooks detached, <see cref="IConsoleCore.Speculating"/> set. Unlike run-ahead the state
    /// is NOT restored afterwards: the re-simulated timeline is the real one.
    /// </summary>
    public static void RunSilently(IConsoleCore core, Action body)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(body);
        core.BeginSpeculation();
        try { body(); }
        finally { core.EndSpeculation(); }
    }
}
