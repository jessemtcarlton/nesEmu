using NesCore.Inspect.Cpu;
using NesCore.Systems;

static partial class CpuDebugTest
{
    /// <summary>The 68000's loop in the Jaguar test cartridge (after it has put the RISC programs in place and started them).</summary>
    static int _jaguarLoop;

    /// <summary>A Jaguar cartridge (no signature: the built-in boot starts it at 802000h). The 68000 writes the same small program
    /// into the GPU's and the DSP's local RAMs (MOVEI table,R1 / loop: LOAD (R1),R2 / ADDQ #1,R3 / JR loop / STORE R3,(R1)
    /// in the slot, at F03000h and F1B000h), sets G_PC / D_PC and GO, then loops: move.b $803000,d0 / addq.w #1,d1 /
    /// move.w d1,$1F0000 / bra.s loop.</summary>
    internal static byte[] JaguarRom()
    {
        var rom = new byte[0x8000];
        rom.AsSpan(0, 0x2000).Fill(0xFF);
        rom[0x404] = 0x00; rom[0x405] = 0x80; rom[0x406] = 0x20; rom[0x407] = 0x00; // the entry, 802000h
        int at = 0x2000;
        void W(ushort w) { rom[at++] = (byte)(w >> 8); rom[at++] = (byte)w; }
        void Risc(uint ram, uint regs)
        {
            ushort[] code = [0x9801, (ushort)(ram + 0x100), (ushort)(ram >> 16), 0xA422, 0x0823, 0xD7A0, 0xBC23];
            for (int i = 0; i < code.Length; i++)
            {
                W(0x33FC); W(code[i]); W((ushort)((ram + (uint)i * 2) >> 16)); W((ushort)(ram + (uint)i * 2)); // move.w #w,(addr).l
            }
            W(0x23FC); W((ushort)(ram >> 16)); W((ushort)ram); W((ushort)((regs + 0x10) >> 16)); W((ushort)(regs + 0x10)); // move.l #ram,PC
            W(0x23FC); W(0); W(1); W((ushort)((regs + 0x14) >> 16)); W((ushort)(regs + 0x14)); // move.l #1,CTRL
        }
        Risc(0xF03000, 0xF02100);
        Risc(0xF1B000, 0xF1A100);
        _jaguarLoop = at;
        W(0x1039); W(0x0080); W(0x3000); // move.b $803000,d0
        W(0x5241); // addq.w #1,d1
        W(0x33C1); W(0x001F); W(0x0000); // move.w d1,$1F0000.l
        W(0x60F0); // bra.s loop
        rom[0x3000] = 0x5A; // the table
        return rom;
    }

    static void MoreJaguar()
    {
        var rom = JaguarRom();
        var entry = CoreTest.AtariEntry(AtariCore.JaguarPlatform.Id);
        (IConsoleCore, ICpuDebugger, Action) Make()
        {
            var c = new PluginConsoleCore(entry) { SampleRate = 48000 };
            c.Load(rom, "debugtest.j64", PluginSettings.Defaults(entry), null, 48000);
            return (c, CpuDebugOwner.DebuggerOf(c)!, () => c.RunFrame());
        }
        var (_, dbg, frame) = Make();
        var names = dbg.DebugCpus.Select(c => c.Name).ToArray();
        Check(names is ["68000", "GPU", "DSP"], $"Jaguar: the debugger lists the 68000, the GPU and the DSP ({string.Join(", ", names)})");
        long loop = 0x800000 + _jaguarLoop;
        Extras(new Probe("Jaguar", 0, loop, loop + 9, "D1 == 9", c => c.GetRegister(1) == 9, _jaguarLoop, 0x3000, 0x3800), dbg, frame);
        (_, dbg, frame) = Make();
        Extras(new Probe("Jaguar", 1, 0xF03006, 0xF0300D, "R3 == 9", c => c.GetRegister(3) == 9), dbg, frame);
        (_, dbg, frame) = Make();
        Extras(new Probe("Jaguar", 2, 0xF1B006, 0xF1B00D, "R3 == 9", c => c.GetRegister(3) == 9), dbg, frame);
        AccessSteps(new AccessProbe("Jaguar", 0, loop, 0x803000, loop + 6, _ => (0x1F0000, 0x1F0001), loop + 14, loop + 6), Make);
        AccessSteps(new AccessProbe("Jaguar", 1, 0xF03006, 0xF03100, 0xF03008, _ => (0xF03100, 0xF03103), 0xF03006, 0xF0300A), Make);
        AccessSteps(new AccessProbe("Jaguar", 2, 0xF1B006, 0xF1B100, 0xF1B008, _ => (0xF1B100, 0xF1B103), 0xF1B006, 0xF1B00A), Make);
        IdleTwin("Jaguar (68000)", Make, 0, 0xDFFFFE, 0x000000, 0x1FFFFF, "PC == $1", 10);
        // the RISCs run their loop without a pause (millions of instructions a frame, each seen by the hook): a few frames
        IdleTwin("Jaguar (GPU)", Make, 1, 0xF03FFE, 0xF03000, 0xF03FFF, "PC == $1", 3);
        IdleTwin("Jaguar (DSP)", Make, 2, 0xF1CFFE, 0xF1B000, 0xF1CFFF, "PC == $1", 3);
    }
}
