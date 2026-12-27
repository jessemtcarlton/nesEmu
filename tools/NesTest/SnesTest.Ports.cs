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
        failed += RunPortInTiming(TimingRom(PortWriteProgram), PortPollSpcProgram, false, "", false);
        failed += RunPortInTiming(TimingRom(PortReadWriteProgram), PortPollSpcProgram, true, ", the console reading the port before each write", false);
        failed += RunPortInTiming(PortDmaRom(), PortSumSpcProgram, false, ", a DMA of 256 bytes to the port again and again", true);
        failed += RunPortClear();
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

    /// <summary>As <see cref="PortWriteProgram"/>, with a read of port 0 before each write (INC A; LDX $2140; STA $2140; 16 NOP;
    /// BRA): the read runs the SPC700 through the instruction crossing it, so a read of $F4 in that instruction's later cycles
    /// is made before the CPU's write a few cycles on is known.</summary>
    static readonly byte[] PortReadWriteProgram =
    [
        0x78, 0x18, 0xFB,       // SEI; CLC; XCE
        0x1A,                   // count: INC A
        0xAE, 0x40, 0x21,       // LDX $2140
        0x8D, 0x40, 0x21,       // STA $2140
        0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA,
        0x80, 0xE7,             // BRA count
    ];

    /// <summary>A console that writes port 0 as fast as anything can: a general-purpose DMA of 256 bytes (0, 1, ... 255) from
    /// $00:9000 to $2140, one byte every 8 master clocks (about 2.6 an SPC700 cycle), started again and again.</summary>
    static byte[] PortDmaRom()
    {
        byte[] program =
        [
            0x78, 0x18, 0xFB,                   // SEI; CLC; XCE
            0xA9, 0x00, 0x8D, 0x00, 0x43,       // DMAP0 = 0: A bus to B bus, one register, increment
            0xA9, 0x40, 0x8D, 0x01, 0x43,       // BBAD0 = $40: $2140
            0xA9, 0x00, 0x8D, 0x02, 0x43,       // again: A1T0 = $00:9000
            0xA9, 0x90, 0x8D, 0x03, 0x43,
            0xA9, 0x00, 0x8D, 0x04, 0x43,
            0xA9, 0x00, 0x8D, 0x05, 0x43,       // DAS0 = $0100: 256 bytes
            0xA9, 0x01, 0x8D, 0x06, 0x43,
            0xA9, 0x01, 0x8D, 0x0B, 0x42,       // MDMAEN: channel 0
            0x80, 0xE0,                         // BRA again
        ];
        var rom = TimingRom(program);
        for (int i = 0; i < 256; i++) rom[0x1000 + i] = (byte)i;
        return rom;
    }

    /// <summary>The SPC700's side, at $0200: MOV A,$F4 (3 cycles, the read in the last); CLRC; ADC A,$10; MOV $10,A; BRA: the
    /// sum of what it reads.</summary>
    static readonly byte[] PortSumSpcProgram = [0xE4, 0xF4, 0x60, 0x84, 0x10, 0xC4, 0x10, 0x2F, 0xF7];

    /// <summary>The SPC700's side, at $0200: MOV A,$F4 (3 cycles, the read in the last); BRA (4 cycles).</summary>
    static readonly byte[] PortPollSpcProgram = [0xE4, 0xF4, 0x2F, 0xFC];

    /// <summary>
    /// The other way: a write by the console to port 0 is seen by the SPC700 from the moment it is made, also by the instruction
    /// that crosses that moment. Before the fix the SPC700 was run up to the write first, so that instruction read the old value
    /// even in its cycles after the write. Dream Basketball - Dunk &amp; Hoop checks for the next upload index twice, about 20
    /// cycles after acknowledging the last byte of a page, and took the late index as the end of the block. A read by an
    /// instruction the SPC700 began before the console had reached the write cannot see it; the catch-ups at the end of each
    /// line and frame stop short of the CPU's time so that none does (Lost Vikings 2 hung on one). With
    /// <paramref name="readFirst"/> (<see cref="PortReadWriteProgram"/>) the reads run ahead by a CPU read of the port are
    /// counted and printed, not failed: that run-ahead is a known issue (docs/cleanroom/SNESCORE.md "Timing constants"). With
    /// <paramref name="queue"/> (<see cref="PortDmaRom"/>) the most writes ever waiting for the SPC700 must stay below the queue's
    /// size: a full queue makes its oldest write visible early.
    /// </summary>
    static int RunPortInTiming(byte[] rom, byte[] spc, bool readFirst, string with, bool queue)
    {
        int failed = 0;
        void Check(bool ok, string what, string detail)
        {
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " (" + detail + ")" : "")}");
            if (!ok) failed++;
        }
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(rom);
        spc.CopyTo(s.Apu.Ram, 0x0200);
        s.Apu.Smp.PC = 0x0200;
        var clock = typeof(Snes).GetField("_clock", BindingFlags.NonPublic | BindingFlags.Instance)!;
        // the console's writes (logged as each is made, before the sound module is run up to it): the moment of each in SPC700
        // cycles (NTSC) and the value
        var writeAt = new List<long>();
        var written = new List<byte>();
        var waiting = typeof(SnesApu).GetField("_portInCount", BindingFlags.NonPublic | BindingFlags.Instance)!;
        int size = ((byte[])typeof(SnesApu).GetField("_portInPort", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s.Apu)!).Length;
        int most = 0;
        s.ApuPortLog = (reg, v, write) =>
        {
            if (!write || reg != 0x40) return;
            writeAt.Add((long)clock.GetValue(s)! * 5632 / 118125);
            written.Add(v);
            most = Math.Max(most, (int)waiting.GetValue(s.Apu)! + 1); // this write joins the ones waiting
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
        // after every frame (its last run of the sound module), the queue holds only writes still to come: PortIn is what the
        // SPC700 sees now
        var queueAt = (long[])typeof(SnesApu).GetField("_portInAt", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s.Apu)!;
        var queueCount = typeof(SnesApu).GetField("_portInCount", BindingFlags.NonPublic | BindingFlags.Instance)!;
        int stale = 0;
        for (int f = 0; f < 4; f++)
        {
            s.RunFrame();
            int n = (int)queueCount.GetValue(s.Apu)!;
            for (int i = 0; i < n; i++) if (queueAt[i] < s.Apu.Cycles) stale++;
        }
        s.Apu.Smp.StepHook = null;
        s.ApuPortLog = null;
        if (!readFirst) Check(stale == 0, "after each frame the port queue holds only console writes still to come", $"{stale} already due");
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
        Check(reads > 1000 && inside > 100, "the SPC700's reads of port 0 fall inside the instruction crossing a console write" + with,
            $"{reads} reads, {inside} within the reading instruction, {unchecked_} not checked");
        Check(wrong == 0, "each SPC700 read sees the console's last write by then, also inside the instruction that crosses it" + with,
            wrong == 0 ? "" : $"{wrong} wrong; first: {first}");
        if (queue)
            Check(most < size, "the writes waiting for the SPC700 never fill the queue" + with, $"at most {most} of {size}");
        if (readFirst)
            Console.WriteLine($"  INFO  SPC700 reads run ahead of a console write by the console's read of the port before it (a known issue): {unchecked_} of {reads + unchecked_}");
        else
            Check(unchecked_ == 0, "no SPC700 read is run ahead of a console write (the end-of-line catch-up stops short of the CPU's time)",
                unchecked_ == 0 ? "" : $"{unchecked_} reads run before the write they fall after was known");
        return failed;
    }

    /// <summary>
    /// A clear of ports 0 and 1 by the SPC700 ($F1 bit 4) while a console write to port 0 is queued: a write due before the
    /// clear's cycle is cleared with the port, one in the clear's cycle or later (a write in an access's cycle comes after it,
    /// SnesApu.ReadPortIn) survives and is seen by the next read.
    /// </summary>
    static int RunPortClear()
    {
        int failed = 0;
        foreach (var (late, want) in new[] { (0, (byte)0x00), (1, (byte)0x55), (3, (byte)0x55) })
        {
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(TimingRom(PortPollProgram));
            var apu = s.Apu;
            long now = apu.Cycles;
            // queued at cycle now + late; the clear's access is in cycle now + 1 (an access ticks first), the read in now + 2 or later
            apu.WritePortIn(0, 0x55, now + late);
            apu.Write(0xF1, 0x10);
            byte got = 0;
            for (int k = 0; k < late + 1; k++) got = apu.Read(0xF4);
            bool ok = got == want;
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} a console write {(late == 0 ? "due before" : late == 1 ? "in the cycle of" : "after")} the SPC700's port clear is {(want == 0 ? "cleared" : "kept")} (port 0 reads {got:X2})");
            if (!ok) failed++;
        }
        return failed;
    }
}
