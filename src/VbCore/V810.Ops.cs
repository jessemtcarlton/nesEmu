namespace VbCore;

// The instruction decoder (Opcode Map): formats I-VII, the documented cycle counts, and the exceptions instructions raise.
public sealed partial class V810
{
    void Illegal(uint pc) => Raise(0xFF90, 0xFFFFFF90, pc, -1);

    void Execute()
    {
        uint pc = PC;
        bool cached = (Chcw & 2) != 0;
        uint hw = _bus.Fetch16(pc, cached);
        int op = (int)(hw >> 10);
        int r1 = (int)(hw & 31), r2 = (int)((hw >> 5) & 31);
        int cycles = 1;
        bool load = false, store = false;
        if (op < 0x20)
        {
            PC = pc + 2;
            switch (op)
            {
                case 0x00: R[r2] = R[r1]; break;
                case 0x01: R[r2] = Add(R[r2], R[r1]); break;
                case 0x02: R[r2] = Sub(R[r2], R[r1]); break;
                case 0x03: Sub(R[r2], R[r1]); break;
                case 0x04: R[r2] = Shl(R[r2], (int)(R[r1] & 31)); break;
                case 0x05: R[r2] = Shr(R[r2], (int)(R[r1] & 31)); break;
                case 0x06: PC = R[r1] & ~1u; cycles = 3; break;
                case 0x07: R[r2] = Sar(R[r2], (int)(R[r1] & 31)); break;
                case 0x08:
                {
                    long p = (long)(int)R[r2] * (int)R[r1];
                    uint lo = (uint)p;
                    R[30] = (uint)(p >> 32);
                    R[r2] = lo;
                    Psw = (Psw & ~(FlagZ | FlagS | FlagOV)) | (lo == 0 ? FlagZ : 0) | (lo >> 31 << 1) | (p != (int)lo ? FlagOV : 0);
                    cycles = 13;
                    break;
                }
                case 0x09:
                {
                    int b = (int)R[r1];
                    if (b == 0) { PC = pc; Raise(0xFF80, 0xFFFFFF80, pc, -1); cycles = 4; break; }
                    int a = (int)R[r2];
                    if (a == int.MinValue && b == -1)
                    {
                        R[30] = 0;
                        R[r2] = 0x80000000;
                        Psw = (Psw & ~(FlagZ | FlagS | FlagOV)) | FlagS | FlagOV;
                    }
                    else
                    {
                        R[30] = (uint)(a % b);
                        uint q = (uint)(a / b);
                        R[r2] = q;
                        SetZS(q);
                    }
                    cycles = 38;
                    break;
                }
                case 0x0A:
                {
                    ulong p = (ulong)R[r2] * R[r1];
                    uint lo = (uint)p;
                    R[30] = (uint)(p >> 32);
                    R[r2] = lo;
                    Psw = (Psw & ~(FlagZ | FlagS | FlagOV)) | (lo == 0 ? FlagZ : 0) | (lo >> 31 << 1) | (p >> 32 != 0 ? FlagOV : 0);
                    cycles = 13;
                    break;
                }
                case 0x0B:
                {
                    uint b = R[r1];
                    if (b == 0) { PC = pc; Raise(0xFF80, 0xFFFFFF80, pc, -1); cycles = 4; break; }
                    uint a = R[r2];
                    R[30] = a % b;
                    uint q = a / b;
                    R[r2] = q;
                    SetZS(q);
                    cycles = 36;
                    break;
                }
                case 0x0C: SetZS(R[r2] |= R[r1]); break;
                case 0x0D: SetZS(R[r2] &= R[r1]); break;
                case 0x0E: SetZS(R[r2] ^= R[r1]); break;
                case 0x0F: SetZS(R[r2] = ~R[r1]); break;
                case 0x10: R[r2] = (uint)((int)(hw << 27) >> 27); break;
                case 0x11: R[r2] = Add(R[r2], (uint)((int)(hw << 27) >> 27)); break;
                case 0x12: R[r2] = Cond(r1 & 15) ? 1u : 0u; break;
                case 0x13: Sub(R[r2], (uint)((int)(hw << 27) >> 27)); break;
                case 0x14: R[r2] = Shl(R[r2], r1); break;
                case 0x15: R[r2] = Shr(R[r2], r1); break;
                case 0x16: Psw &= ~FlagID; cycles = 12; break;
                case 0x17: R[r2] = Sar(R[r2], r1); break;
                case 0x18:
                    Raise((uint)(0xFFA0 + r1), r1 < 16 ? 0xFFFFFFA0 : 0xFFFFFFB0, pc + 2, -1);
                    cycles = 15;
                    break;
                case 0x19:
                    if ((Psw & FlagNP) != 0) { PC = Fepc & ~1u; Psw = Fepsw & PswMask; }
                    else { PC = Eipc & ~1u; Psw = Eipsw & PswMask; }
                    cycles = 10;
                    break;
                case 0x1A: Halted = true; break;
                case 0x1C: SetSystemRegister(r1, R[r2]); cycles = 8; break;
                case 0x1D: R[r2] = GetSystemRegister(r1); cycles = 8; break;
                case 0x1E: Psw |= FlagID; cycles = 12; break;
                case 0x1F: PC = pc; cycles = BitString(r1, pc); break;
                default: PC = pc; Illegal(pc); break;
            }
        }
        else if (op < 0x28)
        {
            // Bcond: 9-bit displacement from the instruction's own address
            if (Cond((int)(hw >> 9) & 15)) { PC = (pc + (uint)((int)(hw << 23) >> 23)) & ~1u; cycles = 3; }
            else PC = pc + 2;
        }
        else
        {
            uint hw2 = _bus.Fetch16(pc + 2, cached);
            PC = pc + 4;
            switch (op)
            {
                case 0x28: R[r2] = R[r1] + (uint)(short)hw2; break;
                case 0x29: R[r2] = Add(R[r1], (uint)(short)hw2); break;
                case 0x2A:
                case 0x2B:
                {
                    uint disp = (uint)((int)((hw & 0x3FF) << 22 | hw2 << 6) >> 6);
                    if (op == 0x2B) R[31] = pc + 4;
                    PC = (pc + disp) & ~1u;
                    cycles = 3;
                    break;
                }
                case 0x2C: SetZS(R[r2] = R[r1] | hw2); break;
                case 0x2D: SetZS(R[r2] = R[r1] & hw2); break;
                case 0x2E: SetZS(R[r2] = R[r1] ^ hw2); break;
                case 0x2F: R[r2] = R[r1] + (hw2 << 16); break;
                case 0x30: R[r2] = (uint)(sbyte)_bus.Read8(R[r1] + (uint)(short)hw2); load = true; break;
                case 0x31: R[r2] = (uint)(short)_bus.Read16(R[r1] + (uint)(short)hw2); load = true; break;
                case 0x33: R[r2] = _bus.Read32(R[r1] + (uint)(short)hw2); load = true; break;
                case 0x34: case 0x3C: _bus.Write8(R[r1] + (uint)(short)hw2, R[r2]); store = true; break;
                case 0x35: case 0x3D: _bus.Write16(R[r1] + (uint)(short)hw2, R[r2]); store = true; break;
                case 0x37: case 0x3F: _bus.Write32(R[r1] + (uint)(short)hw2, R[r2]); store = true; break;
                case 0x38: R[r2] = _bus.Read8(R[r1] + (uint)(short)hw2); load = true; break;
                case 0x39: R[r2] = _bus.Read16(R[r1] + (uint)(short)hw2); load = true; break;
                case 0x3B: R[r2] = _bus.Read32(R[r1] + (uint)(short)hw2); load = true; break;
                case 0x3A:
                {
                    // CAXI: compare the lock word with reg2; store r30 when equal, the word itself otherwise; reg2 = the word
                    uint addr = (R[r1] + (uint)(short)hw2) & ~3u;
                    uint value = _bus.Read32(addr);
                    Sub(R[r2], value);
                    _bus.Write32(addr, (Psw & FlagZ) != 0 ? R[30] : value);
                    R[r2] = value;
                    cycles = 26;
                    break;
                }
                case 0x3E: cycles = Extended((int)(hw2 >> 10), r1, r2, pc); break;
                default: PC = pc; Illegal(pc); break;
            }
        }
        if (load) cycles = _lastLoad ? 4 : 5;
        if (store) cycles = ++_storeRun <= 2 ? 1 : 4;
        else _storeRun = 0;
        _lastLoad = load;
        R[0] = 0;
        Cycles += cycles;
    }

    /// <summary>Format VII with opcode 111110: floating point and the Nintendo instructions. Returns the cycles taken.</summary>
    int Extended(int sub, int r1, int r2, uint pc)
    {
        switch (sub)
        {
            case 0x00: case 0x02: case 0x03: case 0x04: case 0x05: case 0x06: case 0x07: case 0x0B:
                return Float(sub, r1, r2, pc);
            case 0x08:
            {
                uint v = R[r2];
                R[r2] = (v & 0xFFFF0000) | ((v << 8) & 0xFF00) | ((v >> 8) & 0xFF);
                return 6;
            }
            case 0x09:
            {
                uint v = R[r2];
                R[r2] = (v >> 16) | (v << 16);
                return 1;
            }
            case 0x0A: R[r2] = ReverseBits(R[r1]); return 22;
            case 0x0C: R[r2] = (uint)((int)R[r2] * (((int)R[r1] << 15) >> 15)); return 9;
            default:
                PC = pc;
                Illegal(pc);
                return 4;
        }
    }
}
