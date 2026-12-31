using NesCore.Inspect.Cpu;
using NesCore.Systems;

/// <summary>
/// cpudebugtest, the processors added last: the Super NES's Super FX, the Virtual Boy's V810, the Pokémon mini's S1C88, the 32X's
/// two SH-2s, the FM Towns's 386, the Game &amp; Watch SM510 / SM-5A, the Jaguar's 68000, GPU and DSP, the PlayStation's R3000A and the Saturn's two SH-2s. Each runs a tiny program of
/// its own (in RAM or a synthetic cartridge, never a game) through the same checks as the extras (<see cref="Extras(Probe, ICpuDebugger, Action)"/>),
/// read and write breakpoints and run to cursor (<see cref="AccessSteps"/>), and a twin run shows that a session whose breakpoints
/// never stop changes nothing (<see cref="IdleTwin"/>).
/// </summary>
static partial class CpuDebugTest
{
    /// <summary>Runs the probes; <paramref name="only"/> keeps those whose name it contains ("superfx,v810,pm,sh2,towns,gw,jaguar,ps1,saturn";
    /// null: all).</summary>
    static void More(string? only = null)
    {
        bool Run(string name) => only == null || only.Split(',').Contains(name);
        if (Run("superfx")) MoreSuperFx(); // CpuDebugTest.SuperFx.cs
        if (Run("v810")) MoreV810(); // CpuDebugTest.V810.cs
        if (Run("pm")) MorePm(); // CpuDebugTest.Pm.cs
        if (Run("sh2")) MoreSh2(); // CpuDebugTest.Sh2.cs
        if (Run("towns")) MoreTowns(); // CpuDebugTest.Towns.cs
        if (Run("gw")) MoreGw(); // CpuDebugTest.Gw.cs
        if (Run("jaguar")) MoreJaguar(); // CpuDebugTest.Jaguar.cs
        if (Run("ps1")) MorePs1(); // CpuDebugTest.Ps1.cs
        if (Run("saturn")) MoreSaturn(); // CpuDebugTest.Saturn.cs
    }

    /// <summary>Two consoles made alike run <paramref name="frames"/> frames, one with a debugger session on processor
    /// <paramref name="cpu"/> whose execute breakpoint (at <paramref name="never"/>) and read and write breakpoints (on
    /// <paramref name="watchStart"/>-<paramref name="watchEnd"/>, with a condition <paramref name="neverHolds"/> that never holds)
    /// never stop: the session makes every processor report its accesses and see every instruction, and the two must end in the
    /// same state.</summary>
    static void IdleTwin(string who, Func<(IConsoleCore Core, ICpuDebugger Debugger, Action Frame)> make, int cpu, long never,
        long watchStart, long watchEnd, string neverHolds, int frames = 30)
    {
        var (plain, _, plainFrame) = make();
        var (used, dbg, usedFrame) = make();
        var s = new CpuDebugSession(dbg, null);
        var hook = s.Hooks[cpu];
        hook.Add(CpuBreakKind.Exec, never, never);
        hook.Add(CpuBreakKind.Write, watchStart, watchEnd, neverHolds);
        hook.Add(CpuBreakKind.Read, watchStart, watchEnd, neverHolds);
        bool watching = hook.WatchesAccess;
        // on a thread of its own, so that a breakpoint that does stop fails the check instead of waiting for ever
        var run = new Thread(() => { for (int f = 0; f < frames; f++) { plainFrame(); usedFrame(); } }) { IsBackground = true, Name = "cpudebugtest twin" };
        run.Start();
        bool finished = run.Join(300_000);
        int stops = s.StopCount;
        // the save state with the session still attached, then after it is released
        uint attached = finished ? used.StateHash() : 0;
        s.Release();
        if (!finished) run.Join(20_000);
        uint a = plain.StateHash(), b = used.StateHash();
        Check(finished && watching && stops == 0 && a == b && attached == b,
            $"{who}: {frames} frames with breakpoints set that never stop leave the console exactly as without the debugger"
             + (finished ? $" (stops {stops}, state {a:X8} / {b:X8}, {attached:X8} attached)" : " (the frames did not finish in 5 minutes)"));
    }
}
