namespace GwCore;

// The SM510: 1990 Sharp Microcomputers Data Book, "SM510 4-Bit Microcomputer (LCD Driver)": the instruction set table, the
// ROM map (Pu 2 bits, PM 4 bits, PL 6-bit polynomial counter; ACL at 3-7-00, clock restart at 1-0-00), the RAM map (8 files x
// 16 words; files 6 and 7 are the display RAM), the 2-level stack S / R, the W strobe register, L / Y for the bs output, BP / BC
// for the LCD, the R1 / R2 buzzer outputs, the divider with its 1-second flag.
public sealed partial class GwCpu
{
    /// <summary>SM510 stack, first level (S): page and step packed Pu &lt;&lt; 10 | PM &lt;&lt; 6 | PL.</summary>
    public int StackS;
    /// <summary>SM510 stack, second level (R).</summary>
    public int StackR;
    /// <summary>SM510 W register: the S1-S8 key strobes (bit 0 = S1), shifted by WR / WS.</summary>
    public int W;
    /// <summary>SM510 L register (ATL): the bs segment output on each common.</summary>
    public int L;
    /// <summary>SM510 Y register (ATFC): the bs output's flashing mask.</summary>
    public int Y;
    /// <summary>SM510 BC flip-flop (BDC): 1 blanks the LCD (its bleeder current off).</summary>
    public bool Bc;

    void ResetSm510()
    {
        StackS = StackR = 0;
        W = L = Y = 0;
        Bc = false;
    }

    int PackedPc => (Pu << 10) | (Pm << 6) | Pl;

    void JumpPacked(int pc)
    {
        Pu = (pc >> 10) & 3;
        Pm = (pc >> 6) & 15;
        Pl = pc & 63;
    }

    /// <summary>The two-byte instructions: LBL, TL, TML.</summary>
    static bool TwoByteSm510(int op) => op is 0x5F or (>= 0x70 and <= 0x7A) or (>= 0x7C and <= 0x7F);

    int StepSm510()
    {
        int stepPl = Pl;
        int op = Fetch();
        if (Skip)
        {
            // a skipped instruction takes its cycles; the data books do not say how a skipped two-byte one ends, so it is
            // skipped whole
            Skip = false;
            SbmStep = false;
            LaxPrevious = false;
            if (TwoByteSm510(op)) { Fetch(); return 2; }
            return 1;
        }
        bool lax = op is >= 0x20 and <= 0x2F;
        if (lax && LaxPrevious) return 1;   // LAX: "skip when in succession"
        LaxPrevious = lax;
        int ram = RamIndex;
        SbmStep = false;
        int m = Ram[ram];
        switch (op)
        {
            case 0x00: break;                                   // SKIP
            case 0x01: Bp = Acc & 1; break;                     // ATBP
            case 0x02: SbmStep = true; break;                   // SBM: BM2 <- 1 for the next step only
            case 0x03: Pl = (stepPl & 0x30) | Acc; break;       // ATPL: PL3-PL0 <- Acc, within the ATPL's own quarter page
            case >= 0x04 and <= 0x07: Ram[ram] = (byte)(m & ~(1 << (op & 3))); break;   // RM
            case 0x08: Acc = (Acc + m) & 15; break;             // ADD
            case 0x09:                                          // ADD11: with carry, skip on carry
                {
                    int s = Acc + m + (Carry ? 1 : 0);
                    Carry = s > 15;
                    Acc = s & 15;
                    Skip = Carry;
                    break;
                }
            case 0x0A: Acc ^= 15; break;                        // COMA
            case 0x0B: (Acc, Bl) = (Bl, Acc); break;            // EXBLA
            case >= 0x0C and <= 0x0F: Ram[ram] = (byte)(m | (1 << (op & 3))); break;    // SM
            case >= 0x10 and <= 0x1F: ExchangeGroup(op, ram, m, sm5a: false); break;    // EXC, EXCI, LDA, EXCD
            case >= 0x20 and <= 0x2F: Acc = op & 15; break;     // LAX
            case 0x3A: Acc = (Acc + 10) & 15; break;            // DC: Acc + 1010b, no skip
            case >= 0x30 and <= 0x3F:                           // ADX: skip on carry
                {
                    int s = Acc + (op & 15);
                    Acc = s & 15;
                    Skip = s > 15;
                    break;
                }
            case >= 0x40 and <= 0x4F:                           // LB: BL3, BL2 <- I3 or I2; BL1, BL0 <- I3, I2; BM1, BM0 <- I1, I0
                {
                    // The data book's circled plus is read as OR (words 0, D, E, F), not XOR (0, D, E, 3): Turtle Bridge's ACL clear
                    // runs each file down from the word LB E gives, and only with F does it clear whole files, as it does file 7
                    // with LBL; with 3, Turtle Bridge, Oil Panic and Rain Shower never start a game (GWCORE.md).
                    int i3 = (op >> 3) & 1, i2 = (op >> 2) & 1, x = i3 | i2;
                    Bl = (x << 3) | (x << 2) | (i3 << 1) | i2;
                    Bm = (Bm & 4) | (op & 3);
                    break;
                }
            case 0x51: Skip = !KeyBeta; InputRead = true; break;            // TB: skip if beta = 1 (the input idles high)
            case 0x52: Skip = !Carry; break;                                // TC
            case 0x53: Skip = Acc == m; break;                              // TAM
            case >= 0x54 and <= 0x57: Skip = ((m >> (op & 3)) & 1) != 0; break;   // TMI
            case 0x58: Skip = !Gamma; Gamma = false; break;                 // TIS: skip if the 1-second flag is 0; clear it
            case 0x59: L = Acc; break;                                      // ATL
            case 0x5A: Skip = Acc == 0; break;                              // TA0
            case 0x5B: Skip = Acc == Bl; break;                             // TABL
            case 0x5D: Halted = true; break;                                // CEND
            case 0x5E: Skip = !KeyBa; InputRead = true; break;              // TAL: skip if BA = 1
            case 0x5F:                                                      // LBL: BM <- I6-I4, BL <- I3-I0
                {
                    int b = Fetch();
                    Bm = (b >> 4) & 7;
                    Bl = b & 15;
                    return 2;
                }
            case 0x60: Y = Acc; break;                                      // ATFC
            case 0x61: ROut = Acc & 3; break;                               // ATR
            case 0x62: W = (W << 1) & 0xFF; break;                          // WR
            case 0x63: W = ((W << 1) | 1) & 0xFF; break;                    // WS
            case 0x64: Skip = Bl == 15; Bl = (Bl + 1) & 15; break;          // INCB
            case 0x65: Divider = 0; break;                                  // IDIV
            case 0x66: Carry = false; break;                                // RC
            case 0x67: Carry = true; break;                                 // SC
            case 0x68: Skip = (Divider & 0x4000) != 0; break;               // TF1: the divider's last stage
            case 0x69: Skip = (Divider & 0x0800) != 0; break;               // TF4: its fourth from last
            case 0x6A: Acc = KInput(); AclKeys = 0; InputRead = true; break;             // KTA
            case 0x6B:                                                      // ROT: right through carry
                {
                    bool c = (Acc & 1) != 0;
                    Acc = (Acc >> 1) | (Carry ? 8 : 0);
                    Carry = c;
                    break;
                }
            case 0x6C: Skip = Bl == 0; Bl = (Bl - 1) & 15; break;           // DECB
            case 0x6D: Bc = Carry; break;                                   // BDC
            case 0x6E:                                                      // RTN0
            case 0x6F:                                                      // RTN1: and skip
                JumpPacked(StackS);
                StackS = StackR;
                Skip = op == 0x6F;
                break;
            case >= 0x70 and <= 0x7A:                                       // TL: PM <- I3-I0 of the first byte, Pu, PL from the second
                {
                    int b = Fetch();
                    Pm = op & 15;
                    Pu = b >> 6;
                    Pl = b & 63;
                    return 2;
                }
            case >= 0x7C and <= 0x7F:                                       // TML: call, PM <- 00 I1 I0
                {
                    int b = Fetch();
                    StackR = StackS;
                    StackS = PackedPc;
                    Pm = op & 3;
                    Pu = b >> 6;
                    Pl = b & 63;
                    return 2;
                }
            case >= 0x80 and <= 0xBF: Pl = op & 63; break;                  // T
            case >= 0xC0:                                                   // TM: call through the IDX byte at page 0, step x
                {
                    StackR = StackS;
                    StackS = PackedPc;
                    int idx = RomAt(0, op & 63);
                    Tick();
                    Pu = idx >> 6;
                    Pm = 4;
                    Pl = idx & 63;
                    return 2;
                }
            default: break;                                                 // 50h, 5Ch, 7Bh: not in the table
        }
        return 1;
    }

    /// <summary>EXC, EXCI, LDA, EXCD (10h-1Fh): Acc and M exchanged (LDA: loaded), BM1, BM0 XOR x, then BL stepped with a skip
    /// at its end. The SM510 skips when BL steps past F (EXCI) or 0 (EXCD); the SM-5A's book says "BL = 7" for EXCI.</summary>
    void ExchangeGroup(int op, int ram, int m, bool sm5a)
    {
        int group = (op >> 2) & 3;
        if (group != 2) Ram[ram] = (byte)Acc;
        Acc = m;
        Bm ^= op & 3;
        if (group == 1) { Skip = Bl == (sm5a ? 7 : 15); Bl = (Bl + 1) & 15; }
        else if (group == 3) { Skip = Bl == 0; Bl = (Bl - 1) & 15; }
    }

    /// <summary>The SM510's 132 LCD segments now: a1-a16 (display file 6) and b1-b16 (file 7) on commons H1-H4, and bs (the L
    /// register, its bits masked by Y while the divider's 1-second stage is low). <paramref name="segments"/>: [common * 33 +
    /// column], column 0-15 = a, 16-31 = b, 32 = bs.</summary>
    internal void LcdSm510(Span<bool> segments)
    {
        bool on = (Bp & 1) != 0 && !Bc;   // the data book's display mode: BP = 1 and BC = 0
        bool flashOff = (Divider & 0x4000) == 0;
        for (int h = 0; h < 4; h++)
        {
            for (int i = 0; i < 16; i++)
            {
                segments[(h * 33) + i] = on && ((Ram[0x60 + i] >> h) & 1) != 0;
                segments[(h * 33) + 16 + i] = on && ((Ram[0x70 + i] >> h) & 1) != 0;
            }
            bool bs = ((L >> h) & 1) != 0 && !(flashOff && ((Y >> h) & 1) != 0);
            segments[(h * 33) + 32] = on && bs;
        }
    }

    bool Sm510IsConsistent() => W is >= 0 and < 256 && StackS is >= 0 and < 4096 && StackR is >= 0 and < 4096;

    void HashSm510(ref uint h)
    {
        static void B(ref uint x, int b) { x = (x ^ (byte)b) * 16777619; }
        B(ref h, StackS); B(ref h, StackS >> 8); B(ref h, StackR); B(ref h, StackR >> 8); B(ref h, W); B(ref h, L); B(ref h, Y);
        B(ref h, Bc ? 1 : 0);
    }
}
