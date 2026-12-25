namespace GwCore;

// The SM-5A: the 1986 Sharp MOS Semiconductor Data Book's SM-5A sheet (1,827 x 8 ROM, 65 x 4 RAM, BM 3 bits, CA / CB / PU / PL
// program counter with CS / SU / SL, W1-W4 and W1'-W4' of 9 bits, 1/2 duty, R1-R4) gives no instruction table. The table is
// the one of the same family's SM500 (1990 Sharp Microcomputers Data Book), with three changes read from the games' own code
// (GWCORE.md): the subroutine call lands in field 1, page 0; 02h is SBM as on the SM510 (it always sits right before a memory
// instruction, and the RAM has a fifth file); 6Bh is taken as the SM510's ROT. All three are inferences, not documented.
public sealed partial class GwCpu
{
    /// <summary>SM-5A W1-W4 (9 bits each): the segments on common H1.</summary>
    public readonly int[] Wa = new int[4];
    /// <summary>SM-5A W1'-W4' (9 bits each): the segments on common H2, written by WR / WS / DTW.</summary>
    public readonly int[] Wb = new int[4];
    /// <summary>SM-5A CB: the field a far jump or call goes to.</summary>
    public int Cb;
    /// <summary>SM-5A stack: CS (field), SU (page; also the page register of TR outside a subroutine), SL (step).</summary>
    public int Cs, Su, Sl;
    /// <summary>SM-5A "R" flag: in a subroutine (TR stays in the page, TRS jumps within the subroutine pages).</summary>
    public bool InSubroutine;
    /// <summary>SM-5A "E" flag: SSR came last (TRS becomes a far call).</summary>
    public bool SsrStep;
    /// <summary>SM-5A CN (COMCN): which half of a digit the segment decoder gives.</summary>
    public bool Cn;
    /// <summary>SM-5A m' flag (SMF / RMF): the decoder's fourth line in the CN = 1 half.</summary>
    public bool MFlag;

    const int WTop = 8;   // the 9-bit W registers' input end

    void ResetSm5a()
    {
        Array.Clear(Wa);
        Array.Clear(Wb);
        Cb = Cs = 0;
        Su = 15;
        Sl = 0;
        InSubroutine = SsrStep = Cn = MFlag = false;
    }

    static bool TwoByteSm5a(int op) => op is 0x5E or 0x5F;

    /// <summary>The word LB loads: I3, I2 into BL1, BL0 and, unless both are 0, BL3 set (words 0, 9, 10, 11). The SM500 table
    /// gives only "BL &lt;- x (I3, I2)"; the SM-5A's 13-word files need the rest, read from the games (GWCORE.md): their display
    /// loops start with LB and end at word 13 after exactly the 9 columns of the W registers, and in all four programs LBL never
    /// addresses words 0, 9, 10 or 11 of files 0-3 while it does address every other word.</summary>
    static int LbWord(int op)
    {
        int x = (op >> 2) & 3;
        return x == 0 ? 0 : 8 | x;
    }

    int StepSm5a()
    {
        int op = Fetch();
        bool ssr = SsrStep;
        SsrStep = false;
        if (Skip)
        {
            Skip = false;
            SbmStep = false;
            LaxPrevious = false;
            if (TwoByteSm5a(op)) { Fetch(); return 2; }
            return 1;
        }
        bool lax = op is >= 0x20 and <= 0x2F;
        if (lax && LaxPrevious) return 1;
        LaxPrevious = lax;
        int ram = RamIndex;
        SbmStep = false;
        int m = Ram[ram];
        switch (op)
        {
            case 0x00: break;                                   // SKIP
            case 0x01: ROut = Acc; break;                       // ATR
            case 0x02: SbmStep = true; break;                   // SBM (inferred, see above)
            case 0x03: Bp = Acc & 3; break;                     // ATBP
            case >= 0x04 and <= 0x07: Ram[ram] = (byte)(m & ~(1 << (op & 3))); break;   // RM
            case 0x08: Acc = (Acc + m) & 15; break;             // ADD
            case 0x09:                                          // ADDC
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
            case >= 0x10 and <= 0x1F: ExchangeGroup(op, ram, m, sm5a: true); break;     // EXC, EXCI, LDA, EXCD
            case >= 0x20 and <= 0x2F: Acc = op & 15; break;     // LAX
            case 0x30: break;                                   // ATS: the SM500's S register; the SM-5A has none
            case >= 0x31 and <= 0x3F:                           // ADX: skip on carry, never for x = 10 ("30 defines inhibit")
                {
                    int s = Acc + (op & 15);
                    Acc = s & 15;
                    Skip = s > 15 && op != 0x3A;
                    break;
                }
            case >= 0x40 and <= 0x4F: Bl = LbWord(op); Bm = op & 3; break;     // LB: BL <- word of I3, I2; BM <- I1, I0
            case 0x50: Skip = !KeyBa; InputRead = true; break;  // TA: skip if alpha = 1
            case 0x51: Skip = !KeyBeta; InputRead = true; break; // TB
            case 0x52: Skip = !Carry; break;                    // TC
            case 0x53: Skip = Acc == m; break;                  // TAM
            case >= 0x54 and <= 0x57: Skip = ((m >> (op & 3)) & 1) != 0; break;   // TM
            case 0x58: Skip = !Gamma; Gamma = false; break;     // TG
            case 0x59:                                          // PTW: the two newest columns of W' to W
                for (int i = 0; i < 4; i++) Wa[i] = (Wa[i] & ~(3 << (WTop - 1))) | (Wb[i] & (3 << (WTop - 1)));
                break;
            case 0x5A: Skip = Acc == 0; break;                  // TA0
            case 0x5B: Skip = Acc == Bl; break;                 // TABL
            case 0x5C: Array.Copy(Wb, Wa, 4); break;            // TW: W <- W'
            case 0x5D: ShiftW(Decoder()); break;                // DTW: decoder into W', shifting
            case 0x5E:                                          // GEND (5E 00), DTA (5E 04)
                {
                    int b = Fetch();
                    if (b == 0x00) Halted = true;
                    else if (b == 0x04) Acc = (Divider >> 11) & 15;   // Acc3..Acc0 <- f1..f4, the divider's last four stages
                    return 2;
                }
            case 0x5F:                                          // LBL: BM <- I6-I4 (five files), BL <- I3-I0
                {
                    int b = Fetch();
                    Bm = (b >> 4) & 7;
                    Bl = b & 15;
                    return 2;
                }
            case 0x60: Cn = !Cn; break;                         // COMCN
            case 0x61:                                          // PDTW: W'(newest - 1) <- W'(newest) <- decoder
                {
                    int d = Decoder();
                    for (int i = 0; i < 4; i++)
                    {
                        int top = (Wb[i] >> WTop) & 1;
                        Wb[i] = (Wb[i] & ~(3 << (WTop - 1))) | (top << (WTop - 1)) | (((d >> i) & 1) << WTop);
                    }
                    break;
                }
            case 0x62: ShiftW(Acc & 7); break;                  // WR: W'1-W'3 <- Acc0-Acc2, W'4 <- 0, shifting
            case 0x63: ShiftW((Acc & 7) | 8); break;            // WS: ... W'4 <- 1
            case 0x64: Skip = Bl == 7; Bl = (Bl + 1) & 15; break;   // INCB: skip at BL = 7 (SM500 book)
            case 0x65: Divider &= 0x3F; break;                  // IDIV: f9-f1 (the last nine stages) <- 0
            case 0x66: Carry = false; break;                    // RC
            case 0x67: Carry = true; break;                     // SC
            case 0x68: MFlag = false; Acc = 0; break;           // RMF
            case 0x69: MFlag = true; break;                     // SMF
            case 0x6A: Acc = KInput(); AclKeys = 0; InputRead = true; break; // KTA
            case 0x6B:                                          // ROT (inferred, see above)
                {
                    bool c = (Acc & 1) != 0;
                    Acc = (Acc >> 1) | (Carry ? 8 : 0);
                    Carry = c;
                    break;
                }
            case 0x6C: Skip = Bl == 0; Bl = (Bl - 1) & 15; break;   // DECB
            case 0x6D: Cb ^= 1; break;                          // COMCB
            case 0x6E:                                          // RTN
            case 0x6F:                                          // RTNS
                Pu = Cs;
                Pm = Su;
                Pl = Sl;
                InSubroutine = false;
                Skip = op == 0x6F;
                break;
            case >= 0x70 and <= 0x7F: Su = op & 15; SsrStep = true; break;   // SSR: page for the next TR / TRS
            case >= 0x80 and <= 0xBF:                           // TR
                Pl = op & 63;
                if (!InSubroutine) { Pm = Su; Pu = Cb; }
                break;
            default:                                            // C0h-FFh: TRS, TRSA
                if (InSubroutine)
                {
                    Pm = (Pm & 12) | ((op >> 4) & 3);
                    Pl = op & 15;
                }
                else if (ssr)
                {
                    Sl = Pl;
                    (Pm, Su) = (Su, Pm);
                    Cs = Pu;
                    Pu = Cb;
                    Pl = op & 63;
                    InSubroutine = true;
                }
                else
                {
                    Sl = Pl;
                    Su = Pm;
                    Cs = Pu;
                    Pu = 1;
                    Pm = 0;
                    Pl = op & 63;
                    InSubroutine = true;
                }
                break;
        }
        return 1;
    }

    /// <summary>WR / WS / DTW: every W' register shifts one place toward its old end and takes bit i of <paramref name="bits"/>
    /// at its input end.</summary>
    void ShiftW(int bits)
    {
        for (int i = 0; i < 4; i++) Wb[i] = (Wb[i] >> 1) | (((bits >> i) & 1) << WTop);
    }

    /// <summary>The segment decoder: the SM500 book's characters (0-9, A = minus, B = blank; C-F blank here) as 7 segments, of
    /// which CN picks a half. The wiring is the SM500 book's Fig. 4 (a digit over output lines O1-O4 of one column): line 1 is
    /// b on H1 and the point (m') on H2, line 2 a / f, line 3 g / e, line 4 c / d. CN = 1 gives the H1 half (b, a, g, c), CN = 0
    /// the H2 half (m', f, e, d): the games' display routine complements CN, fills W' and copies it to W (H1), then
    /// complements CN again and fills W' (H2), so W is always filled with CN = 1 (GWCORE.md).</summary>
    int Decoder()
    {
        // segments a..g as bits 0..6
        int seg = Acc switch
        {
            0 => 0b0111111, 1 => 0b0000110, 2 => 0b1011011, 3 => 0b1001111, 4 => 0b1100110, 5 => 0b1101101,
            6 => 0b1111101, 7 => 0b0000111, 8 => 0b1111111, 9 => 0b1101111, 10 => 0b1000000, _ => 0,
        };
        static int Bit(int v, int n) => (v >> n) & 1;
        return Cn
            ? Bit(seg, 1) | (Bit(seg, 0) << 1) | (Bit(seg, 6) << 2) | (Bit(seg, 2) << 3)
            : (MFlag ? 1 : 0) | (Bit(seg, 5) << 1) | (Bit(seg, 4) << 2) | (Bit(seg, 3) << 3);
    }

    /// <summary>The SM-5A's 72 LCD segments now: W on common H1, W' on H2, lines O1-O4 x 9 columns (column 8 is the OS pin).
    /// <paramref name="segments"/>: [(common * 4 + line) * 9 + column].</summary>
    internal void LcdSm5a(Span<bool> segments)
    {
        bool on = (Bp & 1) != 0;
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 9; j++)
            {
                segments[(i * 9) + j] = on && ((Wa[i] >> j) & 1) != 0;
                segments[((4 + i) * 9) + j] = on && ((Wb[i] >> j) & 1) != 0;
            }
    }

    bool Sm5aIsConsistent()
    {
        foreach (int w in Wa) if (w is < 0 or >= 512) return false;
        foreach (int w in Wb) if (w is < 0 or >= 512) return false;
        return Cb is 0 or 1 && Cs is >= 0 and < 4 && Su is >= 0 and < 16 && Sl is >= 0 and < 64;
    }

    void HashSm5a(ref uint h)
    {
        static void B(ref uint x, int b) { x = (x ^ (byte)b) * 16777619; }
        foreach (int w in Wa) { B(ref h, w); B(ref h, w >> 8); }
        foreach (int w in Wb) { B(ref h, w); B(ref h, w >> 8); }
        B(ref h, Cb); B(ref h, Cs); B(ref h, Su); B(ref h, Sl); B(ref h, InSubroutine ? 1 : 0); B(ref h, SsrStep ? 1 : 0);
        B(ref h, Cn ? 1 : 0); B(ref h, MFlag ? 1 : 0);
    }
}
