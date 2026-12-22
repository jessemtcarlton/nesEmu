using NesCore;

namespace X86Core;

// The one-byte opcodes.
public sealed partial class Cpu386
{
    /// <summary>Opcodes that accept LOCK (with a memory destination; the handler checks the form).</summary>
    static readonly bool[] Lockable = MakeLockable();

    static bool[] MakeLockable()
    {
        var t = new bool[256];
        for (int op = 0; op < 0x40; op += 8) { t[op] = true; t[op + 1] = true; }
        foreach (int op in (int[])[0x80, 0x81, 0x82, 0x83, 0x86, 0x87, 0xF6, 0xF7, 0xFE, 0xFF, 0x0F]) t[op] = true;
        return t;
    }

    void Execute()
    {
        bool big = Code32;
        _o32 = big; _a32 = big; _segOvr = -1; _rep = 0; _lock = false; _comp = 0;
        bool chargeM = _addM;
        _addM = false;
        int prefixes = 0;
        int op;
        while (true)
        {
            op = Fetch8();
            switch (op)
            {
                case 0x26: _segOvr = ES; break;
                case 0x2E: _segOvr = CS; break;
                case 0x36: _segOvr = SS; break;
                case 0x3E: _segOvr = DS; break;
                case 0x64: _segOvr = FS; break;
                case 0x65: _segOvr = GS; break;
                case 0x66: _o32 = !big; break;
                case 0x67: _a32 = !big; break;
                case 0xF0: _lock = true; break;
                case 0xF2: _rep = 2; break;
                case 0xF3: _rep = 3; break;
                default: goto Decoded;
            }
            if (++prefixes > 14) throw Gp(0);
        }
    Decoded:
        if (_lock && !Lockable[op]) throw Ud();
        if (op < 0x40 && (op & 7) < 6)
        {
            AluForm(op);
        }
        else
        {
            Op(op);
        }
        if (chargeM) Cycles += _comp;
    }

    void AluForm(int op)
    {
        int aop = op >> 3;
        switch (op & 7)
        {
            case 0:
            case 1:
            {
                int sz = (op & 1) == 0 ? 8 : OpSz;
                ModRM();
                if (_lock && (_mod == 3 || aop == 7)) throw Ud();
                uint r = Alu(aop, GetRM(sz), Reg(_reg, sz), sz);
                if (aop != 7) SetRM(sz, r);
                Clk(2, aop == 7 ? 5 : 7);
                break;
            }
            case 2:
            case 3:
            {
                int sz = (op & 1) == 0 ? 8 : OpSz;
                ModRM();
                if (_lock) throw Ud();
                uint r = Alu(aop, Reg(_reg, sz), GetRM(sz), sz);
                if (aop != 7) SetReg(_reg, sz, r);
                Clk(2, 6);
                break;
            }
            case 4:
            {
                if (_lock) throw Ud();
                uint r = Alu(aop, Regs[EAX] & 0xFF, Fetch8(), 8);
                if (aop != 7) SetR8(EAX, r);
                Cycles += 2;
                break;
            }
            default:
            {
                if (_lock) throw Ud();
                int sz = OpSz;
                uint r = Alu(aop, Reg(EAX, sz), FetchImm(sz), sz);
                if (aop != 7) SetReg(EAX, sz, r);
                Cycles += 2;
                break;
            }
        }
    }

    /// <summary>A condition code (the low nibble of Jcc / SETcc).</summary>
    bool Cond(int cc)
    {
        uint f = Eflags;
        bool r = (cc >> 1) switch
        {
            0 => (f & OF) != 0,
            1 => (f & CF) != 0,
            2 => (f & ZF) != 0,
            3 => (f & (CF | ZF)) != 0,
            4 => (f & SF) != 0,
            5 => (f & PF) != 0,
            6 => ((f & SF) != 0) != ((f & OF) != 0),
            _ => (f & ZF) != 0 || ((f & SF) != 0) != ((f & OF) != 0),
        };
        return r ^ ((cc & 1) != 0);
    }

    /// <summary>A near transfer to <paramref name="target"/> in CS (masked to 16 bits for a 16-bit operand size); #GP(0)
    /// beyond the limit.</summary>
    void NearJump(uint target)
    {
        if (!_o32) target &= 0xFFFF;
        if (target < _segLo[CS] || target > _segHi[CS]) throw Gp(0);
        Eip = target;
        _addM = true;
    }

    void Op(int op)
    {
        switch (op)
        {
            case 0x06: PushV(Sel[ES]); Cycles += 2; break;
            case 0x07: PopSeg(ES); break;
            case 0x0E: PushV(Sel[CS]); Cycles += 2; break;
            case 0x0F: Op0F(); break;
            case 0x16: PushV(Sel[SS]); Cycles += 2; break;
            case 0x17: PopSeg(SS); break;
            case 0x1E: PushV(Sel[DS]); Cycles += 2; break;
            case 0x1F: PopSeg(DS); break;
            case 0x27: Daa(); Cycles += 4; break;
            case 0x2F: Das(); Cycles += 4; break;
            case 0x37: Aaa(false); Cycles += 4; break;
            case 0x3F: Aaa(true); Cycles += 4; break;
            case >= 0x40 and <= 0x47: SetReg(op & 7, OpSz, Inc(Reg(op & 7, OpSz), OpSz)); Cycles += 2; break;
            case >= 0x48 and <= 0x4F: SetReg(op & 7, OpSz, Dec(Reg(op & 7, OpSz), OpSz)); Cycles += 2; break;
            case >= 0x50 and <= 0x57: PushV(Reg(op & 7, OpSz)); Cycles += 2; break;
            case >= 0x58 and <= 0x5F: SetReg(op & 7, OpSz, PopV()); Cycles += 4; break;
            case 0x60: Pusha(); break;
            case 0x61: Popa(); break;
            case 0x62: Bound(); break;
            case 0x63: Arpl(); break;
            case 0x68: PushV(FetchImm(OpSz)); Cycles += 2; break;
            case 0x69:
            case 0x6B:
            {
                int sz = OpSz;
                ModRM();
                uint src = GetRM(sz);
                uint imm = op == 0x69 ? FetchImm(sz) : (uint)(sbyte)Fetch8() & Mask(sz);
                SetReg(_reg, sz, Imul(src, imm, sz));
                Cycles += MulClocks(imm, true, sz) + (_mod == 3 ? 0 : 3);
                break;
            }
            case 0x6A: PushV((uint)(sbyte)Fetch8()); Cycles += 2; break;
            case 0x6C: Ins(8); break;
            case 0x6D: Ins(OpSz); break;
            case 0x6E: Outs(8); break;
            case 0x6F: Outs(OpSz); break;
            case >= 0x70 and <= 0x7F:
            {
                int d = (sbyte)Fetch8();
                if (Cond(op & 15)) { NearJump(Eip + (uint)d); Cycles += 7; }
                else Cycles += 3;
                break;
            }
            case 0x80:
            case 0x81:
            case 0x82:
            case 0x83:
            {
                int sz = op == 0x80 || op == 0x82 ? 8 : OpSz;
                ModRM();
                if (_lock && (_mod == 3 || _reg == 7)) throw Ud();
                uint a = GetRM(sz);
                uint imm = op == 0x83 ? (uint)(sbyte)Fetch8() & Mask(sz) : FetchImm(sz);
                uint r = Alu(_reg, a, imm, sz);
                if (_reg != 7) SetRM(sz, r);
                Clk(2, _reg == 7 ? 5 : 7);
                break;
            }
            case 0x84:
            case 0x85:
            {
                int sz = op == 0x84 ? 8 : OpSz;
                ModRM();
                Alu(4, GetRM(sz), Reg(_reg, sz), sz);
                Clk(2, 5);
                break;
            }
            case 0x86:
            case 0x87:
            {
                int sz = op == 0x86 ? 8 : OpSz;
                ModRM();
                LockOk();
                uint a = GetRM(sz), b = Reg(_reg, sz);
                SetRM(sz, b);
                SetReg(_reg, sz, a);
                Clk(3, 5);
                break;
            }
            case 0x88: ModRM(); SetRM(8, R8(_reg)); Cycles += 2; break;
            case 0x89: ModRM(); SetRM(OpSz, Reg(_reg, OpSz)); Cycles += 2; break;
            case 0x8A: ModRM(); SetR8(_reg, GetRM8()); Clk(2, 4); break;
            case 0x8B: ModRM(); SetReg(_reg, OpSz, GetRM(OpSz)); Clk(2, 4); break;
            case 0x8C:
                ModRM();
                if (_reg > 5) throw Ud();
                if (_mod == 3) SetReg(_rm, OpSz, Sel[_reg]);
                else Write16(_eaSeg, _ea, Sel[_reg]);
                Cycles += 2;
                break;
            case 0x8D: ModRM(); NeedMem(); SetReg(_reg, OpSz, _ea); Cycles += 2; break;
            case 0x8E:
            {
                ModRM();
                if (_reg > 5 || _reg == CS) throw Ud();
                ushort sel = (ushort)GetRM16();
                LoadSeg(_reg, sel);
                if (_reg == SS) _shadow = true;
                Cycles += Protected && !V86 ? (_mod == 3 ? 18 : 19) : (_mod == 3 ? 2 : 5);
                break;
            }
            case 0x8F: PopRM(); break;
            case 0x90: Cycles += 3; break;
            case >= 0x91 and <= 0x97:
            {
                int sz = OpSz, r = op & 7;
                uint a = Reg(EAX, sz);
                SetReg(EAX, sz, Reg(r, sz));
                SetReg(r, sz, a);
                Cycles += 3;
                break;
            }
            case 0x98:
                if (_o32) Regs[EAX] = (uint)(short)Regs[EAX];
                else SetR16(EAX, (uint)(sbyte)Regs[EAX]);
                Cycles += 3;
                break;
            case 0x99:
                if (_o32) Regs[EDX] = (Regs[EAX] & 0x80000000) != 0 ? 0xFFFFFFFF : 0;
                else SetR16(EDX, (Regs[EAX] & 0x8000) != 0 ? 0xFFFFu : 0);
                Cycles += 2;
                break;
            case 0x9A:
            {
                uint off = FetchImm(OpSz);
                ushort sel = Fetch16();
                FarCall(sel, off);
                break;
            }
            case 0x9B: Wait(); break;
            case 0x9C: Pushf(); break;
            case 0x9D: Popf(); break;
            case 0x9E:
                Eflags = (Eflags & ~(SF | ZF | AF | PF | CF)) | ((Regs[EAX] >> 8) & (SF | ZF | AF | PF | CF));
                Cycles += 3;
                break;
            case 0x9F: SetR8(4, (Eflags & 0xD7) | 2); Cycles += 2; break;
            case 0xA0: SetR8(EAX, Read8(DataSeg, Moffs())); Cycles += 4; break;
            case 0xA1: SetReg(EAX, OpSz, ReadSz(DataSeg, Moffs(), OpSz)); Cycles += 4; break;
            case 0xA2: Write8(DataSeg, Moffs(), Regs[EAX]); Cycles += 2; break;
            case 0xA3: WriteSz(DataSeg, Moffs(), OpSz, Regs[EAX]); Cycles += 2; break;
            case 0xA4: Movs(8); break;
            case 0xA5: Movs(OpSz); break;
            case 0xA6: Cmps(8); break;
            case 0xA7: Cmps(OpSz); break;
            case 0xA8: Alu(4, Regs[EAX] & 0xFF, Fetch8(), 8); Cycles += 2; break;
            case 0xA9: Alu(4, Reg(EAX, OpSz), FetchImm(OpSz), OpSz); Cycles += 2; break;
            case 0xAA: Stos(8); break;
            case 0xAB: Stos(OpSz); break;
            case 0xAC: Lods(8); break;
            case 0xAD: Lods(OpSz); break;
            case 0xAE: Scas(8); break;
            case 0xAF: Scas(OpSz); break;
            case >= 0xB0 and <= 0xB7: SetR8(op & 7, Fetch8()); Cycles += 2; break;
            case >= 0xB8 and <= 0xBF: SetReg(op & 7, OpSz, FetchImm(OpSz)); Cycles += 2; break;
            case 0xC0:
            case 0xC1:
            {
                int sz = op == 0xC0 ? 8 : OpSz;
                ModRM();
                uint v = GetRM(sz);
                int count = Fetch8();
                SetRM(sz, Shift(_reg, v, count, sz));
                ShiftClocks();
                break;
            }
            case 0xC2:
            {
                uint n = Fetch16();
                uint target = PopV();
                SetSp(Sp + n);
                NearJump(target);
                Cycles += 10;
                break;
            }
            case 0xC3: NearJump(PopV()); Cycles += 10; break;
            case 0xC4: LoadFarPointer(ES); break;
            case 0xC5: LoadFarPointer(DS); break;
            case 0xC6:
                ModRM();
                if (_reg != 0) throw Ud();
                SetRM(8, Fetch8());
                Cycles += 2;
                break;
            case 0xC7:
                ModRM();
                if (_reg != 0) throw Ud();
                SetRM(OpSz, FetchImm(OpSz));
                Cycles += 2;
                break;
            case 0xC8: Enter(); break;
            case 0xC9:
                if (Stack32) Regs[ESP] = Regs[EBP]; else SetR16(ESP, Regs[EBP]);
                SetReg(EBP, OpSz, PopV());
                Cycles += 4;
                break;
            case 0xCA: FarReturn(Fetch16()); break;
            case 0xCB: FarReturn(0); break;
            case 0xCC: Cycles += Protected ? 59 : 33; SoftInt(3, IntKind.Int3); break;
            case 0xCD:
            {
                int v = Fetch8();
                Cycles += Protected ? 59 : 37;
                if (V86 && Iopl < 3) throw Gp(0);
                SoftInt(v, IntKind.Soft);
                break;
            }
            case 0xCE:
                if ((Eflags & OF) != 0) { Cycles += Protected ? 59 : 35; SoftInt(4, IntKind.Int3); }
                else Cycles += 3;
                break;
            case 0xCF: Iret(); break;
            case 0xD0:
            case 0xD1:
            case 0xD2:
            case 0xD3:
            {
                int sz = (op & 1) == 0 ? 8 : OpSz;
                ModRM();
                uint v = GetRM(sz);
                int count = op < 0xD2 ? 1 : (int)(Regs[ECX] & 0xFF);
                SetRM(sz, Shift(_reg, v, count, sz));
                ShiftClocks();
                break;
            }
            case 0xD4:
            {
                uint b = Fetch8();
                if (b == 0) throw Exc(0);
                uint al = Regs[EAX] & 0xFF;
                uint r = al % b;
                SetR16(EAX, (al / b) << 8 | r);
                SetArith(Szp(r, 8));
                Cycles += 17;
                break;
            }
            case 0xD5:
            {
                uint b = Fetch8();
                uint al = (Regs[EAX] + ((Regs[EAX] >> 8) & 0xFF) * b) & 0xFF;
                SetR16(EAX, al);
                SetArith(Szp(al, 8));
                Cycles += 19;
                break;
            }
            case 0xD6: SetR8(EAX, Cf ? 0xFFu : 0); Cycles += 2; break;
            case 0xD7:
            {
                uint off = (_a32 ? Regs[EBX] : Regs[EBX] & 0xFFFF) + (Regs[EAX] & 0xFF);
                if (!_a32) off &= 0xFFFF;
                SetR8(EAX, Read8(DataSeg, off));
                Cycles += 5;
                break;
            }
            case >= 0xD8 and <= 0xDF: Esc(op); break;
            case 0xE0:
            case 0xE1:
            case 0xE2:
            {
                int d = (sbyte)Fetch8();
                uint c = (_a32 ? Regs[ECX] : Regs[ECX] & 0xFFFF) - 1;
                if (_a32) Regs[ECX] = c; else SetR16(ECX, c);
                if (!_a32) c &= 0xFFFF;
                bool take = c != 0 && (op == 0xE2 || op == 0xE1 == ((Eflags & ZF) != 0));
                if (take) NearJump(Eip + (uint)d);
                Cycles += 11;
                break;
            }
            case 0xE3:
            {
                int d = (sbyte)Fetch8();
                uint c = _a32 ? Regs[ECX] : Regs[ECX] & 0xFFFF;
                if (c == 0) { NearJump(Eip + (uint)d); Cycles += 9; }
                else Cycles += 5;
                break;
            }
            case 0xE4: { ushort p = Fetch8(); SetR8(EAX, In(p, 8)); InClocks(12); break; }
            case 0xE5: { ushort p = Fetch8(); SetReg(EAX, OpSz, In(p, OpSz)); InClocks(12); break; }
            case 0xE6: { ushort p = Fetch8(); Out(p, 8, Regs[EAX]); OutClocks(10); break; }
            case 0xE7: { ushort p = Fetch8(); Out(p, OpSz, Regs[EAX]); OutClocks(10); break; }
            case 0xE8:
            {
                uint d = FetchImm(OpSz);
                uint ret = Eip;
                uint target = _o32 ? ret + d : (ret + d) & 0xFFFF;
                if (target < _segLo[CS] || target > _segHi[CS]) throw Gp(0);
                PushV(ret);
                NearJump(target);
                Cycles += 7;
                break;
            }
            case 0xE9: { uint d = FetchImm(OpSz); NearJump(Eip + d); Cycles += 7; break; }
            case 0xEA:
            {
                uint off = FetchImm(OpSz);
                ushort sel = Fetch16();
                FarJump(sel, off);
                break;
            }
            case 0xEB: { int d = (sbyte)Fetch8(); NearJump(Eip + (uint)d); Cycles += 7; break; }
            case 0xEC: SetR8(EAX, In((ushort)Regs[EDX], 8)); InClocks(13); break;
            case 0xED: SetReg(EAX, OpSz, In((ushort)Regs[EDX], OpSz)); InClocks(13); break;
            case 0xEE: Out((ushort)Regs[EDX], 8, Regs[EAX]); OutClocks(11); break;
            case 0xEF: Out((ushort)Regs[EDX], OpSz, Regs[EAX]); OutClocks(11); break;
            case 0xF1: Cycles += 33; SoftInt(1, IntKind.Int3); break;
            case 0xF4:
                if (Protected && Cpl != 0) throw Gp(0);
                Halted = true;
                Cycles += 5;
                break;
            case 0xF5: Eflags ^= CF; Cycles += 2; break;
            case 0xF6: Group3(8); break;
            case 0xF7: Group3(OpSz); break;
            case 0xF8: Eflags &= ~CF; Cycles += 2; break;
            case 0xF9: Eflags |= CF; Cycles += 2; break;
            case 0xFA:
                if (!IfAllowed()) throw Gp(0);
                Eflags &= ~IF;
                Cycles += 3;
                break;
            case 0xFB:
                if (!IfAllowed()) throw Gp(0);
                if ((Eflags & IF) == 0) _shadow = true;
                Eflags |= IF;
                Cycles += 3;
                break;
            case 0xFC: Eflags &= ~DF; Cycles += 2; break;
            case 0xFD: Eflags |= DF; Cycles += 2; break;
            case 0xFE:
                ModRM();
                if (_reg > 1) throw Ud();
                LockOk();
                SetRM(8, _reg == 0 ? Inc(GetRM8(), 8) : Dec(GetRM8(), 8));
                Clk(2, 6);
                break;
            case 0xFF: Group5(); break;
            default: throw Ud();
        }
    }

    /// <summary>CLI / STI are allowed: real mode, CPL at most IOPL, IOPL 3 in virtual-8086 mode.</summary>
    bool IfAllowed() => !Protected || (V86 ? Iopl == 3 : Cpl <= Iopl);

    void ShiftClocks()
    {
        if (_reg is 2 or 3) Clk(9, 10);
        else Clk(3, 7);
    }

    uint Moffs()
    {
        if (_lock) throw Ud();
        return _a32 ? Fetch32() : Fetch16();
    }

    void PopSeg(int s)
    {
        // a 32-bit pop of a segment register reads only the selector word (and still moves the stack by 4)
        uint v = PeekSz(0, false);
        LoadSeg(s, (ushort)v);
        SetSp(Sp + (_o32 ? 4u : 2u));
        if (s == SS) _shadow = true;
        Cycles += Protected && !V86 ? 21 : 7;
    }

    void PopRM()
    {
        int sz = OpSz;
        uint v = PeekSz(0, _o32);
        SetSp(Sp + (uint)(sz / 8));
        ModRM();
        if (_reg != 0) throw Ud();
        SetRM(sz, v);
        Cycles += _mod == 3 ? 4 : 5;
    }

    void Pusha()
    {
        uint sp = Regs[ESP];
        int sz = OpSz;
        for (int r = 0; r < 8; r++) PushV(r == ESP ? (sz == 32 ? sp : sp & 0xFFFF) : Reg(r, sz));
        Cycles += 18;
    }

    void Popa()
    {
        int sz = OpSz;
        uint step = (uint)(sz / 8);
        var v = _popa;
        for (int r = 7; r >= 0; r--) v[r] = PeekSz((uint)(7 - r) * step, _o32);
        for (int r = 7; r >= 0; r--) if (r != ESP) SetReg(r, sz, v[r]);
        uint sp = Sp + 8 * step;
        SetSp(sp);
        // POPAD on a 16-bit stack: the 386 takes ESP's upper half from the popped ESP image (seen on hardware, SingleStepTests)
        if (_o32 && !Stack32) Regs[ESP] = (v[ESP] & 0xFFFF0000) | (sp & 0xFFFF);
        Cycles += 24;
    }

    [NonState] readonly uint[] _popa = new uint[8];

    void Bound()
    {
        ModRM();
        NeedMem();
        int sz = OpSz;
        if (sz == 16)
        {
            int lo = (short)Read16(_eaSeg, _ea), hi = (short)Read16(_eaSeg, Off(_ea, 2));
            int v = (short)Regs[_reg];
            if (v < lo || v > hi) throw Exc(5);
        }
        else
        {
            int lo = (int)Read32(_eaSeg, _ea), hi = (int)Read32(_eaSeg, Off(_ea, 4));
            int v = (int)Regs[_reg];
            if (v < lo || v > hi) throw Exc(5);
        }
        Cycles += 10;
    }

    /// <summary>An offset <paramref name="delta"/> bytes past <paramref name="ea"/>, wrapping at 64 KB in 16-bit addressing.</summary>
    uint Off(uint ea, uint delta) => _a32 ? ea + delta : (ea + delta) & 0xFFFF;

    void Arpl()
    {
        if (!Protected || V86) throw Ud();
        ModRM();
        uint dst = GetRM16();
        uint src = Regs[_reg] & 0xFFFF;
        if ((dst & 3) < (src & 3))
        {
            SetRM(16, (dst & 0xFFFC) | (src & 3));
            Eflags |= ZF;
        }
        else Eflags &= ~ZF;
        Clk(20, 21);
    }

    void LoadFarPointer(int s)
    {
        ModRM();
        NeedMem();
        uint off = _o32 ? Read32(_eaSeg, _ea) : Read16(_eaSeg, _ea);
        ushort sel = Read16(_eaSeg, Off(_ea, _o32 ? 4u : 2u));
        LoadSeg(s, sel);
        SetReg(_reg, OpSz, off);
        if (s == SS) _shadow = true;
        Cycles += Protected && !V86 ? 22 : 7;
    }

    void Enter()
    {
        uint size = Fetch16();
        int level = Fetch8() & 31;
        int sz = OpSz;
        uint frame;
        PushV(Reg(EBP, sz));
        frame = Sp;
        if (level > 0)
        {
            uint bp = Stack32 ? Regs[EBP] : Regs[EBP] & 0xFFFF;
            uint step = (uint)(sz / 8);
            for (int i = 1; i < level; i++)
            {
                bp = Stack32 ? bp - step : (bp - step) & 0xFFFF;
                PushV(ReadSz(SS, bp, sz));
            }
            PushV(frame);
        }
        uint sp = Sp - size;
        if (!Stack32) sp &= 0xFFFF;
        // the new stack bottom must be writable (the 386 checks it)
        if (size != 0) Lin(SS, sp, 1, true);
        SetReg(EBP, sz, frame);
        SetSp(sp);
        Cycles += level == 0 ? 10 : level == 1 ? 12 : 15 + 4 * (level - 1);
    }

    void Pushf()
    {
        if (V86 && Iopl < 3) throw Gp(0);
        if (_o32) Push32(Eflags & ~(VM | RF));
        else Push16(Eflags & 0xFFFF);
        Cycles += 4;
    }

    void Popf()
    {
        if (V86 && Iopl < 3) throw Gp(0);
        uint v = _o32 ? Pop32() : Pop16();
        uint keep = VM | RF;
        if (Protected)
        {
            if (Cpl > 0) keep |= IoplMask;
            if (Cpl > Iopl && !V86) keep |= IF;
            if (V86) keep |= IoplMask;
        }
        if (!_o32) keep |= 0xFFFF0000;
        Eflags = ((v & ~keep) | (Eflags & keep)) & FlagsMask | 2;
        Cycles += 5;
    }

    void Group3(int sz)
    {
        ModRM();
        switch (_reg)
        {
            case 0:
            case 1:
                if (_lock) throw Ud();
                Alu(4, GetRM(sz), FetchImm(sz), sz);
                Clk(2, 5);
                break;
            case 2:
                LockOk();
                SetRM(sz, ~GetRM(sz) & Mask(sz));
                Clk(2, 6);
                break;
            case 3:
                LockOk();
                SetRM(sz, Neg(GetRM(sz), sz));
                Clk(2, 6);
                break;
            case 4: if (_lock) throw Ud(); Mul1(GetRM(sz), sz, false); break;
            case 5: if (_lock) throw Ud(); Mul1(GetRM(sz), sz, true); break;
            case 6: if (_lock) throw Ud(); Div(GetRM(sz), sz, false); break;
            default: if (_lock) throw Ud(); Div(GetRM(sz), sz, true); break;
        }
    }

    void Group5()
    {
        ModRM();
        int sz = OpSz;
        if (_lock && _reg > 1) throw Ud();
        switch (_reg)
        {
            case 0: LockOk(); SetRM(sz, Inc(GetRM(sz), sz)); Clk(2, 6); break;
            case 1: LockOk(); SetRM(sz, Dec(GetRM(sz), sz)); Clk(2, 6); break;
            case 2:
            {
                uint target = GetRM(sz);
                if (!_o32) target &= 0xFFFF;
                if (target < _segLo[CS] || target > _segHi[CS]) throw Gp(0);
                PushV(Eip);
                NearJump(target);
                Clk(7, 10);
                break;
            }
            case 3:
            {
                NeedMem();
                uint off = _o32 ? Read32(_eaSeg, _ea) : Read16(_eaSeg, _ea);
                ushort sel = Read16(_eaSeg, Off(_ea, _o32 ? 4u : 2u));
                FarCall(sel, off);
                break;
            }
            case 4: NearJump(GetRM(sz)); Clk(7, 10); break;
            case 5:
            {
                NeedMem();
                uint off = _o32 ? Read32(_eaSeg, _ea) : Read16(_eaSeg, _ea);
                ushort sel = Read16(_eaSeg, Off(_ea, _o32 ? 4u : 2u));
                FarJump(sel, off);
                break;
            }
            case 6: PushV(GetRM(sz)); Clk(2, 5); break;
            default: throw Ud();
        }
    }

    // ------------------------------------------------------------- I/O

    void InClocks(int real)
    {
        Cycles += !Protected ? real : V86 || Cpl > Iopl ? real + 14 : real - 6;
    }

    void OutClocks(int real)
    {
        Cycles += !Protected ? real : V86 || Cpl > Iopl ? real + 14 : real - 6;
    }

    /// <summary>The I/O permission check: in protected mode with CPL above IOPL, and always in virtual-8086 mode, every port
    /// the access touches must be clear in the TSS's I/O permission bitmap (#GP(0) otherwise).</summary>
    void CheckIo(ushort port, int sz)
    {
        if (!Protected || !V86 && Cpl <= Iopl) return;
        if ((TrType & 8) == 0 || TrLimit < 0x67) throw Gp(0);
        uint mapBase = SysRead16(TrBase + 0x66);
        uint byteOff = mapBase + (uint)(port >> 3);
        if (byteOff + 1 > TrLimit) throw Gp(0);
        uint bits = SysRead16(TrBase + byteOff);
        uint mask = ((1u << (sz / 8)) - 1) << (port & 7);
        if ((bits & mask) != 0) throw Gp(0);
    }

    uint In(ushort port, int sz)
    {
        CheckIo(port, sz);
        return sz == 8 ? _bus.In8(port) : sz == 16 ? _bus.In16(port) : _bus.In32(port);
    }

    void Out(ushort port, int sz, uint v)
    {
        CheckIo(port, sz);
        if (sz == 8) _bus.Out8(port, (byte)v);
        else if (sz == 16) _bus.Out16(port, (ushort)v);
        else _bus.Out32(port, v);
    }

    void Wait()
    {
        if ((Cr0 & (CrMP | CrTS)) == (CrMP | CrTS)) throw Exc(7);
        Cycles += 6;
    }
}
