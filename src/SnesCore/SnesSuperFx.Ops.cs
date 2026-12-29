namespace SnesCore;

/// <summary>
/// The Super FX instruction set (fullsnes "GSU Opcodes" tables): each opcode with its ALT1 / ALT2 / ALT3 variants, the
/// source and destination registers the TO / WITH / FROM prefixes pick, and the flags each one sets.
/// </summary>
public sealed partial class SnesSuperFx
{
    /// <summary>The opcode has an ALT1 variant (3Dh prefix). Other prefixes on it are ignored (fullsnes "Ignored Prefixes").</summary>
    static bool HasAlt1(int op) => op switch
    {
        >= 0x30 and <= 0x3B => true, // STB (Rn)
        >= 0x40 and <= 0x4B => true, // LDB (Rn)
        0x4C or 0x4E => true,        // RPIX, CMODE
        >= 0x50 and <= 0x6F => true, // ADC Rn, SBC Rn
        >= 0x71 and <= 0x7F => true, // BIC Rn
        >= 0x80 and <= 0x8F => true, // UMULT Rn
        0x96 => true,                // DIV2
        >= 0x98 and <= 0x9D => true, // LJMP Rn
        0x9F => true,                // LMULT
        >= 0xA0 and <= 0xAF => true, // LMS
        >= 0xC1 and <= 0xCF => true, // XOR Rn
        0xEF => true,                // GETBH
        >= 0xF0 and <= 0xFF => true, // LM
        _ => false,
    };

    /// <summary>The opcode has an ALT2 variant (3Eh prefix).</summary>
    static bool HasAlt2(int op) => op switch
    {
        >= 0x50 and <= 0x5F => true, // ADD #n
        >= 0x60 and <= 0x6F => true, // SUB #n
        >= 0x71 and <= 0x7F => true, // AND #n
        >= 0x80 and <= 0x8F => true, // MULT #n
        >= 0xA0 and <= 0xAF => true, // SMS
        >= 0xC1 and <= 0xCF => true, // OR #n
        0xDF => true,                // RAMB
        0xEF => true,                // GETBL
        >= 0xF0 and <= 0xFF => true, // SM
        _ => false,
    };

    /// <summary>The opcode has an ALT3 variant (3Fh prefix). ALT3 without a variant acts as ALT1 (fullsnes).</summary>
    static bool HasAlt3(int op) => op switch
    {
        >= 0x50 and <= 0x5F => true, // ADC #n
        >= 0x60 and <= 0x6F => true, // CMP Rn
        >= 0x71 and <= 0x7F => true, // BIC #n
        >= 0x80 and <= 0x8F => true, // UMULT #n
        >= 0xC1 and <= 0xCF => true, // XOR #n
        0xDF => true,                // ROMB
        0xEF => true,                // GETBS
        _ => false,
    };

    /// <summary>The variant the prefixes select for <paramref name="op"/>: 0 plain, 1 ALT1, 2 ALT2, 3 ALT3.</summary>
    int ResolveAlt(int op)
    {
        int alt = (Flag(FlagAlt1) ? 1 : 0) | (Flag(FlagAlt2) ? 2 : 0);
        if (alt == 3)
        {
            if (HasAlt3(op)) return 3;
            alt = 1;
        }
        if (alt == 1) return HasAlt1(op) ? 1 : 0;
        if (alt == 2) return HasAlt2(op) ? 2 : 0;
        return 0;
    }

    /// <summary>The clocks of a multiply: the fast figure when CFGR's MS0 bit (speed select) is set, else the standard one
    /// (fullsnes "GSU Multiply Opcodes").</summary>
    int MulClocks(int fast, int standard) => (_cfgr & 0x20) != 0 ? fast : standard;

    /// <summary>Executes one opcode (its prefixes are already applied). Clocks are the documented first figure of each opcode
    /// from the cache, less the prefix byte that is part of it: the tables' figure for an ALT1 / ALT2 / ALT3 opcode (3D 5n ADC
    /// is 2) and for MOVE and MOVES (2s 1d is 2) counts the prefix (fullsnes "GSU ALU Opcodes"; book II's instruction pages give
    /// 6 clocks from ROM for ADC Rn, two bytes at 3), and the prefix's own clock is spent when it is read (Step). The waits come
    /// on top: the ROM buffer (GETx, ROMB), the RAM write buffer (stores, loads, RAMB) and the pixel cache.</summary>
    void Execute(int op)
    {
        int n = op & 15;
        int alt = ResolveAlt(op);
        int src = _r[_sreg];
        switch (op >> 4)
        {
            case 0x0:
                switch (n)
                {
                    case 0x0:
                        // STOP: GO cleared, IRQ raised. R15 is the STOP's address + 1, or the jump target + 1 when the STOP is
                        // a jump's delay byte (SNES Development Manual book II 5.2.1, the table of R15 after STOP)
                        _sfr &= unchecked((ushort)~FlagGo);
                        _sfr |= FlagIrq;
                        if (_jumpApplied) _r[15] = (ushort)(_r[15] + 1);
                        Spend(1);
                        break;
                    case 0x1: Spend(1); break; // NOP
                    case 0x2: // CACHE: CBR = R15 AND FFF0h; every line empty (fullsnes "Code-Cache Loading Notes")
                        _cbr = (ushort)(_r[15] & 0xFFF0);
                        InvalidateCache();
                        Spend(1);
                        break;
                    case 0x3: // LSR
                        {
                            ushort r = (ushort)(src >> 1);
                            SetFlag(FlagCy, (src & 1) != 0);
                            SetFlag(FlagS, false);
                            SetFlag(FlagZ, r == 0);
                            SetReg(_dreg, r);
                            Spend(1);
                            break;
                        }
                    case 0x4: // ROL: through carry
                        {
                            ushort r = (ushort)((src << 1) | (Flag(FlagCy) ? 1 : 0));
                            SetFlag(FlagCy, (src & 0x8000) != 0);
                            SetZs(r);
                            SetReg(_dreg, r);
                            Spend(1);
                            break;
                        }
                    default: Spend(1); break;
                }
                break;

            case 0x1: // 1n with WITH set: MOVE Rd,Rs (fullsnes "GSU Prefix Opcodes"); without it the TO prefix was taken
                SetReg(n, (ushort)src);
                Spend(1); // 2 with WITH
                break;

            case 0x3:
                if (n <= 11)
                {
                    // STW (Rn) / STB (Rn): store Rs at the address in Rn
                    if (alt == 1) StoreByte(_ramb, _r[n], (byte)src);
                    else StoreWord(_ramb, _r[n], (ushort)src);
                    Spend(1); // STW 1, STB 2 with its prefix
                }
                else if (n == 0xC) // LOOP: R12 - 1, branch to R13 while not zero (flags S and Z only)
                {
                    ushort r12 = (ushort)(_r[12] - 1);
                    _r[12] = r12;
                    SetZs(r12);
                    if (!Flag(FlagZ)) JumpTo(_r[13], false, 0);
                    Spend(1);
                }
                else Spend(1);
                break;

            case 0x4:
                if (n <= 11)
                {
                    // LDW (Rn) / LDB (Rn): Rd from the address in Rn
                    if (alt == 1) { SetReg(_dreg, LoadByte(_ramb, _r[n])); Spend(LoadClocks(5, 1, false)); } // LDB 6 with its prefix
                    else { SetReg(_dreg, LoadWord(_ramb, _r[n])); Spend(LoadClocks(7, 1, true)); } // LDW 7
                    break;
                }
                switch (n)
                {
                    case 0xC: // PLOT; RPIX with ALT1 (SnesSuperFx.Pixels.cs)
                        if (alt == 1)
                        {
                            ushort r = ReadPixel();
                            SetZs(r);
                            SetReg(_dreg, r);
                            // the manual's least figure from the cache, 20 with the prefix; the waits on top (the references 22)
                            Spend(Timing == SuperFxTiming.Emulators ? 21 : 19);
                        }
                        else
                        {
                            Plot();
                            Spend(1);
                        }
                        break;
                    case 0xD: // SWAP
                        {
                            ushort r = (ushort)((src >> 8) | (src << 8));
                            SetZs(r);
                            SetReg(_dreg, r);
                            Spend(1);
                            break;
                        }
                    case 0xE: // COLOR (COLR from Rs, through POR), CMODE with ALT1 (POR = Rs low 5 bits)
                        if (alt == 1)
                        {
                            _por = (byte)(src & 0x1F);
                            Spend(1); // 2 with the prefix
                        }
                        else
                        {
                            SetColor(src);
                            Spend(1);
                        }
                        break;
                    default: // NOT
                        {
                            ushort r = (ushort)~src;
                            SetZs(r);
                            SetReg(_dreg, r);
                            Spend(1);
                            break;
                        }
                }
                break;

            case 0x5: // ADD / ADC with Rn (#n with ALT2 / ALT3)
                {
                    bool immediate = alt is 2 or 3;
                    int operand = immediate ? n : _r[n];
                    int carry = alt is 1 or 3 ? (Flag(FlagCy) ? 1 : 0) : 0;
                    SetReg(_dreg, AddWithCarry((ushort)src, (ushort)operand, carry));
                    Spend(1);
                    break;
                }

            case 0x6: // SUB / SBC with Rn, SUB #n, CMP Rn (ALT3: flags only)
                {
                    bool immediate = alt == 2;
                    int operand = immediate ? n : _r[n];
                    if (alt == 3)
                    {
                        SubWithBorrow((ushort)_r[_sreg], (ushort)operand, 0);
                        Spend(1);
                        break;
                    }
                    int borrow = alt == 1 ? (Flag(FlagCy) ? 0 : 1) : 0;
                    SetReg(_dreg, SubWithBorrow((ushort)src, (ushort)operand, borrow));
                    Spend(1);
                    break;
                }

            case 0x7:
                if (n == 0) // MERGE: high byte of R7, high byte of R8 (fullsnes: flags as listed there, unverified on hardware)
                {
                    ushort r = (ushort)((_r[7] & 0xFF00) | (_r[8] >> 8));
                    SetFlag(FlagS, (r & 0x8080) != 0);
                    SetFlag(FlagOv, (r & 0xC0C0) != 0);
                    SetFlag(FlagCy, (r & 0xE0E0) != 0);
                    SetFlag(FlagZ, (r & 0xF0F0) != 0);
                    SetReg(_dreg, r);
                    Spend(1);
                    break;
                }
                {
                    // AND Rn, BIC Rn, AND #n, BIC #n: S and Z only
                    bool immediate = alt is 2 or 3;
                    int operand = immediate ? n : _r[n];
                    if (alt is 1 or 3) operand = ~operand;
                    ushort r = (ushort)(src & operand);
                    SetZs(r);
                    SetReg(_dreg, r);
                    Spend(1);
                    break;
                }

            case 0x8: // MULT / UMULT on the low bytes, Rn or #n (fullsnes "GSU Multiply Opcodes")
                {
                    bool immediate = alt is 2 or 3;
                    bool signed = alt is 0 or 2;
                    int b = immediate ? n : _r[n] & 0xFF;
                    int a = src & 0xFF;
                    int product = signed ? (sbyte)(byte)a * (sbyte)(byte)b : a * b;
                    ushort r = (ushort)product;
                    SetZs(r);
                    SetReg(_dreg, r);
                    Spend(MulClocks(1, 2)); // MULT Rn 1 / 2; MULT #n and UMULT 2 / 3 with their prefix
                    break;
                }

            case 0x9:
                switch (n)
                {
                    case 0x0: // SBK: store Rs at the last RAM address used
                        StoreWord((int)(_lastRamAddr >> 16), (ushort)_lastRamAddr, (ushort)src);
                        Spend(1);
                        break;
                    case 0x1 or 0x2 or 0x3 or 0x4: // LINK #n: R11 = address after this opcode + n
                        _r[11] = (ushort)(_r[15] + n);
                        Spend(1);
                        break;
                    case 0x5: // SEX
                        {
                            ushort r = (ushort)(sbyte)(byte)src;
                            SetZs(r);
                            SetReg(_dreg, r);
                            Spend(1);
                            break;
                        }
                    case 0x6: // ASR, or DIV2 with ALT1 (-1 divides to 0)
                        {
                            ushort r = alt == 1 ? (src == 0xFFFF ? (ushort)0 : (ushort)((short)src >> 1)) : (ushort)((short)src >> 1);
                            SetFlag(FlagCy, (src & 1) != 0);
                            SetZs(r);
                            SetReg(_dreg, r);
                            Spend(1); // DIV2 2 with its prefix
                            break;
                        }
                    case 0x7: // ROR: through carry
                        {
                            ushort r = (ushort)((src >> 1) | (Flag(FlagCy) ? 0x8000 : 0));
                            SetFlag(FlagCy, (src & 1) != 0);
                            SetZs(r);
                            SetReg(_dreg, r);
                            Spend(1);
                            break;
                        }
                    case 0x8 or 0x9 or 0xA or 0xB or 0xC or 0xD: // JMP Rn, or LJMP Rn with ALT1: PBR = Rn, R15 = Rs
                        if (alt == 1)
                        {
                            JumpTo((ushort)src, true, (byte)_r[n]);
                            Spend(1); // 2 with the prefix
                        }
                        else
                        {
                            JumpTo(_r[n], false, 0);
                            Spend(1);
                        }
                        break;
                    case 0xE: // LOB: low byte, S from its bit 7
                        {
                            ushort r = (ushort)(src & 0xFF);
                            SetFlag(FlagS, (r & 0x80) != 0);
                            SetFlag(FlagZ, r == 0);
                            SetReg(_dreg, r);
                            Spend(1);
                            break;
                        }
                    default: // FMULT, or LMULT with ALT1: the signed 16x16 product's high word
                        {
                            int product = (short)src * (short)_r[6];
                            ushort low = (ushort)product;
                            ushort high = (ushort)(product >> 16);
                            SetFlag(FlagCy, (low & 0x8000) != 0); // (unverified: fullsnes gives no carry rule for the multiplies)
                            SetZs(high);
                            if (alt == 1)
                            {
                                _r[4] = low;
                                SetReg(_dreg, high);
                                Spend(MulClocks(4, 8)); // 5 / 9 with the prefix
                            }
                            else
                            {
                                // Dreg = R4 is written too: fullsnes says it "reportedly" stays unchanged, but the public
                                // GSUFMULT test program expects the product there (docs/site/errata.md)
                                SetReg(_dreg, high);
                                Spend(MulClocks(4, 8));
                            }
                            break;
                        }
                }
                break;

            case 0xA: // IBT Rn,#pp; LMS Rn,(kk*2) with ALT1; SMS (kk*2),Rn with ALT2
                {
                    byte operand = NextByte();
                    if (alt == 1)
                    {
                        SetReg(n, LoadWord(_ramb, (ushort)(operand * 2)));
                        Spend(LoadClocks(9, 2, true)); // LMS 10 with the prefix
                    }
                    else if (alt == 2)
                    {
                        StoreWord(_ramb, (ushort)(operand * 2), _r[n]);
                        Spend(2); // SMS 3 with the prefix
                    }
                    else
                    {
                        SetReg(n, (ushort)(sbyte)operand);
                        Spend(2);
                    }
                    break;
                }

            case 0xB: // MOVES Rd,Rs (WITH set): flags of the value, OV from bit 7
                {
                    ushort v = _r[n];
                    SetReg(_dreg, v);
                    SetFlag(FlagOv, (v & 0x80) != 0);
                    SetFlag(FlagS, (v & 0x8000) != 0);
                    SetFlag(FlagZ, v == 0);
                    Spend(1); // 2 with WITH
                    break;
                }

            case 0xC:
                if (n == 0) // HIB: high byte, S from its bit 7
                {
                    ushort r = (ushort)(src >> 8);
                    SetFlag(FlagS, (r & 0x80) != 0);
                    SetFlag(FlagZ, r == 0);
                    SetReg(_dreg, r);
                    Spend(1);
                    break;
                }
                {
                    // OR, XOR with Rn or #n
                    bool immediate = alt is 2 or 3;
                    int operand = immediate ? n : _r[n];
                    ushort r = (ushort)(alt is 1 or 3 ? src ^ operand : src | operand);
                    SetZs(r);
                    SetReg(_dreg, r);
                    Spend(1);
                    break;
                }

            case 0xD:
                if (n <= 14) // INC Rn
                {
                    ushort r = (ushort)(_r[n] + 1);
                    _r[n] = r;
                    if (n == 14) LoadRomBuffer();
                    SetZs(r);
                    Spend(1);
                    break;
                }
                // GETC (ROM byte to COLR), RAMB and ROMB with ALT2 / ALT3
                // RAMB waits for the RAM write buffer and ROMB for the ROM buffer's load (book II 7.2.1 and 7.1.1); 2 clocks
                // with the prefix
                if (alt == 2) { RamWait(); _ramb = src & 1; Spend(1); }
                else if (alt == 3) { if (_clock < _romReadyAt) _clock = _romReadyAt; _romb = (byte)src; Spend(1); }
                else { SetColor(RomData()); Spend(1); } // GETC: COLR from the ROM buffer, through POR
                break;

            case 0xE:
                if (n <= 14) // DEC Rn
                {
                    ushort r = (ushort)(_r[n] - 1);
                    _r[n] = r;
                    if (n == 14) LoadRomBuffer();
                    SetZs(r);
                    Spend(1);
                    break;
                }
                {
                    // GETB, GETBH, GETBL, GETBS: a ROM byte into Rd; GETBH and GETBL take the other byte from Rs (SNES
                    // Development Manual book II 9.36 and 9.37: Sreg R2 = 4ABDh and the byte 75h give 75BDh and 4A75h)
                    byte v = RomData();
                    ushort r = alt switch
                    {
                        1 => (ushort)((src & 0x00FF) | (v << 8)),
                        2 => (ushort)((src & 0xFF00) | v),
                        3 => (ushort)(sbyte)v,
                        _ => v,
                    };
                    SetReg(_dreg, r);
                    Spend(1); // GETB 1, GETBH / GETBL / GETBS 2 with the prefix
                    break;
                }

            case 0xF: // IWT Rn,#yyxx; LM Rn,(xxyy) with ALT1; SM (xxyy),Rn with ALT2
                {
                    byte lo = NextByte();
                    byte hi = NextByte();
                    ushort address = (ushort)(lo | hi << 8);
                    if (alt == 1)
                    {
                        SetReg(n, LoadWord(_ramb, address));
                        Spend(LoadClocks(10, 3, true)); // LM 11 with the prefix (14 at 21.4 MHz, book II 7.3 example 5)
                    }
                    else if (alt == 2)
                    {
                        StoreWord(_ramb, address, _r[n]);
                        Spend(3); // SM 4 with the prefix
                    }
                    else
                    {
                        SetReg(n, address);
                        Spend(3);
                    }
                    break;
                }

            default:
                Spend(1);
                break;
        }
    }
}
