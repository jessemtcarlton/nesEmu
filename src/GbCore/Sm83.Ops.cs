namespace GbCore;

/// <summary>Instruction decode and execution. Cycle order per GBCTR chapter 7 (each CpuRead / CpuWrite / CpuIdle is one M-cycle).</summary>
public sealed partial class Sm83
{
    void Execute(byte op)
    {
        var gb = _gb;
        switch (op)
        {
            case 0x00: break; // NOP
            case 0x01: case 0x11: case 0x21: case 0x31: SetRR(op >> 4, Imm16()); break;
            case 0x02: gb.CpuWrite(BC, A); break;
            case 0x12: gb.CpuWrite(DE, A); break;
            case 0x22: { ushort hl = HL; gb.CpuWrite(hl, A); HL = (ushort)(hl + 1); break; }
            case 0x32: { ushort hl = HL; gb.CpuWrite(hl, A); HL = (ushort)(hl - 1); break; }
            case 0x03: case 0x13: case 0x23: case 0x33:
            {
                int p = op >> 4; ushort v = GetRR(p);
                gb.CpuIdle(); gb.OamBugIdu(v);
                SetRR(p, (ushort)(v + 1));
                break;
            }
            case 0x0B: case 0x1B: case 0x2B: case 0x3B:
            {
                int p = op >> 4; ushort v = GetRR(p);
                gb.CpuIdle(); gb.OamBugIdu(v);
                SetRR(p, (ushort)(v - 1));
                break;
            }
            case 0x04: case 0x0C: case 0x14: case 0x1C: case 0x24: case 0x2C: case 0x3C:
            { int r = op >> 3 & 7; SetR(r, Inc(GetR(r))); break; }
            case 0x34: gb.CpuWrite(HL, Inc(gb.CpuRead(HL))); break;
            case 0x05: case 0x0D: case 0x15: case 0x1D: case 0x25: case 0x2D: case 0x3D:
            { int r = op >> 3 & 7; SetR(r, Dec(GetR(r))); break; }
            case 0x35: gb.CpuWrite(HL, Dec(gb.CpuRead(HL))); break;
            case 0x06: case 0x0E: case 0x16: case 0x1E: case 0x26: case 0x2E: case 0x3E:
                SetR(op >> 3 & 7, Imm8()); break;
            case 0x36: { byte n = Imm8(); gb.CpuWrite(HL, n); break; }
            case 0x07: A = Shift(0, A); F &= FlagC; break; // RLCA: Z is always 0
            case 0x0F: A = Shift(1, A); F &= FlagC; break; // RRCA
            case 0x17: A = Shift(2, A); F &= FlagC; break; // RLA
            case 0x1F: A = Shift(3, A); F &= FlagC; break; // RRA
            case 0x08:
            {
                ushort nn = Imm16();
                gb.CpuWrite(nn, (byte)SP);
                gb.CpuWrite((ushort)(nn + 1), (byte)(SP >> 8));
                break;
            }
            case 0x09: case 0x19: case 0x29: case 0x39:
            {
                ushort hl = HL, v = GetRR(op >> 4);
                int r = hl + v;
                gb.CpuIdle();
                F = (byte)((F & FlagZ) | ((hl & 0xFFF) + (v & 0xFFF) > 0xFFF ? FlagH : 0) | (r > 0xFFFF ? FlagC : 0));
                HL = (ushort)r;
                break;
            }
            case 0x0A: A = gb.CpuRead(BC); break;
            case 0x1A: A = gb.CpuRead(DE); break;
            case 0x2A: { ushort hl = HL; A = gb.CpuReadIdu(hl); HL = (ushort)(hl + 1); break; }
            case 0x3A: { ushort hl = HL; A = gb.CpuReadIdu(hl); HL = (ushort)(hl - 1); break; }
            case 0x10: Stop(); break;
            case 0x18: { sbyte e = (sbyte)Imm8(); gb.CpuIdle(); PC = (ushort)(PC + e); break; }
            case 0x20: case 0x28: case 0x30: case 0x38:
            {
                sbyte e = (sbyte)Imm8();
                if (Cond(op >> 3 & 3)) { gb.CpuIdle(); PC = (ushort)(PC + e); }
                break;
            }
            case 0x27: Daa(); break;
            case 0x2F: A = (byte)~A; F |= FlagN | FlagH; break;
            case 0x37: F = (byte)((F & FlagZ) | FlagC); break;
            case 0x3F: F = (byte)((F & FlagZ) | ((F & FlagC) ^ FlagC)); break;
            case 0x76: Halt(); break;
            case >= 0x40 and <= 0x7F:
                SetR(op >> 3 & 7, GetR(op & 7)); // (HL) source or destination costs its one access; LD (HL),(HL) is HALT above
                break;
            case >= 0x80 and <= 0xBF: Alu(op >> 3 & 7, GetR(op & 7)); break;
            case 0xC6: case 0xCE: case 0xD6: case 0xDE: case 0xE6: case 0xEE: case 0xF6: case 0xFE:
                Alu(op >> 3 & 7, Imm8()); break;
            case 0xC0: case 0xC8: case 0xD0: case 0xD8:
                gb.CpuIdle();
                if (Cond(op >> 3 & 3)) { PC = Pop(); gb.CpuIdle(); }
                break;
            case 0xC9: PC = Pop(); gb.CpuIdle(); break;
            case 0xD9: PC = Pop(); gb.CpuIdle(); Ime = true; break; // RETI: IME at once, no delay (TCAGBD 3.3)
            case 0xC1: BC = Pop(); break;
            case 0xD1: DE = Pop(); break;
            case 0xE1: HL = Pop(); break;
            case 0xF1: AF = Pop(); break;
            case 0xC5: Push(BC); break;
            case 0xD5: Push(DE); break;
            case 0xE5: Push(HL); break;
            case 0xF5: Push(AF); break;
            case 0xC2: case 0xCA: case 0xD2: case 0xDA:
            {
                ushort nn = Imm16();
                if (Cond(op >> 3 & 3)) { gb.CpuIdle(); PC = nn; }
                break;
            }
            case 0xC3: { ushort nn = Imm16(); gb.CpuIdle(); PC = nn; break; }
            case 0xE9: PC = HL; break;
            case 0xC4: case 0xCC: case 0xD4: case 0xDC:
            {
                ushort nn = Imm16();
                if (Cond(op >> 3 & 3)) { Push(PC); PC = nn; }
                break;
            }
            case 0xCD: { ushort nn = Imm16(); Push(PC); PC = nn; break; }
            case 0xC7: case 0xCF: case 0xD7: case 0xDF: case 0xE7: case 0xEF: case 0xF7: case 0xFF:
                Push(PC); PC = (ushort)(op & 0x38); break;
            case 0xCB: ExecuteCb(); break;
            case 0xE0: { byte n = Imm8(); gb.CpuWrite((ushort)(0xFF00 | n), A); break; }
            case 0xF0: { byte n = Imm8(); A = gb.CpuRead((ushort)(0xFF00 | n)); break; }
            case 0xE2: gb.CpuWrite((ushort)(0xFF00 | C), A); break;
            case 0xF2: A = gb.CpuRead((ushort)(0xFF00 | C)); break;
            case 0xEA: { ushort nn = Imm16(); gb.CpuWrite(nn, A); break; }
            case 0xFA: { ushort nn = Imm16(); A = gb.CpuRead(nn); break; }
            case 0xE8: { sbyte e = (sbyte)Imm8(); gb.CpuIdle(); gb.CpuIdle(); SP = SpPlus(e); break; }
            case 0xF8: { sbyte e = (sbyte)Imm8(); gb.CpuIdle(); HL = SpPlus(e); break; }
            case 0xF9: gb.CpuIdle(); SP = HL; break;
            case 0xF3: Ime = false; _imePending = false; break;
            case 0xFB: _imePending = true; break;
            default: Locked = true; break; // 0xD3, 0xDB, 0xDD, 0xE3, 0xE4, 0xEB, 0xEC, 0xED, 0xF4, 0xFC, 0xFD
        }
    }

    void Halt()
    {
        bool pending = (_gb.IE & _gb.IF & 0x1F) != 0;
        if (pending && (!Ime || _imeJustEnabled))
        {
            // halt bug (Pan Docs "halt"): HALT ends at once and the next fetch does not advance PC
            _haltBug = true;
            return;
        }
        if (!pending) Halted = true;
        // IME = 1 with an interrupt pending: HALT ends at once and the interrupt is dispatched next
    }

    /// <summary>STOP, a 2-byte instruction whose second byte is ignored (Pan Docs "Using the STOP instruction"). On CGB with
    /// a speed switch armed (KEY1 bit 0) it switches speed; otherwise the CPU stops until a selected joypad line goes low.</summary>
    void Stop()
    {
        PC++;
        if (_gb.SpeedSwitch()) return;
        Stopped = true;
        _gb.EnterStop();
    }
}
