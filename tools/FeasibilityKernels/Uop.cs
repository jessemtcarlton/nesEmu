namespace Feasibility;

/// <summary>What a micro-operation does. Each ISA's decoder turns one guest instruction into one or more of these; the
/// interpreter executes them, the recompiler turns them into IL.</summary>
public enum UopKind : byte
{
    Nop,
    // integer (R file): D = A op B (B is Imm with UopFlags.Imm)
    Add, Sub, And, Or, Xor, Nor, AndNot, Shl, Shr, Sar, Ror, SltS, SltU, Mov, Not, Neg,
    /// <summary>D = Imm.</summary>
    LoadImm,
    /// <summary>D = low 32 bits of A * B.</summary>
    MulLo,
    /// <summary>D = A * B + C (32-bit).</summary>
    MulAdd,
    /// <summary>HI:LO = A * B (32 x 32 -> 64, MIPS); Imm = latency (cycles until MFHI/MFLO may read it).</summary>
    MulHiLo,
    /// <summary>LO = A / B, HI = A % B (MIPS; a zero divisor gives the MIPS results); Imm = latency.</summary>
    DivHiLo,
    /// <summary>D = A / B (32-bit, PowerPC: a zero divisor gives 0).</summary>
    Div,
    /// <summary>Stall until HI/LO are ready (MFHI, MFLO).</summary>
    WaitHiLo,
    // flags
    /// <summary>N, Z from A (32 bits).</summary>
    FlagsNZ,
    /// <summary>C, V of the addition A + B = C (32 bits).</summary>
    FlagsAdd,
    /// <summary>C, V of the subtraction A - B = C (32 bits); Cond 1: C is the borrow (Jaguar), else not-borrow (ARM).</summary>
    FlagsSub,
    /// <summary>T = A cmp B (SH-style compares; Cond is a <see cref="Cmp"/>).</summary>
    SetT,
    /// <summary>PowerPC CR field Size = compare A with B (signed unless Cond == 1).</summary>
    CmpCr,
    /// <summary>D = 1 if the branch condition (Cond, operands A/B or Imm) holds, else 0.</summary>
    EvalCond,
    /// <summary>ARM conditional execution: skip the next Size uops unless condition Imm holds.</summary>
    CondSkip,
    // memory: address R[A] + Imm (or + R[B] with UopFlags.Indexed); Size bytes
    Load, Store, LoadF, StoreF, LoadS, StoreS, LoadV, StoreV, LoadQ, StoreQ, PsqLoad, PsqStore,
    // control (end of block)
    /// <summary>Branch to Imm if R[A] != 0; Size = extra cycles when taken.</summary>
    BranchIf,
    /// <summary>Jump to Imm.</summary>
    Jump,
    /// <summary>Jump to R[A].</summary>
    JumpReg,
    // scalar double file F (UopFlags.Single rounds the result to single precision)
    FAdd, FSub, FMul, FDiv, FMadd, FMov, FNeg,
    // single file S (SH-4 FR/XF, R5900 FPU)
    SAdd, SSub, SMul, SDiv, SMadd, SMov,
    /// <summary>S[D] = dot(S[A..A+3], S[B..B+3]) (SH-4 FIPR).</summary>
    SFipr,
    /// <summary>S[D..D+3] = XMTRX (S[16..31]) x S[D..D+3] (SH-4 FTRV).</summary>
    SFtrv,
    // 4 x float vectors V (VU0 macro mode): VMadd is D = C + A * B, VMulAcc is C = A * B
    VAdd, VSub, VMul, VMadd, VMulAcc,
    // 128-bit integer on R (low 64) / RHi (high 64): R5900 MMI
    QAddW, QSubW, QAnd, QOr, QXor,
    // paired singles P (Gekko): rounded to single per lane; PMadd is D = A * B + C
    PAdd, PSub, PMul, PMadd,
}

/// <summary>Uop modifiers.</summary>
[Flags]
public enum UopFlags : ushort
{
    None = 0,
    /// <summary>Operand B is <see cref="Uop.Imm"/>.</summary>
    Imm = 1,
    /// <summary>32-bit operation (the result is zero-extended unless <see cref="SExt"/>).</summary>
    W32 = 2,
    /// <summary>A 32-bit result or a load is sign-extended to 64 bits (MIPS).</summary>
    SExt = 4,
    /// <summary>Signed (multiply, divide, compare, load).</summary>
    Signed = 8,
    /// <summary>The address is R[A] + R[B].</summary>
    Indexed = 16,
    /// <summary>R[A] = the effective address afterwards (PowerPC update forms, SH pre-decrement with a negative Imm).</summary>
    Update = 32,
    /// <summary>R[A] += Size after the access (SH @Rm+).</summary>
    PostInc = 64,
    /// <summary>Round to single precision.</summary>
    Single = 128,
    /// <summary>R3000 load delay: the loaded value lands after the next instruction.</summary>
    Delayed = 256,
    /// <summary>JumpReg only jumps if R[B] != 0.</summary>
    Conditional = 512,
}

/// <summary>SH / generic compare kinds (SetT and EvalCond's register forms).</summary>
public enum Cmp : byte
{
    Eq, Ne, Gt, Ge, Hi, Hs, Tst, Ltz, Gez, Lez, Gtz, TSet, TClr, Arm, CrSet, CrClr, Jag, Nz, Always,
}

/// <summary>One micro-operation.</summary>
public struct Uop
{
    public UopKind K;
    public UopFlags F;
    public byte D, A, B, C;
    /// <summary>Memory access size in bytes, CR field, skip count or taken-branch extra cycles.</summary>
    public byte Size;
    public Cmp Cond;
    public long Imm;
    /// <summary>Cycles of the guest instruction this uop starts (0 on its other uops); every instruction has at least one uop.</summary>
    public byte Cyc;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static Uop Make(UopKind k, int d = 0, int a = 0, int b = 0, long imm = 0, UopFlags f = UopFlags.None, int size = 0,
        Cmp cond = Cmp.Eq, int c = 0) =>
        new() { K = k, D = (byte)d, A = (byte)a, B = (byte)b, C = (byte)c, Imm = imm, F = f, Size = (byte)size, Cond = cond };

    public override readonly string ToString() => $"{K} d{D} a{A} b{B} c{C} imm{Imm:X} {F} s{Size} {Cond}";
}

/// <summary>One decoded guest instruction: its uops are Buffer[First..First+Count).</summary>
public struct DecodedInstr
{
    public int First, Count;
    /// <summary>Bytes the instruction takes.</summary>
    public int Length;
    /// <summary>Cycles it takes (before wait states and interlocks).</summary>
    public int Cycles;
    /// <summary>Ends a basic block (a branch, jump or call).</summary>
    public bool EndsBlock;
    /// <summary>The next instruction executes before the branch takes effect (MIPS, SH, Jaguar).</summary>
    public bool DelaySlot;
}
