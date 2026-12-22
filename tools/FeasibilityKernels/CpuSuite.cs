using System.Diagnostics;
using System.Globalization;

namespace Feasibility;

/// <summary>One CPU kernel: a guest CPU, the systems it stands for, its clock and its mix.</summary>
public sealed class CpuKernel
{
    public required string Id { get; init; }
    public required string Cpu { get; init; }
    /// <summary>The systems and their clocks (MHz) this CPU stands for.</summary>
    public required string Systems { get; init; }
    /// <summary>The clock the verdict uses (the fastest system it stands for, unless noted).</summary>
    public required double ClockMHz { get; init; }
    public Func<Isa>? NewIsa { get; init; }
    public Func<ProgramEncoder>? NewEncoder { get; init; }
    public required Mix Mix { get; init; }
    public int BodyOps { get; init; } = 1024;
    /// <summary>"sh2", "68000" or "v810": also measured on that real core.</summary>
    public string? Core { get; init; }
    public bool OwnKernel => NewIsa != null;
}

/// <summary>A measurement: median and spread over repeated runs.</summary>
public sealed class CpuResult
{
    public required string Kernel { get; init; }
    public required Engine Engine { get; init; }
    public double Mips, MipsMin, MipsMax, Mhz, Cpi;
    public int Reps;
    public long Blocks;
    public double CompileMs;

    public string Line() =>
        string.Create(CultureInfo.InvariantCulture, $"{Kernel,-8} {Engine,-12} {Mips,8:F1} MIPS ({MipsMin:F1}-{MipsMax:F1})  {Mhz,8:F1} guest MHz  CPI {Cpi:F2}")
        + (Blocks > 0 ? string.Create(CultureInfo.InvariantCulture, $"  blocks {Blocks} compile {CompileMs:F1} ms") : "");
}

/// <summary>The CPU kernels, the selftest that checks the engines agree, and the measurement.</summary>
public static class CpuSuite
{
    public static readonly CpuKernel[] Kernels =
    [
        new() { Id = "r3000a", Cpu = "MIPS R3000A", Systems = "PS1 33.87; PS2 IOP 36.86", ClockMHz = 33.8688,
            NewIsa = () => new MipsIsa(MipsVariant.R3000A), NewEncoder = () => new MipsEncoder(MipsVariant.R3000A), Mix = Mixes.Int },
        new() { Id = "vr4300", Cpu = "NEC VR4300", Systems = "N64 93.75", ClockMHz = 93.75,
            NewIsa = () => new MipsIsa(MipsVariant.Vr4300), NewEncoder = () => new MipsEncoder(MipsVariant.Vr4300), Mix = Mixes.Fp },
        new() { Id = "r5900", Cpu = "Sony R5900 (EE core)", Systems = "PS2 294.912", ClockMHz = 294.912,
            NewIsa = () => new MipsIsa(MipsVariant.R5900), NewEncoder = () => new MipsEncoder(MipsVariant.R5900), Mix = Mixes.Ee },
        new() { Id = "sh2", Cpu = "Hitachi SH-2", Systems = "Saturn 2x 28.64; 32X 2x 23.01", ClockMHz = 28.6364,
            NewIsa = () => new ShIsa(false), NewEncoder = () => new ShEncoder(false), Mix = Mixes.IntNoDiv, BodyOps = 600, Core = "sh2" },
        new() { Id = "sh4", Cpu = "Hitachi SH-4", Systems = "Dreamcast 200", ClockMHz = 200,
            NewIsa = () => new ShIsa(true), NewEncoder = () => new ShEncoder(true), Mix = Mixes.Sh4, BodyOps = 600 },
        new() { Id = "gekko", Cpu = "IBM Gekko / Broadway (PowerPC 750)", Systems = "GameCube 486; Wii 729; Pippin (603) 66", ClockMHz = 486,
            NewIsa = () => new PpcIsa(), NewEncoder = () => new PpcEncoder(), Mix = Mixes.Gekko },
        new() { Id = "arm60", Cpu = "ARM60 (ARMv3)", Systems = "3DO 12.5", ClockMHz = 12.5,
            NewIsa = () => new ArmIsa(), NewEncoder = () => new ArmEncoder(), Mix = Mixes.Arm },
        new() { Id = "jagrisc", Cpu = "Jaguar GPU / DSP RISC", Systems = "Jaguar 2x 26.59", ClockMHz = 26.59,
            NewIsa = () => new JaguarIsa(), NewEncoder = () => new JaguarEncoder(), Mix = Mixes.JaguarRisc, BodyOps = 600 },
        new() { Id = "v810", Cpu = "NEC V810", Systems = "PC-FX 21.48; Virtual Boy 20", ClockMHz = 21.477, Mix = Mixes.IntNoDiv, Core = "v810" },
        new() { Id = "m68000", Cpu = "Motorola 68000 (stand-in for 68070 / 68EC020)",
            Systems = "Neo Geo CD 12; CD-i 68070 15.5; CD32 68EC020 14.18; Jaguar 13.3", ClockMHz = 15.5, Mix = Mixes.IntNoDiv,
            Core = "68000" },
    ];

    public const int SelftestIterations = 40;

    // ---------------------------------------------------------------- selftest

    /// <summary>Runs each kernel's program to its halt with every engine and checks they end in the same state (registers,
    /// PC, instruction and cycle counts, the data written); the SH-2 kernel is also checked against Sh2Core. Returns the
    /// number of failures.</summary>
    public static int Selftest(Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(log);
        int failures = 0;
        foreach (var k in Kernels)
        {
            if (!k.OwnKernel) continue;
            var body = ProgramGen.Generate(k.Mix, k.BodyOps, 77);
            string? reference = null;
            long refTime = 0, refInstr = 0;
            int refData = 0;
            foreach (var e in new[] { Engine.Interpreter, Engine.DecodeCache, Engine.Recompiler })
            {
                var isa = k.NewIsa!();
                var enc = k.NewEncoder!();
                var m = new Machine(isa, enc, body, SelftestIterations, e);
                m.Run(long.MaxValue / 4);
                string fp = m.State.Fingerprint();
                int data = m.DataHash(enc.DataBase);
                bool halted = m.Pc == m.Program.Halt;
                string line = string.Create(CultureInfo.InvariantCulture,
                    $"{k.Id,-8} {e,-12} state {fp} data {data:X8} time {m.Time} instr {m.Instructions} halted {halted} unknown {isa.Unknown}");
                bool ok = halted && isa.Unknown == 0;
                if (reference == null) { reference = fp; refTime = m.Time; refInstr = m.Instructions; refData = data; }
                else ok &= fp == reference && m.Time == refTime && m.Instructions == refInstr && data == refData;
                log((ok ? "ok   " : "FAIL ") + line);
                if (!ok) failures++;
            }
            if (k.Core == "sh2") failures += Sh2Check(k, body, log);
        }
        failures += KnownAnswers.Run(log);
        return failures;
    }

    /// <summary>Our SH decoder against Sh2Core (the 32X core's CPU, validated against the SH-2 test suites): the same
    /// program must end with the same R0-R14, T and MACL and the same data.</summary>
    static int Sh2Check(CpuKernel k, List<AOp> body, Action<string> log)
    {
        var enc = new ShEncoder(false);
        var own = new Machine(new ShIsa(false), enc, body, SelftestIterations, Engine.Interpreter);
        own.Run(long.MaxValue / 4);
        var core = new Machine("sh2", new ShEncoder(false), body, SelftestIterations);
        long budget = own.Time * 4 + 100000;
        while (core.Time < budget && (core.Pc < core.Program.Halt || core.Pc > core.Program.Halt + 4)) core.Run(core.Time + 1000);
        core.Run(core.Time + 200);
        bool ok = true;
        var sb = new System.Text.StringBuilder();
        // R15 is the stack pointer, which only the core takes from the reset vector; the programs do not use it
        for (int r = 0; r < 15; r++)
        {
            if ((uint)own.State.R[r] == core.Sh2!.R[r]) continue;
            ok = false;
            sb.Append(CultureInfo.InvariantCulture, $" R{r} {(uint)own.State.R[r]:X8}/{core.Sh2.R[r]:X8}");
        }
        if ((own.State.R[Reg.T] & 1) != (core.Sh2!.SR & 1)) { ok = false; sb.Append(" T"); }
        if ((uint)own.State.R[Reg.Macl] != core.Sh2.MACL) { ok = false; sb.Append(" MACL"); }
        if (own.DataHash(enc.DataBase) != core.DataHash(enc.DataBase)) { ok = false; sb.Append(" data"); }
        log((ok ? "ok   " : "FAIL ") + $"{k.Id,-8} vs Sh2Core: registers, T, MACL and data" + sb);
        return ok ? 0 : 1;
    }

    // ---------------------------------------------------------------- measurement

    /// <summary>Measures one kernel on one engine: <paramref name="reps"/> runs of about <paramref name="seconds"/> each after a
    /// warm-up (which also compiles the blocks).</summary>
    public static CpuResult Measure(CpuKernel k, Engine e, int reps = 5, double seconds = 0.25, int maxBlock = 64)
    {
        ArgumentNullException.ThrowIfNull(k);
        var body = ProgramGen.Generate(k.Mix, k.BodyOps, 77);
        const int forever = 1 << 30;
        Func<long> time, instr;
        Action<long> run;
        Machine? machine = null;
        VbMachine? vb = null;
        double cpiOverride = 0;
        if (e == Engine.Core && k.Core == "v810")
        {
            vb = new VbMachine(body, forever);
            // instructions are counted by single-stepping a stretch first (the V810 has no counter)
            vb.Run(200_000);
            long steps = 200_000;
            cpiOverride = vb.Step(steps) / (double)steps;
            time = () => vb.Time;
            long baseTime = vb.Time;
            instr = () => (long)((vb.Time - baseTime) / cpiOverride);
            run = vb.Run;
        }
        else
        {
            machine = e == Engine.Core
                ? new Machine(k.Core!, k.Core == "sh2" ? new ShEncoder(false) : new M68kEncoder(), body, forever)
                : new Machine(k.NewIsa!(), k.NewEncoder!(), body, forever, e, maxBlock);
            var mm = machine;
            time = () => mm.Time;
            instr = () => mm.Instructions;
            run = mm.Run;
        }
        // warm-up: at least 3 M cycles and 100 ms, then size the runs
        var sw = Stopwatch.StartNew();
        long t0 = time();
        do run(time() + 1_000_000); while (time() - t0 < 3_000_000 || sw.Elapsed.TotalMilliseconds < 100);
        double cyclesPerSecond = (time() - t0) / sw.Elapsed.TotalSeconds;
        long chunk = Math.Max(100_000, (long)(cyclesPerSecond * seconds));
        var mips = new List<double>();
        var mhz = new List<double>();
        long totalCycles = 0, totalInstr = 0;
        for (int r = 0; r < reps; r++)
        {
            long c0 = time(), i0 = instr();
            sw.Restart();
            run(c0 + chunk);
            double dt = sw.Elapsed.TotalSeconds;
            long dc = time() - c0, di = instr() - i0;
            mips.Add(di / dt / 1e6);
            mhz.Add(dc / dt / 1e6);
            totalCycles += dc;
            totalInstr += di;
        }
        mips.Sort();
        mhz.Sort();
        return new CpuResult
        {
            Kernel = k.Id, Engine = e, Mips = mips[reps / 2], MipsMin = mips[0], MipsMax = mips[^1], Mhz = mhz[reps / 2],
            Cpi = totalInstr == 0 ? 0 : totalCycles / (double)totalInstr, Reps = reps,
            Blocks = machine?.Recompiler?.BlocksCompiled ?? 0,
            CompileMs = machine?.Recompiler?.CompileTime.Elapsed.TotalMilliseconds ?? 0,
        };
    }

    /// <summary>The engines measured for a kernel.</summary>
    public static IEnumerable<Engine> EnginesOf(CpuKernel k)
    {
        if (k.OwnKernel) { yield return Engine.Interpreter; yield return Engine.DecodeCache; yield return Engine.Recompiler; }
        if (k.Core != null) yield return Engine.Core;
    }
}
