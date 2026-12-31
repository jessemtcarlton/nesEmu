using NesCore.Inspect.Cpu;

/// <summary>
/// disasmtest: the shared disassemblers (src/NesCore/Inspect/Cpu) against the opcode tables of each processor's documentation:
/// every opcode's length against a length table typed from the data sheet, chosen instructions' text and flow against the
/// documented encodings, and a round trip through this tool's assemblers where there is one (6502 and HuC6280 through
/// <see cref="Asm6502"/>, SM83 through <see cref="AsmSm83"/>, 68000 through <see cref="Asm68k"/>).
/// </summary>
static partial class DisasmTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    public static int Run(string[] args)
    {
        _ = args;
        _fail = 0;
        W65816();
        Spc700();
        Z80();
        Sm83();
        M6502();
        M68000();
        Arm();
        SuperFx(); // DisasmTest.SuperFx.cs
        V810(); // DisasmTest.V810.cs
        S1c88(); // DisasmTest.S1c88.cs
        Sh2(); // DisasmTest.Sh2.cs
        X86(); // DisasmTest.X86.cs
        Sm510(); // DisasmTest.Sm510.cs
        JaguarRisc(); // DisasmTest.Jaguar.cs
        R3000A(); // DisasmTest.R3000A.cs
        Console.WriteLine(_fail == 0 ? "disasmtest: all passed" : $"disasmtest: {_fail} check(s) FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static DisasmLine D(IDisassembler d, long pc, int mode, params byte[] code)
    {
        var buf = new byte[Math.Max(code.Length, d.MaxLength)];
        code.CopyTo(buf, 0);
        return d.Decode(buf, pc, mode);
    }

    // Lengths of all 256 opcodes, 16 per row, as hex digits.
    static int[] Table(string rows)
    {
        var s = rows.Replace(" ", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal).Replace("\r", "", StringComparison.Ordinal);
        if (s.Length != 256) throw new InvalidOperationException($"length table has {s.Length} entries");
        return s.Select(ch => Convert.ToInt32(ch.ToString(), 16)).ToArray();
    }

    static void Lengths(string name, IDisassembler d, int mode, int[] want, Func<int, bool>? skip = null, byte prefix = 0)
    {
        var bad = new List<string>();
        for (int op = 0; op < 256; op++)
        {
            if (skip?.Invoke(op) == true) continue;
            var line = prefix == 0 ? D(d, 0x1000, mode, (byte)op, 0x12, 0x34, 0x56) : D(d, 0x1000, mode, prefix, (byte)op, 0x12, 0x34);
            if (line.Length != want[op]) bad.Add($"{(prefix == 0 ? "" : $"{prefix:X2} ")}{op:X2} is {line.Length} ({line.Text}), table {want[op]}");
        }
        Check(bad.Count == 0, $"{name}: every opcode's length matches the data sheet's table{(bad.Count > 0 ? " (" + bad.Count + " differ: " + string.Join("; ", bad.Take(70)) + ")" : "")}");
    }

    static void Text(string name, DisasmLine line, string text, DisasmFlow flow = DisasmFlow.None, long target = -2, int length = 0)
    {
        bool ok = line.Text == text && line.Flow == flow && (target == -2 || line.Target == target) && (length == 0 || line.Length == length);
        Check(ok, $"{name}: decodes as \"{text}\"{(flow != DisasmFlow.None ? $" ({flow}{(target >= 0 ? $" ${target:X}" : "")})" : "")}"
                  + (ok ? "" : $" (got \"{line.Text}\", {line.Flow}, ${line.Target:X}, {line.Length} bytes)"));
    }

    // ---------------------------------------------------------------- 65816 (W65C816S data sheet, table 5-4 / 5-7)

    static void W65816()
    {
        var d = Disasm65816.Instance;
        // byte counts with an 8-bit accumulator and index registers (emulation mode)
        var eight = Table("""
            2222222212113334
            2222222213113334
            3242222212113334
            2222222213113334
            1222322212113334
            2222322213114334
            1232222212113334
            2222222213113334
            2232222212113334
            2222222213113334
            2222222212113334
            2222222213113334
            2222222212113334
            2222222213113334
            2222222212113334
            2222322213113334
            """);
        Lengths("65816 (M=1 X=1)", d, 3, eight);
        var sixteen = (int[])eight.Clone();
        foreach (int op in new[] { 0x09, 0x29, 0x49, 0x69, 0x89, 0xA9, 0xC9, 0xE9 }) sixteen[op]++;
        var withX = (int[])sixteen.Clone();
        foreach (int op in new[] { 0xA0, 0xA2, 0xC0, 0xE0 }) withX[op]++;
        Lengths("65816 (M=0 X=0)", d, 0, withX);
        Lengths("65816 (M=0 X=1)", d, 2, sixteen);
        Text("65816 LDA #imm16", D(d, 0x8000, 0, 0xA9, 0x34, 0x12), "LDA #$1234", length: 3);
        Text("65816 LDX #imm8 with X=1", D(d, 0x8000, 2, 0xA2, 0x34), "LDX #$34", length: 2);
        Text("65816 MVN (destination bank first in the bytes)", D(d, 0x8000, 0, 0x54, 0x7E, 0x7F), "MVN $7F,$7E");
        Text("65816 JSL", D(d, 0x808000, 0, 0x22, 0x56, 0x34, 0x12), "JSL $12:3456", DisasmFlow.Call, 0x123456);
        Text("65816 JSR keeps the bank", D(d, 0x808000, 0, 0x20, 0x00, 0x90), "JSR $9000", DisasmFlow.Call, 0x809000);
        Text("65816 BRL", D(d, 0x80FFF0, 0, 0x82, 0x10, 0x00), "BRL $0003", DisasmFlow.Jump, 0x800003);
        Text("65816 BNE back", D(d, 0x808010, 0, 0xD0, 0xFE), "BNE $8010", DisasmFlow.Jump | DisasmFlow.Conditional, 0x808010);
        Text("65816 RTL", D(d, 0x8000, 0, 0x6B), "RTL", DisasmFlow.Return);
        Text("65816 JML [abs]", D(d, 0x8000, 0, 0xDC, 0x00, 0x02), "JML [$0200]", DisasmFlow.Jump, -1);
        Text("65816 LDA [dp],Y", D(d, 0x8000, 0, 0xB7, 0x10), "LDA [$10],Y");
        Text("65816 LDA (sr,S),Y", D(d, 0x8000, 0, 0xB3, 0x03), "LDA ($03,S),Y");
        Text("65816 STA long,X", D(d, 0x8000, 0, 0x9F, 0x00, 0x20, 0x7E), "STA $7E:2000,X");
        Text("65816 REP", D(d, 0x8000, 0, 0xC2, 0x30), "REP #$30");
        Text("65816 PEA", D(d, 0x8000, 0, 0xF4, 0x34, 0x12), "PEA $1234");
    }

    // ---------------------------------------------------------------- SPC700 (fullsnes "SPC700 opcode table")

    static void Spc700()
    {
        var d = DisasmSpc700.Instance;
        var len = Table("""
            1123231223323131
            2123233231221133
            1123231223323132
            2123233231221123
            1123231223323132
            2123233231221133
            1123231223323131
            2123233231221121
            1123231223323213
            2123233231221111
            1123231223323211
            2123233231221111
            1123231223323211
            2123233222221131
            1123231223323111
            2123233222321121
            """);
        Lengths("SPC700", d, 0, len);
        Text("SPC700 MOV dp,#imm (the immediate byte first)", D(d, 0x0200, 0, 0x8F, 0x6C, 0xF2), "MOV $F2,#$6C");
        Text("SPC700 MOV dd,ds (the source byte first)", D(d, 0x0200, 0, 0xFA, 0x10, 0x20), "MOV $20,$10");
        Text("SPC700 CBNE dp,rel", D(d, 0x0200, 0, 0x2E, 0x44, 0xFD), "CBNE $44,$0200", DisasmFlow.Jump | DisasmFlow.Conditional, 0x0200);
        Text("SPC700 BBS dp.bit,rel", D(d, 0x0200, 0, 0xE3, 0x05, 0x02), "BBS $05.7,$0205", DisasmFlow.Jump | DisasmFlow.Conditional, 0x0205);
        Text("SPC700 CALL", D(d, 0x0200, 0, 0x3F, 0x00, 0x08), "CALL !$0800", DisasmFlow.Call, 0x0800);
        Text("SPC700 PCALL", D(d, 0x0200, 0, 0x4F, 0x20), "PCALL $20", DisasmFlow.Call, 0xFF20);
        Text("SPC700 RET", D(d, 0x0200, 0, 0x6F), "RET", DisasmFlow.Return);
        Text("SPC700 MOV1 mem.bit,C", D(d, 0x0200, 0, 0xCA, 0x34, 0x52), "MOV1 $1234.2,C");
        Text("SPC700 MOV X,SP", D(d, 0x0200, 0, 0x9D), "MOV X,SP");
        Text("SPC700 MOV A,#imm", D(d, 0x0200, 0, 0xE8, 0xAA), "MOV A,#$AA");
        Text("SPC700 JMP [!abs+X]", D(d, 0x0200, 0, 0x1F, 0x00, 0x10), "JMP [!$1000+X]", DisasmFlow.Jump, -1);
    }

    // ---------------------------------------------------------------- Z80 (Zilog Z80 user manual, opcode tables)

    static void Z80()
    {
        var d = DisasmZ80.Instance;
        var len = Table("""
            1311112111111121
            2311112121111121
            2331112121311121
            2331112121311121
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1133312111323321
            1132312111323021
            1131312111313021
            1131312111313021
            """);
        Lengths("Z80 (no prefix)", d, 0, len, op => op is 0xCB or 0xDD or 0xED or 0xFD);
        Lengths("Z80 (CB prefix)", d, 0, Enumerable.Repeat(2, 256).ToArray(), prefix: 0xCB);
        // DD prefix: (IX+d) forms take one more byte than the HL form, plus the prefix
        var ix = len.Select(n => n + 1).ToArray();
        foreach (int op in new[] { 0x34, 0x35, 0x36, 0x46, 0x4E, 0x56, 0x5E, 0x66, 0x6E, 0x7E, 0x70, 0x71, 0x72, 0x73, 0x74, 0x75, 0x77, 0x86, 0x8E, 0x96, 0x9E, 0xA6, 0xAE, 0xB6, 0xBE })
            ix[op]++;
        Lengths("Z80 (DD prefix)", d, 0, ix, op => op is 0xCB or 0xDD or 0xED or 0xFD, 0xDD);
        Text("Z80 LD (IX+d),n", D(d, 0, 0, 0xDD, 0x36, 0x05, 0x99), "LD (IX+$05),$99", length: 4);
        Text("Z80 LD H,(IY-d) keeps H", D(d, 0, 0, 0xFD, 0x66, 0xFE), "LD H,(IY-$02)", length: 3);
        Text("Z80 LD IXH,A", D(d, 0, 0, 0xDD, 0x67), "LD IXH,A");
        Text("Z80 BIT 7,(IX+d)", D(d, 0, 0, 0xDD, 0xCB, 0x10, 0x7E), "BIT 7,(IX+$10)", length: 4);
        Text("Z80 RES 0,(IY+d),B (undocumented copy)", D(d, 0, 0, 0xFD, 0xCB, 0x01, 0x80), "RES 0,(IY+$01),B", length: 4);
        Text("Z80 LDIR", D(d, 0, 0, 0xED, 0xB0), "LDIR", length: 2);
        Text("Z80 LD (nn),BC", D(d, 0, 0, 0xED, 0x43, 0x00, 0xC0), "LD ($C000),BC", length: 4);
        Text("Z80 IM 1", D(d, 0, 0, 0xED, 0x56), "IM 1");
        Text("Z80 RETI", D(d, 0, 0, 0xED, 0x4D), "RETI", DisasmFlow.Return);
        Text("Z80 CALL nn", D(d, 0x100, 0, 0xCD, 0x34, 0x12), "CALL $1234", DisasmFlow.Call, 0x1234);
        Text("Z80 CALL NZ,nn", D(d, 0x100, 0, 0xC4, 0x34, 0x12), "CALL NZ,$1234", DisasmFlow.Call | DisasmFlow.Conditional, 0x1234);
        Text("Z80 DJNZ", D(d, 0x100, 0, 0x10, 0xFE), "DJNZ $0100", DisasmFlow.Jump | DisasmFlow.Conditional, 0x100);
        Text("Z80 JR", D(d, 0x100, 0, 0x18, 0x02), "JR $0104", DisasmFlow.Jump, 0x104);
        Text("Z80 RST 38h", D(d, 0x100, 0, 0xFF), "RST $38", DisasmFlow.Call, 0x38);
        Text("Z80 JP (HL)", D(d, 0x100, 0, 0xE9), "JP (HL)", DisasmFlow.Jump, -1);
        Text("Z80 RET Z", D(d, 0x100, 0, 0xC8), "RET Z", DisasmFlow.Return | DisasmFlow.Conditional);
        Text("Z80 ADD IX,IX", D(d, 0x100, 0, 0xDD, 0x29), "ADD IX,IX");
        Text("Z80 OUT (n),A", D(d, 0x100, 0, 0xD3, 0xBE), "OUT ($BE),A");
    }

    // ---------------------------------------------------------------- SM83 (Pan Docs, CPU instruction set)

    static void Sm83()
    {
        var d = DisasmSm83.Instance;
        var len = Table("""
            1311112131111121
            2311112121111121
            2311112121111121
            2311112121111121
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1133312111323321
            1131312111313121
            2111112121311121
            2111112121311121
            """);
        Lengths("SM83", d, 0, len);
        Lengths("SM83 (CB prefix)", d, 0, Enumerable.Repeat(2, 256).ToArray(), prefix: 0xCB);
        Text("SM83 LDH (n),A", D(d, 0, 0, 0xE0, 0x40), "LDH ($FF40),A");
        Text("SM83 LD HL,SP+e", D(d, 0, 0, 0xF8, 0xFE), "LD HL,SP-2");
        Text("SM83 SWAP A", D(d, 0, 0, 0xCB, 0x37), "SWAP A");
        Text("SM83 RETI", D(d, 0, 0, 0xD9), "RETI", DisasmFlow.Return);
        Text("SM83 undefined $D3", D(d, 0, 0, 0xD3), "db $D3", length: 1);
        // round trip: each documented opcode through the boot program assembler's syntax and back to the same bytes
        var asm = new AsmSm83();
        string dir = Path.Combine(Path.GetTempPath(), "beamracer-disasmtest");
        Directory.CreateDirectory(dir);
        var lines = new List<string>();
        var expect = new List<byte>();
        int skipped = 0;
        for (int prefix = 0; prefix < 2; prefix++)
            for (int op = 0; op < 256; op++)
            {
                byte[] code = prefix == 0 ? [(byte)op, 0x12, 0x34] : [0xCB, (byte)op, 0];
                if (prefix == 0 && op == 0xCB) continue;
                var line = d.Decode(code, 0x1000, 0);
                if (line.Text.StartsWith("db", StringComparison.Ordinal) || op == 0x10 && prefix == 0) { skipped++; continue; }
                lines.Add($".org ${0x1000 + expect.Count:X4}");
                // relative branches are printed as targets for an instruction at $1000: move them to this one's address
                var at = 0x1000 + expect.Count;
                var line2 = d.Decode(code, at, 0);
                lines.Add(ToRgbds(line2.Text));
                expect.AddRange(code.AsSpan(0, line2.Length).ToArray());
            }
        string file = Path.Combine(dir, "sm83.s");
        File.WriteAllLines(file, lines);
        byte[] built;
        string error = "";
        try { built = asm.Assemble(file, 0x1000, expect.Count); }
        catch (InvalidDataException e) { built = []; error = e.Message.Split('\n')[0]; }
        int diff = built.Length == expect.Count ? Enumerable.Range(0, expect.Count).Count(i => built[i] != expect[i]) : -1;
        Check(diff == 0, $"SM83: {expect.Count} bytes of all documented opcodes disassemble and assemble back to the same bytes ({skipped} skipped: undefined and STOP){(error.Length > 0 ? " (" + error + ")" : diff != 0 ? $" ({diff} bytes differ)" : "")}");
        Directory.Delete(dir, true);
    }

    static string ToRgbds(string s)
    {
        s = s.Replace("($FF00+C)", "[$ff00+c]", StringComparison.Ordinal).Replace('(', '[').Replace(')', ']');
        int sp = s.IndexOf(' ', StringComparison.Ordinal);
        if (sp > 0) s = s[..sp] + " " + s[(sp + 1)..].Replace(",", ", ", StringComparison.Ordinal);
        return s.ToLowerInvariant();
    }

    // ---------------------------------------------------------------- 6502 family

    static void M6502()
    {
        var n = Disasm6502.Nmos;
        Text("6502 JSR", D(n, 0xC000, 0, 0x20, 0x00, 0xD0), "JSR $D000", DisasmFlow.Call, 0xD000);
        Text("6502 BEQ", D(n, 0xC000, 0, 0xF0, 0x10), "BEQ $C012", DisasmFlow.Jump | DisasmFlow.Conditional, 0xC012);
        Text("6502 JMP (abs)", D(n, 0xC000, 0, 0x6C, 0xFC, 0xFF), "JMP ($FFFC)", DisasmFlow.Jump, -1);
        Text("6502 unofficial *LAX", D(n, 0xC000, 0, 0xA7, 0x10), "*LAX $10");
        var cm = Disasm6502.Cmos;
        Text("65C02 STZ abs,X", D(cm, 0x8000, 0, 0x9E, 0x00, 0x02), "STZ $0200,X");
        Text("65C02 BBR3", D(cm, 0x8000, 0, 0x3F, 0x10, 0xFD), "BBR3 $10,$8000", DisasmFlow.Jump | DisasmFlow.Conditional, 0x8000);
        Text("65C02 BRA", D(cm, 0x8000, 0, 0x80, 0x00), "BRA $8002", DisasmFlow.Jump, 0x8002);
        var h = Disasm6502.HuC6280;
        Text("HuC6280 TII", D(h, 0xE000, 0, 0x73, 0x00, 0x20, 0x00, 0x22, 0x10, 0x00), "TII $2000,$2200,$0010", length: 7);
        Text("HuC6280 TAM", D(h, 0xE000, 0, 0x53, 0x01), "TAM #$01");
        Text("HuC6280 BSR", D(h, 0xE000, 0, 0x44, 0x10), "BSR $E012", DisasmFlow.Call, 0xE012);
        Text("HuC6280 TST #,abs,X", D(h, 0xE000, 0, 0xB3, 0x80, 0x00, 0x22), "TST #$80,$2200,X", length: 4);
        // the 65C02 set has no assembler of its own here: the HuC6280 round trip covers its opcodes (all but WAI and STP), and
        // the two share their decoding tables
        Text("HuC6280 LDA zp (the zero page at $2000)", D(h, 0xE000, 0, 0xA5, 0x10), "LDA $2010", length: 2);
        Text("65C02 LDA zp", D(cm, 0x8000, 0, 0xA5, 0x10), "LDA $10", length: 2);
        RoundTrip6502("HuC6280 opcodes", Disasm6502.HuC6280, op => h.Decode([(byte)op, 0, 0, 0, 0, 0, 0], 0, 0).Text.StartsWith("NOP", StringComparison.Ordinal) && op != 0xEA);
        RoundTrip6502("6502 official opcodes", Disasm6502.Nmos, op => n.Decode([(byte)op, 0, 0], 0, 0).Text.StartsWith('*'), nmos: true);
    }

    static void RoundTrip6502(string name, Disasm6502 d, Func<int, bool> skip, bool nmos = false)
    {
        var asm = new Asm6502(huc6280: !nmos);
        string dir = Path.Combine(Path.GetTempPath(), "beamracer-disasmtest");
        Directory.CreateDirectory(dir);
        var lines = new List<string>();
        var expect = new List<byte>();
        int origin = 0x8000, skipped = 0;
        for (int op = 0; op < 256; op++)
        {
            if (skip(op)) { skipped++; continue; }
            // operands far from zero page (and from the HuC6280's zero page at $2000-$20FF)
            byte[] code = [(byte)op, 0x34, 0x45, 0x56, 0x47, 0x78, 0x49];
            int at = origin + expect.Count;
            var line = d.Decode(code, at, 0);
            lines.Add($".org ${at:X4}");
            lines.Add(line.Text.ToLowerInvariant().Replace(",x", ", x", StringComparison.Ordinal).Replace(",y", ", y", StringComparison.Ordinal));
            expect.AddRange(code.AsSpan(0, line.Length).ToArray());
        }
        string file = Path.Combine(dir, "m6502.s");
        File.WriteAllLines(file, lines);
        byte[] built;
        string error = "";
        try { built = asm.Assemble(file, origin, expect.Count); }
        catch (InvalidDataException e) { built = []; error = e.Message.Split('\n')[0]; }
        int diff = built.Length == expect.Count ? Enumerable.Range(0, expect.Count).Count(i => built[i] != expect[i]) : -1;
        int first = diff > 0 ? Enumerable.Range(0, expect.Count).First(i => built[i] != expect[i]) : -1;
        Check(diff == 0, $"{name}: {expect.Count} bytes disassemble and assemble back to the same bytes ({skipped} skipped){(error.Length > 0 ? " (" + error + ")" : diff != 0 ? $" ({diff} bytes differ, first at ${origin + first:X4})" : "")}");
        Directory.Delete(dir, true);
    }

    // ---------------------------------------------------------------- 68000 (M68000 PRM), built with Asm68k

    static void M68000()
    {
        var d = Disasm68000.Instance;
        void Pair(string name, Func<Asm68k, Asm68k> emit, string text, DisasmFlow flow = DisasmFlow.None, long target = -2, int len = 0)
        {
            var asm = new Asm68k(0x1000);
            emit(asm);
            var bytes = asm.Build();
            var line = d.Decode(bytes, 0x1000, 0);
            Text("68000 " + name, line, text, flow, target, len == 0 ? bytes.Length : len);
        }
        Pair("MOVE.W Dn,(An)", a => a.Move('w', Asm68k.Ea.D(1), Asm68k.Ea.Ind(2)), "MOVE.W D1,(A2)");
        Pair("MOVE.L abs,-(SP)", a => a.Move('l', Asm68k.Ea.AbsL(0xFF0010), Asm68k.Ea.PreDec(7)), "MOVE.L $FF0010,-(SP)");
        Pair("MOVE.B #imm,d(An)", a => a.Move('b', Asm68k.Ea.Imm(0x7F), Asm68k.Ea.Disp(-4, 6)), "MOVE.B #$7F,-4(A6)");
        Pair("LEA abs.L", a => a.Lea(Asm68k.Ea.AbsL(0x123456), 3), "LEA $123456,A3");
        Pair("JSR abs.L", a => a.Jsr(Asm68k.Ea.AbsL(0xFF0000)), "JSR $FF0000", DisasmFlow.Call, 0xFF0000);
        Pair("JMP (An)", a => a.Jmp(Asm68k.Ea.Ind(0)), "JMP (A0)", DisasmFlow.Jump, -1);
        Pair("RTS", a => a.Rts(), "RTS", DisasmFlow.Return);
        Pair("RTE", a => a.Rte(), "RTE", DisasmFlow.Return);
        Pair("MOVE #imm,SR", a => a.MoveToSr(0x2700), "MOVE #$2700,SR");
        Pair("MOVEQ", a => a.Moveq(-1, 3), "MOVEQ #-1,D3");
        Pair("CMP.W (An)+,Dn", a => a.Cmp('w', Asm68k.Ea.PostInc(1), 4), "CMP.W (A1)+,D4");
        Pair("CMPI.B", a => a.Cmpi('b', 0x12, Asm68k.Ea.D(0)), "CMPI.B #$12,D0");
        Pair("TST.L", a => a.Tst('l', Asm68k.Ea.AbsW(0x8000)), "TST.L $FF8000.W");
        Pair("CLR.W", a => a.Clr('w', Asm68k.Ea.D(5)), "CLR.W D5");
        Pair("BTST #", a => a.Btst(3, Asm68k.Ea.D(2)), "BTST #3,D2");
        Pair("BSET #", a => a.Bset(7, Asm68k.Ea.Ind(1)), "BSET #7,(A1)");
        Pair("ADDQ.L", a => a.Addq('l', 8, Asm68k.Ea.A(0)), "ADDQ.L #8,A0");
        Pair("SUBQ.W", a => a.Subq('w', 1, Asm68k.Ea.D(7)), "SUBQ.W #1,D7");
        Pair("ADD.L d(An),Dn", a => a.Add('l', Asm68k.Ea.Disp(16, 5), 2), "ADD.L 16(A5),D2");
        Pair("MOVEA.L #imm", a => a.Movea(Asm68k.Ea.Imm(0x1000), 5), "MOVEA.L #$00001000,A5");
        Pair("BNE.W forward", a => a.B("ne", "x").Nop().Label("x"), "BNE.W $1006", DisasmFlow.Jump | DisasmFlow.Conditional, 0x1006, 4);
        Pair("BSR.W", a => a.B("sr", "x").Nop().Label("x"), "BSR.W $1006", DisasmFlow.Call, 0x1006, 4);
        Pair("DBRA back", a => a.Label("x").Dbra(0, "x"), "DBRA D0,$1000", DisasmFlow.Jump | DisasmFlow.Conditional, 0x1000);
        Text("68000 MOVEM.L regs,-(SP)", D(d, 0x1000, 0, 0x48, 0xE7, 0xC0, 0xC0), "MOVEM.L D0-D1/A0-A1,-(SP)", length: 4);
        Text("68000 MOVEM.L (SP)+,regs", D(d, 0x1000, 0, 0x4C, 0xDF, 0x03, 0x03), "MOVEM.L (SP)+,D0-D1/A0-A1", length: 4);
        Text("68000 BRA.S", D(d, 0x1000, 0, 0x60, 0xFE), "BRA.S $1000", DisasmFlow.Jump, 0x1000);
        Text("68000 TRAP", D(d, 0x1000, 0, 0x4E, 0x41), "TRAP #1", DisasmFlow.Call);
        Text("68000 LSL.W #", D(d, 0x1000, 0, 0xE3, 0x48), "LSL.W #1,D0");
        Text("68000 MULU.W", D(d, 0x1000, 0, 0xC2, 0xC0), "MULU.W D0,D1");
        Text("68000 EXG", D(d, 0x1000, 0, 0xC1, 0x41), "EXG D0,D1");
        Text("68000 ORI to SR", D(d, 0x1000, 0, 0x00, 0x7C, 0x07, 0x00), "ORI #$0700,SR");
        Text("68000 d8(PC,Xn)", D(d, 0x1000, 0, 0x30, 0x3B, 0x00, 0x06), "MOVE.W $1008(PC,D0.W),D0");
    }

    // ---------------------------------------------------------------- ARM7TDMI (ARM DDI 0029)

    static void Arm()
    {
        var d = DisasmArm7.Instance;
        DisasmLine A(uint pc, uint op) => D(d, pc, 0, (byte)op, (byte)(op >> 8), (byte)(op >> 16), (byte)(op >> 24));
        DisasmLine T(uint pc, params ushort[] h) => D(d, pc, DisasmArm7.Thumb, h.SelectMany(x => new[] { (byte)x, (byte)(x >> 8) }).ToArray());
        Text("ARM MOV R0,#1", A(0x08000000, 0xE3A00001), "MOV R0,#$1");
        Text("ARM MOV imm rotated", A(0x08000000, 0xE3A004FF), "MOV R0,#$FF000000");
        Text("ARM BX LR", A(0x08000000, 0xE12FFF1E), "BX LR", DisasmFlow.Return);
        Text("ARM BL (PC + 8)", A(0x08000000, 0xEB000000), "BL $08000008", DisasmFlow.Call, 0x08000008);
        Text("ARM BNE back", A(0x08000010, 0x1AFFFFFC), "BNE $08000008", DisasmFlow.Jump | DisasmFlow.Conditional, 0x08000008);
        Text("ARM LDR PC-relative", A(0x08000000, 0xE59F1004), "LDR R1,[$0800000C]");
        Text("ARM STMFD", A(0x08000000, 0xE92D4010), "STMFD SP!,{R4,LR}");
        Text("ARM LDMFD with PC", A(0x08000000, 0xE8BD8010), "LDMFD SP!,{R4,PC}", DisasmFlow.Return);
        Text("ARM ADD reg", A(0x08000000, 0xE0810002), "ADD R0,R1,R2");
        Text("ARM ADDS shifted", A(0x08000000, 0xE0910102), "ADDS R0,R1,R2,LSL #2");
        Text("ARM MUL", A(0x08000000, 0xE0000291), "MUL R0,R1,R2");
        Text("ARM UMULL", A(0x08000000, 0xE0810392), "UMULL R0,R1,R2,R3");
        Text("ARM SWI", A(0x08000000, 0xEF000005), "SWI $5", DisasmFlow.Call);
        Text("ARM LDRH imm", A(0x08000000, 0xE1D000B2), "LDRH R0,[R0,#$2]");
        Text("ARM LDRSB reg", A(0x08000000, 0xE19100D2), "LDRSB R0,[R1,R2]");
        Text("ARM MRS", A(0x08000000, 0xE10F0000), "MRS R0,CPSR");
        Text("ARM MSR", A(0x08000000, 0xE129F000), "MSR CPSR_fc,R0");
        Text("ARM CMP", A(0x08000000, 0xE3500000), "CMP R0,#$0");
        Text("ARM SWP", A(0x08000000, 0xE1010092), "SWP R0,R2,[R1]");
        Text("Thumb MOV imm", T(0x08000000, 0x2001), "MOV R0,#$1");
        Text("Thumb BX LR", T(0x08000000, 0x4770), "BX LR", DisasmFlow.Return);
        Text("Thumb BL pair (PC + 4)", T(0x08000000, 0xF000, 0xF802), "BL $08000008", DisasmFlow.Call, 0x08000008, 4);
        Text("Thumb PUSH", T(0x08000000, 0xB510), "PUSH {R4,LR}");
        Text("Thumb POP with PC", T(0x08000000, 0xBD10), "POP {R4,PC}", DisasmFlow.Return);
        Text("Thumb BEQ self", T(0x08000000, 0xD0FE), "BEQ $08000000", DisasmFlow.Jump | DisasmFlow.Conditional, 0x08000000);
        Text("Thumb B self", T(0x08000000, 0xE7FE), "B $08000000", DisasmFlow.Jump, 0x08000000);
        Text("Thumb LDR PC-relative (word aligned)", T(0x08000002, 0x4801), "LDR R0,[$08000008]");
        Text("Thumb ADD reg", T(0x08000000, 0x1840), "ADD R0,R0,R1");
        Text("Thumb SWI", T(0x08000000, 0xDF05), "SWI $05", DisasmFlow.Call);
        Text("Thumb LSL", T(0x08000000, 0x0088), "LSL R0,R1,#2");
        Text("Thumb LDR SP", T(0x08000000, 0x9801), "LDR R0,[SP,#$4]");
    }
}
