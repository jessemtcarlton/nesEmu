using SnesCore;

// snestest --part nmi: when an NMI raised by enabling it during the vblank is taken, and that the CPU's one NMI flag takes two
// raised together once.
static partial class SnesTest
{
    /// <summary>
    /// Waits for the vblank with the NMI off, enables it (STA $4200) while the vblank flag is set, then counts with INC $10 twice;
    /// the NMI handler at $8040 copies the count to $11 and stops there (it does not return). fullsnes ("4210h - RDNMI"): such an NMI is executed "around after the
    /// next opcode", so the handler sees 1.
    /// </summary>
    static byte[] NmiEnableRom()
    {
        byte[] program =
        [
            0x78, 0x18, 0xFB,       // SEI; CLC; XCE (native, 8-bit A and X)
            0x9C, 0x00, 0x42,       // STZ $4200: NMI off
            0x64, 0x10, 0x64, 0x11, // STZ $10; STZ $11
            0x2C, 0x12, 0x42,       // wait: BIT $4212 (the vblank flag is left set: $4210 is never read)
            0x10, 0xFB,             // BPL wait
            0xA9, 0x80,             // LDA #$80
            0x8D, 0x00, 0x42,       // STA $4200: NMI on, with the vblank flag set
            0xE6, 0x10,             // INC $10: the next instruction
            0xE6, 0x10,             // INC $10
            0x80, 0xFE,             // BRA *
        ];
        var rom = TimingRom(program);
        byte[] handler = [0xA5, 0x10, 0x85, 0x11, 0x80, 0xFE]; // LDA $10; STA $11; BRA *
        handler.CopyTo(rom, 0x40);
        rom[0x7FEA] = 0x40; rom[0x7FEB] = 0x80; // native NMI vector: $8040
        return rom;
    }

    static int RunNmiTiming()
    {
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(NmiEnableRom());
        for (int f = 0; f < 3; f++) s.RunFrame();
        int inc = s.PeekBus(0x10), seen = s.PeekBus(0x11);
        bool ok = inc == 1 && seen == 1; // taken at once, the handler would see 0
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} an NMI enabled during the vblank is taken after the next instruction (the handler saw {seen} increment{(seen == 1 ? "" : "s")}, {inc} made)");
        return (ok ? 0 : 1) + RunNmiMerge();
    }

    /// <summary>
    /// An NMI raised while one enabled by the instruction before still waits for the next instruction (NmiPending and
    /// NmiAfterNext both set, as a state can hold them) is taken once: fullsnes ("4210h - RDNMI") describes one internal NMI
    /// flag, "cleared when the NMI gets executed". The program counts in its main loop with the NMI off ($4200 = 0, so the
    /// vblank raises none); the handler at $8040 counts at $11 and returns.
    /// </summary>
    static int RunNmiMerge()
    {
        byte[] program =
        [
            0x78, 0x18, 0xFB,       // SEI; CLC; XCE
            0x9C, 0x00, 0x42,       // STZ $4200: NMI off
            0x64, 0x11,             // STZ $11
            0xE6, 0x10,             // loop: INC $10
            0x80, 0xFC,             // BRA loop
        ];
        var rom = TimingRom(program);
        byte[] handler = [0xE6, 0x11, 0x40]; // INC $11; RTI
        handler.CopyTo(rom, 0x40);
        rom[0x7FEA] = 0x40; rom[0x7FEB] = 0x80;
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(rom);
        for (int f = 0; f < 2; f++) s.RunFrame();
        bool raised = false;
        s.StepHook = () =>
        {
            if (raised || s.Cpu.PC < 0x8008) return; // in the main loop
            s.Cpu.NmiPending = true;
            s.Cpu.NmiAfterNext = true;
            raised = true;
        };
        s.RunFrame();
        s.StepHook = null;
        int taken = s.PeekBus(0x11);
        bool ok = raised && taken == 1;
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} an NMI raised while another waits for the next instruction is taken once (the handler ran {taken} time{(taken == 1 ? "" : "s")})");
        return ok ? 0 : 1;
    }
}
