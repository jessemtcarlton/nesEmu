using System.Reflection;
using SnesCore;

// snestest --part ports: when the console's CPU sees the SPC700's writes to the communication ports, and the SPC700 the CPU's.
static partial class SnesTest
{
    /// <summary>The console's side: read port 0 ($2140) for ever (LDA $2140; BRA).</summary>
    static readonly byte[] PortPollProgram =
    [
        0x78, 0x18, 0xFB,       // SEI; CLC; XCE
        0xAD, 0x40, 0x21,       // poll: LDA $2140
        0x80, 0xFB,             // BRA poll
    ];

    /// <summary>The SPC700's side, at $0200: INC $80 (4 cycles); MOV $F4,$80 (5 cycles, the write in the last); BRA (4 cycles).</summary>
    static readonly byte[] PortCountProgram = [0xAB, 0x80, 0xFA, 0x80, 0xF4, 0x2F, 0xF9];

    /// <summary>
    /// A write by the SPC700 to port 0 is seen by the console from the SPC700 cycle the write takes place in, not from the start
    /// of the instruction that makes it. The console catches the SPC700 up a whole instruction at a time, so the instruction that
    /// crosses the moment of a CPU read has already run; before the fix the CPU saw a MOV $F4,$80's value up to four cycles early.
    /// Parlor! Mini 6 and Sankyo Fever! Fever! read ports 2 and 3 right after acknowledging a transfer through port 0; seeing the
    /// acknowledgement early let the console overwrite them first, and the sound program ran off into its data.
    /// </summary>
    static int RunPortTiming()
    {
        int failed = 0;
        void Check(bool ok, string what, string detail)
        {
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " (" + detail + ")" : "")}");
            if (!ok) failed++;
        }
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(TimingRom(PortPollProgram));
        PortCountProgram.CopyTo(s.Apu.Ram, 0x0200);
        s.Apu.Ram[0x80] = 0;
        s.Apu.Smp.PC = 0x0200;
        var clock = typeof(Snes).GetField("_clock", BindingFlags.NonPublic | BindingFlags.Instance)!;
        // the SPC700's writes: the cycle of each (MOV $F4,$80 starts at $0202; its write is its fifth cycle) and the value written
        var writeAt = new List<long>();
        var written = new List<byte>();
        s.Apu.Smp.StepHook = () =>
        {
            if (s.Apu.Smp.PC != 0x0202) return;
            writeAt.Add(s.Apu.Cycles + 5);
            written.Add(s.Apu.Ram[0x80]);
        };
        int reads = 0, inside = 0, early = 0, wrong = 0;
        string first = "";
        s.ApuPortLog = (reg, v, write) =>
        {
            if (write || reg != 0x40) return;
            long at = (long)clock.GetValue(s)! * 5632 / 118125; // the read's moment in SPC700 cycles (NTSC)
            int k = writeAt.Count - 1;
            while (k >= 0 && writeAt[k] > at) k--;
            if (k < 0) return; // before the first write
            reads++;
            bool pending = k + 1 < writeAt.Count && writeAt[k + 1] - 5 <= at; // the read falls inside the next MOV, before its write
            if (pending) inside++;
            if (v == written[k]) return;
            wrong++;
            if (pending && k + 1 < written.Count && v == written[k + 1]) early++;
            if (first.Length == 0) first = $"read at cycle {at} saw {v:X2}, the write of {written[k]:X2} was at {writeAt[k]}";
        };
        for (int f = 0; f < 4; f++) s.RunFrame();
        s.Apu.Smp.StepHook = null;
        s.ApuPortLog = null;
        Check(reads > 1000 && inside > 100, "the console's reads of port 0 fall inside the SPC700's writing instruction",
            $"{reads} reads, {inside} inside");
        Check(wrong == 0, "each read sees the last value written by then, never the one an instruction still being made writes",
            wrong == 0 ? "" : $"{wrong} wrong, {early} of them the next value early; first: {first}");
        failed += RunPortInTiming();
        return failed;
    }

    /// <summary>The console's side: count on port 0 for ever, a write every 15 SPC700 cycles or so (INC A; STA $2140; 16 NOP;
    /// BRA), so that the SPC700's reads fall at every place in its instructions.</summary>
    static readonly byte[] PortWriteProgram =
    [
        0x78, 0x18, 0xFB,       // SEI; CLC; XCE
        0x1A,                   // count: INC A
        0x8D, 0x40, 0x21,       // STA $2140
        0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA,
        0x80, 0xEA,             // BRA count
    ];

    /// <summary>The SPC700's side, at $0200: MOV A,$F4 (3 cycles, the read in the last); BRA (4 cycles).</summary>
    static readonly byte[] PortPollSpcProgram = [0xE4, 0xF4, 0x2F, 0xFC];

    /// <summary>
    /// The other way: a write by the console to port 0 is seen by the SPC700 from the moment it is made, also by the instruction
    /// that crosses that moment. Before the fix the SPC700 was run up to the write first, so that instruction read the old value
    /// even in its cycles after the write. Dream Basketball - Dunk &amp; Hoop checks for the next upload index twice, about 20
    /// cycles after acknowledging the last byte of a page, and took the late index as the end of the block. A read by an
    /// instruction the SPC700 began before the console had reached the write cannot see it; the catch-ups at the end of each
    /// line and frame stop short of the CPU's time so that none does (Lost Vikings 2 hung on one).
    /// </summary>
    static int RunPortInTiming()
    {
        int failed = 0;
        void Check(bool ok, string what, string detail)
        {
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " (" + detail + ")" : "")}");
            if (!ok) failed++;
        }
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(TimingRom(PortWriteProgram));
        PortPollSpcProgram.CopyTo(s.Apu.Ram, 0x0200);
        s.Apu.Smp.PC = 0x0200;
        var clock = typeof(Snes).GetField("_clock", BindingFlags.NonPublic | BindingFlags.Instance)!;
        // the console's writes (logged as each is made, before the sound module is run up to it): the moment of each in SPC700
        // cycles (NTSC) and the value
        var writeAt = new List<long>();
        var written = new List<byte>();
        s.ApuPortLog = (reg, v, write) =>
        {
            if (!write || reg != 0x40) return;
            writeAt.Add((long)clock.GetValue(s)! * 5632 / 118125);
            written.Add(v);
        };
        // the SPC700's reads: MOV A,$F4 starts at $0200 and reads in its third cycle; A holds the value when BRA starts. Each
        // with the number of console writes made when the SPC700 began the instruction (the sound module is also caught up at
        // the end of each line, which can fall in the same cycle as a write but before it).
        var readAt = new List<long>();
        var begunAt = new List<int>();
        var read = new List<byte>();
        long pendingAt = -1;
        int pendingBegun = 0;
        s.Apu.Smp.StepHook = () =>
        {
            if (s.Apu.Smp.PC == 0x0200) { pendingAt = s.Apu.Cycles + 3; pendingBegun = writeAt.Count; }
            else if (s.Apu.Smp.PC == 0x0202 && pendingAt >= 0) { readAt.Add(pendingAt); begunAt.Add(pendingBegun); read.Add(s.Apu.Smp.A); }
        };
        for (int f = 0; f < 4; f++) s.RunFrame();
        s.Apu.Smp.StepHook = null;
        s.ApuPortLog = null;
        int reads = 0, inside = 0, unchecked_ = 0, wrong = 0, k = -1;
        string first = "";
        for (int r = 0; r < readAt.Count; r++)
        {
            long at = readAt[r];
            while (k + 1 < writeAt.Count && writeAt[k + 1] < at) k++; // a write in the read's cycle comes after it (SnesApu.ReadPortIn)
            if (k < 0) continue; // before the first write
            if (begunAt[r] <= k) { unchecked_++; continue; } // begun before the console made the write
            reads++;
            if (at - writeAt[k] < 3) inside++; // the write fell inside the reading instruction
            if (read[r] == written[k]) continue;
            wrong++;
            if (first.Length == 0) first = $"read at cycle {at} saw {read[r]:X2}, the write of {written[k]:X2} was at {writeAt[k]}";
        }
        Check(reads > 1000 && inside > 100, "the SPC700's reads of port 0 fall inside the instruction crossing a console write",
            $"{reads} reads, {inside} within the reading instruction, {unchecked_} not checked");
        Check(wrong == 0, "each SPC700 read sees the console's last write by then, also inside the instruction that crosses it",
            wrong == 0 ? "" : $"{wrong} wrong; first: {first}");
        Check(unchecked_ == 0, "no SPC700 read is run ahead of a console write (the end-of-line catch-up stops short of the CPU's time)",
            unchecked_ == 0 ? "" : $"{unchecked_} reads run before the write they fall after was known");
        return failed;
    }
}
