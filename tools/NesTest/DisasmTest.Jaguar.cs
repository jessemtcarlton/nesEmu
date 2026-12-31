using NesCore.Inspect.Cpu;

static partial class DisasmTest
{
    // ---------------------------------------------------------------- the Jaguar's GPU and DSP (Jaguar Technical Reference Manual, "Instruction Set")

    static DisasmLine J(bool dsp, long pc, params ushort[] words)
    {
        var b = new byte[Math.Max(6, words.Length * 2)];
        for (int i = 0; i < words.Length; i++) { b[i * 2] = (byte)(words[i] >> 8); b[i * 2 + 1] = (byte)words[i]; }
        return (dsp ? DisasmJaguarRisc.Dsp : DisasmJaguarRisc.Gpu).Decode(b, pc, 0);
    }

    static ushort Jw(int opc, int s, int d) => (ushort)(opc << 10 | s << 5 | d);

    static void JaguarRisc()
    {
        // every opcode is one word except MOVEI (three: the opcode, then the value's low and high words)
        bool lengths = true;
        for (int opc = 0; opc < 64; opc++)
            foreach (bool dsp in new[] { false, true })
                lengths &= J(dsp, 0xF03000, Jw(opc, 1, 2), 0, 0).Length == (opc == 38 ? 6 : 2);
        Check(lengths, "Jaguar RISC: every opcode is 2 bytes, MOVEI 6 (GPU and DSP)");
        Text("Jaguar MOVEI (low word first)", J(false, 0xF03000, 0x9801, 0x3100, 0x00F0), "MOVEI #$00F03100,R1", length: 6);
        Text("Jaguar ADD (source first)", J(false, 0, Jw(0, 1, 2)), "ADD R1,R2");
        Text("Jaguar ADDQ (quick 0 means 32)", J(false, 0, Jw(2, 0, 3)), "ADDQ #32,R3");
        Text("Jaguar ADDQ #1", J(false, 0, 0x0823), "ADDQ #1,R3");
        Text("Jaguar SHLQ (the field holds 32 - n)", J(false, 0, Jw(24, 28, 5)), "SHLQ #4,R5");
        Text("Jaguar SHRQ", J(false, 0, Jw(25, 4, 5)), "SHRQ #4,R5");
        Text("Jaguar CMPQ (signed)", J(false, 0, Jw(31, 0x1F, 2)), "CMPQ #-1,R2");
        Text("Jaguar BTST", J(false, 0, Jw(13, 7, 2)), "BTST #7,R2");
        Text("Jaguar MOVEQ", J(false, 0, Jw(35, 9, 4)), "MOVEQ #9,R4");
        Text("Jaguar NEG", J(false, 0, Jw(8, 0, 4)), "NEG R4");
        Text("Jaguar LOAD (Rn),Rn", J(false, 0, 0xA422), "LOAD (R1),R2");
        Text("Jaguar LOAD (R14+n)", J(false, 0, Jw(43, 3, 2)), "LOAD (R14+$C),R2");
        Text("Jaguar LOAD (R15+Rn)", J(false, 0, Jw(59, 3, 2)), "LOAD (R15+R3),R2");
        Text("Jaguar STOREW", J(false, 0, Jw(46, 1, 2)), "STOREW R2,(R1)");
        Text("Jaguar STORE (cpudebugtest's write, BC23h)", J(false, 0, 0xBC23), "STORE R3,(R1)");
        Text("Jaguar STORE (R14+n)", J(false, 0, Jw(49, 1, 2)), "STORE R2,(R14+$4)");
        Text("Jaguar MOVE PC", J(false, 0, Jw(51, 0, 7)), "MOVE PC,R7");
        Text("Jaguar JR always, back", J(false, 0xF0300A, 0xD7A0), "JR T,$F03006", DisasmFlow.Jump, 0xF03006);
        Text("Jaguar JR EQ forward", J(false, 0xF03000, Jw(53, 4, 2)), "JR EQ,$F0300A", DisasmFlow.Jump | DisasmFlow.Conditional, 0xF0300A);
        Text("Jaguar JUMP NE,(Rn)", J(false, 0, Jw(52, 3, 1)), "JUMP NE,(R3)", DisasmFlow.Jump | DisasmFlow.Conditional);
        Text("Jaguar JUMP T,(Rn)", J(false, 0, Jw(52, 3, 0)), "JUMP T,(R3)", DisasmFlow.Jump);
        Text("Jaguar NOP", J(false, 0, 0xE400), "NOP");
        Text("Jaguar GPU LOADP", J(false, 0, Jw(42, 1, 2)), "LOADP (R1),R2");
        Text("Jaguar GPU SAT8", J(false, 0, Jw(32, 0, 2)), "SAT8 R2");
        Text("Jaguar GPU PACK", J(false, 0, Jw(63, 0, 2)), "PACK R2");
        Text("Jaguar GPU UNPACK", J(false, 0, Jw(63, 1, 2)), "UNPACK R2");
        Text("Jaguar DSP SUBQMOD", J(true, 0, Jw(32, 2, 3)), "SUBQMOD #2,R3");
        Text("Jaguar DSP SAT32S", J(true, 0, Jw(42, 0, 2)), "SAT32S R2");
        Text("Jaguar DSP MIRROR", J(true, 0, Jw(48, 0, 2)), "MIRROR R2");
        Text("Jaguar DSP ADDQMOD", J(true, 0, Jw(63, 1, 2)), "ADDQMOD #1,R2");
        Text("Jaguar DSP opcode 62", J(true, 0, Jw(62, 0, 2)), "NOP");
        Text("Jaguar MMULT", J(false, 0, Jw(54, 1, 2)), "MMULT R1,R2");
    }
}
