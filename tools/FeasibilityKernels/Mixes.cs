namespace Feasibility;

/// <summary>
/// The instruction mixes. No game-code profile of these CPUs is published, so the integer part follows the dynamic MIPS
/// mixes for SPECint in Hennessy and Patterson, Computer Architecture: A Quantitative Approach (appendix A: loads about a
/// quarter, stores about a tenth, conditional branches 10-20 %, calls about 1 %), the FP part their SPECfp mixes, and the
/// vector part an assumption (about 10 % SIMD in transform and lighting loops). Each abstract operation becomes 1-3 guest
/// instructions, so the guest-level mix differs a little from these weights.
/// </summary>
public static class Mixes
{
    const string HpInt = "H&P SPECint-like integer mix (loads ~25 %, stores ~10 %, branches ~15 %, calls ~1.5 %)";

    static (AKind, double)[] IntCore(double scale = 1) =>
    [
        (AKind.Alu, 30 * scale), (AKind.AluImm, 14 * scale), (AKind.Shift, 5 * scale), (AKind.Load, 22 * scale),
        (AKind.Store, 10 * scale), (AKind.Branch, 12 * scale), (AKind.Call, 1.5 * scale), (AKind.Mul, 1.5 * scale),
        (AKind.LoadIo, 1 * scale), (AKind.StoreIo, 0.5 * scale),
    ];

    public static readonly Mix Int = new() { Name = "int", Weights = [.. IntCore(), (AKind.Div, 0.2)], Basis = HpInt };

    public static readonly Mix IntNoDiv = new() { Name = "int", Weights = IntCore(), Basis = HpInt };

    public static readonly Mix Arm = new()
    {
        Name = "int+cond",
        Weights = [.. IntCore(), (AKind.CondAlu, 6)],
        Basis = HpInt + ", plus conditional instructions after compares",
    };

    public static readonly Mix Fp = new()
    {
        Name = "int+fp",
        Weights =
        [
            .. IntCore(0.7), (AKind.Div, 0.1), (AKind.FLoad, 8), (AKind.FStore, 4), (AKind.FAdd, 6), (AKind.FMul, 6),
            (AKind.FMadd, 4), (AKind.FDiv, 0.3),
        ],
        Basis = HpInt + " at 70 %, plus an H&P SPECfp-like FP part (FP loads 8, stores 4, add 6, mul 6, madd 4, div 0.3)",
    };

    public static readonly Mix Sh4 = new()
    {
        Name = "int+fp+vec",
        Weights =
        [
            .. IntCore(0.65), (AKind.FLoad, 8), (AKind.FStore, 4), (AKind.FAdd, 5), (AKind.FMul, 5), (AKind.FMadd, 4),
            (AKind.FDiv, 0.2), (AKind.VDot, 2), (AKind.VXform, 3),
        ],
        Basis = "the FP mix plus FIPR 2 / FTRV 3 (an assumed transform-and-lighting share)",
    };

    public static readonly Mix Ee = new()
    {
        Name = "int+fp+vec+mmi",
        Weights =
        [
            .. IntCore(0.6), (AKind.Div, 0.1), (AKind.FLoad, 5), (AKind.FStore, 2), (AKind.FAdd, 3), (AKind.FMul, 3),
            (AKind.FMadd, 3), (AKind.VLoad, 3), (AKind.VStore, 1.5), (AKind.VAdd, 2), (AKind.VMul, 2), (AKind.VMadd, 3),
            (AKind.QOp, 3), (AKind.QLoad, 1.5), (AKind.QStore, 1),
        ],
        Basis = "the FP mix plus VU0 macro-mode vector ops (~10 %) and 128-bit MMI integer ops / LQ / SQ (~5 %)",
    };

    public static readonly Mix Gekko = new()
    {
        Name = "int+fp+ps",
        Weights =
        [
            .. IntCore(0.65), (AKind.Div, 0.1), (AKind.FLoad, 6), (AKind.FStore, 3), (AKind.FAdd, 4), (AKind.FMul, 4),
            (AKind.FMadd, 4), (AKind.FDiv, 0.2), (AKind.PLoad, 3), (AKind.PStore, 1.5), (AKind.PAdd, 2), (AKind.PMul, 2),
            (AKind.PMadd, 3),
        ],
        Basis = "the FP mix plus paired-single arithmetic and quantised loads / stores (~10 %)",
    };

    public static readonly Mix JaguarRisc = new()
    {
        Name = "gpu",
        Weights =
        [
            (AKind.Alu, 30), (AKind.AluImm, 15), (AKind.Shift, 10), (AKind.Mul, 8), (AKind.Load, 15), (AKind.Store, 10),
            (AKind.Branch, 8), (AKind.Div, 0.5), (AKind.LoadIo, 2), (AKind.StoreIo, 1),
        ],
        Basis = "an assumed GPU / DSP inner-loop mix (more multiplies and shifts, fewer branches, no calls)",
    };
}
