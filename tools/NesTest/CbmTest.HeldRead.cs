using CommodoreCore;

// cbmtest: a read the VIC-II holds (RDY low on a Bad Line) clears nothing until it is made.
static partial class CbmTest
{
    /// <summary>A C64 with the screen on polls DC0Dh for CIA 1's FLAG (BIT DC0Dh / BEQ, as turbo tape loaders do) while a tape of
    /// 6,000 pulses of 37 to 41 TAP units (296-328 cycles) plays: every edge is counted. The loop is run with 0 to 3 NOPs after
    /// the BIT (9 to 15 cycles a turn), so its reads of DC0Dh fall at every point of a Bad Line's start (a 9-cycle loop alone keeps
    /// one phase: a line of 63 cycles is 7 of its turns). The held cycles of a read in the three cycles after BA falls, with AEC
    /// still high, used to clear the ICR, and an edge that fell just before one was lost (Silent Service's block checksum failed).</summary>
    static void HeldReads()
    {
        for (int nops = 0; nops <= 3; nops++)
        {
            var m = (C64)Empty(CbmKind.C64);
            Frames(m, 200);
            const int pulses = 6000;
            var tap = new byte[20 + pulses];
            "C64-TAPE-RAW"u8.CopyTo(tap);
            tap[12] = 1;
            tap[16] = pulses & 0xFF; tap[17] = pulses >> 8;
            for (int i = 0; i < pulses; i++) tap[20 + i] = (byte)(37 + i % 5);
            // SEI; mask CIA 1's interrupts (LDA #7Fh, STA DC0Dh; LDA DC0Dh); clear the count (FBh-FCh); motor on (port bit 5 low:
            // LDA #07h, STA 01h); loop: LDA #10h, BIT DC0Dh, NOP x n, BEQ loop; INC FBh; BNE loop; INC FCh; JMP loop
            var code = new List<byte> { 0x78, 0xA9, 0x7F, 0x8D, 0x0D, 0xDC, 0xAD, 0x0D, 0xDC, 0xA9, 0x00, 0x85, 0xFB, 0x85, 0xFC, 0xA9, 0x07, 0x85, 0x01 };
            int loop = 0xC000 + code.Count;
            code.AddRange([0xA9, 0x10, 0x2C, 0x0D, 0xDC]);
            for (int n = 0; n < nops; n++) code.Add(0xEA);
            code.Add(0xF0); code.Add((byte)(loop - (0xC000 + code.Count + 1)));
            code.AddRange([0xE6, 0xFB, 0xD0]); code.Add((byte)(loop - (0xC000 + code.Count + 1)));
            code.AddRange([0xE6, 0xFC, 0x4C, (byte)loop, (byte)(loop >> 8)]);
            code.CopyTo(m.Ram, 0xC000);
            m.Tape.Insert(new TapImage(tap));
            m.Cpu.PC = 0xC000;
            int f = 0;
            while (m.Tape.Position < pulses && f++ < 200) Frames(m, 1);
            Frames(m, 1);
            int counted = m.Ram[0xFB] | m.Ram[0xFC] << 8;
            bool screenOn = (m.Vic.Peek(0x11) & 0x10) != 0;
            Check(screenOn && m.Tape.Position == pulses && counted == pulses,
                $"C64: a loop of {9 + 2 * nops} cycles polling DC0Dh with the screen on sees every FLAG edge of the tape ({counted} of {m.Tape.Position} edges, {f} frames)");
        }
    }
}
