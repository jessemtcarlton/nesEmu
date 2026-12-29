using NesCore.Inspect.Cpu;

static partial class DisasmTest
{
    // ---------------------------------------------------------------- i386 (80386 Programmer's Reference Manual, Appendix A opcode map)

    static DisasmLine X(long pc, int mode, params byte[] b)
    {
        var buf = new byte[16];
        b.CopyTo(buf, 0);
        return DisasmX86.Instance.Decode(buf, pc, mode);
    }

    static void X86()
    {
        const DisasmFlow cond = DisasmFlow.Jump | DisasmFlow.Conditional;
        Check(DisasmX86.Instance.Name == "i386" && DisasmX86.Instance.MaxLength == 15, "i386: name and longest instruction (15 bytes)");

        // every one-byte code in a 32-bit segment, followed by ModR/M 00h ([EAX], reg 0) and zeros, from the opcode map: Ev/Gv
        // forms 2, eAX,Iz 5, Iz 4 bytes, Ap 6, Ob 4 (32-bit addresses); 0F 00 00 is SLDT [EAX]; a prefix (26 2E 36 3E 64-67 F0
        // F2 F3) counts with the ADD [EAX],AL after it (3); D6h and F1h are undefined (1)
        int[] want = Table(@"
            2222251122222513
            2222251122222511
            2222253122222531
            2222253122222531
            1111111111111111
            1111111111111111
            1122333356231111
            2222222222222222
            3633222222222222
            1111111111711111
            5555111125111111
            2222222255555555
            3331223641311211
            2222221122222222
            2222222255721111
            3133113611111122");
        var bad = new List<string>();
        for (int op = 0; op < 256; op++)
        {
            var line = X(0x1000, 1, (byte)op, 0x00);
            if (line.Length != want[op]) bad.Add($"{op:X2} is {line.Length} ({line.Text}), table {want[op]}");
        }
        Check(bad.Count == 0, "i386: every one-byte code's length matches the opcode map" + (bad.Count > 0 ? " (" + string.Join("; ", bad) + ")" : ""));

        // 32-bit ModR/M and SIB
        Text("i386 [reg+disp8]", X(0, 1, 0x8B, 0x43, 0x10), "MOV EAX,[EBX+$10]", length: 3);
        Text("i386 SIB base+index*4+disp8", X(0, 1, 0x8B, 0x44, 0x8B, 0x08), "MOV EAX,[EBX+ECX*4+$08]", length: 4);
        Text("i386 SIB index*4+disp32, no base", X(0, 1, 0x8B, 0x04, 0x8D, 0x00, 0x10, 0x00, 0x00), "MOV EAX,[ECX*4+$00001000]", length: 7);
        Text("i386 disp32 alone", X(0, 1, 0x8B, 0x05, 0x78, 0x56, 0x34, 0x12), "MOV EAX,[$12345678]", length: 6);
        Text("i386 negative disp8", X(0, 1, 0x89, 0x45, 0xFC), "MOV [EBP-$04],EAX", length: 3);
        Text("i386 SIB [ESP+disp8]", X(0, 1, 0x8B, 0x44, 0x24, 0x04), "MOV EAX,[ESP+$04]", length: 4);
        Text("i386 LEA scale 2", X(0, 1, 0x8D, 0x04, 0x49), "LEA EAX,[ECX+ECX*2]", length: 3);

        // 16-bit ModR/M, prefixes
        Text("i386 16-bit [BP+DI]", X(0, 0, 0x8B, 0x03), "MOV AX,[BP+DI]", length: 2);
        Text("i386 16-bit disp16 alone", X(0, 0, 0x8B, 0x1E, 0x34, 0x12), "MOV BX,[$1234]", length: 4);
        Text("i386 segment override", X(0, 0, 0x26, 0x8B, 0x40, 0x04), "MOV AX,ES:[BX+SI+$04]", length: 4);
        Text("i386 66h in a 32-bit segment", X(0, 1, 0x66, 0xB8, 0x34, 0x12), "MOV AX,$1234", length: 4);
        Text("i386 66h in a 16-bit segment", X(0, 0, 0x66, 0xB8, 0x78, 0x56, 0x34, 0x12), "MOV EAX,$12345678", length: 6);
        Text("i386 67h in a 32-bit segment", X(0, 1, 0x67, 0x8B, 0x07), "MOV EAX,[BX]", length: 3);
        Text("i386 67h in a 16-bit segment", X(0, 0, 0x67, 0x8B, 0x03), "MOV AX,[EBX]", length: 3);
        Text("i386 moffs with FS", X(0, 1, 0x64, 0xA1, 0x00, 0x00, 0x00, 0x00), "MOV EAX,FS:[$00000000]", length: 6);
        Text("i386 REP MOVSD", X(0, 1, 0xF3, 0xA5), "REP MOVSD", length: 2);
        Text("i386 REP MOVSW (16-bit)", X(0, 0, 0xF3, 0xA5), "REP MOVSW", length: 2);
        Text("i386 REPE CMPSB", X(0, 1, 0xF3, 0xA6), "REPE CMPSB", length: 2);
        Text("i386 REPNE SCASB", X(0, 1, 0xF2, 0xAE), "REPNE SCASB", length: 2);
        Text("i386 CS: LODSB", X(0, 1, 0x2E, 0xAC), "CS: LODSB", length: 2);
        Text("i386 LOCK ADD", X(0, 1, 0xF0, 0x01, 0x18), "LOCK ADD [EAX],EBX", length: 3);

        // immediates and groups
        Text("i386 MOV r/m32,imm32", X(0, 1, 0xC7, 0x45, 0xF8, 0x01, 0x00, 0x00, 0x00), "MOV DWORD PTR [EBP-$08],$00000001", length: 7);
        Text("i386 MOV r/m8,imm8 (16-bit)", X(0, 0, 0xC6, 0x06, 0x34, 0x12, 0x56), "MOV BYTE PTR [$1234],$56", length: 5);
        Text("i386 group 1 sign-extended imm8", X(0, 1, 0x83, 0xEC, 0x10), "SUB ESP,$00000010", length: 3);
        Text("i386 group 1 negative imm8", X(0, 1, 0x83, 0xC0, 0xFF), "ADD EAX,$FFFFFFFF", length: 3);
        Text("i386 group 1 imm8 (16-bit)", X(0, 0, 0x83, 0xC3, 0xFE), "ADD BX,$FFFE", length: 3);
        Text("i386 group 1 imm16 to memory", X(0, 0, 0x81, 0x3E, 0x34, 0x12, 0x78, 0x56), "CMP WORD PTR [$1234],$5678", length: 6);
        Text("i386 SHL by CL", X(0, 1, 0xD3, 0xE0), "SHL EAX,CL", length: 2);
        Text("i386 SHL memory by CL", X(0, 1, 0xD3, 0x23), "SHL DWORD PTR [EBX],CL", length: 2);
        Text("i386 SAR by imm8", X(0, 1, 0xC1, 0xF8, 0x04), "SAR EAX,$04", length: 3);
        Text("i386 SHL by 1 (16-bit)", X(0, 0, 0xD0, 0x26, 0x34, 0x12), "SHL BYTE PTR [$1234],1", length: 4);
        Text("i386 TEST r/m32,imm32", X(0, 1, 0xF7, 0xC1, 0x00, 0x01, 0x00, 0x00), "TEST ECX,$00000100", length: 6);
        Text("i386 TEST r/m8,imm8", X(0, 1, 0xF6, 0x00, 0x80), "TEST BYTE PTR [EAX],$80", length: 3);
        Text("i386 MUL", X(0, 1, 0xF7, 0xE3), "MUL EBX", length: 2);
        Text("i386 IMUL r,r/m,imm8", X(0, 1, 0x6B, 0xC1, 0x0A), "IMUL EAX,ECX,$0000000A", length: 3);
        Text("i386 IMUL r,r/m,imm32", X(0, 1, 0x69, 0xD8, 0xE8, 0x03, 0x00, 0x00), "IMUL EBX,EAX,$000003E8", length: 6);
        Text("i386 PUSH imm8", X(0, 1, 0x6A, 0xFF), "PUSH $FFFFFFFF", length: 2);
        Text("i386 ENTER", X(0, 1, 0xC8, 0x10, 0x00, 0x00), "ENTER $0010,$00", length: 4);
        Text("i386 MOV Sreg", X(0, 0, 0x8E, 0xD8), "MOV DS,AX", length: 2);
        Text("i386 IN AX,DX", X(0, 1, 0x66, 0xED), "IN AX,DX", length: 2);
        Text("i386 AAM", X(0, 1, 0xD4, 0x0A), "AAM", length: 2);

        // the 0Fh page
        Text("i386 JE rel32", X(0x1000, 1, 0x0F, 0x84, 0x10, 0x00, 0x00, 0x00), "JE $00001016", cond, 0x1016, 6);
        Text("i386 JNE rel16 (16-bit)", X(0x7C00, 0, 0x0F, 0x85, 0xFC, 0xFF), "JNE $00007C00", cond, 0x7C00, 4);
        Text("i386 SETE", X(0, 1, 0x0F, 0x94, 0xC0), "SETE AL", length: 3);
        Text("i386 SETG memory", X(0, 1, 0x0F, 0x9F, 0x03), "SETG [EBX]", length: 3);
        Text("i386 MOVZX r32,r8", X(0, 1, 0x0F, 0xB6, 0xC3), "MOVZX EAX,BL", length: 3);
        Text("i386 MOVZX r32,m16", X(0, 1, 0x0F, 0xB7, 0x06), "MOVZX EAX,WORD PTR [ESI]", length: 3);
        Text("i386 MOVSX r16,m8 (16-bit)", X(0, 0, 0x0F, 0xBE, 0x07), "MOVSX AX,BYTE PTR [BX]", length: 3);
        Text("i386 BT imm8", X(0, 1, 0x0F, 0xBA, 0xE0, 0x05), "BT EAX,$05", length: 4);
        Text("i386 BTS memory,imm8", X(0, 1, 0x0F, 0xBA, 0x2B, 0x03), "BTS DWORD PTR [EBX],$03", length: 4);
        Text("i386 SHLD imm8", X(0, 1, 0x0F, 0xA4, 0xC2, 0x04), "SHLD EDX,EAX,$04", length: 4);
        Text("i386 SHRD CL", X(0, 1, 0x0F, 0xAD, 0xD0), "SHRD EAX,EDX,CL", length: 3);
        Text("i386 MOV CR0,EAX", X(0, 1, 0x0F, 0x22, 0xC0), "MOV CR0,EAX", length: 3);
        Text("i386 MOV EAX,CR3", X(0, 1, 0x0F, 0x20, 0xD8), "MOV EAX,CR3", length: 3);
        Text("i386 MOV DR7,EAX", X(0, 1, 0x0F, 0x23, 0xF8), "MOV DR7,EAX", length: 3);
        Text("i386 LGDT (16-bit)", X(0, 0, 0x0F, 0x01, 0x16, 0x34, 0x12), "LGDT [$1234]", length: 5);
        Text("i386 LMSW", X(0, 0, 0x0F, 0x01, 0xF0), "LMSW AX", length: 3);
        Text("i386 LLDT", X(0, 1, 0x0F, 0x00, 0xD0), "LLDT AX", length: 3);
        Text("i386 BSWAP (486)", X(0, 1, 0x0F, 0xC9), "BSWAP ECX", length: 2);
        Text("i386 LOCK CMPXCHG (486)", X(0, 1, 0xF0, 0x0F, 0xB1, 0x0B), "LOCK CMPXCHG [EBX],ECX", length: 4);

        // x87
        Text("i386 FLD m64", X(0, 1, 0xDD, 0x05, 0x00, 0x20, 0x00, 0x00), "FLD QWORD PTR [$00002000]", length: 6);
        Text("i386 FLD m64 (16-bit)", X(0, 0, 0xDD, 0x46, 0x08), "FLD QWORD PTR [BP+$08]", length: 3);
        Text("i386 FLD m80", X(0, 1, 0xDB, 0x28), "FLD TBYTE PTR [EAX]", length: 2);
        Text("i386 FLDCW", X(0, 0, 0xD9, 0x2E, 0x34, 0x12), "FLDCW [$1234]", length: 4);
        Text("i386 FNSTSW AX", X(0, 1, 0xDF, 0xE0), "FNSTSW AX", length: 2);
        Text("i386 FADDP", X(0, 1, 0xDE, 0xC1), "FADDP ST(1),ST", length: 2);
        Text("i386 FSUBP", X(0, 1, 0xDE, 0xE9), "FSUBP ST(1),ST", length: 2);
        Text("i386 FXCH", X(0, 1, 0xD9, 0xC9), "FXCH ST(1)", length: 2);
        Text("i386 FLDZ", X(0, 1, 0xD9, 0xEE), "FLDZ", length: 2);
        Text("i386 FNINIT", X(0, 1, 0xDB, 0xE3), "FNINIT", length: 2);

        // flow
        Text("i386 CALL rel32", X(0x401000, 1, 0xE8, 0xFB, 0x0F, 0x00, 0x00), "CALL $00402000", DisasmFlow.Call, 0x402000, 5);
        Text("i386 CALL [EAX]", X(0, 1, 0xFF, 0x10), "CALL [EAX]", DisasmFlow.Call, -1, 2);
        Text("i386 CALL FAR [BX] (16-bit)", X(0, 0, 0xFF, 0x1F), "CALL FAR [BX]", DisasmFlow.Call, -1, 2);
        Text("i386 JMP EAX", X(0, 1, 0xFF, 0xE0), "JMP EAX", DisasmFlow.Jump, -1, 2);
        Text("i386 JMP short to itself", X(0x2000, 1, 0xEB, 0xFE), "JMP $00002000", DisasmFlow.Jump, 0x2000, 2);
        Text("i386 JMP rel16 wraps in its segment", X(0x1FFF0, 0, 0xE9, 0x20, 0x00), "JMP $00010013", DisasmFlow.Jump, 0x10013, 3);
        Text("i386 JE short wraps below 0 (16-bit)", X(0x0010, 0, 0x74, 0xE0), "JE $0000FFF2", cond, 0xFFF2, 2);
        Text("i386 JMP FAR ptr16:16", X(0xFFFF0, 0, 0xEA, 0x5B, 0xE0, 0x00, 0xF0), "JMP FAR $F000:$E05B", DisasmFlow.Jump, -1, 5);
        Text("i386 CALL FAR ptr16:32", X(0, 1, 0x9A, 0x00, 0x10, 0x00, 0x00, 0x08, 0x00), "CALL FAR $0008:$00001000", DisasmFlow.Call, -1, 7);
        Text("i386 RET imm16", X(0, 1, 0xC2, 0x08, 0x00), "RET $0008", DisasmFlow.Return, length: 3);
        Text("i386 RETF", X(0, 0, 0xCB), "RETF", DisasmFlow.Return, length: 1);
        Text("i386 IRET (16-bit)", X(0, 0, 0xCF), "IRET", DisasmFlow.Return, length: 1);
        Text("i386 IRETD", X(0, 1, 0xCF), "IRETD", DisasmFlow.Return, length: 1);
        Text("i386 INT $21", X(0, 0, 0xCD, 0x21), "INT $21", DisasmFlow.Call, -1, 2);
        Text("i386 INT3", X(0, 1, 0xCC), "INT3", DisasmFlow.Call, -1, 1);
        Text("i386 LOOP", X(0x1010, 1, 0xE2, 0xF0), "LOOP $00001002", cond, 0x1002, 2);
        Text("i386 JCXZ (16-bit)", X(0x100, 0, 0xE3, 0x05), "JCXZ $00000107", cond, 0x107, 2);
        Text("i386 JECXZ", X(0x100, 1, 0xE3, 0x05), "JECXZ $00000107", cond, 0x107, 2);

        // undefined codes: "db" of the first byte
        Text("i386 undefined D6h", X(0, 1, 0xD6), "db $D6", length: 1);
        Text("i386 undefined 0F FFh", X(0, 1, 0x0F, 0xFF), "db $0F", length: 1);
        Text("i386 undefined FF /7", X(0, 1, 0xFF, 0xFF), "db $FF", length: 1);
        Text("i386 LEA with a register operand", X(0, 1, 0x8D, 0xC0), "db $8D", length: 1);
    }
}
