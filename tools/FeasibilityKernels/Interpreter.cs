using System.Runtime.CompilerServices;

namespace Feasibility;

/// <summary>What executing uops left for the caller: a taken branch, and an R3000 load still in its delay slot.</summary>
public struct Control
{
    public bool Taken;
    public uint Target;
    public int PendReg;
    public ulong PendVal;
}

/// <summary>
/// The interpreter: fetches and decodes every instruction from its encoding each time it runs (no decode cache, like our
/// FM Towns 386), executes its uops and counts its cycles, wait states, multiply latency and the delay slots.
/// </summary>
public sealed class Interpreter
{
    readonly Isa _isa;
    readonly CpuState _s;
    readonly GuestBus _bus;
    readonly Uop[] _buf = new Uop[64];
    bool _inDelay;
    uint _delayTarget;
    int _pendReg = -1;
    ulong _pendVal;

    public Interpreter(Isa isa, CpuState s, GuestBus bus)
    {
        _isa = isa;
        _s = s;
        _bus = bus;
    }

    /// <summary>Runs until the cycle count (CPU cycles plus wait states) reaches <paramref name="until"/>.</summary>
    public void Run(long until)
    {
        while (_s.Cycles + _bus.Waits < until) Step();
    }

    /// <summary>Runs until the PC reaches <paramref name="halt"/> (or <paramref name="maxCycles"/> pass).</summary>
    public void RunTo(uint halt, long maxCycles)
    {
        while (_s.Pc != halt && _s.Cycles + _bus.Waits < maxCycles) Step();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Step()
    {
        var s = _s;
        uint pc = s.Pc;
        _isa.Decode(_bus, pc, _buf, 0, out var ins);
        int prevReg = _pendReg;
        ulong prevVal = _pendVal;
        var ctl = new Control { PendReg = -1 };
        Executor.Run(s, _bus, _buf, 0, ins.Count, ref ctl);
        if (prevReg >= 0) s.R[prevReg] = prevVal;
        _pendReg = ctl.PendReg;
        _pendVal = ctl.PendVal;
        if (_inDelay)
        {
            _inDelay = false;
            s.Pc = _delayTarget;
        }
        else if (ctl.Taken)
        {
            if (ins.DelaySlot)
            {
                _inDelay = true;
                _delayTarget = ctl.Target;
                s.Pc = pc + (uint)ins.Length;
            }
            else s.Pc = ctl.Target;
        }
        else s.Pc = pc + (uint)ins.Length;
    }
}

/// <summary>Executes uops: the interpreter's and the decode-cache interpreter's core.</summary>
public static class Executor
{
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Run(CpuState s, GuestBus bus, Uop[] u, int first, int count, ref Control ctl)
    {
        ulong[] r = s.R;
        int end = first + count;
        for (int i = first; i < end; i++)
        {
            ref Uop x = ref u[i];
            if (x.Cyc != 0) { s.Cycles += x.Cyc; s.Instructions++; }
            bool w32 = (x.F & UopFlags.W32) != 0;
            ulong a = r[x.A];
            ulong b = (x.F & UopFlags.Imm) != 0 ? (ulong)x.Imm : r[x.B];
            switch (x.K)
            {
                case UopKind.Nop: break;
                case UopKind.Add: r[x.D] = w32 ? Ext(x, (uint)a + (uint)b) : a + b; break;
                case UopKind.Sub: r[x.D] = w32 ? Ext(x, (uint)a - (uint)b) : a - b; break;
                case UopKind.And: r[x.D] = a & b; break;
                case UopKind.Or: r[x.D] = a | b; break;
                case UopKind.Xor: r[x.D] = a ^ b; break;
                case UopKind.Nor: r[x.D] = w32 ? Ext(x, ~((uint)a | (uint)b)) : ~(a | b); break;
                case UopKind.AndNot: r[x.D] = a & ~b; break;
                case UopKind.Shl: r[x.D] = w32 ? Ext(x, (uint)a << (int)(b & 31)) : a << (int)(b & 63); break;
                case UopKind.Shr: r[x.D] = w32 ? Ext(x, (uint)a >> (int)(b & 31)) : a >> (int)(b & 63); break;
                case UopKind.Sar: r[x.D] = w32 ? Ext(x, (uint)((int)a >> (int)(b & 31))) : (ulong)((long)a >> (int)(b & 63)); break;
                case UopKind.Ror: r[x.D] = Ext(x, Ops.Ror32((uint)a, (int)b)); break;
                case UopKind.SltS: r[x.D] = (w32 ? (int)a < (int)b : (long)a < (long)b) ? 1u : 0u; break;
                case UopKind.SltU: r[x.D] = (w32 ? (uint)a < (uint)b : a < b) ? 1u : 0u; break;
                case UopKind.Mov: r[x.D] = a; break;
                case UopKind.Not: r[x.D] = w32 ? Ext(x, ~(uint)a) : ~a; break;
                case UopKind.Neg: r[x.D] = w32 ? Ext(x, 0 - (uint)a) : 0 - a; break;
                case UopKind.LoadImm: r[x.D] = (ulong)x.Imm; break;
                case UopKind.MulLo: r[x.D] = Ext(x, (uint)a * (uint)b); break;
                case UopKind.MulAdd: r[x.D] = Ext(x, (uint)a * (uint)b + (uint)r[x.C]); break;
                case UopKind.MulHiLo:
                {
                    ulong p = (x.F & UopFlags.Signed) != 0 ? (ulong)((long)(int)a * (int)b) : (ulong)(uint)a * (uint)b;
                    r[Reg.Lo] = (ulong)(long)(int)p;
                    r[Reg.Hi] = (ulong)(long)(int)(p >> 32);
                    s.HiLoReady = s.Cycles + bus.Waits + x.Imm;
                    break;
                }
                case UopKind.DivHiLo:
                    Ops.DivMips(a, b, (x.F & UopFlags.Signed) != 0, out r[Reg.Lo], out r[Reg.Hi]);
                    s.HiLoReady = s.Cycles + bus.Waits + x.Imm;
                    break;
                case UopKind.Div: r[x.D] = Ops.Div32(a, b, (x.F & UopFlags.Signed) != 0); break;
                case UopKind.WaitHiLo:
                {
                    long wait = s.HiLoReady - (s.Cycles + bus.Waits);
                    if (wait > 0) s.Cycles += wait;
                    break;
                }
                case UopKind.FlagsNZ:
                    r[Reg.N] = (uint)a >> 31;
                    r[Reg.Z] = (uint)a == 0 ? 1u : 0u;
                    break;
                case UopKind.FlagsAdd:
                {
                    uint res = (uint)r[x.C];
                    r[Reg.C] = ((ulong)(uint)a + (uint)b) >> 32;
                    r[Reg.V] = (((uint)a ^ res) & ((uint)b ^ res)) >> 31;
                    break;
                }
                case UopKind.FlagsSub:
                {
                    uint res = (uint)r[x.C];
                    bool borrow = (uint)a < (uint)b;
                    r[Reg.C] = (x.Size == 1 ? borrow : !borrow) ? 1u : 0u;
                    r[Reg.V] = (((uint)a ^ (uint)b) & ((uint)a ^ res)) >> 31;
                    break;
                }
                case UopKind.SetT: r[Reg.T] = Ops.SetT(x.Cond, a, b) ? 1u : 0u; break;
                case UopKind.CmpCr: r[Reg.Cr] = Ops.CrUpdate(r[Reg.Cr], x.Size, a, b, x.Cond == Cmp.Hi); break;
                case UopKind.EvalCond: r[x.D] = Cond(r, x, a, b) ? 1u : 0u; break;
                case UopKind.CondSkip: if (!Cond(r, x, a, b)) i += x.Size; break;
                case UopKind.Load:
                {
                    uint ea = Ea(r, x);
                    ulong v = x.Size switch
                    {
                        1 => (x.F & UopFlags.Signed) != 0 ? (ulong)(sbyte)bus.Read8(ea) : bus.Read8(ea),
                        2 => (x.F & UopFlags.Signed) != 0 ? (ulong)(short)bus.Read16(ea) : bus.Read16(ea),
                        4 => (x.F & UopFlags.Signed) != 0 ? (ulong)(int)bus.Read32(ea) : bus.Read32(ea),
                        _ => bus.Read64(ea),
                    };
                    if ((x.F & UopFlags.Delayed) != 0) { ctl.PendReg = x.D; ctl.PendVal = v; }
                    else r[x.D] = v;
                    After(r, x, ea);
                    break;
                }
                case UopKind.Store:
                {
                    uint ea = Ea(r, x);
                    ulong v = r[x.D];
                    switch (x.Size)
                    {
                        case 1: bus.Write8(ea, (byte)v); break;
                        case 2: bus.Write16(ea, (ushort)v); break;
                        case 4: bus.Write32(ea, (uint)v); break;
                        default: bus.Write64(ea, v); break;
                    }
                    After(r, x, ea);
                    break;
                }
                case UopKind.LoadF: { uint ea = Ea(r, x); Ops.LoadF(s, bus, ea, x.D, x.Size); After(r, x, ea); break; }
                case UopKind.StoreF: { uint ea = Ea(r, x); Ops.StoreF(s, bus, ea, x.D, x.Size); After(r, x, ea); break; }
                case UopKind.LoadS: { uint ea = Ea(r, x); Ops.LoadS(s, bus, ea, x.D); After(r, x, ea); break; }
                case UopKind.StoreS: { uint ea = Ea(r, x); Ops.StoreS(s, bus, ea, x.D); After(r, x, ea); break; }
                case UopKind.LoadV: { uint ea = Ea(r, x); Ops.LoadV(s, bus, ea, x.D); After(r, x, ea); break; }
                case UopKind.StoreV: { uint ea = Ea(r, x); Ops.StoreV(s, bus, ea, x.D); After(r, x, ea); break; }
                case UopKind.LoadQ: { uint ea = Ea(r, x); Ops.LoadQ(s, bus, ea, x.D); After(r, x, ea); break; }
                case UopKind.StoreQ: { uint ea = Ea(r, x); Ops.StoreQ(s, bus, ea, x.D); After(r, x, ea); break; }
                case UopKind.PsqLoad: { uint ea = Ea(r, x); Ops.PsqLoad(s, bus, ea, x.D, x.Size, x.C != 0); After(r, x, ea); break; }
                case UopKind.PsqStore: { uint ea = Ea(r, x); Ops.PsqStore(s, bus, ea, x.D, x.Size, x.C != 0); After(r, x, ea); break; }
                case UopKind.BranchIf:
                    if (a != 0) { ctl.Taken = true; ctl.Target = (uint)x.Imm; s.Cycles += x.Size; }
                    break;
                case UopKind.Jump: ctl.Taken = true; ctl.Target = (uint)x.Imm; break;
                case UopKind.JumpReg:
                    if ((x.F & UopFlags.Conditional) == 0 || r[x.B] != 0) { ctl.Taken = true; ctl.Target = (uint)a; }
                    break;
                case UopKind.FAdd: s.F[x.D] = Fr(x, s.F[x.A] + s.F[x.B]); break;
                case UopKind.FSub: s.F[x.D] = Fr(x, s.F[x.A] - s.F[x.B]); break;
                case UopKind.FMul: s.F[x.D] = Fr(x, s.F[x.A] * s.F[x.B]); break;
                case UopKind.FDiv: s.F[x.D] = Fr(x, s.F[x.A] / s.F[x.B]); break;
                case UopKind.FMadd: s.F[x.D] = Fr(x, s.F[x.A] * s.F[x.B] + s.F[x.C]); break;
                case UopKind.FMov: s.F[x.D] = s.F[x.A]; break;
                case UopKind.FNeg: s.F[x.D] = -s.F[x.A]; break;
                case UopKind.SAdd: s.S[x.D] = s.S[x.A] + s.S[x.B]; break;
                case UopKind.SSub: s.S[x.D] = s.S[x.A] - s.S[x.B]; break;
                case UopKind.SMul: s.S[x.D] = s.S[x.A] * s.S[x.B]; break;
                case UopKind.SDiv: s.S[x.D] = s.S[x.A] / s.S[x.B]; break;
                case UopKind.SMadd: s.S[x.D] = s.S[x.A] * s.S[x.B] + s.S[x.C]; break;
                case UopKind.SMov: s.S[x.D] = s.S[x.A]; break;
                case UopKind.SFipr: Ops.Fipr(s.S, x.D, x.A, x.B); break;
                case UopKind.SFtrv: Ops.Ftrv(s.S, x.D); break;
                case UopKind.VAdd or UopKind.VSub or UopKind.VMul or UopKind.VMadd or UopKind.VMulAcc:
                    Ops.Vec(s.V, x.K, x.D, x.A, x.B, x.C);
                    break;
                case UopKind.QAddW or UopKind.QSubW or UopKind.QAnd or UopKind.QOr or UopKind.QXor:
                    Ops.Quad(s, x.K, x.D, x.A, x.B);
                    break;
                case UopKind.PAdd or UopKind.PSub or UopKind.PMul or UopKind.PMadd:
                    Ops.Paired(s.P, x.K, x.D, x.A, x.B, x.C);
                    break;
                default: throw new InvalidOperationException("uop " + x.K);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ulong Ext(in Uop x, uint v) => (x.F & UopFlags.SExt) != 0 ? (ulong)(long)(int)v : v;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static double Fr(in Uop x, double v) => (x.F & UopFlags.Single) != 0 ? (float)v : v;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Ea(ulong[] r, in Uop x) => (uint)(r[x.A] + ((x.F & UopFlags.Indexed) != 0 ? r[x.B] : (ulong)x.Imm));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void After(ulong[] r, in Uop x, uint ea)
    {
        if ((x.F & UopFlags.Update) != 0) r[x.A] = ea;
        else if ((x.F & UopFlags.PostInc) != 0) r[x.A] += x.Size;
    }

    /// <summary>EvalCond / CondSkip conditions.</summary>
    public static bool Cond(ulong[] r, in Uop x, ulong a, ulong b) => x.Cond switch
    {
        Cmp.Eq => a == b,
        Cmp.Ne => a != b,
        Cmp.Ltz => (long)a < 0,
        Cmp.Gez => (long)a >= 0,
        Cmp.Lez => (long)a <= 0,
        Cmp.Gtz => (long)a > 0,
        Cmp.TSet => r[Reg.T] != 0,
        Cmp.TClr => r[Reg.T] == 0,
        Cmp.Arm => Ops.ArmCond(r[Reg.N], r[Reg.Z], r[Reg.C], r[Reg.V], (int)x.Imm),
        Cmp.CrSet => ((r[Reg.Cr] >> (31 - (int)x.Imm)) & 1) != 0,
        Cmp.CrClr => ((r[Reg.Cr] >> (31 - (int)x.Imm)) & 1) == 0,
        Cmp.Jag => Ops.JagCond(r[Reg.Z], r[Reg.N], r[Reg.C], (int)x.Imm),
        Cmp.Nz => a != 0,
        _ => true,
    };
}
