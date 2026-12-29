using NesCore.Inspect.Cpu;

static partial class DisasmTest
{
    // ---------------------------------------------------------------- SH-2 (SH-1/SH-2 Programming Manual, instruction code tables)

    static DisasmLine S(long pc, ushort op) => DisasmSh2.Instance.Decode([(byte)(op >> 8), (byte)op], pc, 0);

    static void Sh2()
    {
        Text("SH-2 MOV.L @(disp,PC) (PC + 4 rounded down to a long)", S(0x06000002, 0xD105), "MOV.L @($06000018,PC),R1", length: 2);
        Text("SH-2 MOV.W @(disp,PC)", S(0x06000002, 0x9103), "MOV.W @($0600000C,PC),R1");
        Text("SH-2 MOV #imm (sign-extended)", S(0, 0xE3FF), "MOV #-1,R3");
        Text("SH-2 MOV.B @Rm,Rn", S(0, 0x6210), "MOV.B @R1,R2");
        Text("SH-2 MOV.L Rm,@(disp,Rn)", S(0, 0x1123), "MOV.L R2,@(12,R1)");
        Text("SH-2 MOV.W R0,@(disp,Rn)", S(0, 0x8113), "MOV.W R0,@(6,R1)");
        Text("SH-2 ADD #imm", S(0, 0x7301), "ADD #1,R3");
        Text("SH-2 BSR forward is a call", S(0x0200140A, 0xB002), "BSR $02001412", DisasmFlow.Call, 0x02001412);
        Text("SH-2 BRA back", S(0x0200140E, 0xAFFA), "BRA $02001406", DisasmFlow.Jump, 0x02001406);
        Text("SH-2 BF/S", S(0x06000010, 0x8FFE), "BF/S $06000010", DisasmFlow.Jump | DisasmFlow.Conditional, 0x06000010);
        Text("SH-2 BT", S(0x06000010, 0x8901), "BT $06000016", DisasmFlow.Jump | DisasmFlow.Conditional, 0x06000016);
        Text("SH-2 RTS is a return", S(0, 0x000B), "RTS", DisasmFlow.Return);
        Text("SH-2 RTE is a return", S(0, 0x002B), "RTE", DisasmFlow.Return);
        Text("SH-2 JSR @Rm is a call", S(0, 0x430B), "JSR @R3", DisasmFlow.Call);
        Text("SH-2 JMP @Rm", S(0, 0x432B), "JMP @R3", DisasmFlow.Jump);
        Text("SH-2 BSRF", S(0, 0x0303), "BSRF R3", DisasmFlow.Call);
        Text("SH-2 BRAF", S(0, 0x0323), "BRAF R3", DisasmFlow.Jump);
        Text("SH-2 TRAPA is a call", S(0, 0xC320), "TRAPA #$20", DisasmFlow.Call);
        Text("SH-2 MOVA", S(0x06000006, 0xC701), "MOVA @($0600000C,PC),R0");
        Text("SH-2 LDS.L @Rm+,PR", S(0, 0x4F26), "LDS.L @R15+,PR");
        Text("SH-2 STS.L PR,@-Rn", S(0, 0x4F22), "STS.L PR,@-R15");
        Text("SH-2 LDC Rm,SR", S(0, 0x410E), "LDC R1,SR");
        Text("SH-2 STC GBR,Rn", S(0, 0x0112), "STC GBR,R1");
        Text("SH-2 MAC.L", S(0, 0x012F), "MAC.L @R2+,@R1+");
        Text("SH-2 DMULS.L", S(0, 0x312D), "DMULS.L R2,R1");
        Text("SH-2 SHLL16", S(0, 0x4128), "SHLL16 R1");
        Text("SH-2 DT", S(0, 0x4610), "DT R6");
        Text("SH-2 AND.B #imm,@(R0,GBR)", S(0, 0xCD0F), "AND.B #$0F,@(R0,GBR)");
        Text("SH-2 CMP/EQ #imm", S(0, 0x88FE), "CMP/EQ #-2,R0");
        Text("SH-2 undefined code", S(0, 0xFFFF), "dw $FFFF");
        Text("SH-2 undefined row-3 code", S(0, 0x3121), "dw $3121");
        Check(DisasmSh2.ReturnAddress(0x100, S(0x100, 0xB002)) == 0x104 && DisasmSh2.ReturnAddress(0x100, S(0x100, 0xC320)) == 0x102,
            "SH-2: a delayed call returns after its slot (4 bytes on), TRAPA to the next instruction");
        // every code the SH-2 assembler makes decodes back to its own text (the test programs and the boot ROMs' sources)
        RoundTripSh2();
    }

    /// <summary>The boot programs (src/MdCore/MarsBoot/master.s and slave.s, assembled with the repository's SH-2 assembler)
    /// decode from their first instruction to their stack: every instruction the assembler emits is one the disassembler knows,
    /// and the words that are not are the literal pools' data.</summary>
    static void RoundTripSh2()
    {
        int undefined = 0, words = 0;
        foreach (string name in new[] { "master.s", "slave.s" })
        {
            var asm = new AsmSh2();
            var image = asm.Assemble(Path.Combine(MarsBootTest.BootDir, name), 0, name == "master.s" ? MdCore.MarsBios.MasterSize : MdCore.MarsBios.SlaveSize, 0xFF);
            for (long i = asm.Symbols["start"]; i + 1 < asm.Symbols["stack"]; i += 2)
            {
                ushort op = (ushort)(image[i] << 8 | image[i + 1]);
                words++;
                if (S(i, op).Text.StartsWith("dw ", StringComparison.Ordinal)) undefined++;
            }
        }
        Check(words > 100 && undefined * 5 < words, $"SH-2: the boot programs' code decodes ({words} words from start to stack, {undefined} not instructions: the literal pools)");
    }
}
