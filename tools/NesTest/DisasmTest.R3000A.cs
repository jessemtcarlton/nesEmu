using NesCore.Inspect.Cpu;

static partial class DisasmTest
{
    // ---------------------------------------------------------------- R3000A (psx-spx "CPU Specifications", "GTE")

    static DisasmLine R3(long pc, uint word) => DisasmR3000A.Instance.Decode(BitConverter.GetBytes(word), pc, 0);

    static uint R3I(int op, int rs, int rt, int imm) => (uint)(op << 26 | rs << 21 | rt << 16 | (imm & 0xFFFF));

    static void R3000A()
    {
        const long pc = 0x80010000;
        Text("R3000A nop", R3(pc, 0), "nop", length: 4);
        Text("R3000A lui", R3(pc, R3I(0xF, 0, 8, 0x1F80)), "lui t0,$1F80", length: 4);
        Text("R3000A addiu with zero is li", R3(pc, R3I(9, 0, 2, -1)), "li v0,-$1");
        Text("R3000A addiu", R3(pc, R3I(9, 29, 29, -0x18)), "addiu sp,sp,-$18");
        Text("R3000A ori", R3(pc, R3I(0xD, 8, 8, 0x1810)), "ori t0,t0,$1810");
        Text("R3000A lw", R3(pc, R3I(0x23, 29, 31, 0x14)), "lw ra,$14(sp)");
        Text("R3000A sb with a negative offset", R3(pc, R3I(0x28, 4, 5, -4)), "sb a1,-$4(a0)");
        Text("R3000A addu", R3(pc, 4u << 21 | 5 << 16 | 2 << 11 | 0x21), "addu v0,a0,a1");
        Text("R3000A sll", R3(pc, 4u << 16 | 2 << 11 | 2 << 6), "sll v0,a0,2");
        Text("R3000A mult", R3(pc, 4u << 21 | 5 << 16 | 0x18), "mult a0,a1");
        Text("R3000A mflo", R3(pc, 2u << 11 | 0x12), "mflo v0");
        Text("R3000A beq back", R3(pc + 0x10, R3I(4, 2, 3, -5)), "beq v0,v1,$80010000", DisasmFlow.Jump | DisasmFlow.Conditional, pc);
        Text("R3000A beq zero,zero is b", R3(pc, R3I(4, 0, 0, 3)), "b $80010010", DisasmFlow.Jump, pc + 0x10);
        Text("R3000A bgezal links", R3(pc, R3I(1, 4, 0x11, 2)), "bgezal a0,$8001000C", DisasmFlow.Call, pc + 0xC);
        Text("R3000A j keeps the top four bits", R3(0xBFC00100, 2u << 26 | (0x0FC00400u >> 2)), "j $BFC00400", DisasmFlow.Jump, 0xBFC00400);
        Text("R3000A jal", R3(pc, 3u << 26 | (0x00012000u >> 2)), "jal $80012000", DisasmFlow.Call, 0x80012000);
        Text("R3000A jr ra is a return", R3(pc, 31u << 21 | 8), "jr ra", DisasmFlow.Return);
        Text("R3000A jr t0", R3(pc, 8u << 21 | 8), "jr t0", DisasmFlow.Jump);
        Text("R3000A jalr", R3(pc, 9u << 21 | 31 << 11 | 9), "jalr t1", DisasmFlow.Call);
        Text("R3000A syscall", R3(pc, 0x0C), "syscall $0", DisasmFlow.Call);
        Text("R3000A mfc0 SR", R3(pc, 0x10u << 26 | 8 << 16 | 12 << 11), "mfc0 t0,SR");
        Text("R3000A mtc0 CAUSE", R3(pc, 0x10u << 26 | 4 << 21 | 8 << 16 | 13 << 11), "mtc0 t0,CAUSE");
        Text("R3000A rfe", R3(pc, 0x42000010), "rfe", DisasmFlow.Return);
        Text("R3000A mtc2", R3(pc, 0x12u << 26 | 4 << 21 | 8 << 16 | 0 << 11), "mtc2 t0,gd0");
        Text("R3000A ctc2", R3(pc, 0x12u << 26 | 6 << 21 | 8 << 16 | 5 << 11), "ctc2 t0,gc5");
        Text("R3000A lwc2", R3(pc, R3I(0x32, 4, 1, 8)), "lwc2 gd1,$8(a0)");
        Text("R3000A GTE RTPT", R3(pc, 0x4A280030), "RTPT sf");
        Text("R3000A GTE MVMVA", R3(pc, 0x4A400012 | 1 << 17 | 2 << 15), "MVMVA mx1,v2,cv0");
        Text("R3000A undefined opcode", R3(pc, 0xFC000000), "dw $FC000000", length: 4);
        // the debugger's return address: past the delay slot, but SYSCALL's handler returns to the next instruction
        Check(DisasmR3000A.ReturnAddress(pc, R3(pc, 3u << 26)) == pc + 8 && DisasmR3000A.ReturnAddress(pc, R3(pc, 0x0C)) == pc + 4,
            "R3000A: a call returns past its delay slot, a syscall to the next instruction");
    }
}
