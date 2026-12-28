using SnesCore;

// snestest --part irq: when a write to $4200 or VTIME raises the V-only timer IRQ (SnesTest.Irq.cs).
static partial class SnesTest
{
    /// <summary>
    /// A program that polls TIMEUP ($4211) with interrupts off. With VTIME = 32 and the V-only IRQ on, it waits for line 32's
    /// flag (so it runs just after H=2.5 of line 32), then on the same line: turns the IRQ off and on again ($10: the flag is
    /// raised again), writes the same $4200 value once more ($11: not raised, the condition was already true), sets VTIME to
    /// another line and back to 32 ($12: raised), and sets VTIME to 100 and turns the IRQ off and on ($13: not raised, not
    /// that line). $14 = 1 when it is done. RoboCop versus The Terminator acknowledges its line-31 IRQ by writing $4200 off and
    /// on about 20 dots into line 32 and needs line 32's IRQ to be there afterwards (docs/cleanroom/SNESCORE.md).
    /// </summary>
    static byte[] IrqWriteRom()
    {
        byte[] program =
        [
            0x78, 0x18, 0xFB,       // SEI; CLC; XCE (native, 8-bit A and X)
            0x9C, 0x00, 0x42,       // STZ $4200: timer off
            0x64, 0x14,             // STZ $14
            0xA9, 0x20,             // LDA #$20
            0x8D, 0x09, 0x42,       // STA $4209: VTIME = 32
            0x9C, 0x0A, 0x42,       // STZ $420A
            0x8D, 0x00, 0x42,       // STA $4200: V-only IRQ on
            0x2C, 0x11, 0x42,       // wait: BIT $4211 (reading clears the flag)
            0x10, 0xFB,             // BPL wait: line 32, just after H=2.5
            0x9C, 0x00, 0x42,       // STZ $4200: off (acknowledges)
            0xA9, 0x20,             // LDA #$20
            0x8D, 0x00, 0x42,       // STA $4200: on again on line 32
            0xAD, 0x11, 0x42,       // LDA $4211
            0x85, 0x10,             // STA $10: bit 7 expected set
            0xA9, 0x20,             // LDA #$20
            0x8D, 0x00, 0x42,       // STA $4200: the same value again
            0xAD, 0x11, 0x42,       // LDA $4211
            0x85, 0x11,             // STA $11: bit 7 expected clear
            0xA9, 0x50,             // LDA #$50
            0x8D, 0x09, 0x42,       // STA $4209: VTIME = 80
            0xAD, 0x11, 0x42,       // LDA $4211 (clears)
            0xA9, 0x20,             // LDA #$20
            0x8D, 0x09, 0x42,       // STA $4209: VTIME = 32, the current line
            0xAD, 0x11, 0x42,       // LDA $4211
            0x85, 0x12,             // STA $12: bit 7 expected set
            0xA9, 0x64,             // LDA #$64
            0x8D, 0x09, 0x42,       // STA $4209: VTIME = 100
            0x9C, 0x00, 0x42,       // STZ $4200
            0xA9, 0x20,             // LDA #$20
            0x8D, 0x00, 0x42,       // STA $4200: on again, not on line 100
            0xAD, 0x11, 0x42,       // LDA $4211
            0x85, 0x13,             // STA $13: bit 7 expected clear
            0xA9, 0x01, 0x85, 0x14, // LDA #1; STA $14
            0x80, 0xFE,             // BRA *
        ];
        return TimingRom(program);
    }

    static int RunIrqTiming()
    {
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(IrqWriteRom());
        for (int f = 0; f < 2; f++) s.RunFrame();
        int failed = 0;
        void Check(int address, bool set, string what)
        {
            int v = s.PeekBus(address);
            bool ok = s.PeekBus(0x14) == 1 && ((v & 0x80) != 0) == set;
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {what} (TIMEUP bit 7 {(v & 0x80) >> 7}, expected {(set ? 1 : 0)})");
            if (!ok) failed++;
        }
        Check(0x10, true, "turning the V-only IRQ off and on again on line VTIME after H=2.5 raises it");
        Check(0x11, false, "writing $4200 with the IRQ already on and its condition true raises nothing more");
        Check(0x12, true, "setting VTIME to the current line after H=2.5 raises the V-only IRQ");
        Check(0x13, false, "turning the V-only IRQ on on another line raises nothing");
        return failed;
    }
}
