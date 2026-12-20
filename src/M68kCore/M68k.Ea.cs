using NesCore;

namespace M68kCore;

// Effective addresses. Modes are numbered 0-11: Dn, An, (An), (An)+, -(An), d16(An), d8(An,Xn), abs.W, abs.L, d16(PC),
// d8(PC,Xn), #imm (EaMode). Timing follows the user's manual's effective address table: each extension word and each operand
// word is a 4-clock bus cycle, -(An) and the indexed modes add 2 internal clocks.
public sealed partial class M68k
{
    /// <summary>Operand address of the last memory operand (read-modify-write instructions write back there).</summary>
    [NonState] uint _ea;

    const int MDn = 0, MAn = 1, MInd = 2, MPost = 3, MPre = 4, MDisp = 5, MIdx = 6, MAbsW = 7, MAbsL = 8, MPcDisp = 9, MPcIdx = 10, MImm = 11;

    /// <summary>The mode number 0-11 of the ea field in the low 6 bits of <paramref name="op"/>, 12+ for the invalid ones.</summary>
    static int EaMode(int op) { int m = (op >> 3) & 7; return m < 7 ? m : 7 + (op & 7); }

    /// <summary>The index register's value of a brief extension word.</summary>
    uint Index(ushort ext)
    {
        int r = (ext >> 12) & 7;
        uint x = (ext & 0x8000) != 0 ? A[r] : D[r];
        if ((ext & 0x0800) == 0) x = (uint)(short)x;
        return x + (uint)(sbyte)ext;
    }

    /// <summary>Computes the address of a memory operand (modes 2-10), fetching extension words; (An)+ and -(An) update An.
    /// <paramref name="predecPenalty"/>: -(An) spends its 2 internal clocks (not for MOVE's and the X instructions' destination).</summary>
    uint Address(int mode, int reg, int size, bool predecPenalty = true)
    {
        switch (mode)
        {
            case MInd: return A[reg];
            case MPost:
                {
                    uint a = A[reg];
                    A[reg] = a + (size == 0 && reg == 7 ? 2u : 1u << size);
                    return a;
                }
            case MPre:
                {
                    if (predecPenalty) Cycles += 2;
                    uint a = A[reg] - (size == 0 && reg == 7 ? 2u : 1u << size);
                    A[reg] = a;
                    return a;
                }
            case MDisp: return A[reg] + (uint)(short)FetchExt();
            case MIdx:
                {
                    ushort ext = FetchExt();
                    Cycles += 2;
                    return A[reg] + Index(ext);
                }
            case MAbsW: return (uint)(short)FetchExt();
            case MAbsL:
                {
                    uint hi = FetchExt();
                    return hi << 16 | FetchExt();
                }
            case MPcDisp:
                {
                    uint b = _fp - 2;
                    return b + (uint)(short)FetchExt();
                }
            default: // MPcIdx
                {
                    uint b = _fp - 2;
                    ushort ext = FetchExt();
                    Cycles += 2;
                    return b + Index(ext);
                }
        }
    }

    /// <summary>Reads a sized memory operand.</summary>
    uint ReadAt(uint a, int size) => size == 0 ? ReadB(a) : size == 1 ? ReadW(a) : ReadL(a);

    /// <summary>Writes a sized memory operand (long: high word first).</summary>
    void WriteAt(uint a, int size, uint v)
    {
        if (size == 0) WriteB(a, v);
        else if (size == 1) WriteW(a, v);
        else WriteL(a, v);
    }

    /// <summary>Reads the operand of any mode (register, memory or immediate); a memory operand's address is left in <see cref="_ea"/>.</summary>
    uint ReadEa(int mode, int reg, int size)
    {
        switch (mode)
        {
            case MDn: return D[reg] & Mask(size);
            case MAn: return A[reg] & Mask(size);
            case MImm:
                if (size < 2) return FetchExt() & Mask(size);
                uint hi = FetchExt();
                return hi << 16 | FetchExt();
            default:
                _ea = Address(mode, reg, size);
                return ReadAt(_ea, size);
        }
    }

    /// <summary>The target of JMP / JSR: extension words are taken from IRC without refilling it (the jump refills the queue),
    /// except the first word of abs.L. Internal clocks: 2 for d16 and abs.W, 6 for the indexed modes.</summary>
    uint JumpAddress(int mode, int reg)
    {
        switch (mode)
        {
            case MInd: return A[reg];
            case MDisp: Cycles += 2; return A[reg] + (uint)(short)IRC;
            case MIdx: Cycles += 6; return A[reg] + Index(IRC);
            case MAbsW: Cycles += 2; return (uint)(short)IRC;
            case MAbsL:
                {
                    uint hi = FetchExt();
                    return hi << 16 | IRC;
                }
            case MPcDisp: Cycles += 2; return _fp - 2 + (uint)(short)IRC;
            default: Cycles += 6; return _fp - 2 + Index(IRC); // MPcIdx
        }
    }

    /// <summary>Extension words of a control mode (the return address of JSR skips them).</summary>
    static int ExtWords(int mode) => mode switch { MDisp or MIdx or MAbsW or MPcDisp or MPcIdx => 1, MAbsL => 2, _ => 0 };
}
