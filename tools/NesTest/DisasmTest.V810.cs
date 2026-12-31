using NesCore.Inspect.Cpu;

static partial class DisasmTest
{
    // ---------------------------------------------------------------- V810 (Virtual Boy Sacred Tech Scroll, "Instruction Set")

    static DisasmLine V(long pc, params ushort[] halfwords)
    {
        var b = new byte[Math.Max(4, halfwords.Length * 2)];
        for (int i = 0; i < halfwords.Length; i++) { b[i * 2] = (byte)halfwords[i]; b[i * 2 + 1] = (byte)(halfwords[i] >> 8); }
        return DisasmV810.Instance.Decode(b, pc, 0);
    }

    static void V810()
    {
        // every opcode (the top six bits): formats I-III below 28h are 16 bits, IV-VII 32 bits; the undefined 1Bh, 32h and 36h
        // decode as one halfword
        var bad = new List<string>();
        for (int op = 0; op < 64; op++)
        {
            int want = op is 0x1B or 0x32 or 0x36 ? 2 : op < 0x28 ? 2 : 4;
            var line = V(0x07000000, (ushort)(op << 10 | 0x21), 0x0000);
            if (line.Length != want) bad.Add($"{op:X2} is {line.Length} ({line.Text})");
        }
        Check(bad.Count == 0, "V810: every opcode's length matches the format table" + (bad.Count > 0 ? " (" + string.Join("; ", bad) + ")" : ""));
        Text("V810 MOVHI", V(0x07000000, 0xBC20, 0x0700), "MOVHI $0700,r0,r1", length: 4);
        Text("V810 MOVEA", V(0x07000000, 0xA021, 0x1000), "MOVEA $1000,r1,r1", length: 4);
        Text("V810 LD.B with a negative displacement", V(0x07000000, 0xC041, 0xFFFC), "LD.B -$4[r1],r2", length: 4);
        Text("V810 ST.W", V(0x07000000, 0xDC43, 0x0010), "ST.W r2,$10[r3]", length: 4);
        Text("V810 ST.B (cpudebugtest's write)", V(0x07000000, 0xD081, 0x0000), "ST.B r4,$0[r1]", length: 4);
        Text("V810 ADD imm5 (sign-extended)", V(0x07000000, 0x447F), "ADD -$1,r3", length: 2);
        Text("V810 MOV reg", V(0x07000000, 0x0061), "MOV r1,r3", length: 2);
        Text("V810 BR back (from its own address)", V(0x07FF0012, 0x8BF6), "BR $07FF0008", DisasmFlow.Jump, 0x07FF0008, 2);
        Text("V810 BNE", V(0x07000000, 0x8A00 & ~0x0A00 | 10 << 9 | 0x010), "BNZ $07000010", DisasmFlow.Jump | DisasmFlow.Conditional, 0x07000010);
        Text("V810 Bcond 13 is NOP", V(0x07000000, 0x9A00), "NOP", length: 2);
        Text("V810 JAL forward", V(0x07FF000E, 0xAC00, 0x0006), "JAL $07FF0014", DisasmFlow.Call, 0x07FF0014, 4);
        Text("V810 JR back across 64 KB", V(0xFFFFFFF0, 0xABFF, 0x0010), "JR $FFFF0000", DisasmFlow.Jump, 0xFFFF0000, 4);
        Text("V810 JMP [r31] is a return", V(0x07000000, 0x181F), "JMP [r31]", DisasmFlow.Return, length: 2);
        Text("V810 JMP [r5]", V(0x07000000, 0x1805), "JMP [r5]", DisasmFlow.Jump, length: 2);
        Text("V810 RETI", V(0x07000000, 0x6400), "RETI", DisasmFlow.Return, length: 2);
        Text("V810 TRAP", V(0x07000000, 0x6005), "TRAP 5", DisasmFlow.Call, length: 2);
        Text("V810 LDSR to PSW", V(0x07000000, 0x7025), "LDSR r1,PSW", length: 2);
        Text("V810 STSR from ECR", V(0x07000000, 0x7444), "STSR ECR,r2", length: 2);
        Text("V810 SETF", V(0x07000000, 0x4842), "SETF Z,r2", length: 2);
        Text("V810 bit string MOVBSU", V(0x07000000, 0x7C0B), "MOVBSU", length: 2);
        Text("V810 floating point ADDF.S", V(0x07000000, 0xF841, 0x1000), "ADDF.S r1,r2", length: 4);
        Text("V810 Nintendo MPYHW", V(0x07000000, 0xF841, 0x3000), "MPYHW r1,r2", length: 4);
        Text("V810 CAXI", V(0x07000000, 0xE841, 0x0000), "CAXI $0[r1],r2", length: 4);
        Text("V810 undefined opcode", V(0x07000000, 0x6C00), "dw $6C00", length: 2);
    }
}
