using NesCore.Inspect.Cpu;

static partial class DisasmTest
{
    // ---------------------------------------------------------------- Super FX (fullsnes "GSU Opcodes")

    static void SuperFx()
    {
        var d = DisasmSuperFx.Instance;
        // the opcodes without prefixes: the branches and IBT / LMS / SMS take one byte of operand, IWT / LM / SM two; the
        // prefixes (TO, WITH, FROM, ALT1-3: 0 here) are checked with what follows them
        var len = Table("""
            1111122222222222
            0000000000000000
            0000000000000000
            1111111111111000
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            1111111111111111
            2222222222222222
            0000000000000000
            1111111111111111
            1111111111111111
            1111111111111111
            3333333333333333
            """);
        Lengths("Super FX", d, 0, len, op => op is (>= 0x10 and <= 0x2F) or (>= 0x3D and <= 0x3F) or (>= 0xB0 and <= 0xBF));
        Text("Super FX IWT", D(d, 0x8100, 0, 0xFE, 0x00, 0x90), "IWT R14,#$9000", length: 3);
        Text("Super FX GETB", D(d, 0x8103, 0, 0xEF), "GETB", length: 1);
        Text("Super FX BRA back (from the byte after its operand)", D(d, 0x8105, 0, 0x05, 0xFC), "BRA $8103", DisasmFlow.Jump, 0x8103, 2);
        Text("Super FX BNE in bank 01", D(d, 0x018000, 0, 0x08, 0x10), "BNE $8012", DisasmFlow.Jump | DisasmFlow.Conditional, 0x018012);
        Text("Super FX ALT1 STW is STB", D(d, 0x8000, 0, 0x3D, 0x31), "STB (R1)", length: 2);
        Text("Super FX ALT3 ADD is ADC #n", D(d, 0x8000, 0, 0x3F, 0x53), "ADC #3", length: 2);
        Text("Super FX ALT3 SUB is CMP Rn", D(d, 0x8000, 0, 0x3F, 0x64), "CMP R4", length: 2);
        Text("Super FX ALT2 GETC is RAMB", D(d, 0x8000, 0, 0x3E, 0xDF), "RAMB", length: 2);
        Text("Super FX ALT3 without an ALT3 variant acts as ALT1 (RPIX)", D(d, 0x8000, 0, 0x3F, 0x4C), "RPIX", length: 2);
        Text("Super FX ALT2 on an opcode without the variant is ignored", D(d, 0x8000, 0, 0x3E, 0x31), "STW (R1)", length: 2);
        Text("Super FX WITH then TO is MOVE", D(d, 0x8000, 0, 0x21, 0x12), "MOVE R2,R1", length: 2);
        Text("Super FX WITH then FROM is MOVES", D(d, 0x8000, 0, 0x21, 0xB2), "MOVES R1,R2", length: 2);
        Text("Super FX FROM and TO before an ALU opcode", D(d, 0x8000, 0, 0xB1, 0x12, 0x53), "FROM R1; TO R2; ADD R3", length: 3);
        Text("Super FX WITH before an ALU opcode", D(d, 0x8000, 0, 0x24, 0x3D, 0x55), "WITH R4; ADC R5", length: 3);
        Text("Super FX LINK is a call that names its return", D(d, 0x8000, 0, 0x94), "LINK #4", DisasmFlow.Call, 0x8005, 1);
        Text("Super FX JMP R11 is a return", D(d, 0x8000, 0, 0x9B), "JMP R11", DisasmFlow.Return, length: 1);
        Text("Super FX JMP R9", D(d, 0x8000, 0, 0x99), "JMP R9", DisasmFlow.Jump, length: 1);
        Text("Super FX ALT1 JMP is LJMP", D(d, 0x8000, 0, 0x3D, 0x9B), "LJMP R11", DisasmFlow.Jump, length: 2);
        Text("Super FX IWT R15 jumps in the bank", D(d, 0x028000, 0, 0xFF, 0x00, 0x82), "IWT R15,#$8200", DisasmFlow.Jump, 0x028200);
        Text("Super FX LMS (the operand is half the address)", D(d, 0x8000, 0, 0x3D, 0xA1, 0xFF), "LMS R1,($1FE)", length: 3);
        Text("Super FX SM", D(d, 0x8000, 0, 0x3E, 0xF2, 0x34, 0x12), "SM ($1234),R2", length: 4);
        Text("Super FX LOOP", D(d, 0x8000, 0, 0x3C), "LOOP", DisasmFlow.Jump | DisasmFlow.Conditional, length: 1);
        Text("Super FX GETBS", D(d, 0x8000, 0, 0x3F, 0xEF), "GETBS", length: 2);
    }
}
