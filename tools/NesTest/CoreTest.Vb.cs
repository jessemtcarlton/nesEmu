using NesCore;
using NesCore.Achievements;
using NesCore.Systems;
using VbCore;

/// <summary>
/// coretest on the Virtual Boy core, with a small program written here (no game needed): it turns the display on, fills both eyes'
/// frame buffers, then reads the game pad over and over and adds what it reads into work RAM, so the state follows the input.
/// Determinism, rewind, run-ahead, rollback netplay, movies with a power cycle, RAM search and the achievements map, through
/// <see cref="IConsoleCore"/> only; the Game Boy checks are system-neutral and are reused.
/// </summary>
static partial class CoreTest
{
    static void VirtualBoyCore()
    {
        byte[] rom = VbPadProgram();
        Func<IConsoleCore?> make = () =>
        {
            var v = new Vb { SampleRate = 48000 };
            v.Load(rom);
            return v;
        };
        var probe = make()!;
        const string sys = "Virtual Boy";
        probe.RunFrame();
        Check(probe.System == ConsoleSystem.VirtualBoy && Math.Abs(probe.FrameRate - 50.27) < 0.01 && probe.FrameWidth == 384
            && probe.FrameHeight == 224 && probe.Input.Ports.Count == 1 && probe.Input.Ports[0].Buttons.Count == 14 && probe.Input.FlagsOffset == 11,
            $"{sys}: system, {probe.FrameRate:F4} fps, {probe.FrameWidth}x{probe.FrameHeight}, {probe.Input.Ports.Count} port, 14 buttons, flags at byte 11");
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
        VbMemory(make()!, sys);
    }

    static void VbMemory(IConsoleCore core, string sys)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var wram = core.Memory.First(m => m.Name == "wram");
        wram.Poke(0x1234, 0x99);
        var rs = RamSearch.ForCore(core);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x99);
        bool found = Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0x05001234); // CPU addresses: work RAM is at 05000000h
        Check(found, $"{sys}: ram search finds a value poked into work RAM ({rs.Count} results)");
        var ach = core.FindMemory(MemoryKind.Achievements)!;
        Check(ach.Peek(0x1234) == 0x99 && ach.Size == AchievementSession.MemoryMapSize(core.System),
            $"{sys}: achievements map: work RAM at 0, game pak RAM at 10000h, {ach.Size:X} bytes");
        Check(AchievementSession.ConsoleId(core.System) == 28u, $"{sys}: RetroAchievements console id");
    }

    /// <summary>A 64 KiB Virtual Boy program (V810 encodings from the Sacred Tech Scroll): display on, both frame
    /// buffers of each eye filled with bands, then forever: start a hardware pad read, add the last one read into r12 and
    /// store r12 at the start of work RAM.</summary>
    static byte[] VbPadProgram()
    {
        var code = new List<ushort>();
        void H(int v) => code.Add((ushort)v);
        void I(int op, int r1, int r2) => H(op << 10 | r2 << 5 | (r1 & 31));
        void II(int op, int imm, int r2) => H(op << 10 | r2 << 5 | (imm & 31));
        void V(int op, int r1, int r2, int imm) { H(op << 10 | r2 << 5 | r1); H(imm & 0xFFFF); }
        void Li(int reg, uint value)
        {
            V(0x2F, 0, reg, (int)(value >> 16) + ((value & 0x8000) != 0 ? 1 : 0));
            V(0x28, reg, reg, (int)(value & 0xFFFF));
        }
        const int StH = 0x35, StW = 0x37, StB = 0x34, LdB = 0x30, Add = 0x11, AddR = 0x01, Cmp = 0x03;
        II(0x1C, 5, 0); // ldsr r0, PSW
        Li(5, 0x0005F800);
        Li(10, 64);
        V(StH, 5, 10, 0x24); V(StH, 5, 10, 0x26); V(StH, 5, 10, 0x28);
        Li(10, 0x0202);
        V(StH, 5, 10, 0x22);
        Li(6, 0); Li(9, 0x00010000); Li(7, 0x0000E000); Li(8, 0x1B1B1B1B); Li(11, 0xE4E4E4E4); // both frame buffers of each eye (the display alternates them)
        int fill = code.Count;
        V(StW, 6, 8, 0); V(StW, 9, 11, 0);
        II(Add, 4, 6); II(Add, 4, 9);
        I(Cmp, 7, 6);
        H(0x8000 | 10 << 9 | ((fill - code.Count) * 2 & 0x1FF)); // bne
        Li(5, 0x02000000); Li(14, 0x05000000); Li(10, 0x04); Li(12, 0);
        int loop = code.Count;
        V(StB, 5, 10, 0x28);  // SCR: hardware read
        V(LdB, 5, 13, 0x10);  // SDLR
        I(AddR, 13, 12);
        V(LdB, 5, 13, 0x14);  // SDHR
        I(AddR, 13, 12);
        V(StW, 14, 12, 0);
        H(0x8000 | 5 << 9 | ((loop - code.Count) * 2 & 0x1FF)); // br
        var rom = new byte[0x10000];
        for (int i = 0; i < code.Count; i++) { rom[i * 2] = (byte)code[i]; rom[i * 2 + 1] = (byte)(code[i] >> 8); }
        code.Clear();
        Li(1, 0x07000000);
        I(0x06, 1, 0); // jmp [r1]
        for (int i = 0; i < code.Count; i++) { rom[0xFFF0 + i * 2] = (byte)code[i]; rom[0xFFF0 + i * 2 + 1] = (byte)(code[i] >> 8); }
        return rom;
    }
}
