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
    /// of the instruction that makes it. The console once caught the SPC700 up a whole instruction at a time, so the instruction
    /// crossing the moment of a CPU read had already run; before the first fix the CPU saw a MOV $F4,$80's value up to four
    /// cycles early. Now the SPC700 stops at the console's moment, partway through the instruction (Spc700.StepWithin): at
    /// each read it must stand exactly there, never past it.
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
        int reads = 0, inside = 0, early = 0, wrong = 0, notThere = 0;
        string first = "", firstNotThere = "";
        s.ApuPortLog = (reg, v, write) =>
        {
            if (write || reg != 0x40) return;
            long at = (long)clock.GetValue(s)! * 5632 / 118125; // the read's moment in SPC700 cycles (NTSC)
            if (s.Apu.Cycles != at)
            {
                notThere++;
                if (firstNotThere.Length == 0) firstNotThere = $"read at cycle {at}, the SPC700 at {s.Apu.Cycles}";
            }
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
        Check(notThere == 0, "at each read the SPC700 stands exactly at the console's moment, also inside an instruction",
            notThere == 0 ? "" : $"{notThere} not; first: {firstNotThere}");
        failed += RunPortInTiming(TimingRom(PortWriteProgram), PortPollSpcProgram, false, "", false);
        failed += RunPortInTiming(TimingRom(PortReadWriteProgram), PortPollSpcProgram, true, ", the console reading the port before each write", false);
        failed += RunPortInTiming(PortDmaRom(), PortSumSpcProgram, false, ", a DMA of 256 bytes to the port again and again", true);
        failed += RunPortClear();
        failed += RunPortState();
        return failed;
    }

    /// <summary>A save state made while the SPC700 is stopped partway through an instruction (a CPU read of the port stopped
    /// it there, and the frame ended before the SPC700 went on) keeps that instruction: loaded into a second console, both run
    /// the same afterwards.</summary>
    static int RunPortState()
    {
        var a = new Snes();
        a.Apu.DiscardOutput = true;
        a.Load(TimingRom(PortReadWriteProgram));
        PortPollSpcProgram.CopyTo(a.Apu.Ram, 0x0200);
        a.Apu.Smp.PC = 0x0200;
        int f = 0;
        while (f < 600 && !a.Apu.Smp.InInstruction) { a.RunFrame(); f++; }
        bool stopped = a.Apu.Smp.InInstruction;
        var b = new Snes();
        b.Apu.DiscardOutput = true;
        b.Load(TimingRom(PortReadWriteProgram));
        b.LoadState(a.SaveState());
        for (int k = 0; k < 30; k++) { a.RunFrame(); b.RunFrame(); }
        bool ok = stopped && a.StateHash() == b.StateHash() && a.Apu.Smp.PC == b.Apu.Smp.PC && a.Apu.Cycles == b.Apu.Cycles;
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} a save state made with an SPC700 instruction stopped partway runs the same in a second console ({(stopped ? $"stopped after frame {f}" : "never stopped at a frame's end")})");
        return ok ? 0 : 1;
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
    /// BRA): the read runs the SPC700 up to it, into the instruction crossing it; a read of $F4 in that instruction's later
    /// cycles must wait for the CPU's write a few cycles on. (Run whole, that instruction made the read before the write was
    /// known.)</summary>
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
    /// read the SPC700 made before the console had reached the write cannot see it, so none may be made early: the catch-ups at
    /// the end of each line and frame stop short of the CPU's time (Lost Vikings 2 hung on one), and the one for a CPU read of
    /// the ports (<paramref name="readFirst"/>, <see cref="PortReadWriteProgram"/>) stops exactly at it, partway through the
    /// instruction crossing it (run whole, 329 of 9390 reads were made early). A read is made early when the SPC700 had already
    /// passed its cycle when the console made the write it comes after. With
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
        var progressAt = new List<long>(); // how far the SPC700 had run when the console made each write
        var waiting = typeof(SnesApu).GetField("_portInCount", BindingFlags.NonPublic | BindingFlags.Instance)!;
        int size = ((byte[])typeof(SnesApu).GetField("_portInPort", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s.Apu)!).Length;
        int most = 0;
        s.ApuPortLog = (reg, v, write) =>
        {
            if (!write || reg != 0x40) return;
            writeAt.Add((long)clock.GetValue(s)! * 5632 / 118125);
            written.Add(v);
            progressAt.Add(s.Apu.Cycles);
            most = Math.Max(most, (int)waiting.GetValue(s.Apu)! + 1); // this write joins the ones waiting
        };
        // the SPC700's reads: MOV A,$F4 starts at $0200 and reads in its third cycle; A holds the value when BRA starts
        var readAt = new List<long>();
        var read = new List<byte>();
        long pendingAt = -1;
        s.Apu.Smp.StepHook = () =>
        {
            if (s.Apu.Smp.PC == 0x0200) pendingAt = s.Apu.Cycles + 3;
            else if (s.Apu.Smp.PC == 0x0202 && pendingAt >= 0) { readAt.Add(pendingAt); read.Add(s.Apu.Smp.A); }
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
            for (int i = 0; i < n; i++) if (queueAt[i] + SnesApu.ReadLead < s.Apu.Cycles) stale++;
        }
        s.Apu.Smp.StepHook = null;
        s.ApuPortLog = null;
        if (!readFirst) Check(stale == 0, "after each frame the port queue holds only console writes still to come", $"{stale} already due");
        int reads = 0, inside = 0, ahead = 0, wrong = 0, k = -1;
        string first = "";
        for (int r = 0; r < readAt.Count; r++)
        {
            long at = readAt[r];
            // a read takes the port at the start of its cycle: it sees the writes made before then (SnesApu.ReadPortIn)
            while (k + 1 < writeAt.Count && writeAt[k + 1] < at - SnesApu.ReadLead) k++;
            if (k < 0) continue; // before the first write
            reads++;
            if (progressAt[k] >= at) ahead++; // made before the console made the write
            if (at - SnesApu.ReadLead - writeAt[k] < 3) inside++; // the write fell inside the reading instruction
            if (read[r] == written[k]) continue;
            wrong++;
            if (first.Length == 0) first = $"read at cycle {at} saw {read[r]:X2}, the write of {written[k]:X2} was at {writeAt[k]}";
        }
        Check(reads > 1000 && inside > 100, "the SPC700's reads of port 0 fall inside the instruction crossing a console write" + with,
            $"{reads} reads, {inside} within the reading instruction");
        Check(wrong == 0, "each SPC700 read sees the console's last write by then, also inside the instruction that crosses it" + with,
            wrong == 0 ? "" : $"{wrong} wrong; first: {first}");
        if (queue)
            Check(most < size, "the writes waiting for the SPC700 never fill the queue" + with, $"at most {most} of {size}");
        Check(ahead == 0, "no SPC700 read is made before the console write it comes after is known"
            + (readFirst ? " (a CPU read of the port stops the SPC700 at its moment)" : " (the end-of-line catch-up stops short of the CPU's time)"),
            $"{ahead} of {reads} run ahead");
        return failed;
    }

    /// <summary>
    /// A clear of ports 0 and 1 by the SPC700 ($F1 bit 4) while a console write to port 0 is queued: a write made before the
    /// clear's cycle ends is cleared with the port, also one too late in the cycle before it for a read to have seen it; one
    /// made after the clear survives and is seen by a later read. And a read takes the port at the start of its cycle: a write
    /// is seen from the first cycle that starts after it (SnesApu.ReadPortIn). Kishin Douji Zenki - Tenchi Meidou clears the
    /// ports and reads port 1 eight cycles later while the CPU writes it about every 6, and waited for good with the read and
    /// the clear at the same point of their cycles.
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
            // queued at cycle now + late; the clear's access is in cycle now + 1 (an access ticks first), the reads in now + 2 on
            apu.WritePortIn(0, 0x55, now + late);
            apu.Write(0xF1, 0x10);
            byte got = 0;
            for (int k = 0; k < late + 2; k++) got = apu.Read(0xF4);
            bool ok = got == want;
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} a console write {(late == 0 ? "made in the cycle before" : late == 1 ? "made in the cycle of" : "after")} the SPC700's port clear is {(want == 0 ? "cleared" : "kept")} (port 0 reads {got:X2})");
            if (!ok) failed++;
        }
        {
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(TimingRom(PortPollProgram));
            var apu = s.Apu;
            long now = apu.Cycles;
            apu.WritePortIn(0, 0x55, now + 1); // made in the time from now + 1 to now + 2: inside cycle now + 2
            byte r1 = apu.Read(0xF4), r2 = apu.Read(0xF4), r3 = apu.Read(0xF4); // cycles now + 1, now + 2, now + 3
            bool ok = r1 == 0 && r2 == 0 && r3 == 0x55;
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} an SPC700 read takes the port at the start of its cycle: a console write is seen from the cycle after the one it is made in (reads {r1:X2} {r2:X2} {r3:X2})");
            if (!ok) failed++;
        }
        return failed;
    }
}
