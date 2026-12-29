using NesCore.Inspect.Cpu;

static partial class DisasmTest
{
    // ---------------------------------------------------------------- S1C88 (S1C88 Core CPU Manual, Appendix A operation code maps)

    static DisasmLine P(long pc, params byte[] b) => DisasmS1c88.Instance.Decode(b.Length < 4 ? [.. b, 0, 0, 0] : b, pc, 0);

    static void S1c88()
    {
        // the first page's lengths, from the instruction list (operands after the code: #nn, ll and rr one byte, hhll, mmnn and
        // qqrr two); CEh and CFh are prefixes
        int[] main = new int[256];
        for (int op = 0; op < 256; op++)
        {
            main[op] = op switch
            {
                < 0x40 => (op & 7) switch { 2 or 4 => 2, 5 => 3, _ => 1 },
                < 0x60 => (op & 7) == 4 ? 2 : 1,
                0x7C => 1,
                < 0x78 => (op & 7) == 4 ? 2 : 1,
                < 0x80 => 2,
                0x85 or 0x8D or 0x95 or 0x96 or 0x97 => 2,
                >= 0x9C and <= 0x9F => 2,
                >= 0xB0 and <= 0xB7 => 2,
                >= 0xB8 and <= 0xC7 => 3,
                >= 0xD0 and <= 0xD7 => 3,
                >= 0xD8 and <= 0xDD => 3,
                >= 0xE0 and <= 0xE7 => 2,
                >= 0xE8 and <= 0xEF => 3,
                0xF0 or 0xF1 or 0xF5 or 0xFC or 0xFD => 2,
                0xF2 or 0xF3 or 0xFB => 3,
                0xCE or 0xCF => -1,
                _ => 1,
            };
        }
        var bad = new List<string>();
        for (int op = 0; op < 256; op++)
            if (main[op] > 0 && P(0x2300, (byte)op).Length != main[op]) bad.Add($"{op:X2} is {P(0x2300, (byte)op).Length}");
        Check(bad.Count == 0, "S1C88: every first-page code's length matches the instruction list" + (bad.Count > 0 ? " (" + string.Join(", ", bad) + ")" : ""));
        Text("S1C88 LD HL,#mmnn", P(0x2300, 0xC5, 0x00, 0x30), "LD HL,#$3000", length: 3);
        Text("S1C88 LD A,[HL]", P(0x2300, 0x45), "LD A,[HL]", length: 1);
        Text("S1C88 LD B,[BR:ll]", P(0x2300, 0x4C, 0x21), "LD B,[BR:$21]", length: 2);
        Text("S1C88 LD [BR:ll],A", P(0x2300, 0x78, 0x10), "LD [BR:$10],A", length: 2);
        Text("S1C88 ADD A,#nn", P(0x2300, 0x02, 0x12), "ADD A,#$12", length: 2);
        Text("S1C88 CP A,[hhll]", P(0x2300, 0x35, 0x34, 0x12), "CP A,[$1234]", length: 3);
        Text("S1C88 INC [BR:ll]", P(0x2300, 0x85, 0x07), "INC [BR:$07]", length: 2);
        Text("S1C88 PUSH IP", P(0x2300, 0xA6), "PUSH IP");
        Text("S1C88 LD SC,#nn", P(0x2300, 0x9F, 0xC0), "LD SC,#$C0", length: 2);
        Text("S1C88 CARS (from the last byte)", P(0x2307, 0xF0, 0x03), "CARS $00230B", DisasmFlow.Call, 0x230B, 2);
        Text("S1C88 JRS back", P(0x2309, 0xF1, 0xFB), "JRS $002305", DisasmFlow.Jump, 0x2305, 2);
        Text("S1C88 JRL", P(0x2102, 0xF3, 0xFC, 0x01), "JRL $002300", DisasmFlow.Jump, 0x2300, 3);
        Text("S1C88 JRS NZ in a code bank", P(0x18010, 0xE7, 0x10), "JRS NZ,$018021", DisasmFlow.Jump | DisasmFlow.Conditional, 0x18021, 2);
        Text("S1C88 CARL C", P(0x2300, 0xE8, 0x00, 0x01), "CARL C,$002402", DisasmFlow.Call | DisasmFlow.Conditional, 0x2402, 3);
        Text("S1C88 DJR NZ", P(0x2300, 0xF5, 0xFE), "DJR NZ,$0022FF", DisasmFlow.Jump | DisasmFlow.Conditional, 0x22FF, 2);
        Text("S1C88 RET", P(0x2300, 0xF8), "RET", DisasmFlow.Return);
        Text("S1C88 RETE", P(0x2300, 0xF9), "RETE", DisasmFlow.Return);
        Text("S1C88 CALL [hhll]", P(0x2300, 0xFB, 0x00, 0x21), "CALL [$2100]", DisasmFlow.Call, length: 3);
        Text("S1C88 INT [kk]", P(0x2300, 0xFC, 0x10), "INT [$10]", DisasmFlow.Call, length: 2);
        Text("S1C88 JP HL", P(0x2300, 0xF4), "JP HL", DisasmFlow.Jump);
        Text("S1C88 AND [BR:ll],#nn", P(0x2300, 0xD8, 0x20, 0x0F), "AND [BR:$20],#$0F", length: 3);
        Text("S1C88 NOP", P(0x2300, 0xFF), "NOP");
        Text("S1C88 CE ADD A,[IX+dd]", P(0x2300, 0xCE, 0x00, 0xFE), "ADD A,[IX-$02]", length: 3);
        Text("S1C88 CE XOR [HL],#nn", P(0x2300, 0xCE, 0x3D, 0x55), "XOR [HL],#$55", length: 3);
        Text("S1C88 CE LD [IY+L],H", P(0x2300, 0xCE, 0x5F), "LD [IY+L],H", length: 2);
        Text("S1C88 CE LD [IX],[IY+dd]", P(0x2300, 0xCE, 0x69, 0x04), "LD [IX],[IY+$04]", length: 3);
        Text("S1C88 CE RRC [BR:ll]", P(0x2300, 0xCE, 0x9E, 0x40), "RRC [BR:$40]", length: 3);
        Text("S1C88 CE HALT", P(0x2300, 0xCE, 0xAE), "HALT", length: 2);
        Text("S1C88 CE LD NB,#nn", P(0x2300, 0xCE, 0xC4, 0x03), "LD NB,#$03", length: 3);
        Text("S1C88 CE LD [hhll],L", P(0x2300, 0xCE, 0xD6, 0x00, 0x15), "LD [$1500],L", length: 4);
        Text("S1C88 CE JRS GE", P(0x2300, 0xCE, 0xE3, 0x10), "JRS GE,$002312", DisasmFlow.Jump | DisasmFlow.Conditional, 0x2312, 3);
        Text("S1C88 CE CARS NV", P(0x2300, 0xCE, 0xF5, 0x10), "CARS NV,$002312", DisasmFlow.Call | DisasmFlow.Conditional, 0x2312, 3);
        Text("S1C88 CE undefined", P(0x2300, 0xCE, 0xDA), "db $CE,$DA", length: 2);
        Text("S1C88 CF SBC HL,IY", P(0x2300, 0xCF, 0x2F), "SBC HL,IY", length: 2);
        Text("S1C88 CF LD SP,#mmnn", P(0x2300, 0xCF, 0x6E, 0x00, 0x20), "LD SP,#$2000", length: 4);
        Text("S1C88 CF LD BA,[SP+dd]", P(0x2300, 0xCF, 0x70, 0x02), "LD BA,[SP+$02]", length: 3);
        Text("S1C88 CF PUSH ALE", P(0x2300, 0xCF, 0xB9), "PUSH ALE", length: 2);
        Text("S1C88 CF LD IX,HL", P(0x2300, 0xCF, 0xE9), "LD IX,HL", length: 2);
        Text("S1C88 CF LD BA,PC", P(0x2300, 0xCF, 0xF9), "LD BA,PC", length: 2);
        Text("S1C88 CF undefined", P(0x2300, 0xCF, 0x10), "db $CF,$10", length: 2);
    }
}
