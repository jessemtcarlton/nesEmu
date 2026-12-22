using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Intrinsics;

namespace Feasibility;

/// <summary>
/// The IL recompiler: each basic block becomes a <see cref="DynamicMethod"/> that keeps the guest integer registers it uses
/// in IL locals (the JIT puts them in host registers), does the integer, flag, memory and branch uops inline, calls the
/// shared helpers in <see cref="Ops"/> for FP-vector work, and adds the block's cycles once at its exit. The JIT then turns it
/// into machine code. Dispatch is a direct-mapped block cache per PC; a store to a code page drops the cache.
/// </summary>
public sealed class Recompiler
{
    readonly Isa _isa;
    readonly CpuState _s;
    readonly GuestBus _bus;
    readonly BlockCache _cache = new();
    /// <summary>Longest block (1 = one instruction per block).</summary>
    public int MaxBlock = 64;
    /// <summary>Time spent decoding and generating code.</summary>
    public readonly System.Diagnostics.Stopwatch CompileTime = new();
    public long BlocksCompiled => _cache.Compiled;

    public Recompiler(Isa isa, CpuState s, GuestBus bus)
    {
        _isa = isa;
        _s = s;
        _bus = bus;
    }

    public void Run(long until, uint halt = 0xFFFFFFFF)
    {
        var s = _s;
        var bus = _bus;
        while (s.Cycles + bus.Waits < until && s.Pc != halt)
        {
            uint pc = s.Pc;
            var b = _cache.Find(pc);
            if (b == null)
            {
                CompileTime.Start();
                b = Block.Build(_isa, bus, pc, MaxBlock);
                b.Fn = Emit(b);
                CompileTime.Stop();
                _cache.Put(b);
            }
            s.Pc = b.Fn!(s, bus);
            if (bus.CodeWritten) { _cache.Clear(); bus.CodeWritten = false; }
        }
    }

    // ---------------------------------------------------------------- code generation

    static readonly FieldInfo FR = Field(nameof(CpuState.R)), FF = Field(nameof(CpuState.F)), FS = Field(nameof(CpuState.S)),
        FV = Field(nameof(CpuState.V)), FP = Field(nameof(CpuState.P)), FCycles = Field(nameof(CpuState.Cycles)),
        FInstr = Field(nameof(CpuState.Instructions)), FHiLo = Field(nameof(CpuState.HiLoReady)),
        FWaits = typeof(GuestBus).GetField(nameof(GuestBus.Waits))!;

    static FieldInfo Field(string name) => typeof(CpuState).GetField(name)!;
    static MethodInfo Bus(string name) => typeof(GuestBus).GetMethod(name)!;
    static MethodInfo Op(string name) => typeof(Ops).GetMethod(name)!;

    static readonly MethodInfo MRead8 = Bus(nameof(GuestBus.Read8)), MRead16 = Bus(nameof(GuestBus.Read16)),
        MRead32 = Bus(nameof(GuestBus.Read32)), MRead64 = Bus(nameof(GuestBus.Read64)), MWrite8 = Bus(nameof(GuestBus.Write8)),
        MWrite16 = Bus(nameof(GuestBus.Write16)), MWrite32 = Bus(nameof(GuestBus.Write32)), MWrite64 = Bus(nameof(GuestBus.Write64)),
        MArmCond = Op(nameof(Ops.ArmCond)), MJagCond = Op(nameof(Ops.JagCond)), MCr = Op(nameof(Ops.CrUpdate)),
        MDivMips = Op(nameof(Ops.DivMips)), MDiv32 = Op(nameof(Ops.Div32)), MRor = Op(nameof(Ops.Ror32)),
        MLoadF = Op(nameof(Ops.LoadF)), MStoreF = Op(nameof(Ops.StoreF)), MLoadS = Op(nameof(Ops.LoadS)),
        MStoreS = Op(nameof(Ops.StoreS)), MLoadV = Op(nameof(Ops.LoadV)), MStoreV = Op(nameof(Ops.StoreV)),
        MLoadQ = Op(nameof(Ops.LoadQ)), MStoreQ = Op(nameof(Ops.StoreQ)), MPsqL = Op(nameof(Ops.PsqLoad)),
        MPsqS = Op(nameof(Ops.PsqStore)), MFipr = Op(nameof(Ops.Fipr)), MFtrv = Op(nameof(Ops.Ftrv)), MVec = Op(nameof(Ops.Vec)),
        MQuad = Op(nameof(Ops.Quad)), MPaired = Op(nameof(Ops.Paired));

    sealed class Gen
    {
        public readonly ILGenerator Il;
        public readonly LocalBuilder?[] Regs = new LocalBuilder?[64];
        public readonly bool[] Written = new bool[64];
        public LocalBuilder Ea, Tgt, Extra, P64;
        public LocalBuilder? DivLo, DivHi;

        public Gen(ILGenerator il)
        {
            Il = il;
            Ea = il.DeclareLocal(typeof(uint));
            Tgt = il.DeclareLocal(typeof(uint));
            Extra = il.DeclareLocal(typeof(long));
            P64 = il.DeclareLocal(typeof(long));
        }

        public void Ld(int r)
        {
            if (r == Reg.Zero) Il.Emit(OpCodes.Ldc_I8, 0L);
            else Il.Emit(OpCodes.Ldloc, Regs[r]!);
        }

        public void St(int r)
        {
            if (r == Reg.Zero) { Il.Emit(OpCodes.Pop); return; }
            Il.Emit(OpCodes.Stloc, Regs[r]!);
            Written[r] = true;
        }

        public void LdB(in Uop u)
        {
            if ((u.F & UopFlags.Imm) != 0) Il.Emit(OpCodes.Ldc_I8, u.Imm);
            else Ld(u.B);
        }

        /// <summary>An int32 on the stack to the 64-bit register form.</summary>
        public void Ext(in Uop u) => Il.Emit((u.F & UopFlags.SExt) != 0 ? OpCodes.Conv_I8 : OpCodes.Conv_U8);

        public void Int(int v) => Il.Emit(OpCodes.Ldc_I4, v);

        /// <summary>Writes the locals of <paramref name="regs"/> to the state's array (before a helper reads it).</summary>
        public void SyncOut(params ReadOnlySpan<int> regs)
        {
            foreach (int r in regs)
            {
                if (r == Reg.Zero || Regs[r] == null) continue;
                Il.Emit(OpCodes.Ldarg_0);
                Il.Emit(OpCodes.Ldfld, FR);
                Int(r);
                Il.Emit(OpCodes.Ldloc, Regs[r]!);
                Il.Emit(OpCodes.Stelem_I8);
            }
        }

        /// <summary>Reloads the local of <paramref name="r"/> from the state's array (after a helper wrote it).</summary>
        public void SyncIn(int r)
        {
            if (r == Reg.Zero || Regs[r] == null) return;
            Il.Emit(OpCodes.Ldarg_0);
            Il.Emit(OpCodes.Ldfld, FR);
            Int(r);
            Il.Emit(OpCodes.Ldelem_I8);
            Il.Emit(OpCodes.Stloc, Regs[r]!);
        }
    }

    /// <summary>The R registers a uop reads or writes.</summary>
    static void Uses(in Uop u, Span<bool> used)
    {
        bool immB = (u.F & UopFlags.Imm) != 0;
        switch (u.K)
        {
            case UopKind.Nop or UopKind.WaitHiLo or UopKind.Jump: return;
            case UopKind.FlagsNZ: used[u.A] = used[Reg.N] = used[Reg.Z] = true; return;
            case UopKind.FlagsAdd or UopKind.FlagsSub:
                used[u.A] = used[u.C] = used[Reg.C] = used[Reg.V] = true;
                if (!immB) used[u.B] = true;
                return;
            case UopKind.SetT: used[u.A] = used[Reg.T] = true; if (!immB) used[u.B] = true; return;
            case UopKind.CmpCr: used[u.A] = used[Reg.Cr] = true; if (!immB) used[u.B] = true; return;
            case UopKind.EvalCond or UopKind.CondSkip:
                used[u.D] = used[u.A] = used[Reg.T] = used[Reg.N] = used[Reg.Z] = used[Reg.C] = used[Reg.V] = used[Reg.Cr] = true;
                if (!immB) used[u.B] = true;
                return;
            case UopKind.MulHiLo or UopKind.DivHiLo: used[u.A] = used[u.B] = used[Reg.Hi] = used[Reg.Lo] = true; return;
            case UopKind.BranchIf: used[u.A] = true; return;
            case UopKind.JumpReg: used[u.A] = used[u.B] = true; return;
            case UopKind.Load or UopKind.Store or UopKind.LoadQ or UopKind.StoreQ:
                used[u.A] = used[u.D] = true;
                if ((u.F & UopFlags.Indexed) != 0) used[u.B] = true;
                return;
            case UopKind.LoadF or UopKind.StoreF or UopKind.LoadS or UopKind.StoreS or UopKind.LoadV or UopKind.StoreV
                or UopKind.PsqLoad or UopKind.PsqStore:
                used[u.A] = true;
                if ((u.F & UopFlags.Indexed) != 0) used[u.B] = true;
                return;
            case UopKind.QAddW or UopKind.QSubW or UopKind.QAnd or UopKind.QOr or UopKind.QXor:
                used[u.D] = used[u.A] = used[u.B] = true;
                return;
        }
        if (u.K >= UopKind.FAdd) return;
        // integer ALU
        used[u.D] = used[u.A] = used[u.C] = true;
        if (!immB) used[u.B] = true;
    }

    BlockFn Emit(Block b)
    {
        var dm = new DynamicMethod("blk_" + b.Pc.ToString("X8", System.Globalization.CultureInfo.InvariantCulture), typeof(uint),
            [typeof(CpuState), typeof(GuestBus)], typeof(CpuState).Module, skipVisibility: true);
        var il = dm.GetILGenerator();
        var g = new Gen(il);
        Span<bool> used = stackalloc bool[64];
        foreach (var u in b.Uops) Uses(u, used);
        used[Reg.Zero] = false;
        for (int r = 0; r < 64; r++)
        {
            if (!used[r]) continue;
            g.Regs[r] = il.DeclareLocal(typeof(long));
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, FR);
            g.Int(r);
            il.Emit(OpCodes.Ldelem_I8);
            il.Emit(OpCodes.Stloc, g.Regs[r]!);
        }
        il.Emit(OpCodes.Ldc_I8, 0L);
        il.Emit(OpCodes.Stloc, g.Extra);

        var uops = b.Uops;
        var labels = new Label?[uops.Length + 1];
        Label notTaken = il.DefineLabel(), taken = il.DefineLabel();
        int takenExtra = 0;
        bool hasTaken = false, targetInLocal = false;
        uint target = 0;
        for (int i = 0; i < uops.Length; i++)
        {
            if (labels[i] is { } l) il.MarkLabel(l);
            var u = uops[i];
            switch (u.K)
            {
                case UopKind.BranchIf:
                    g.Ld(u.A);
                    il.Emit(OpCodes.Brtrue, taken);
                    il.Emit(OpCodes.Br, notTaken);
                    hasTaken = true;
                    takenExtra = u.Size;
                    target = (uint)u.Imm;
                    break;
                case UopKind.Jump:
                    il.Emit(OpCodes.Br, taken);
                    hasTaken = true;
                    target = (uint)u.Imm;
                    break;
                case UopKind.JumpReg:
                    g.Ld(u.A);
                    il.Emit(OpCodes.Conv_U4);
                    il.Emit(OpCodes.Stloc, g.Tgt);
                    if ((u.F & UopFlags.Conditional) != 0)
                    {
                        g.Ld(u.B);
                        il.Emit(OpCodes.Brfalse, notTaken);
                    }
                    il.Emit(OpCodes.Br, taken);
                    hasTaken = targetInLocal = true;
                    break;
                case UopKind.CondSkip:
                {
                    int to = Math.Min(i + 1 + u.Size, uops.Length);
                    labels[to] ??= il.DefineLabel();
                    EmitCond(g, u);
                    il.Emit(OpCodes.Brfalse, labels[to]!.Value);
                    break;
                }
                default:
                    EmitUop(g, u, b.Off[i]);
                    break;
            }
        }
        if (labels[uops.Length] is { } end) il.MarkLabel(end);
        il.Emit(OpCodes.Br, notTaken);

        il.MarkLabel(notTaken);
        Exit(g, b, 0);
        il.Emit(OpCodes.Ldc_I4, (int)b.NextPc);
        il.Emit(OpCodes.Ret);
        il.MarkLabel(taken);
        if (hasTaken)
        {
            Exit(g, b, takenExtra);
            if (targetInLocal) il.Emit(OpCodes.Ldloc, g.Tgt);
            else il.Emit(OpCodes.Ldc_I4, (int)target);
            il.Emit(OpCodes.Ret);
        }
        else
        {
            il.Emit(OpCodes.Ldc_I4, (int)b.NextPc);
            il.Emit(OpCodes.Ret);
        }
        return dm.CreateDelegate<BlockFn>();
    }

    /// <summary>Writes back the registers the block changed and adds its cycles and instructions.</summary>
    static void Exit(Gen g, Block b, int extra)
    {
        var il = g.Il;
        for (int r = 0; r < 64; r++) if (g.Written[r]) g.SyncOut(r);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldfld, FCycles);
        il.Emit(OpCodes.Ldc_I8, (long)(b.Cycles + extra));
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldloc, g.Extra);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stfld, FCycles);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldfld, FInstr);
        il.Emit(OpCodes.Ldc_I8, (long)b.Instructions);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stfld, FInstr);
    }

    /// <summary>Pushes the condition of an EvalCond / CondSkip as an int32 0 or 1.</summary>
    static void EmitCond(Gen g, in Uop u)
    {
        var il = g.Il;
        switch (u.Cond)
        {
            case Cmp.Eq or Cmp.Ne:
                g.Ld(u.A);
                g.LdB(u);
                il.Emit(OpCodes.Ceq);
                if (u.Cond == Cmp.Ne) { il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); }
                break;
            case Cmp.Ltz: g.Ld(u.A); il.Emit(OpCodes.Ldc_I8, 0L); il.Emit(OpCodes.Clt); break;
            case Cmp.Gtz: g.Ld(u.A); il.Emit(OpCodes.Ldc_I8, 0L); il.Emit(OpCodes.Cgt); break;
            case Cmp.Gez: g.Ld(u.A); il.Emit(OpCodes.Ldc_I8, 0L); il.Emit(OpCodes.Clt); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); break;
            case Cmp.Lez: g.Ld(u.A); il.Emit(OpCodes.Ldc_I8, 0L); il.Emit(OpCodes.Cgt); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); break;
            case Cmp.TSet or Cmp.TClr:
                g.Ld(Reg.T);
                il.Emit(OpCodes.Ldc_I8, 0L);
                il.Emit(OpCodes.Ceq);
                if (u.Cond == Cmp.TSet) { il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); }
                break;
            case Cmp.Nz: g.Ld(u.A); il.Emit(OpCodes.Ldc_I8, 0L); il.Emit(OpCodes.Ceq); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); break;
            case Cmp.Arm:
                g.Ld(Reg.N); g.Ld(Reg.Z); g.Ld(Reg.C); g.Ld(Reg.V);
                g.Int((int)u.Imm);
                il.Emit(OpCodes.Call, MArmCond);
                break;
            case Cmp.Jag:
                g.Ld(Reg.Z); g.Ld(Reg.N); g.Ld(Reg.C);
                g.Int((int)u.Imm);
                il.Emit(OpCodes.Call, MJagCond);
                break;
            case Cmp.CrSet or Cmp.CrClr:
                g.Ld(Reg.Cr);
                g.Int(31 - (int)u.Imm);
                il.Emit(OpCodes.Shr_Un);
                il.Emit(OpCodes.Ldc_I8, 1L);
                il.Emit(OpCodes.And);
                il.Emit(OpCodes.Ldc_I8, 0L);
                il.Emit(OpCodes.Ceq);
                if (u.Cond == Cmp.CrSet) { il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); }
                break;
            default: il.Emit(OpCodes.Ldc_I4_1); break;
        }
    }

    /// <summary>Pushes the effective address into <see cref="Gen.Ea"/>.</summary>
    static void EmitEa(Gen g, in Uop u)
    {
        var il = g.Il;
        g.Ld(u.A);
        if ((u.F & UopFlags.Indexed) != 0) g.Ld(u.B);
        else il.Emit(OpCodes.Ldc_I8, u.Imm);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Conv_U4);
        il.Emit(OpCodes.Stloc, g.Ea);
    }

    static void EmitAfter(Gen g, in Uop u)
    {
        var il = g.Il;
        if ((u.F & UopFlags.Update) != 0) { il.Emit(OpCodes.Ldloc, g.Ea); il.Emit(OpCodes.Conv_U8); g.St(u.A); }
        else if ((u.F & UopFlags.PostInc) != 0) { g.Ld(u.A); il.Emit(OpCodes.Ldc_I8, (long)u.Size); il.Emit(OpCodes.Add); g.St(u.A); }
    }

    /// <summary>s.Cycles + bus.Waits + off + extra, as an int64 on the stack (the time "now" within the block).</summary>
    static void EmitNow(Gen g, int off)
    {
        var il = g.Il;
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, FCycles);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldfld, FWaits);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldc_I8, (long)off);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldloc, g.Extra);
        il.Emit(OpCodes.Add);
    }

    static void Bin(Gen g, in Uop u, OpCode op, bool w32Narrow)
    {
        var il = g.Il;
        bool w32 = w32Narrow && (u.F & UopFlags.W32) != 0;
        g.Ld(u.A);
        if (w32) il.Emit(OpCodes.Conv_U4);
        g.LdB(u);
        if (w32) il.Emit(OpCodes.Conv_U4);
        il.Emit(op);
        if (w32) g.Ext(u);
        g.St(u.D);
    }

    static void Shift(Gen g, in Uop u, OpCode op)
    {
        var il = g.Il;
        bool w32 = (u.F & UopFlags.W32) != 0;
        g.Ld(u.A);
        if (w32) il.Emit(OpCodes.Conv_U4);
        g.LdB(u);
        il.Emit(OpCodes.Conv_I4);
        g.Int(w32 ? 31 : 63);
        il.Emit(OpCodes.And);
        il.Emit(op);
        if (w32) g.Ext(u);
        g.St(u.D);
    }

    static void ArrayElem(Gen g, FieldInfo file, int index)
    {
        g.Il.Emit(OpCodes.Ldarg_0);
        g.Il.Emit(OpCodes.Ldfld, file);
        g.Int(index);
    }

    static void EmitUop(Gen g, Uop u, int off)
    {
        var il = g.Il;
        bool w32 = (u.F & UopFlags.W32) != 0;
        switch (u.K)
        {
            case UopKind.Nop: break;
            case UopKind.Add: Bin(g, u, OpCodes.Add, true); break;
            case UopKind.Sub: Bin(g, u, OpCodes.Sub, true); break;
            case UopKind.And: Bin(g, u, OpCodes.And, false); break;
            case UopKind.Or: Bin(g, u, OpCodes.Or, false); break;
            case UopKind.Xor: Bin(g, u, OpCodes.Xor, false); break;
            case UopKind.Nor:
                g.Ld(u.A); g.LdB(u); il.Emit(OpCodes.Or); il.Emit(OpCodes.Not);
                if (w32) { il.Emit(OpCodes.Conv_U4); g.Ext(u); }
                g.St(u.D);
                break;
            case UopKind.AndNot: g.Ld(u.A); g.LdB(u); il.Emit(OpCodes.Not); il.Emit(OpCodes.And); g.St(u.D); break;
            case UopKind.Shl: Shift(g, u, OpCodes.Shl); break;
            case UopKind.Shr: Shift(g, u, OpCodes.Shr_Un); break;
            case UopKind.Sar:
                if (w32)
                {
                    g.Ld(u.A); il.Emit(OpCodes.Conv_I4); g.LdB(u); il.Emit(OpCodes.Conv_I4); g.Int(31); il.Emit(OpCodes.And);
                    il.Emit(OpCodes.Shr); g.Ext(u); g.St(u.D);
                }
                else Shift(g, u, OpCodes.Shr);
                break;
            case UopKind.Ror:
                g.Ld(u.A); il.Emit(OpCodes.Conv_U4); g.LdB(u); il.Emit(OpCodes.Conv_I4); il.Emit(OpCodes.Call, MRor); g.Ext(u); g.St(u.D);
                break;
            case UopKind.SltS or UopKind.SltU:
                g.Ld(u.A);
                if (w32) il.Emit(OpCodes.Conv_I4);
                g.LdB(u);
                if (w32) il.Emit(OpCodes.Conv_I4);
                il.Emit(u.K == UopKind.SltS ? OpCodes.Clt : OpCodes.Clt_Un);
                il.Emit(OpCodes.Conv_U8);
                g.St(u.D);
                break;
            case UopKind.Mov: g.Ld(u.A); g.St(u.D); break;
            case UopKind.Not:
                g.Ld(u.A); il.Emit(OpCodes.Not);
                if (w32) { il.Emit(OpCodes.Conv_U4); g.Ext(u); }
                g.St(u.D);
                break;
            case UopKind.Neg:
                g.Ld(u.A); il.Emit(OpCodes.Neg);
                if (w32) { il.Emit(OpCodes.Conv_U4); g.Ext(u); }
                g.St(u.D);
                break;
            case UopKind.LoadImm: il.Emit(OpCodes.Ldc_I8, u.Imm); g.St(u.D); break;
            case UopKind.MulLo:
                g.Ld(u.A); il.Emit(OpCodes.Conv_U4); g.LdB(u); il.Emit(OpCodes.Conv_U4); il.Emit(OpCodes.Mul); g.Ext(u); g.St(u.D);
                break;
            case UopKind.MulAdd:
                g.Ld(u.A); il.Emit(OpCodes.Conv_U4); g.LdB(u); il.Emit(OpCodes.Conv_U4); il.Emit(OpCodes.Mul);
                g.Ld(u.C); il.Emit(OpCodes.Conv_U4); il.Emit(OpCodes.Add); g.Ext(u); g.St(u.D);
                break;
            case UopKind.MulHiLo:
            {
                bool signed = (u.F & UopFlags.Signed) != 0;
                g.Ld(u.A); il.Emit(signed ? OpCodes.Conv_I4 : OpCodes.Conv_U4); il.Emit(signed ? OpCodes.Conv_I8 : OpCodes.Conv_U8);
                g.Ld(u.B); il.Emit(signed ? OpCodes.Conv_I4 : OpCodes.Conv_U4); il.Emit(signed ? OpCodes.Conv_I8 : OpCodes.Conv_U8);
                il.Emit(OpCodes.Mul);
                il.Emit(OpCodes.Stloc, g.P64);
                il.Emit(OpCodes.Ldloc, g.P64); il.Emit(OpCodes.Conv_I4); il.Emit(OpCodes.Conv_I8); g.St(Reg.Lo);
                il.Emit(OpCodes.Ldloc, g.P64); g.Int(32); il.Emit(OpCodes.Shr_Un); il.Emit(OpCodes.Conv_I4); il.Emit(OpCodes.Conv_I8);
                g.St(Reg.Hi);
                il.Emit(OpCodes.Ldarg_0); EmitNow(g, off); il.Emit(OpCodes.Ldc_I8, u.Imm); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stfld, FHiLo);
                break;
            }
            case UopKind.DivHiLo:
                g.DivLo ??= il.DeclareLocal(typeof(ulong));
                g.DivHi ??= il.DeclareLocal(typeof(ulong));
                g.Ld(u.A); g.Ld(u.B);
                il.Emit((u.F & UopFlags.Signed) != 0 ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ldloca, g.DivLo); il.Emit(OpCodes.Ldloca, g.DivHi);
                il.Emit(OpCodes.Call, MDivMips);
                il.Emit(OpCodes.Ldloc, g.DivLo); g.St(Reg.Lo);
                il.Emit(OpCodes.Ldloc, g.DivHi); g.St(Reg.Hi);
                il.Emit(OpCodes.Ldarg_0); EmitNow(g, off); il.Emit(OpCodes.Ldc_I8, u.Imm); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stfld, FHiLo);
                break;
            case UopKind.Div:
                g.Ld(u.A); g.LdB(u); il.Emit((u.F & UopFlags.Signed) != 0 ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Call, MDiv32); g.St(u.D);
                break;
            case UopKind.WaitHiLo:
            {
                // wait = HiLoReady - now; if (wait > 0) extra += wait
                var skip = il.DefineLabel();
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, FHiLo); EmitNow(g, off); il.Emit(OpCodes.Sub);
                il.Emit(OpCodes.Stloc, g.P64);
                il.Emit(OpCodes.Ldloc, g.P64); il.Emit(OpCodes.Ldc_I8, 0L); il.Emit(OpCodes.Ble, skip);
                il.Emit(OpCodes.Ldloc, g.Extra); il.Emit(OpCodes.Ldloc, g.P64); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stloc, g.Extra);
                il.MarkLabel(skip);
                break;
            }
            case UopKind.FlagsNZ:
                g.Ld(u.A); il.Emit(OpCodes.Conv_U4); g.Int(31); il.Emit(OpCodes.Shr_Un); il.Emit(OpCodes.Conv_U8); g.St(Reg.N);
                g.Ld(u.A); il.Emit(OpCodes.Conv_U4); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); il.Emit(OpCodes.Conv_U8); g.St(Reg.Z);
                break;
            case UopKind.FlagsAdd:
                g.Ld(u.A); il.Emit(OpCodes.Conv_U4); il.Emit(OpCodes.Conv_U8);
                g.LdB(u); il.Emit(OpCodes.Conv_U4); il.Emit(OpCodes.Conv_U8);
                il.Emit(OpCodes.Add); g.Int(32); il.Emit(OpCodes.Shr_Un); g.St(Reg.C);
                g.Ld(u.A); g.Ld(u.C); il.Emit(OpCodes.Xor); g.LdB(u); g.Ld(u.C); il.Emit(OpCodes.Xor); il.Emit(OpCodes.And);
                il.Emit(OpCodes.Conv_U4); g.Int(31); il.Emit(OpCodes.Shr_Un); il.Emit(OpCodes.Conv_U8); g.St(Reg.V);
                break;
            case UopKind.FlagsSub:
                g.Ld(u.A); il.Emit(OpCodes.Conv_U4); g.LdB(u); il.Emit(OpCodes.Conv_U4); il.Emit(OpCodes.Clt_Un);
                if (u.Size != 1) { il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Xor); }
                il.Emit(OpCodes.Conv_U8); g.St(Reg.C);
                g.Ld(u.A); g.LdB(u); il.Emit(OpCodes.Xor); g.Ld(u.A); g.Ld(u.C); il.Emit(OpCodes.Xor); il.Emit(OpCodes.And);
                il.Emit(OpCodes.Conv_U4); g.Int(31); il.Emit(OpCodes.Shr_Un); il.Emit(OpCodes.Conv_U8); g.St(Reg.V);
                break;
            case UopKind.SetT:
                switch (u.Cond)
                {
                    case Cmp.Tst:
                        g.Ld(u.A); g.LdB(u); il.Emit(OpCodes.And); il.Emit(OpCodes.Conv_U4); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq);
                        break;
                    default:
                        g.Ld(u.A); il.Emit(OpCodes.Conv_U4); g.LdB(u); il.Emit(OpCodes.Conv_U4);
                        switch (u.Cond)
                        {
                            case Cmp.Eq: il.Emit(OpCodes.Ceq); break;
                            case Cmp.Gt: il.Emit(OpCodes.Cgt); break;
                            case Cmp.Ge: il.Emit(OpCodes.Clt); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); break;
                            case Cmp.Hi: il.Emit(OpCodes.Cgt_Un); break;
                            case Cmp.Hs: il.Emit(OpCodes.Clt_Un); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); break;
                            default: il.Emit(OpCodes.Pop); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ldc_I4_0); break;
                        }
                        break;
                }
                il.Emit(OpCodes.Conv_U8);
                g.St(Reg.T);
                break;
            case UopKind.CmpCr:
                g.Ld(Reg.Cr); g.Int(u.Size); g.Ld(u.A); g.LdB(u); il.Emit(u.Cond == Cmp.Hi ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Call, MCr); g.St(Reg.Cr);
                break;
            case UopKind.EvalCond: EmitCond(g, u); il.Emit(OpCodes.Conv_U8); g.St(u.D); break;
            case UopKind.Load:
            {
                EmitEa(g, u);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldloc, g.Ea);
                bool signed = (u.F & UopFlags.Signed) != 0;
                switch (u.Size)
                {
                    case 1: il.Emit(OpCodes.Call, MRead8); if (signed) il.Emit(OpCodes.Conv_I1); break;
                    case 2: il.Emit(OpCodes.Call, MRead16); if (signed) il.Emit(OpCodes.Conv_I2); break;
                    case 4: il.Emit(OpCodes.Call, MRead32); break;
                    default: il.Emit(OpCodes.Call, MRead64); break;
                }
                if (u.Size != 8) il.Emit(signed ? OpCodes.Conv_I8 : OpCodes.Conv_U8);
                g.St(u.D);
                EmitAfter(g, u);
                break;
            }
            case UopKind.Store:
                EmitEa(g, u);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldloc, g.Ea);
                g.Ld(u.D);
                switch (u.Size)
                {
                    case 1: il.Emit(OpCodes.Conv_U1); il.Emit(OpCodes.Call, MWrite8); break;
                    case 2: il.Emit(OpCodes.Conv_U2); il.Emit(OpCodes.Call, MWrite16); break;
                    case 4: il.Emit(OpCodes.Conv_U4); il.Emit(OpCodes.Call, MWrite32); break;
                    default: il.Emit(OpCodes.Call, MWrite64); break;
                }
                EmitAfter(g, u);
                break;
            case UopKind.LoadF or UopKind.StoreF:
                EmitEa(g, u);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldloc, g.Ea); g.Int(u.D); g.Int(u.Size);
                il.Emit(OpCodes.Call, u.K == UopKind.LoadF ? MLoadF : MStoreF);
                EmitAfter(g, u);
                break;
            case UopKind.LoadS or UopKind.StoreS or UopKind.LoadV or UopKind.StoreV:
                EmitEa(g, u);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldloc, g.Ea); g.Int(u.D);
                il.Emit(OpCodes.Call, u.K switch { UopKind.LoadS => MLoadS, UopKind.StoreS => MStoreS, UopKind.LoadV => MLoadV, _ => MStoreV });
                EmitAfter(g, u);
                break;
            case UopKind.LoadQ or UopKind.StoreQ:
                EmitEa(g, u);
                g.SyncOut(u.D);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldloc, g.Ea); g.Int(u.D);
                il.Emit(OpCodes.Call, u.K == UopKind.LoadQ ? MLoadQ : MStoreQ);
                if (u.K == UopKind.LoadQ) { g.SyncIn(u.D); g.Written[u.D] = true; }
                EmitAfter(g, u);
                break;
            case UopKind.PsqLoad or UopKind.PsqStore:
                EmitEa(g, u);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldloc, g.Ea); g.Int(u.D); g.Int(u.Size);
                il.Emit(u.C != 0 ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Call, u.K == UopKind.PsqLoad ? MPsqL : MPsqS);
                EmitAfter(g, u);
                break;
            case UopKind.FAdd or UopKind.FSub or UopKind.FMul or UopKind.FDiv or UopKind.FMadd or UopKind.FMov or UopKind.FNeg:
                ArrayElem(g, FF, u.D);
                ArrayElem(g, FF, u.A); il.Emit(OpCodes.Ldelem_R8);
                if (u.K is not (UopKind.FMov or UopKind.FNeg)) { ArrayElem(g, FF, u.B); il.Emit(OpCodes.Ldelem_R8); }
                switch (u.K)
                {
                    case UopKind.FAdd: il.Emit(OpCodes.Add); break;
                    case UopKind.FSub: il.Emit(OpCodes.Sub); break;
                    case UopKind.FMul: il.Emit(OpCodes.Mul); break;
                    case UopKind.FDiv: il.Emit(OpCodes.Div); break;
                    case UopKind.FMadd: il.Emit(OpCodes.Mul); ArrayElem(g, FF, u.C); il.Emit(OpCodes.Ldelem_R8); il.Emit(OpCodes.Add); break;
                    case UopKind.FNeg: il.Emit(OpCodes.Neg); break;
                }
                if ((u.F & UopFlags.Single) != 0 && u.K is not (UopKind.FMov or UopKind.FNeg)) { il.Emit(OpCodes.Conv_R4); il.Emit(OpCodes.Conv_R8); }
                il.Emit(OpCodes.Stelem_R8);
                break;
            case UopKind.SAdd or UopKind.SSub or UopKind.SMul or UopKind.SDiv or UopKind.SMadd or UopKind.SMov:
                ArrayElem(g, FS, u.D);
                ArrayElem(g, FS, u.A); il.Emit(OpCodes.Ldelem_R4);
                if (u.K != UopKind.SMov) { ArrayElem(g, FS, u.B); il.Emit(OpCodes.Ldelem_R4); }
                switch (u.K)
                {
                    case UopKind.SAdd: il.Emit(OpCodes.Add); break;
                    case UopKind.SSub: il.Emit(OpCodes.Sub); break;
                    case UopKind.SMul: il.Emit(OpCodes.Mul); break;
                    case UopKind.SDiv: il.Emit(OpCodes.Div); break;
                    case UopKind.SMadd:
                        il.Emit(OpCodes.Mul); il.Emit(OpCodes.Conv_R4);
                        ArrayElem(g, FS, u.C); il.Emit(OpCodes.Ldelem_R4); il.Emit(OpCodes.Add);
                        break;
                }
                if (u.K != UopKind.SMov) il.Emit(OpCodes.Conv_R4);
                il.Emit(OpCodes.Stelem_R4);
                break;
            case UopKind.SFipr:
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, FS); g.Int(u.D); g.Int(u.A); g.Int(u.B); il.Emit(OpCodes.Call, MFipr);
                break;
            case UopKind.SFtrv:
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, FS); g.Int(u.D); il.Emit(OpCodes.Call, MFtrv);
                break;
            case UopKind.VAdd or UopKind.VSub or UopKind.VMul or UopKind.VMadd or UopKind.VMulAcc:
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, FV); g.Int((int)u.K); g.Int(u.D); g.Int(u.A); g.Int(u.B); g.Int(u.C);
                il.Emit(OpCodes.Call, MVec);
                break;
            case UopKind.QAddW or UopKind.QSubW or UopKind.QAnd or UopKind.QOr or UopKind.QXor:
                g.SyncOut(u.A, u.B, u.D);
                il.Emit(OpCodes.Ldarg_0); g.Int((int)u.K); g.Int(u.D); g.Int(u.A); g.Int(u.B);
                il.Emit(OpCodes.Call, MQuad);
                g.SyncIn(u.D);
                g.Written[u.D] = true;
                break;
            case UopKind.PAdd or UopKind.PSub or UopKind.PMul or UopKind.PMadd:
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, FP); g.Int((int)u.K); g.Int(u.D); g.Int(u.A); g.Int(u.B); g.Int(u.C);
                il.Emit(OpCodes.Call, MPaired);
                break;
            default: throw new InvalidOperationException("uop " + u.K);
        }
    }

    /// <summary>Whether this runtime compiles dynamic code (false: Reflection.Emit is interpreted or unavailable).</summary>
    public static string RuntimeReport() =>
        $"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, "
        + $"dynamic code supported {System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}, compiled {System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled}, "
        + $"Vector128 accelerated {Vector128.IsHardwareAccelerated}, runtime {(Type.GetType("Mono.Runtime") != null ? "Mono" : "CoreCLR")}";

    /// <summary>Builds a small DynamicMethod (a + b * 3), checks its answer and times calls through its delegate: whether
    /// this runtime generates and runs code at run time, and what one call costs.</summary>
    public static string Probe()
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var dm = new DynamicMethod("probe", typeof(int), [typeof(int), typeof(int)], typeof(CpuState).Module, true);
            var il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldc_I4_3);
            il.Emit(OpCodes.Mul);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Ret);
            var f = dm.CreateDelegate<Func<int, int, int>>();
            int first = f(4, 5);
            double buildMs = sw.Elapsed.TotalMilliseconds;
            const int calls = 10_000_000;
            int acc = 0;
            sw.Restart();
            for (int i = 0; i < calls; i++) acc = f(acc, i);
            double ns = sw.Elapsed.TotalMilliseconds * 1e6 / calls;
            return string.Create(CultureInfo.InvariantCulture,
                $"DynamicMethod built and ran: f(4, 5) = {first} ({(first == 19 ? "right" : "WRONG")}), first build and call {buildMs:F2} ms, {ns:F2} ns per call (checksum {acc})");
        }
        catch (Exception e) when (e is PlatformNotSupportedException or NotSupportedException or InvalidProgramException)
        {
            return "DynamicMethod not available: " + e.GetType().Name + ": " + e.Message;
        }
    }
}
