namespace SaturnCore;

/// <summary>
/// The SCU's DSP (SCU User's Manual ST-097, chapter 4): 256 words of program RAM, four 64-word data RAMs addressed by CT0-CT3,
/// the 32 x 32 multiplier into P (48 bits, PH:PL), the 48-bit ALU into A (ACH:ACL), the X, Y and D1 bus moves of an operation
/// command running together, the load-immediate (MVI) with its conditions, the D0-bus DMA (to and from the data RAMs, into the
/// program RAM), the jumps, the loop bottom (BTM, LPS) and END / ENDI. The program control port PPAF (25FE0080h) starts, steps
/// and pauses it; the program and data ports (PPD, PDA, PDD) load it.
/// <para>Each instruction takes one DSP cycle, two SH-2 states (the DSP runs at 14.3 MHz). A jump, BTM and a load of PC take
/// effect after the instruction that follows them, which the DSP has already fetched ("pre-fetched commands will be
/// executed", section 4.3). An operation command reads every source first (data RAM, ACL, PL, the product of RX and RY), then
/// writes: the ALU's result of this instruction is what MOV ALU,A and MOV ALL / ALH take. D0-bus DMA runs to its end at once
/// (T0 is set and cleared inside the instruction).</para>
/// </summary>
public sealed class ScuDsp
{
    /// <summary>The D0 bus as the DSP's DMA sees it (the SCU's view of the A-bus, the B-bus and the work RAM).</summary>
    public interface ID0Bus
    {
        uint Read32(uint address);
        void Write32(uint address, uint value);
    }

    [NonState] ID0Bus? _bus;

    public readonly uint[] Program = new uint[256];
    /// <summary>The data RAMs: RAM n is words n*64 to n*64+63.</summary>
    public readonly uint[] Data = new uint[256];
    public readonly byte[] Ct = new byte[4];

    public byte Pc;
    public uint Rx, Ry;
    /// <summary>P (48 bits) and A (48 bits), held sign-extended in 64 bits.</summary>
    public long P, A;
    /// <summary>The ALU's last result (48 bits; ALH:ALL).</summary>
    public long Alu;
    public uint Ra0, Wa0;
    public ushort Lop;
    public byte Top;
    public bool Ex, Paused, FlagS, FlagZ, FlagC, FlagV, FlagE, FlagT0;
    /// <summary>The data RAM address port (PDA): RAM in bits 7-6, the word in bits 5-0.</summary>
    byte _pda;
    /// <summary>A jump waiting for the next instruction to run (-1: none).</summary>
    int _delayedPc = -1;
    /// <summary>LPS is repeating the instruction at this address.</summary>
    bool _repeat;
    /// <summary>SH-2 states not yet turned into DSP cycles.</summary>
    long _owed;

    /// <summary>ENDI ran: the SCU's DSP-end interrupt.</summary>
    [NonState] public Action? EndInterrupt;

    /// <summary>Instructions run since power on (statistics).</summary>
    [NonState] public long Instructions;

    public void Attach(ID0Bus bus) => _bus = bus;

    public void Reset()
    {
        Array.Clear(Program);
        Array.Clear(Data);
        Array.Clear(Ct);
        Pc = 0;
        Rx = Ry = 0;
        P = A = Alu = 0;
        Ra0 = Wa0 = 0;
        Lop = 0; Top = 0;
        Ex = Paused = FlagS = FlagZ = FlagC = FlagV = FlagE = FlagT0 = false;
        _pda = 0;
        _delayedPc = -1;
        _repeat = false;
        _owed = 0;
    }

    public bool IsConsistent() => Program.Length == 256 && Data.Length == 256 && Ct.Length == 4;

    // ------------------------------------------------------------------ the ports

    /// <summary>PPAF read: T0 (23), S (22), Z (21), C (20), V (19, cleared by the read), E (18, cleared by the read), EX (16),
    /// the program counter (7-0).</summary>
    public uint ReadControl()
    {
        uint v = (FlagT0 ? 1u << 23 : 0) | (FlagS ? 1u << 22 : 0) | (FlagZ ? 1u << 21 : 0) | (FlagC ? 1u << 20 : 0)
            | (FlagV ? 1u << 19 : 0) | (FlagE ? 1u << 18 : 0) | (Ex ? 1u << 16 : 0) | Pc;
        FlagV = false;
        FlagE = false;
        return v;
    }

    /// <summary>The value <see cref="ReadControl"/> would give, without clearing anything (debuggers, tests).</summary>
    public uint PeekControl()
    {
        bool v = FlagV, e = FlagE;
        uint r = ReadControl();
        FlagV = v; FlagE = e;
        return r;
    }

    /// <summary>PPAF write: PR (26) ends a pause, EP (25) pauses, ES (17) steps one instruction while stopped, EX (16) starts or
    /// stops, LE (15) loads the program counter from bits 7-0 while stopped.</summary>
    public void WriteControl(uint v)
    {
        if (Ex)
        {
            if ((v & 1u << 26) != 0) Paused = false;
            if ((v & 1u << 25) != 0) Paused = true;
        }
        if (!Ex && (v & 1u << 15) != 0) { Pc = (byte)v; _delayedPc = -1; _repeat = false; }
        bool ex = (v & 1u << 16) != 0;
        if (!Ex && !ex && (v & 1u << 17) != 0) Step();
        Ex = ex;
        if (!ex) Paused = false;
    }

    /// <summary>PPD write: a word into the program RAM at the program counter, which counts up (refused while running).</summary>
    public void WriteProgram(uint v)
    {
        if (Ex) return;
        Program[Pc] = v;
        Pc++;
    }

    /// <summary>PDA write.</summary>
    public void WriteDataAddress(uint v)
    {
        if (!Ex) _pda = (byte)v;
    }

    /// <summary>PDD read: the data RAM word at PDA, which counts up within its RAM (refused while running: 0).</summary>
    public uint ReadData()
    {
        if (Ex) return 0;
        uint v = Data[_pda];
        _pda = (byte)((_pda & 0xC0) | ((_pda + 1) & 0x3F));
        return v;
    }

    /// <summary>PDD write.</summary>
    public void WriteData(uint v)
    {
        if (Ex) return;
        Data[_pda] = v;
        _pda = (byte)((_pda & 0xC0) | ((_pda + 1) & 0x3F));
    }

    // ------------------------------------------------------------------ running

    /// <summary>Runs for <paramref name="sh2States"/> SH-2 states (one instruction per two) while EX is set and not paused.</summary>
    public void Run(long sh2States)
    {
        if (!Ex || Paused) { _owed = 0; return; }
        _owed += sh2States;
        while (_owed >= 2 && Ex && !Paused)
        {
            _owed -= 2;
            Step();
        }
        if (!Ex) _owed = 0;
    }

    /// <summary>Runs one instruction.</summary>
    public void Step()
    {
        int at = Pc;
        uint op = Program[at];
        Instructions++;
        int jumpAfter = _delayedPc;
        _delayedPc = -1;
        if (_repeat)
        {
            // LPS: the instruction after it runs LOP + 1 times in all, the PC staying on it
            if (Lop == 0) { _repeat = false; Pc = (byte)(at + 1); }
            else Lop--;
        }
        else Pc = (byte)(at + 1);
        switch (op >> 30)
        {
            case 0: Operation(op); break;
            case 2: LoadImmediate(op, at); break;
            case 3:
                switch ((op >> 28) & 3)
                {
                    case 0: Dma(op); break;
                    case 1: if (Condition((int)(op >> 19) & 0x3F)) _delayedPc = (int)(op & 0xFF); break;
                    case 2:
                        if ((op & 1u << 27) == 0)
                        {
                            // BTM: back to TOP while LOP is not 0
                            if (Lop != 0) { Lop--; _delayedPc = Top; }
                        }
                        else if (Lop != 0) _repeat = true; // LPS: the next instruction runs LOP + 1 times
                        break;
                    default:
                        Ex = false;
                        if ((op & 1u << 27) != 0) { FlagE = true; EndInterrupt?.Invoke(); }
                        break;
                }
                break;
            default: break; // bits 31-30 = 01: not an instruction (no operation)
        }
        if (jumpAfter >= 0 && !_repeat) Pc = (byte)jumpAfter;
    }

    /// <summary>The MVI and JMP conditions: bits 3-0 choose T0, C, S, Z; bit 5 says whether a chosen flag must be set (any of
    /// them) or all of them clear. 0: always.</summary>
    bool Condition(int c)
    {
        if (c == 0) return true;
        bool any = ((c & 1) != 0 && FlagZ) || ((c & 2) != 0 && FlagS) || ((c & 4) != 0 && FlagC) || ((c & 8) != 0 && FlagT0);
        return (c & 0x20) != 0 ? any : !any;
    }

    uint ReadRam(int sel, ref bool inc0, ref bool inc1, ref bool inc2, ref bool inc3)
    {
        int ram = sel & 3;
        uint v = Data[ram * 64 + (Ct[ram] & 63)];
        if ((sel & 4) != 0)
        {
            switch (ram)
            {
                case 0: inc0 = true; break;
                case 1: inc1 = true; break;
                case 2: inc2 = true; break;
                default: inc3 = true; break;
            }
        }
        return v;
    }

    void Operation(uint op)
    {
        bool i0 = false, i1 = false, i2 = false, i3 = false;
        long product = (long)(int)Rx * (int)Ry << 16 >> 16; // the low 48 bits of the 64-bit product, sign-extended
        uint acl = (uint)A, pl = (uint)P;

        // ALU (bits 29-26) from the registers as they stand; a 32-bit operation keeps ACH in the result's upper 16 bits
        // (unverified: the manual gives only the 32-bit result)
        int aluCode = (int)(op >> 26) & 15;
        uint r32 = 0;
        bool op32 = true;
        switch (aluCode)
        {
            case 0x1: r32 = acl & pl; FlagC = false; break;
            case 0x2: r32 = acl | pl; FlagC = false; break;
            case 0x3: r32 = acl ^ pl; FlagC = false; break;
            case 0x4:
                {
                    ulong s = (ulong)acl + pl;
                    r32 = (uint)s;
                    FlagC = (s >> 32) != 0;
                    if ((~(acl ^ pl) & (acl ^ r32) & 0x80000000) != 0) FlagV = true;
                    break;
                }
            case 0x5:
                {
                    ulong s = (ulong)acl - pl;
                    r32 = (uint)s;
                    FlagC = (s >> 32) != 0;
                    if (((acl ^ pl) & (acl ^ r32) & 0x80000000) != 0) FlagV = true;
                    break;
                }
            case 0x6:
                {
                    // AD2: ACH:ACL + PH:PL, 48 bits
                    ulong a48 = (ulong)A & 0xFFFFFFFFFFFF, p48 = (ulong)P & 0xFFFFFFFFFFFF;
                    ulong s = a48 + p48;
                    FlagC = (s >> 48) != 0;
                    ulong r = s & 0xFFFFFFFFFFFF;
                    if ((~(a48 ^ p48) & (a48 ^ r) & 0x800000000000) != 0) FlagV = true;
                    FlagS = (r & 0x800000000000) != 0;
                    FlagZ = r == 0;
                    Alu = (long)(r << 16) >> 16;
                    op32 = false;
                    break;
                }
            case 0x8: FlagC = (acl & 1) != 0; r32 = (uint)((int)acl >> 1); break;
            case 0x9: FlagC = (acl & 1) != 0; r32 = acl >> 1 | acl << 31; break;
            case 0xA: FlagC = (acl & 0x80000000) != 0; r32 = acl << 1; break;
            case 0xB: FlagC = (acl & 0x80000000) != 0; r32 = acl << 1 | acl >> 31; break;
            case 0xF: FlagC = (acl & 0x01000000) != 0; r32 = acl << 8 | acl >> 24; break;
            default: op32 = false; break; // NOP and the unused codes leave the ALU alone
        }
        if (op32)
        {
            FlagS = (r32 & 0x80000000) != 0;
            FlagZ = r32 == 0;
            Alu = (long)((((ulong)A & 0xFFFF00000000) | r32) << 16) >> 16;
        }
        // sources of the moves, all read before anything is written
        bool xMove = (op & 1u << 25) != 0;
        int pOp = (int)(op >> 23) & 3;
        int xSel = (int)(op >> 20) & 7;
        bool yMove = (op & 1u << 19) != 0;
        int aOp = (int)(op >> 17) & 3;
        int ySel = (int)(op >> 14) & 7;
        uint xVal = 0, yVal = 0, pVal = 0, aVal = 0;
        if (xMove) xVal = ReadRam(xSel, ref i0, ref i1, ref i2, ref i3);
        if (pOp == 3) { bool j0 = false, j1 = false, j2 = false, j3 = false; pVal = ReadRam(xSel, ref j0, ref j1, ref j2, ref j3); i0 |= j0; i1 |= j1; i2 |= j2; i3 |= j3; }
        if (yMove) yVal = ReadRam(ySel, ref i0, ref i1, ref i2, ref i3);
        if (aOp == 3) { bool j0 = false, j1 = false, j2 = false, j3 = false; aVal = ReadRam(ySel, ref j0, ref j1, ref j2, ref j3); i0 |= j0; i1 |= j1; i2 |= j2; i3 |= j3; }

        int d1 = (int)(op >> 12) & 3;
        int dest = (int)(op >> 8) & 15;
        uint d1Val = 0;
        bool d1Write = false;
        if (d1 == 1) { d1Val = (uint)(sbyte)op; d1Write = true; }
        else if (d1 == 3)
        {
            int src = (int)op & 15;
            d1Write = true;
            switch (src)
            {
                case <= 7: d1Val = ReadRam(src, ref i0, ref i1, ref i2, ref i3); break;
                case 9: d1Val = (uint)Alu; break;                  // ALL
                case 10: d1Val = (uint)(Alu >> 32) & 0xFFFF; break; // ALH (unverified: the ALU's high 16 bits)
                default: d1Write = false; break;
            }
        }

        // writes
        if (xMove) Rx = xVal;
        if (pOp == 2) P = product;
        else if (pOp == 3) P = (int)pVal;
        if (yMove) Ry = yVal;
        if (aOp == 1) A = 0;
        else if (aOp == 2) A = Alu;
        else if (aOp == 3) A = (int)aVal;
        if (i0) Ct[0] = (byte)((Ct[0] + 1) & 63);
        if (i1) Ct[1] = (byte)((Ct[1] + 1) & 63);
        if (i2) Ct[2] = (byte)((Ct[2] + 1) & 63);
        if (i3) Ct[3] = (byte)((Ct[3] + 1) & 63);
        if (d1Write) WriteDest(dest, d1Val);
    }


    /// <summary>The D1-bus and MVI destinations: 0-3 data RAM n at CTn (then CTn counts up), 4 RX, 5 PL (PH from its sign), 6 RA0,
    /// 7 WA0, 10 LOP, 11 TOP, 12-15 CT0-CT3.</summary>
    void WriteDest(int d, uint v)
    {
        switch (d)
        {
            case <= 3: Data[d * 64 + (Ct[d] & 63)] = v; Ct[d] = (byte)((Ct[d] + 1) & 63); break;
            case 4: Rx = v; break;
            case 5: P = (int)v; break;
            case 6: Ra0 = v; break;
            case 7: Wa0 = v; break;
            case 10: Lop = (ushort)(v & 0xFFF); break;
            case 11: Top = (byte)v; break;
            case 12: case 13: case 14: case 15: Ct[d - 12] = (byte)(v & 63); break;
        }
    }

    /// <summary>MVI: bits 29-26 the destination (as D1's, and 12 = PC); bit 25 clear: a 25-bit signed immediate, always;
    /// set: a 19-bit one under the condition in bits 24-19. A load of PC keeps the address after the MVI in TOP (the
    /// subroutine call of section 4.4) and jumps after the next instruction.</summary>
    void LoadImmediate(uint op, int at)
    {
        int d = (int)(op >> 26) & 15;
        uint imm;
        if ((op & 1u << 25) == 0) imm = (uint)((int)(op << 7) >> 7);
        else
        {
            if (!Condition((int)(op >> 19) & 0x3F)) return;
            imm = (uint)((int)(op << 13) >> 13);
        }
        if (d == 12)
        {
            Top = (byte)(at + 1);
            _delayedPc = (int)(imm & 0xFF);
            return;
        }
        WriteDest(d, imm);
    }

    static readonly int[] AddStep = [0, 1, 2, 4, 8, 16, 32, 64];

    /// <summary>DMA over the D0 bus. Bits 17-15 the address step (0, 1, 2, 4 ... 64 long words), bit 14 hold (RA0 / WA0 keep their
    /// start value), bit 13 the count from a data RAM (bits 2-0 as an X source) instead of bits 7-0, bit 12 the direction
    /// (0: D0 to the DSP, 1: the DSP to D0), bits 10-8 the RAM (0-3 data RAM n at CTn, 4 the program RAM from address 0).</summary>
    void Dma(uint op)
    {
        int step = AddStep[(op >> 15) & 7];
        bool hold = (op & 1u << 14) != 0;
        bool toD0 = (op & 1u << 12) != 0;
        int ram = (int)(op >> 8) & 7;
        int count;
        if ((op & 1u << 13) == 0) count = (int)(op & 0xFF);
        else
        {
            bool i0 = false, i1 = false, i2 = false, i3 = false;
            count = (int)ReadRam((int)op & 7, ref i0, ref i1, ref i2, ref i3);
            if (i0) Ct[0] = (byte)((Ct[0] + 1) & 63);
            if (i1) Ct[1] = (byte)((Ct[1] + 1) & 63);
            if (i2) Ct[2] = (byte)((Ct[2] + 1) & 63);
            if (i3) Ct[3] = (byte)((Ct[3] + 1) & 63);
        }
        if (count <= 0) count = count == 0 && (op & 1u << 13) == 0 ? 256 : Math.Max(count, 0); // an immediate 0 moves 256 words (unverified)
        count = Math.Min(count, 256);
        FlagT0 = true;
        uint addr = toD0 ? Wa0 : Ra0;
        int progAt = 0;
        for (int i = 0; i < count; i++)
        {
            uint byteAddr = (addr << 2) & 0x07FFFFFC;
            if (toD0)
            {
                int r = ram & 3;
                uint v = Data[r * 64 + (Ct[r] & 63)];
                Ct[r] = (byte)((Ct[r] + 1) & 63);
                _bus?.Write32(byteAddr, v);
            }
            else
            {
                uint v = _bus?.Read32(byteAddr) ?? 0;
                if (ram >= 4) Program[progAt++ & 0xFF] = v;
                else
                {
                    Data[ram * 64 + (Ct[ram] & 63)] = v;
                    Ct[ram] = (byte)((Ct[ram] + 1) & 63);
                }
            }
            addr += (uint)step;
        }
        if (!hold)
        {
            if (toD0) Wa0 = addr;
            else Ra0 = addr;
        }
        FlagT0 = false;
    }
}
