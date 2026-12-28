using SnesCore;

// snestest --part nmi: when an NMI raised by enabling it during the vblank is taken, that the CPU's one NMI flag takes two
// raised together once, and when an NMI raised during a DMA is taken.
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
        return (ok ? 0 : 1) + RunNmiMerge() + RunNmiAfterDma();
    }

    /// <summary>
    /// An NMI raised during a general-purpose DMA is taken after the instruction that follows the DMA (fullsnes "4210h - RDNMI":
    /// the NMI is executed "around after the next opcode", "if a DMA transfer is in progress, then it is somewhere after the
    /// DMA"). With the NMI on and the screen off, the program starts a 64 KiB DMA to VRAM from a fixed work RAM byte outside the
    /// vblank (524288 master clocks, so the next vblank starts during it), then counts with INC $10 twice; the NMI handler at
    /// $8040 copies the count to $11 and stops. Popful Mail clears its DMA request with the instruction after a VRAM fill that
    /// outlasts a frame; taken before it, the NMI started the fill again for ever.
    /// </summary>
    static int RunNmiAfterDma()
    {
        byte[] program =
        [
            0x78, 0x18, 0xFB,       // SEI; CLC; XCE (native, 8-bit A and X)
            0x9C, 0x00, 0x42,       // STZ $4200: NMI off
            0x64, 0x10, 0x64, 0x11, // STZ $10; STZ $11
            0xA9, 0x80,             // LDA #$80
            0x8D, 0x00, 0x21,       // STA $2100: screen off
            0xA9, 0x08,             // LDA #$08
            0x8D, 0x00, 0x43,       // STA $4300: A to B, one register, fixed A-bus address
            0xA9, 0x18,             // LDA #$18
            0x8D, 0x01, 0x43,       // STA $4301: VRAM data ($2118)
            0x9C, 0x02, 0x43,       // STZ $4302
            0x9C, 0x03, 0x43,       // STZ $4303
            0x9C, 0x04, 0x43,       // STZ $4304: from 00:0000 (work RAM)
            0x9C, 0x05, 0x43,       // STZ $4305
            0x9C, 0x06, 0x43,       // STZ $4306: 0 = 64 KiB
            0x2C, 0x12, 0x42,       // wait: BIT $4212
            0x30, 0xFB,             // BMI wait: out of the vblank
            0xAD, 0x10, 0x42,       // LDA $4210: NMI flag clear
            0xA9, 0x80,             // LDA #$80
            0x8D, 0x00, 0x42,       // STA $4200: NMI on
            0xA9, 0x01,             // LDA #$01
            0x8D, 0x0B, 0x42,       // STA $420B: the DMA (longer than a frame)
            0xE6, 0x10,             // INC $10: the instruction after the DMA
            0xE6, 0x10,             // INC $10
            0x80, 0xFE,             // BRA *
        ];
        var rom = TimingRom(program);
        byte[] handler = [0xA5, 0x10, 0x85, 0x11, 0x80, 0xFE]; // LDA $10; STA $11; BRA *
        handler.CopyTo(rom, 0x40);
        rom[0x7FEA] = 0x40; rom[0x7FEB] = 0x80;
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(rom);
        for (int f = 0; f < 4; f++) s.RunFrame();
        int inc = s.PeekBus(0x10), seen = s.PeekBus(0x11);
        bool ok = inc == 1 && seen == 1; // taken straight after the DMA, the handler would see 0
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} an NMI raised during a DMA is taken after the instruction that follows it (the handler saw {seen} increment{(seen == 1 ? "" : "s")}, {inc} made)");
        return ok ? 0 : 1;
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
