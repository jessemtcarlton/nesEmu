using System.Collections.Concurrent;
using System.Diagnostics;
using NesCore.Display;
using NesCore.Systems;
using VbCore;

// vbtest [--part cpu|games|state] [--roms dir] [--shots dir] [--frames n] [--jobs n] [--json <compat data file>]
//   The Virtual Boy core: CPU instruction checks (tiny programs assembled into a test game pak, expectations from the Sacred Tech
//   Scroll's instruction tables), a sweep of the No-Intro set (read in place from the zips; per game ok / blank / static /
//   exception, a PNG of the last frame; --json writes the documentation site's compat data), determinism, save state and raw
//   state round trips and a rewind-style replay.
// vbshot <rom|zip> <frames> <out.png> [--mode anaglyph|left|sbs|cross]
//   Runs a game headless with the sweep's scripted input and saves the last picture.
static class VbTest
{
    const string DefaultSet = @"X:\Emulators\Roms\Nintendo - Virtual Boy";

    public static int Run(string[] a)
    {
        string? part = null, roms = null, shots = null, json = null;
        int frames = 3000, jobs = 2;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--part": part = a[++i]; break;
                case "--roms": roms = a[++i]; break;
                case "--shots": shots = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--jobs": jobs = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--json": json = a[++i]; break;
            }
        }
        roms ??= Environment.GetEnvironmentVariable("NES_ROMSETS") is { } r ? Path.Combine(r, "Nintendo - Virtual Boy") : DefaultSet;
        int fails = 0;
        if (part is null or "cpu") fails += CpuChecks();
        if (part is null or "state") fails += StateChecks(roms);
        if (part is null or "games") fails += Sweep(roms, shots, frames, jobs, json);
        Console.WriteLine(fails == 0 ? "vbtest: all passed" : $"vbtest: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>The scripted input of the sweep and the baseline: Start for 6 frames every 2 s, A for 6 frames between, and
    /// the left D-pad's right now and then.</summary>
    public static ushort ScriptedInput(int f)
    {
        int t = f % 100;
        ushort b = 0;
        if (f >= 150 && t < 6) b |= VbInputLayout.Start;
        if (f >= 150 && t is >= 50 and < 56) b |= VbInputLayout.A;
        if (f >= 600 && f % 400 is >= 200 and < 260) b |= VbInputLayout.LeftRight;
        return b;
    }

    /// <summary>The .vb image in a file or zip (read in memory).</summary>
    public static byte[] ReadRom(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (!RomFiles.IsZip(file)) return file;
        return RomFiles.ExtractRom(file, Path.GetFileName(path), RomFiles.VirtualBoyExtensions).Data;
    }

    // ---------------------------------------------------------------- assembler

    /// <summary>A tiny V810 assembler for the instruction checks (formats from the Sacred Tech Scroll).</summary>
    sealed class Asm
    {
        public readonly List<ushort> Code = [];
        public uint Here => 0x07000000u + (uint)Code.Count * 2;

        public void H(int v) => Code.Add((ushort)v);
        public void I(int op, int r1, int r2) => H(op << 10 | r2 << 5 | (r1 & 31));
        public void II(int op, int imm, int r2) => H(op << 10 | r2 << 5 | (imm & 31));
        public void V(int op, int r1, int r2, int imm) { H(op << 10 | r2 << 5 | r1); H(imm & 0xFFFF); }
        public void VII(int sub, int r1, int r2) { H(0x3E << 10 | r2 << 5 | r1); H(sub << 10); }
        public void Bcond(int cond, uint target) => H(0x8000 | cond << 9 | (int)((target - Here) & 0x1FF));
        public void IV(int op, uint target) { int d = (int)(target - Here); H(op << 10 | ((d >> 16) & 0x3FF)); H(d & 0xFFFF); }

        public void Li(int reg, uint value)
        {
            int hi = (int)(value >> 16) + ((value & 0x8000) != 0 ? 1 : 0);
            V(0x2F, 0, reg, hi);
            V(0x28, reg, reg, (int)(value & 0xFFFF));
        }
        public void Mov(int r1, int r2) => I(0x00, r1, r2);
        public void Ldsr(int reg, int sr) => II(0x1C, sr, reg);
        public void Stsr(int sr, int reg) => II(0x1D, sr, reg);
        public void Halt() => II(0x1A, 0, 0);
        public void Reti() => II(0x19, 0, 0);
        public void St(int op, int reg, int baseReg, int disp = 0) => V(op, baseReg, reg, disp);
        public void Ld(int op, int reg, int baseReg, int disp = 0) => V(op, baseReg, reg, disp);
        public void Float(int sub, int r1, int r2) => VII(sub, r1, r2);
        public void LiF(int reg, float f) => Li(reg, BitConverter.SingleToUInt32Bits(f));
    }

    const int OpStW = 0x37, OpStH = 0x35, OpStB = 0x34, OpLdW = 0x33, OpLdH = 0x31, OpLdB = 0x30, OpInB = 0x38, OpInH = 0x39, OpInW = 0x3B, OpOutW = 0x3F;
    const uint Wram = 0x05000000;

    /// <summary>Assembles <paramref name="body"/> after a prologue that clears PSW (reset leaves NP set), ends it with HALT and
    /// runs it in a 64 KiB test game pak with exception handlers that record ECR / EIPC / FEPC / PSW in r20-r23 and halt (TRAP
    /// handlers return with RETI; interrupt handlers count in r25, write r23 to [r24] and return).</summary>
    static Vb RunProgram(Action<Asm> body, int frames = 1)
    {
        var asm = new Asm();
        asm.Ldsr(0, 5);
        body(asm);
        asm.Halt();
        var rom = new byte[0x10000];
        for (int i = 0; i < asm.Code.Count; i++) { rom[i * 2] = (byte)asm.Code[i]; rom[i * 2 + 1] = (byte)(asm.Code[i] >> 8); }
        void Put(uint vector, Action<Asm> handler)
        {
            var h = new Asm();
            handler(h);
            int o = (int)(vector - 0xFFFF0000);
            for (int i = 0; i < h.Code.Count; i++) { rom[o + i * 2] = (byte)h.Code[i]; rom[o + i * 2 + 1] = (byte)(h.Code[i] >> 8); }
        }
        void Record(Asm h) { h.Stsr(4, 20); h.Stsr(0, 21); h.Stsr(2, 22); h.Stsr(5, 23); h.Halt(); }
        for (uint v = 0xFFFFFE00; v <= 0xFFFFFE40; v += 0x10)
            Put(v, h => { h.II(0x11, 1, 25); h.St(OpStH, 23, 24); h.Reti(); });
        foreach (uint v in new uint[] { 0xFFFFFF60, 0xFFFFFF80, 0xFFFFFF90, 0xFFFFFFC0, 0xFFFFFFD0 }) Put(v, Record);
        Put(0xFFFFFFA0, h => { h.Stsr(4, 20); h.Stsr(5, 23); h.Reti(); });
        Put(0xFFFFFFB0, h => { h.Stsr(4, 20); h.Stsr(5, 23); h.Reti(); });
        Put(0xFFFFFFF0, h => { h.Li(1, 0x07000000); h.I(0x06, 1, 0); });
        var vb = new Vb();
        vb.Vsu.DiscardOutput = true;
        vb.Load(rom);
        for (int f = 0; f < frames; f++) vb.RunFrame();
        return vb;
    }

    static int _checks, _failed;

    static void Check(string name, bool ok, string detail = "")
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"  FAIL {name} {detail}");
    }

    static void Expect(string name, uint got, uint want) => Check(name, got == want, $"got {got:X8} want {want:X8}");

    const uint Z = V810.FlagZ, S = V810.FlagS, OV = V810.FlagOV, CY = V810.FlagCY;

    static void Flags(string name, Vb vb, uint want, uint mask = Z | S | OV | CY) =>
        Check(name + " flags", (vb.Cpu.Psw & mask) == want, $"psw {vb.Cpu.Psw:X8} want {want:X} in {mask:X}");

    /// <summary>reg2 op reg1 with r10 = a, r11 = b; result in r10.</summary>
    static Vb Op1(int op, uint a, uint b) => RunProgram(s => { s.Li(10, a); s.Li(11, b); s.I(op, 11, 10); });

    static Vb Fop(int sub, float a, float b) => RunProgram(s => { s.LiF(10, a); s.LiF(11, b); s.Float(sub, 11, 10); });

    static float F(uint bits) => BitConverter.UInt32BitsToSingle(bits);

    /// <summary>Condition table re-stated from the Sacred Tech Scroll (Bcond / SETF).</summary>
    static bool Condition(int c, uint psw)
    {
        bool z = (psw & 1) != 0, s = (psw & 2) != 0, ov = (psw & 4) != 0, cy = (psw & 8) != 0;
        return c switch
        {
            0 => ov, 1 => cy, 2 => z, 3 => cy | z, 4 => s, 5 => true, 6 => ov ^ s, 7 => (ov ^ s) | z,
            8 => !ov, 9 => !cy, 10 => !z, 11 => !(cy | z), 12 => !s, 13 => false, 14 => !(ov ^ s), _ => !((ov ^ s) | z),
        };
    }

    static int CpuChecks()
    {
        _checks = _failed = 0;
        var sw = Stopwatch.StartNew();
        Vb v;

        // ---- arithmetic
        v = Op1(0x01, 0x7FFFFFFF, 1); Expect("add overflow", v.Cpu.R[10], 0x80000000); Flags("add overflow", v, S | OV);
        v = Op1(0x01, 0xFFFFFFFF, 1); Expect("add carry", v.Cpu.R[10], 0); Flags("add carry", v, Z | CY);
        v = RunProgram(s => { s.Li(10, 5); s.II(0x11, -1, 10); }); Expect("add imm sign-extended", v.Cpu.R[10], 4); Flags("add imm", v, CY);
        v = RunProgram(s => { s.V(0x29, 0, 10, 0xFFFE); }); Expect("addi", v.Cpu.R[10], 0xFFFFFFFE); Flags("addi", v, S);
        v = Op1(0x02, 0, 1); Expect("sub borrow", v.Cpu.R[10], 0xFFFFFFFF); Flags("sub borrow", v, S | CY);
        v = Op1(0x02, 0x80000000, 1); Expect("sub overflow", v.Cpu.R[10], 0x7FFFFFFF); Flags("sub overflow", v, OV);
        v = RunProgram(s => { s.Li(10, 5); s.II(0x13, 5, 10); }); Expect("cmp keeps", v.Cpu.R[10], 5); Flags("cmp equal", v, Z);
        v = Op1(0x03, 3, 5); Flags("cmp less", v, S | CY);
        v = RunProgram(s => s.Li(10, 0x12348678)); Expect("movhi/movea", v.Cpu.R[10], 0x12348678);
        v = RunProgram(s => { s.Li(10, 7); s.II(0x10, -3, 10); }); Expect("mov imm", v.Cpu.R[10], 0xFFFFFFFD);
        v = Op1(0x08, 0xFFFFFFFE, 3); Expect("mul", v.Cpu.R[10], 0xFFFFFFFA); Expect("mul hi", v.Cpu.R[30], 0xFFFFFFFF); Flags("mul", v, S, Z | S | OV);
        v = Op1(0x08, 0x10000, 0x10000); Expect("mul big", v.Cpu.R[10], 0); Expect("mul big hi", v.Cpu.R[30], 1); Flags("mul big", v, Z | OV, Z | S | OV);
        v = Op1(0x0A, 0xFFFFFFFF, 2); Expect("mulu", v.Cpu.R[10], 0xFFFFFFFE); Expect("mulu hi", v.Cpu.R[30], 1); Flags("mulu", v, S | OV, Z | S | OV);
        v = Op1(0x09, unchecked((uint)-7), 2); Expect("div", v.Cpu.R[10], unchecked((uint)-3)); Expect("div rem", v.Cpu.R[30], 0xFFFFFFFF);
        v = Op1(0x09, 0x80000000, 0xFFFFFFFF); Expect("div overflow", v.Cpu.R[10], 0x80000000); Expect("div overflow rem", v.Cpu.R[30], 0);
        Flags("div overflow", v, S | OV, Z | S | OV);
        v = Op1(0x0B, 0xFFFFFFFF, 0x10); Expect("divu", v.Cpu.R[10], 0x0FFFFFFF); Expect("divu rem", v.Cpu.R[30], 15);
        uint divAt = 0;
        v = RunProgram(s => { s.Li(10, 9); s.Li(11, 0); divAt = s.Here; s.I(0x09, 11, 10); });
        Expect("div by zero code", v.Cpu.R[20], 0xFF80); Expect("div by zero restore pc", v.Cpu.R[21], divAt); Expect("div by zero keeps reg", v.Cpu.R[10], 9);
        v = RunProgram(s => { s.Li(10, 9); s.Li(11, 0); s.I(0x0B, 11, 10); });
        Expect("divu by zero code", v.Cpu.R[20], 0xFF80);

        // ---- bitwise and shifts
        v = Op1(0x0D, 0xF0F0F0F0, 0x8F00FF00); Expect("and", v.Cpu.R[10], 0x8000F000); Flags("and", v, S, Z | S | OV);
        v = Op1(0x0C, 0x0F000000, 0x00000001); Expect("or", v.Cpu.R[10], 0x0F000001);
        v = Op1(0x0E, 0xFFFF0000, 0xFFFF0000); Expect("xor", v.Cpu.R[10], 0); Flags("xor", v, Z, Z | S | OV);
        v = Op1(0x0F, 0, 0x0000FFFF); Expect("not", v.Cpu.R[10], 0xFFFF0000);
        v = RunProgram(s => { s.Li(11, 0xFFFFFFFF); s.V(0x2D, 11, 10, 0x8001); }); Expect("andi zero-extends", v.Cpu.R[10], 0x8001); Flags("andi", v, 0, Z | S | OV);
        v = RunProgram(s => { s.V(0x2C, 0, 10, 0x8000); }); Expect("ori zero-extends", v.Cpu.R[10], 0x8000);
        v = RunProgram(s => { s.Li(11, 0x0000FFFF); s.V(0x2E, 11, 10, 0x00FF); }); Expect("xori", v.Cpu.R[10], 0xFF00);
        v = RunProgram(s => { s.Li(10, 0x80000001); s.II(0x14, 1, 10); }); Expect("shl", v.Cpu.R[10], 2); Flags("shl carry", v, CY);
        v = Op1(0x05, 0x1F, 4); Expect("shr", v.Cpu.R[10], 1); Flags("shr carry", v, CY);
        v = RunProgram(s => { s.Li(10, 0x80000000); s.II(0x17, 4, 10); }); Expect("sar", v.Cpu.R[10], 0xF8000000); Flags("sar", v, S);
        v = RunProgram(s => { s.Li(10, 0x80000000); s.II(0x14, 0, 10); }); Expect("shl 0", v.Cpu.R[10], 0x80000000); Flags("shl 0", v, S);
        v = Op1(0x07, 0x80000002, 33); Expect("sar by reg masks to 5 bits", v.Cpu.R[10], 0xC0000001); Flags("sar reg", v, S);
        v = Op1(0x04, 0x40000000, 2); Expect("shl out", v.Cpu.R[10], 0); Flags("shl out", v, Z | CY);

        // ---- loads and stores
        v = RunProgram(s => { s.Li(5, Wram); s.Li(10, 0xCAFEBABE); s.St(OpStW, 10, 5, 8); s.Ld(OpLdW, 11, 5, 8); s.Ld(OpInW, 12, 5, 8); });
        Expect("st.w/ld.w", v.Cpu.R[11], 0xCAFEBABE); Expect("in.w", v.Cpu.R[12], 0xCAFEBABE);
        v = RunProgram(s => { s.Li(5, Wram); s.Li(10, 0x80); s.St(OpStB, 10, 5, 3); s.Ld(OpLdB, 11, 5, 3); s.Ld(OpInB, 12, 5, 3); });
        Expect("ld.b sign-extends", v.Cpu.R[11], 0xFFFFFF80); Expect("in.b zero-extends", v.Cpu.R[12], 0x80);
        v = RunProgram(s => { s.Li(5, Wram); s.Li(10, 0x12348001); s.St(OpStH, 10, 5, 6); s.Ld(OpLdH, 11, 5, 6); s.Ld(OpInH, 12, 5, 6); s.Ld(OpLdW, 13, 5, 4); });
        Expect("ld.h sign-extends", v.Cpu.R[11], 0xFFFF8001); Expect("in.h zero-extends", v.Cpu.R[12], 0x8001); Expect("st.h stores 16 bits", v.Cpu.R[13], 0x80010000);
        v = RunProgram(s => { s.Li(5, Wram); s.Li(10, 0x11223344); s.St(OpStW, 10, 5, 0); s.Ld(OpLdW, 11, 5, 2); s.Ld(OpLdH, 12, 5, 1); });
        Expect("unaligned word rounds down", v.Cpu.R[11], 0x11223344); Expect("unaligned halfword rounds down", v.Cpu.R[12], 0x3344);
        v = RunProgram(s => { s.Li(5, Wram); s.Li(6, 0x05010000); s.Li(7, 0xFD000000); s.Li(10, 0x5A5A1234); s.St(OpStW, 10, 5, 0x20); s.Ld(OpLdW, 11, 6, 0x20); s.Ld(OpLdW, 12, 7, 0x20); });
        Expect("wram mirror", v.Cpu.R[11], 0x5A5A1234); Expect("upper address bits ignored", v.Cpu.R[12], 0x5A5A1234);
        v = RunProgram(s => { s.Li(5, 0x07000000); s.Li(6, 0x07810000); s.Ld(OpLdW, 11, 5, 0); s.Ld(OpLdW, 12, 6, 0); });
        Expect("rom read", v.Cpu.R[11], BitConverter.ToUInt32(v.Rom)); Expect("rom mirror", v.Cpu.R[12], v.Cpu.R[11]);
        v = RunProgram(s => { s.Li(5, Wram); s.Li(10, 0xA5A5A5A5); s.St(OpOutW, 10, 5, 0x40); s.Ld(OpInW, 11, 5, 0x40); });
        Expect("out.w/in.w", v.Cpu.R[11], 0xA5A5A5A5);
        v = RunProgram(s => { s.Li(5, 0x03000000); s.Li(10, 0x12345678); s.St(OpStW, 10, 5, 0); s.Ld(OpLdW, 11, 5, 0); });
        Expect("unmapped reads zero", v.Cpu.R[11], 0);
        v = RunProgram(s => { s.Li(5, 0x06000000); s.Li(10, 0x0BADF00D); s.St(OpStW, 10, 5, 0x10); s.Li(6, 0x06002000); s.Ld(OpLdW, 11, 6, 0x10); });
        Expect("game pak ram mirrors every 8 KiB", v.Cpu.R[11], 0x0BADF00D);
        Check("game pak ram becomes a save", v.GetBatteryRam() is { Length: 8192 } sram && sram[0x10] == 0x0D);

        // ---- conditions: SETF of all 16 conditions under every flag combination, Bcond taken / not taken
        for (uint psw = 0; psw < 16; psw++)
        {
            uint p = psw;
            v = RunProgram(s => { s.Li(9, p); s.Ldsr(9, 5); for (int c = 0; c < 16; c++) s.II(0x12, c, 10 + c); });
            for (int c = 0; c < 16; c++) Expect($"setf {c} psw {p:X}", v.Cpu.R[10 + c], Condition(c, p) ? 1u : 0u);
            v = RunProgram(s =>
            {
                for (int c = 0; c < 16; c++)
                {
                    s.Li(9, p); s.Ldsr(9, 5);
                    uint skip = s.Here + 6;
                    s.Bcond(c, skip);
                    s.II(0x10, 1, 10 + c); // not taken: r = 1
                    s.H(0x0000); // mov r0, r0 (both paths)
                }
            });
            for (int c = 0; c < 16; c++) Expect($"b{c} psw {p:X}", v.Cpu.R[10 + c], Condition(c, p) ? 0u : 1u);
        }
        v = RunProgram(s =>
        {
            s.Li(10, 5);
            uint top = s.Here;
            s.II(0x11, 1, 11);
            s.II(0x11, -1, 10);
            s.Bcond(10, top);
        });
        Expect("backward branch loop", v.Cpu.R[11], 5);
        uint jalAt = 0;
        v = RunProgram(s =>
        {
            jalAt = s.Here;
            s.IV(0x2B, jalAt + 10);   // jal sub          (+0)
            s.II(0x10, 7, 12);        // r12 = 7          (+4)
            s.IV(0x2A, jalAt + 14);   // jr end           (+6)
            s.II(0x10, 9, 11);        // sub: r11 = 9     (+10)
            s.I(0x06, 31, 0);         // jmp [r31]        (+12)
        });
        Expect("jal link", v.Cpu.R[31], jalAt + 4); Expect("jal target ran", v.Cpu.R[11], 9); Expect("jmp returned", v.Cpu.R[12], 7);

        // ---- system registers
        v = RunProgram(s => { s.Li(9, 0xFFFFFFFF); s.Ldsr(9, 5); s.Stsr(5, 10); s.Ldsr(0, 5); });
        Expect("psw writable bits", v.Cpu.R[10], 0x000FF3FF);
        v = RunProgram(s => { s.Stsr(6, 10); s.Stsr(7, 11); s.Stsr(30, 12); s.Li(9, unchecked((uint)-5)); s.Ldsr(9, 31); s.Stsr(31, 13); s.Ldsr(9, 4); s.Stsr(4, 14); s.Ldsr(9, 29); s.Stsr(29, 15); s.Stsr(10, 16); });
        Expect("pir", v.Cpu.R[10], 0x5346); Expect("tkcw", v.Cpu.R[11], 0xE0); Expect("sr30", v.Cpu.R[12], 4); Expect("sr31 abs", v.Cpu.R[13], 5);
        Expect("ecr not writable", v.Cpu.R[14], 0xFFF0); Expect("sr29", v.Cpu.R[15], unchecked((uint)-5)); Expect("reserved sr reads 0", v.Cpu.R[16], 0);
        v = RunProgram(s => { s.II(0x1E, 0, 0); s.Stsr(5, 10); s.II(0x16, 0, 0); s.Stsr(5, 11); });
        Expect("sei", v.Cpu.R[10] & V810.FlagID, V810.FlagID); Expect("cli", v.Cpu.R[11] & V810.FlagID, 0);
        v = RunProgram(s => { s.II(0x18, 5, 0); s.II(0x10, 3, 10); s.Stsr(5, 11); s.II(0x18, 20, 0); s.II(0x10, 4, 12); });
        Expect("trap code / reti", v.Cpu.R[20], 0xFFB4); Expect("trap returns after", v.Cpu.R[10], 3); Expect("trap 20 returns", v.Cpu.R[12], 4);
        Expect("trap sets EP and ID in handler", v.Cpu.R[23] & (V810.FlagEP | V810.FlagID), V810.FlagEP | V810.FlagID);
        Expect("reti restores psw", v.Cpu.R[11] & (V810.FlagEP | V810.FlagID), 0);
        v = RunProgram(s => s.II(0x18, 5, 0)); Expect("trap < 16 code", v.Cpu.R[20], 0xFFA5);
        uint illegalAt = 0;
        v = RunProgram(s => { illegalAt = s.Here; s.H(0x1B << 10); });
        Expect("illegal opcode", v.Cpu.R[20], 0xFF90); Expect("illegal restore pc", v.Cpu.R[21], illegalAt);
        v = RunProgram(s => { s.V(0x32, 0, 0, 0); }); Expect("illegal 110010", v.Cpu.R[20], 0xFF90);
        v = RunProgram(s => { s.II(0x1F, 5, 0); }); Expect("illegal bit-string sub-opcode", v.Cpu.R[20], 0xFF90);
        v = RunProgram(s => { s.VII(0x01, 0, 0); }); Expect("illegal extended sub-opcode", v.Cpu.R[20], 0xFF90);
        uint dupAt = 0;
        v = RunProgram(s => { s.Li(9, V810.FlagEP); s.Ldsr(9, 5); s.Li(10, 1); dupAt = s.Here; s.I(0x09, 0, 10); });
        Expect("duplexed: FECC", v.Cpu.R[20] >> 16, 0xFF80); Expect("duplexed: FEPC", v.Cpu.R[22], dupAt);
        Expect("duplexed: NP set", v.Cpu.R[23] & V810.FlagNP, V810.FlagNP);
        v = RunProgram(s => { s.Li(9, V810.FlagNP); s.Ldsr(9, 5); s.Li(10, 1); s.I(0x09, 0, 10); });
        Check("fatal exception halts", v.Cpu.Fatal);
        Expect("fatal writes the code", BitConverter.ToUInt32(v.Vip.Vram, 0), 0xFFFFFF80);
        uint trapAt = 0;
        v = RunProgram(s =>
        {
            uint target = s.Here + 8 * 2 + 4; // after Li(9) (8 bytes), Ldsr (2), Li(10) (8 bytes), Ldsr (2) = 20 bytes
            s.Li(9, target); s.Ldsr(9, 25); s.Li(10, V810.FlagAE); s.Ldsr(10, 5);
            trapAt = s.Here;
            s.H(0); s.H(0);
        });
        Expect("address trap code", v.Cpu.R[20], 0xFFC0); Expect("address trap pc", v.Cpu.R[21], trapAt);
        Expect("address trap clears AE", v.Cpu.R[23] & V810.FlagAE, 0);

        // ---- interrupts: the timer (level 1) and the VIP (level 4), HALT, masking by level
        v = RunProgram(s =>
        {
            s.Li(24, 0x02000020); s.Li(23, 0x1D);
            s.Li(5, 0x02000000);
            s.II(0x10, 10, 9); s.St(OpStB, 9, 5, 0x18); s.St(OpStB, 0, 5, 0x1C); // reload 10
            s.II(0x10, 0x19, 9); s.St(OpStB, 9, 5, 0x20);                        // 20 µs, interrupt, enable
            uint top = s.Here;
            s.Halt();
            s.II(0x13, 3, 25);
            s.Bcond(6, top); // blt
            s.II(0x1E, 0, 0);
        });
        Check("timer interrupts wake HALT", v.Cpu.R[25] >= 3, $"count {v.Cpu.R[25]}");
        v = RunProgram(s =>
        {
            s.Li(24, 0x0005F804); s.Li(23, Vip.FrameStart);
            s.Li(5, 0x0005F800); s.Li(9, Vip.FrameStart); s.St(OpStH, 9, 5, 2);
            uint top = s.Here;
            s.Halt();
            s.II(0x13, 2, 25);
            s.Bcond(6, top);
            s.II(0x1E, 0, 0);
        }, 4);
        Check("VIP frame start interrupt", v.Cpu.R[25] >= 2, $"count {v.Cpu.R[25]}");
        v = RunProgram(s =>
        {
            s.Li(24, 0x0005F804); s.Li(23, Vip.FrameStart);
            s.Li(9, 5 << 16); s.Ldsr(9, 5);
            s.Li(5, 0x0005F800); s.Li(9, Vip.FrameStart); s.St(OpStH, 9, 5, 2);
            s.Li(10, 100000);
            uint top = s.Here;
            s.II(0x11, -1, 10);
            s.Bcond(10, top);
        }, 2);
        Expect("interrupt below the mask level waits", v.Cpu.R[25], 0);
        v = RunProgram(s =>
        {
            s.Li(5, 0x0005F800);
            s.Li(9, 0x0202); s.St(OpStH, 9, 5, 0x22); // display on
            s.Ld(OpInH, 10, 5, 0x44);                  // VER
            s.Ld(OpInH, 11, 5, 0x20);                  // DPSTTS
            s.Li(9, 0xE4); s.St(OpStB, 9, 5, 0x60);   // GPLT0 byte write = halfword
            s.Ld(OpInH, 12, 5, 0x60);
            s.Li(9, 0x1212); s.St(OpStB, 9, 5, 0x49); // SPT0, odd byte: low 8 bits shifted up
            s.Ld(OpInH, 13, 5, 0x48);
        });
        Expect("VIP version", v.Cpu.R[10], 2); Expect("DPSTTS display bits", v.Cpu.R[11] & 0x0242, 0x0242);
        Expect("VIP byte write even", v.Cpu.R[12], 0xE4); Expect("VIP byte write odd", v.Cpu.R[13], 0x1200 & 0x3FF);

        // ---- floating point
        v = Fop(0x04, 1.5f, 2.25f); Expect("addf", v.Cpu.R[10], BitConverter.SingleToUInt32Bits(3.75f)); Flags("addf", v, 0);
        v = Fop(0x05, 1f, 3f); Check("subf", F(v.Cpu.R[10]) == -2f); Flags("subf", v, S | CY);
        v = Fop(0x06, 1.5f, -4f); Check("mulf", F(v.Cpu.R[10]) == -6f);
        v = Fop(0x07, 1f, 3f); Check("divf", F(v.Cpu.R[10]) == 1f / 3f); Check("divf precision", (v.Cpu.Psw & V810.FlagFPR) != 0);
        v = Fop(0x04, 1f, 2f); Check("addf exact keeps FPR clear", (v.Cpu.Psw & V810.FlagFPR) == 0);
        v = Fop(0x07, 1f, 0f); Expect("divf zero division", v.Cpu.R[20], 0xFF68); Check("FZD", (v.Cpu.R[23] & V810.FlagFZD) != 0);
        v = Fop(0x07, 0f, 0f); Expect("divf 0/0 invalid", v.Cpu.R[20], 0xFF70); Check("FIV", (v.Cpu.R[23] & V810.FlagFIV) != 0);
        v = Fop(0x00, 2f, 3f); Flags("cmpf less", v, S | CY); Check("cmpf keeps", F(v.Cpu.R[10]) == 2f);
        v = Fop(0x00, 3f, 3f); Flags("cmpf equal", v, Z);
        v = Fop(0x00, 4f, -3f); Flags("cmpf greater", v, 0);
        v = RunProgram(s => { s.Li(11, 7); s.Float(0x02, 11, 10); }); Check("cvt.ws", F(v.Cpu.R[10]) == 7f);
        v = RunProgram(s => { s.Li(11, 16777217); s.Float(0x02, 11, 10); }); Check("cvt.ws precision", (v.Cpu.Psw & V810.FlagFPR) != 0 && F(v.Cpu.R[10]) == 16777216f);
        foreach (var (f, want) in new[] { (2.5f, 2), (3.5f, 4), (-1.5f, -2), (-2.7f, -3), (1e6f, 1000000) })
        {
            v = RunProgram(s => { s.LiF(11, f); s.Float(0x03, 11, 10); });
            Expect($"cvt.sw {f}", v.Cpu.R[10], (uint)want);
        }
        v = RunProgram(s => { s.LiF(11, -2.7f); s.Float(0x0B, 11, 10); }); Expect("trnc.sw", v.Cpu.R[10], unchecked((uint)-2)); Flags("trnc.sw", v, S, Z | S | OV);
        v = RunProgram(s => { s.LiF(11, 3e9f); s.Float(0x03, 11, 10); }); Expect("cvt.sw out of range", v.Cpu.R[20], 0xFF70);
        v = RunProgram(s => { s.Li(10, 0x7FC00000); s.LiF(11, 1f); s.Float(0x04, 11, 10); }); Expect("reserved operand", v.Cpu.R[20], 0xFF60); Check("FRO", (v.Cpu.R[23] & V810.FlagFRO) != 0);
        v = RunProgram(s => { s.Li(10, 0x00000001); s.LiF(11, 1f); s.Float(0x06, 11, 10); }); Expect("denormal is reserved", v.Cpu.R[20], 0xFF60);
        v = Fop(0x06, 3e38f, 10f); Expect("mulf overflow", v.Cpu.R[20], 0xFF64); Check("FOV", (v.Cpu.R[23] & V810.FlagFOV) != 0);
        v = Fop(0x06, 1e-30f, 1e-30f); Expect("mulf underflow is zero", v.Cpu.R[10], 0); Check("FUD", (v.Cpu.Psw & V810.FlagFUD) != 0); Flags("underflow zero", v, Z);

        // ---- Nintendo instructions
        v = RunProgram(s => { s.Li(10, 0x12345678); s.VII(0x08, 0, 10); }); Expect("xb", v.Cpu.R[10], 0x12347856);
        v = RunProgram(s => { s.Li(10, 0x12345678); s.VII(0x09, 0, 10); }); Expect("xh", v.Cpu.R[10], 0x56781234);
        v = RunProgram(s => { s.Li(11, 0x00000001); s.VII(0x0A, 11, 10); }); Expect("rev", v.Cpu.R[10], 0x80000000);
        v = RunProgram(s => { s.Li(11, 0x12345678); s.VII(0x0A, 11, 10); }); Expect("rev pattern", v.Cpu.R[10], 0x1E6A2C48);
        v = RunProgram(s => { s.Li(10, 3); s.Li(11, 0x0001FFFF); s.VII(0x0C, 11, 10); }); Expect("mpyhw 17-bit sign", v.Cpu.R[10], unchecked((uint)-3));
        v = RunProgram(s => { s.Li(10, 3); s.Li(11, 0xFFFF0002); s.VII(0x0C, 11, 10); }); Expect("mpyhw", v.Cpu.R[10], unchecked((uint)(3 * -65534)));

        // ---- bit strings
        void BitSetup(Asm s, uint src0, uint src1, uint dst0, uint dst1, int sOff, int dOff, uint len)
        {
            s.Li(5, Wram);
            s.Li(9, src0); s.St(OpStW, 9, 5, 0); s.Li(9, src1); s.St(OpStW, 9, 5, 4);
            s.Li(9, dst0); s.St(OpStW, 9, 5, 0x10); s.Li(9, dst1); s.St(OpStW, 9, 5, 0x14);
            s.Li(30, Wram); s.Li(29, Wram + 0x10); s.Li(27, (uint)sOff); s.Li(26, (uint)dOff); s.Li(28, len);
        }
        uint Word(Vb vb, int o) => BitConverter.ToUInt32(vb.Memory.First(m => m.Name == "wram").Snapshot(), o);
        v = RunProgram(s => { BitSetup(s, 0xF0F0F0F0, 0, 0, 0, 4, 8, 16); s.II(0x1F, 0x0B, 0); });
        Expect("movbsu", Word(v, 0x10), 0x000F0F00); Expect("movbsu r28", v.Cpu.R[28], 0); Expect("movbsu r26", v.Cpu.R[26], 24); Expect("movbsu r27", v.Cpu.R[27], 20);
        Expect("movbsu r29", v.Cpu.R[29], Wram + 0x10); Expect("movbsu r30", v.Cpu.R[30], Wram);
        v = RunProgram(s => { BitSetup(s, 0xFFFFFFFF, 0x000000AA, 0, 0, 0, 4, 40); s.II(0x1F, 0x0B, 0); });
        Expect("movbsu across words 0", Word(v, 0x10), 0xFFFFFFF0); Expect("movbsu across words 1", Word(v, 0x14), 0x00000AAF);
        Expect("movbsu across r29", v.Cpu.R[29], Wram + 0x14); Expect("movbsu across r26", v.Cpu.R[26], 12);
        Expect("movbsu across r30", v.Cpu.R[30], Wram + 4); Expect("movbsu across r27", v.Cpu.R[27], 8);
        uint sv = 0x00FF00FF, dv = 0x0000FFFF;
        foreach (var (sub, name, want) in new (int, string, uint)[]
        {
            (0x08, "orbsu", dv | sv), (0x09, "andbsu", dv & sv), (0x0A, "xorbsu", dv ^ sv), (0x0C, "ornbsu", dv | ~sv),
            (0x0D, "andnbsu", dv & ~sv), (0x0E, "xornbsu", dv ^ ~sv), (0x0F, "notbsu", ~sv),
        })
        {
            v = RunProgram(s => { BitSetup(s, sv, 0, dv, 0, 0, 0, 32); s.II(0x1F, sub, 0); });
            Expect(name, Word(v, 0x10), want);
        }
        v = RunProgram(s => { BitSetup(s, 0xFFFF0000, 0, 0x12345678, 0, 0, 4, 8); s.II(0x1F, 0x0B, 0); });
        Expect("movbsu keeps bits outside", Word(v, 0x10), 0x12345008);
        v = RunProgram(s => { BitSetup(s, 0x00000100, 0, 0, 0, 0, 0, 32); s.Li(29, 0); s.II(0x1F, 0x02, 0); });
        Flags("sch1bsu found", v, 0, Z); Expect("sch1bsu skipped", v.Cpu.R[29], 8); Expect("sch1bsu r28", v.Cpu.R[28], 23); Expect("sch1bsu r27", v.Cpu.R[27], 9);
        v = RunProgram(s => { BitSetup(s, 0xFFFFFFFF, 0, 0, 0, 0, 0, 32); s.Li(29, 0); s.II(0x1F, 0x00, 0); });
        Flags("sch0bsu not found", v, Z, Z); Expect("sch0bsu skipped", v.Cpu.R[29], 32); Expect("sch0bsu r28", v.Cpu.R[28], 0);
        Expect("sch0bsu r30", v.Cpu.R[30], Wram + 4); Expect("sch0bsu r27", v.Cpu.R[27], 0);
        v = RunProgram(s => { BitSetup(s, 0x00000100, 0, 0, 0, 31, 0, 32); s.Li(29, 0); s.II(0x1F, 0x03, 0); });
        Flags("sch1bsd found", v, 0, Z); Expect("sch1bsd skipped", v.Cpu.R[29], 23); Expect("sch1bsd r28", v.Cpu.R[28], 8); Expect("sch1bsd r27", v.Cpu.R[27], 7);
        v = RunProgram(s => { BitSetup(s, 0xFFFFFFFE, 0xFFFFFFFF, 0, 0, 3, 0, 40); s.Li(30, Wram + 4); s.Li(29, 0); s.II(0x1F, 0x01, 0); });
        Flags("sch0bsd across words", v, 0, Z); Expect("sch0bsd skipped", v.Cpu.R[29], 35); Expect("sch0bsd r30", v.Cpu.R[30], Wram - 4);
        Expect("sch0bsd r27", v.Cpu.R[27], 31); Expect("sch0bsd r28", v.Cpu.R[28], 4);
        v = RunProgram(s => { BitSetup(s, 0, 0, 0, 0, 0, 0, 0); s.Li(29, 0); s.II(0x1F, 0x02, 0); });
        Flags("search of nothing", v, Z, Z);
        // a long move with the timer interrupting in the middle completes all the same
        v = RunProgram(s =>
        {
            s.Li(24, 0x02000020); s.Li(23, 0x1D);
            s.Li(5, 0x02000000);
            s.II(0x10, 1, 9); s.St(OpStB, 9, 5, 0x18); s.St(OpStB, 0, 5, 0x1C);
            s.II(0x10, 0x19, 9); s.St(OpStB, 9, 5, 0x20);
            s.Li(30, 0x07000000); s.Li(29, Wram + 0x1000); s.Li(27, 0); s.Li(26, 0); s.Li(28, 32 * 4096);
            s.II(0x1F, 0x0B, 0);
            s.II(0x1E, 0, 0);
            s.Li(5, Wram + 0x1000); s.Li(6, 0x07000000);
            s.Ld(OpLdW, 10, 5, 0x400); s.Ld(OpLdW, 11, 6, 0x400);
        });
        Check("bit string survives interrupts", v.Cpu.R[25] > 0 && v.Cpu.R[10] == v.Cpu.R[11] && v.Cpu.R[28] == 0, $"irqs {v.Cpu.R[25]} r28 {v.Cpu.R[28]}");

        // ---- CAXI
        v = RunProgram(s => { s.Li(5, Wram); s.II(0x10, 5, 9); s.St(OpStW, 9, 5, 0); s.II(0x10, 5, 10); s.II(0x10, 9, 30); s.V(0x3A, 5, 10, 0); s.Ld(OpLdW, 11, 5, 0); });
        Expect("caxi equal stores r30", v.Cpu.R[11], 9); Expect("caxi reg2 = old", v.Cpu.R[10], 5); Flags("caxi equal", v, Z, Z);
        v = RunProgram(s => { s.Li(5, Wram); s.II(0x10, 5, 9); s.St(OpStW, 9, 5, 0); s.II(0x10, 4, 10); s.II(0x10, 9, 30); s.V(0x3A, 5, 10, 0); s.Ld(OpLdW, 11, 5, 0); });
        Expect("caxi unequal keeps", v.Cpu.R[11], 5); Expect("caxi unequal reg2", v.Cpu.R[10], 5); Flags("caxi unequal", v, 0, Z);

        // ---- cycles: a loop of 1000 iterations of ADD + Bcond (1 + 3 cycles) runs from WRAM-free code at about 4000 cycles
        v = RunProgram(s =>
        {
            s.Li(9, 0x02000024); s.II(0x10, 1, 10); s.St(OpStB, 10, 9, 0);   // ROM with 1 wait
            s.Li(9, 2); s.Ldsr(9, 24);                                          // instruction cache on: fetches are free
            s.Li(10, 1000);
            s.Stsr(10, 0); // placeholder (reads 0)
            uint top = s.Here;
            s.II(0x11, -1, 10);
            s.Bcond(10, top);
        });
        Check("ran to halt", v.Cpu.Halted);

        Console.WriteLine($"cpu: {_checks - _failed}/{_checks} checks passed ({sw.ElapsedMilliseconds} ms)");
        return _failed;
    }

    // ---------------------------------------------------------------- state, determinism, replay

    static int StateChecks(string dir)
    {
        string? path = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.zip").OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault() : null;
        if (path == null) { Console.WriteLine($"state: no games in {dir}, skipped"); return 0; }
        int fails = 0;
        void Fail(string m) { fails++; Console.WriteLine("  FAIL state: " + m); }
        byte[] rom = ReadRom(path);
        Vb Make()
        {
            var vb = new Vb();
            vb.Vsu.DiscardOutput = true;
            vb.Load(rom);
            return vb;
        }
        void Run(Vb vb, int from, int n)
        {
            for (int f = from; f < from + n; f++)
            {
                vb.Buttons = ScriptedInput(f);
                vb.RunFrame();
            }
        }
        // determinism
        var a = Make(); var b = Make();
        Run(a, 0, 700); Run(b, 0, 700);
        if (a.StateHash() != b.StateHash()) Fail("two runs differ");
        // portable state round trip
        byte[] st = a.SaveState();
        Run(a, 700, 200);
        uint want = a.StateHash();
        var c = Make();
        c.LoadState(st);
        Run(c, 700, 200);
        if (c.StateHash() != want) Fail("SaveState / LoadState then 200 frames differ");
        if (!c.FrameBuffer.AsSpan().SequenceEqual(a.FrameBuffer)) Fail("picture after state load differs");
        // refusals leave the game unchanged
        uint before = c.StateHash();
        var bad = (byte[])st.Clone(); bad[^5] ^= 0x55;
        try { c.LoadState(bad); Fail("damaged state accepted"); } catch (InvalidDataException) { }
        try { c.LoadState([1, 2, 3]); Fail("garbage accepted"); } catch (InvalidDataException) { }
        if (c.StateHash() != before) Fail("refused state changed the game");
        // raw states: rewind-style, save every frame then replay from one in the past
        var d = Make();
        var snaps = new List<byte[]>();
        var hashes = new List<uint>();
        using var ms = new MemoryStream();
        for (int f = 0; f < 300; f++)
        {
            d.SaveStateRaw(ms);
            snaps.Add(ms.ToArray());
            d.Buttons = ScriptedInput(f);
            d.RunFrame();
            hashes.Add(d.StateHash());
        }
        foreach (int back in new[] { 1, 37, 150, 299 })
        {
            int at = 300 - back;
            d.LoadStateRaw(snaps[at]);
            for (int f = at; f < 300; f++)
            {
                d.Buttons = ScriptedInput(f);
                d.RunFrame();
                if (d.StateHash() != hashes[f]) { Fail($"replay from {back} frames back differs at frame {f}"); break; }
            }
        }
        // speculation drops audio but not determinism
        var e = Make();
        e.Vsu.DiscardOutput = false;
        Run(e, 0, 100);
        e.BeginSpeculation(); Run(e, 100, 5); e.EndSpeculation();
        if (e.Vsu.DiscardOutput) Fail("speculation left audio off");
        // display modes
        foreach (StereoView m in Enum.GetValues<StereoView>())
        {
            a.DisplayMode = m;
            a.RunFrame();
            int w = ((IConsoleCore)a).FrameWidth;
            if (w != (m is StereoView.SideBySide or StereoView.CrossEye ? 768 : 384)) Fail($"{m} width {w}");
        }
        // bad files
        foreach (int size in new[] { 100, 0x3000, 0x2000000 })
        {
            try { new Vb().Load(new byte[size]); Fail($"{size}-byte file accepted"); } catch (InvalidDataException) { }
        }
        Console.WriteLine(fails == 0 ? $"state: ok ({Path.GetFileName(path)})" : $"state: {fails} failure(s)");
        return fails;
    }

    // ---------------------------------------------------------------- games

    sealed record GameResult(string Name, string Title, string Verdict, int LitFrames, int Changes, bool Sound, long Ms, string Error);

    static int Sweep(string dir, string? shots, int frames, int jobs, string? json = null)
    {
        if (!Directory.Exists(dir)) { Console.WriteLine($"games: {dir} not found, skipped"); return 0; }
        var files = Directory.EnumerateFiles(dir, "*.zip").OrderBy(p => p, StringComparer.Ordinal).ToList();
        if (shots != null) Directory.CreateDirectory(shots);
        var results = new ConcurrentBag<GameResult>();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Limits.Jobs(jobs) }, path =>
        {
            using var slot = Limits.Slot();
            results.Add(RunGame(path, shots, frames));
        });
        int bad = 0;
        Console.WriteLine($"{"game",-48} {"verdict",-10} {"lit",5} {"chg",4} {"snd",4} {"ms",6}  title");
        foreach (var r in results.OrderBy(r => r.Name, StringComparer.Ordinal))
        {
            Console.WriteLine($"{r.Name,-48} {r.Verdict,-10} {r.LitFrames,5} {r.Changes,4} {(r.Sound ? "yes" : "no"),4} {r.Ms,6}  {r.Title}{(r.Error.Length > 0 ? "  " + r.Error : "")}");
            if (r.Verdict is "exception" or "blank") bad++;
        }
        int ok = results.Count(r => r.Verdict == "ok");
        Console.WriteLine($"games: {ok}/{results.Count} ok, {bad} blank or failed");
        // --json: the documentation site's compat data; ok, blank (never lit), static (fewer than 4 picture changes),
        // blank-end (lit, then dark at the end: the sweep's dark-end), exception
        if (json != null)
            CompatJson.Write(json, "vb", "Virtual Boy (No-Intro)", $"NesTest vbtest --part games, {frames} frames per game, scripted input",
                "NesTest vbtest --json", null,
                results.Select(r => new CompatJson.Entry(r.Name, r.Verdict == "dark-end" ? "blank-end" : r.Verdict,
                    r.Error.Length > 0 ? r.Error : $"lit {r.LitFrames}, picture changes {r.Changes}, sound {(r.Sound ? "yes" : "no")}")));
        return bad;
    }

    static GameResult RunGame(string path, string? shots, int frames)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        var sw = Stopwatch.StartNew();
        var vb = new Vb();
        int lit = 0, changes = 0;
        bool sound = false;
        uint lastHash = 0;
        var audio = new float[16384];
        try
        {
            vb.Load(ReadRom(path));
            for (int f = 0; f < frames; f++)
            {
                vb.Buttons = ScriptedInput(f);
                vb.RunFrame();
                int n = vb.ReadSamples(audio);
                for (int i = 0; i < n && !sound; i++) if (Math.Abs(audio[i]) > 0.002f) sound = true;
                if (f % 30 == 29)
                {
                    uint h = 2166136261;
                    bool any = false;
                    foreach (uint px in vb.FrameBuffer.AsSpan(0, 384 * 224)) { h = (h ^ px) * 16777619; any |= (px & 0xFFFFFF) != 0; }
                    if (any) lit++;
                    if (h != lastHash) changes++;
                    lastHash = h;
                }
            }
            if (shots != null) GbaTest.SavePng(Path.Combine(shots, Safe(name) + ".png"), vb.FrameBuffer, 384, 224);
            bool lastLit = vb.FrameBuffer.AsSpan(0, 384 * 224).IndexOfAnyExcept(0xFF000000u) >= 0;
            string verdict = lit == 0 ? "blank" : changes < 4 ? "static" : lastLit ? "ok" : "dark-end";
            return new(name, vb.Title, verdict, lit, changes, sound, sw.ElapsedMilliseconds, vb.Cpu.Fatal ? "cpu fatal exception" : "");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or IndexOutOfRangeException or ArgumentException or InvalidOperationException)
        {
            return new(name, vb.Title, "exception", lit, changes, sound, sw.ElapsedMilliseconds, ex.GetType().Name + ": " + ex.Message);
        }
    }

    static string Safe(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));

    public static int Shot(string[] a)
    {
        if (a.Length < 4) { Console.WriteLine("vbshot <rom|zip> <frames> <out.png> [--mode anaglyph|left|sbs|cross] [--idle]"); return 1; }
        var vb = new Vb();
        vb.Vsu.DiscardOutput = true;
        bool idle = false;
        for (int i = 4; i < a.Length; i++)
        {
            if (a[i] == "--idle") idle = true;
            else if (a[i] == "--mode")
                vb.DisplayMode = a[++i] switch { "left" => StereoView.LeftEye, "sbs" => StereoView.SideBySide, "cross" => StereoView.CrossEye, _ => StereoView.Anaglyph };
        }
        vb.Load(ReadRom(a[1]));
        int frames = int.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
        var sw = Stopwatch.StartNew();
        for (int f = 0; f < frames; f++)
        {
            vb.Buttons = idle ? (ushort)0 : ScriptedInput(f);
            vb.RunFrame();
        }
        Console.WriteLine($"{vb.Title}: {frames} frames in {sw.ElapsedMilliseconds} ms, pc {vb.Cpu.PC:X8}{(vb.Cpu.Fatal ? " (fatal)" : "")}{(vb.Cpu.Halted ? " (halted)" : "")}");
        GbaTest.SavePng(a[3], vb.FrameBuffer, vb.FrameWidth, Vb.FrameHeight);
        return 0;
    }
}
