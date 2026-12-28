using NesCore;
using NesCore.Systems;

/// <summary>
/// coretest: the rewind settings (speeds and fast-forward scrubbing, the history length, the memory budget) on the test core, and
/// "Save states keep rewind history" (RewindPlan.StateFile / AfterLoad, StateHistoryChunk) on every core GbRewind runs on.
/// </summary>
static partial class CoreTest
{
    /// <summary>Each speed (and each with fast-forward held) steps back exactly its snapshots per shown frame: the state is the
    /// one that many frames back and the picture the frame after it.</summary>
    static void RewindSpeeds()
    {
        foreach (bool scrub in new[] { false, true })
            foreach (int speed in RewindBuffer.Speeds)
            {
                var core = new TestCore();
                var rw = new RewindBuffer(seconds: 10);
                var hash = new uint[401]; var pic = new uint[401];
                for (int k = 1; k <= 400; k++) { core.ApplyInput(Script(k)); core.RunFrame(); hash[k] = core.StateHash(); pic[k] = FbHash(core); rw.Capture(core); }
                int steps = RewindBuffer.StepsPerFrame(speed, scrub), at = 400;
                bool ok = steps == speed * (scrub ? RewindBuffer.ScrubFactor : 1);
                for (int t = 0; t < 5 && ok; t++)
                {
                    at -= steps;
                    ok = rw.StepBack(core, false, steps) && core.StateHash() == hash[at] && FbHash(core) == pic[at + 1] && rw.Count == at;
                }
                Check(ok, $"rewind at {speed}x{(scrub ? " with fast-forward held" : "")}: {steps} frames per shown frame, 5 shown frames land on frame {at}");
            }
        Check(RewindBuffer.ValidSpeed(3) is 2 or 4 && RewindBuffer.ValidSpeed(100) == 8 && RewindBuffer.ValidLength(0) == 30 && RewindBuffer.ValidLength(10000) == 600,
            "rewind: settings outside the offered speeds / lengths come back to the nearest one");
    }

    /// <summary>The history holds exactly the length asked for (snapshots at 60 per second), a shorter length drops the oldest and
    /// keeps the rest usable, a longer one keeps what is there and grows.</summary>
    static void RewindLength()
    {
        var core = new TestCore();
        var rw = new RewindBuffer(seconds: 2);
        var hash = new uint[601];
        for (int k = 1; k <= 600; k++) { core.ApplyInput(Script(k)); core.RunFrame(); hash[k] = core.StateHash(); rw.Capture(core); }
        Check(rw.Count == 120 && Math.Abs(rw.SecondsAvailable - 2) < 1e-9, $"rewind length 2 s: {rw.Count} snapshots ({rw.SecondsAvailable:0.00} s) after 600 frames");
        int n = 0;
        while (rw.StepBack(core)) n++;
        Check(n == 119 && core.StateHash() == hash[481], $"rewind length 2 s: {n} steps back reach frame 481, the oldest kept");
        var r2 = new RewindBuffer(seconds: 5);
        var c2 = new TestCore();
        for (int k = 1; k <= 400; k++) { c2.ApplyInput(Script(k)); c2.RunFrame(); hash[k] = c2.StateHash(); r2.Capture(c2); }
        r2.Reconfigure(1, r2.MemoryBudget);
        bool shrunk = r2.Count == 60;
        r2.Reconfigure(30, r2.MemoryBudget);
        for (int k = 401; k <= 500; k++) { c2.ApplyInput(Script(k)); c2.RunFrame(); hash[k] = c2.StateHash(); r2.Capture(c2); }
        int m = 0; bool same = true;
        while (r2.StepBack(c2)) { m++; if (c2.StateHash() != hash[500 - m]) same = false; }
        Check(shrunk && r2.Count == 1 && m == 159 && same && c2.StateHash() == hash[341],
            $"rewind length 5 s -> 1 s keeps the newest 60; -> 30 s keeps them and grows ({m} steps, every state right)");
    }

    /// <summary>The compressed history never takes more than the budget: past it the oldest goes, the rest still rewinds exactly;
    /// the estimate is within the budget; compression keeps far more than raw snapshots would.</summary>
    static void RewindMemoryCap(Func<IConsoleCore?> make, string sys)
    {
        var core = make()!;
        const long budget = 1 << 20;
        var rw = new RewindBuffer(600, 1, budget);
        var hash = new uint[3001];
        long peakHist = 0, peakUsed = 0;
        for (int k = 1; k <= 3000; k++)
        {
            core.ApplyInput(GbScript(k)); core.RunFrame(); hash[k] = core.StateHash(); rw.Capture(core);
            peakHist = Math.Max(peakHist, rw.HistoryBytes); peakUsed = Math.Max(peakUsed, rw.MemoryUsed);
        }
        int raw = rw.SnapshotBytes, held = rw.Count;
        bool ok = true;
        for (int s = 1; s <= 30 && ok; s++) ok = rw.StepBack(core) && core.StateHash() == hash[3000 - s];
        long est = rw.EstimateBytes(600);
        Check(peakHist <= budget && peakUsed <= budget + 6L * raw + 4L * 36000 * (2 + core.Input.Ports.Count) && ok && est > 0 && est <= budget + 3L * raw,
            $"{sys}: 10 min in a 1 MB budget: history at most {peakHist / 1024} KB, all memory at most {peakUsed / 1024} KB, {held} snapshots of {raw} bytes kept, rewinds exactly, estimate {est / 1024} KB");
        Check(held == 3000 || held > budget / Math.Max(1, raw), $"{sys}: compression keeps {held} snapshots where raw ones would fit {budget / Math.Max(1, raw)}");
    }

    /// <summary>
    /// "Save states keep rewind history" on a core: the state file is the plain state followed by the history section; split, the
    /// state is byte for byte the plain one; loaded into a fresh console with its history, rewinding past the save point gives the
    /// same states and pictures as the original run. A history whose console differs (another build) or that is damaged is refused
    /// with a reason and the state still loads; with the setting off the file is the plain state.
    /// </summary>
    static void StateHistory(Func<IConsoleCore?> make, string sys)
    {
        var a = make()!;
        var rw = new RewindBuffer(10);
        var hash = new uint[181]; var pic = new uint[181];
        for (int k = 1; k <= 180; k++) { a.ApplyInput(GbScript(k)); a.RunFrame(); hash[k] = a.StateHash(); pic[k] = FbHash(a); rw.Capture(a); }
        byte[] state = a.SaveState();
        Check(ReferenceEquals(RewindPlan.StateFile(state, a, rw, false), state), $"{sys}: setting off: the state file is the plain state");
        byte[] file = RewindPlan.StateFile(state, a, rw, true);
        StateHistoryChunk.Split(file, out var st, out var hist, out int ver);
        StateHistoryChunk.Split(state, out var plain, out var noHist, out int noVer);
        Check(file.Length > state.Length && st.AsSpan().SequenceEqual(state) && hist != null && ver == StateHistoryChunk.Version
            && ReferenceEquals(plain, state) && noHist == null && noVer == 0,
            $"{sys}: the file is the plain state ({state.Length} bytes) + the history section ({file.Length - state.Length} bytes); a plain state has none");
        var b = make()!;
        b.LoadState(st);
        var rb = RewindPlan.AfterLoad(b, hist, ver, 10, 64L << 20, out var note);
        bool ok = rb != null && note == null && rb.Count == rw.Count && b.StateHash() == hash[180];
        for (int k = 180; k > 120 && ok; k--)
            ok = rb!.StepBack(b) && b.StateHash() == hash[k - 1] && FbHash(b) == pic[k];
        Check(ok, $"{sys}: state with history round trip: loaded into a fresh console, 60 steps back past the save point equal the original run{(note != null ? " (" + note + ")" : "")}");
        var c = make()!;
        c.LoadState(st);
        c.RunFrame(); // not the saved console any more: as a state from another build would be
        var other = RewindPlan.AfterLoad(c, hist, ver, 10, 64L << 20, out var otherNote);
        var damaged = file.ToArray();
        damaged[state.Length + (file.Length - state.Length) / 2] ^= 0x5A;
        StateHistoryChunk.Split(damaged, out var dst, out var dhist, out int dver);
        var d = make()!;
        d.LoadState(dst);
        var bad = RewindPlan.AfterLoad(d, dhist, dver, 10, 64L << 20, out var badNote);
        var newer = RewindPlan.AfterLoad(d, dhist, StateHistoryChunk.Version + 1, 10, 64L << 20, out var newerNote);
        Check(other == null && otherNote != null && otherNote.Contains("another build", StringComparison.Ordinal) && bad == null && badNote != null
            && newer == null && newerNote != null && dst.AsSpan().SequenceEqual(state),
            $"{sys}: a history that does not fit is refused, the state still loads: \"{otherNote}\" / \"{badNote}\"");
    }
}
