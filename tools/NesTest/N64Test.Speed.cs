using System.Buffers.Binary;
using N64Core;
using NesCore.Systems;

// n64test's checks on the speed work: the vector unit's SIMD path against the lane-by-lane reference, the RDP worker's
// page fences (the emulation thread waits only where the worker's work can be seen), and the same pictures with the worker
// on and off.
static partial class N64Test
{
    // ------------------------------------------------------------------ the vector unit: SIMD = scalar, bit for bit

    // the operations the SIMD path runs (Rsp.Simd.cs)
    static readonly int[] SimdOps = [0x00, 0x01, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0C, 0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x13, 0x14, 0x15,
        0x1D, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x2B, 0x2C, 0x2D];

    static ushort RandomLane(Random rng) => rng.Next(4) switch
    {
        0 => (ushort)rng.Next(0x10000),
        1 => (ushort)(rng.Next(9) switch { 0 => 0, 1 => 1, 2 => 0xFFFF, 3 => 0x7FFF, 4 => 0x8000, 5 => 0x7FFE, 6 => 0x8001, 7 => 0xFFFE, _ => 2 }),
        2 => (ushort)(rng.Next(64) - 32),
        _ => (ushort)(rng.Next(2) == 0 ? rng.Next(0x7F00, 0x8100) : rng.Next(0x10000) & 0xFF00),
    };

    static void SimdChecks()
    {
        if (!Rsp.SimdSupported) { Console.WriteLine("SKIP  RSP SIMD: the host has no SSSE3 (the scalar path runs)"); return; }
        var rng = new Random(64);
        var a = new N64();
        var b = new N64();
        a.PowerOn();
        b.PowerOn();
        var simd = a.Rsp;
        var scalar = b.Rsp;
        simd.UseSimd = true;
        scalar.UseSimd = false;
        var bad = new Dictionary<int, string>();
        var count = new int[64];
        for (int round = 0; round < 6000; round++)
        {
            for (int i = 0; i < simd.V.Length; i++) simd.V[i] = scalar.V[i] = RandomLane(rng);
            for (int i = 0; i < 8; i++)
            {
                simd.AccHi[i] = scalar.AccHi[i] = RandomLane(rng);
                simd.AccMid[i] = scalar.AccMid[i] = RandomLane(rng);
                simd.AccLo[i] = scalar.AccLo[i] = RandomLane(rng);
            }
            simd.Vco = scalar.Vco = (ushort)rng.Next(0x10000);
            simd.Vcc = scalar.Vcc = (ushort)rng.Next(0x10000);
            simd.Vce = scalar.Vce = (byte)rng.Next(256);
            // a chain of operations on the same registers, so accumulators and flags carry from one to the next
            for (int k = 0; k < 24; k++)
            {
                int fn = SimdOps[rng.Next(SimdOps.Length)];
                int e = fn == 0x1D ? 8 + rng.Next(4) : rng.Next(16);
                uint instr = (uint)(0x12 << 26 | 1 << 25 | e << 21 | rng.Next(8) << 16 | rng.Next(8) << 11 | rng.Next(8) << 6 | fn);
                simd.RunVectorOp(instr);
                scalar.RunVectorOp(instr);
                count[fn]++;
                if (bad.ContainsKey(fn)) continue;
                string? diff = null;
                for (int i = 0; i < simd.V.Length && diff == null; i++)
                    if (simd.V[i] != scalar.V[i]) diff = $"v{i >> 3}[{i & 7}] {simd.V[i]:X4} / {scalar.V[i]:X4}";
                for (int i = 0; i < 8 && diff == null; i++)
                    if (simd.Acc(i) != scalar.Acc(i)) diff = $"acc[{i}] {simd.Acc(i):X12} / {scalar.Acc(i):X12}";
                if (diff == null && (simd.Vco != scalar.Vco || simd.Vcc != scalar.Vcc || simd.Vce != scalar.Vce))
                    diff = $"flags {simd.Vco:X4} {simd.Vcc:X4} {simd.Vce:X2} / {scalar.Vco:X4} {scalar.Vcc:X4} {scalar.Vce:X2}";
                if (diff != null)
                {
                    bad[fn] = $"op {fn:X2} e {e}: {diff}";
                    // resynchronise so one wrong operation does not hide the others
                    Array.Copy(scalar.V, simd.V, simd.V.Length);
                    Array.Copy(scalar.AccHi, simd.AccHi, 8); Array.Copy(scalar.AccMid, simd.AccMid, 8); Array.Copy(scalar.AccLo, simd.AccLo, 8);
                    simd.Vco = scalar.Vco; simd.Vcc = scalar.Vcc; simd.Vce = scalar.Vce;
                }
            }
        }
        int ops = count.Sum();
        Check(bad.Count == 0, $"RSP SIMD: {ops} random operations ({SimdOps.Length} kinds, every element field) give the scalar path's registers, "
            + $"accumulators and flags bit for bit{(bad.Count == 0 ? "" : ": " + string.Join("; ", bad.Values))}");
        Check(SimdOps.All(f => count[f] > 1000), "RSP SIMD: every operation kind ran more than 1000 times");
    }

    // ------------------------------------------------------------------ the RDP worker's page fences

    /// <summary>A threaded RDP whose worker starts each batch late, so a missing fence shows as a wrong pixel.</summary>
    static N64 LateRdpMachine()
    {
        var m = new N64();
        m.Rdp.Threaded = true;
        m.Rdp.WorkerDelayMs = 40;
        m.PowerOn();
        return m;
    }

    static void Send(N64 m, ulong[] commands)
    {
        for (int i = 0; i < commands.Length; i++) BinaryPrimitives.WriteUInt64BigEndian(m.Rdram.AsSpan((int)Cbuf + i * 8), commands[i]);
        m.Write32(0x04100000, Cbuf, ~0u);
        m.Write32(0x04100004, Cbuf + (uint)commands.Length * 8, ~0u);
    }

    static void FenceChecks()
    {
        // a texture load, then the CPU (through the bus) overwrites the texture at once: the RDP must still load the old texels
        var m = LateRdpMachine();
        for (int t = 0; t < 4; t++)
            for (int s = 0; s < 4; s++) BinaryPrimitives.WriteUInt16BigEndian(m.Rdram.AsSpan((int)Tex + (t * 4 + s) * 2), (ushort)(0x1000 + 0x10 * t + s));
        ulong setTexImage = 0x3DUL << 56 | 2UL << 51 | 3UL << 32 | Tex;
        ulong setTile = 0x35UL << 56 | 2UL << 51 | 1UL << 41;
        ulong loadTile = 0x34UL << 56 | (3UL * 4) << 12 | 3UL * 4;
        ulong texRect0 = 0x24UL << 56 | (13UL * 4) << 44 | (23UL * 4) << 32 | (10UL * 4) << 12 | 20UL * 4;
        ulong texRect1 = (4UL << 10) << 16 | 1UL << 10;
        Send(m, [ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(2), setTexImage, setTile, loadTile, 0x26UL << 56, texRect0, texRect1, FullSync]);
        m.Write32(Tex, 0xDEADBEEF, ~0u);
        uint seen = m.Read32(Image + (20 * 64 + 10) * 2); // pixels (10,20) and (11,20)
        m.Rdp.WaitIdle();
        Check(seen == 0x10001001 && Px(m, 10, 20) == 0x1000 && Px(m, 11, 20) == 0x1001,
            $"RDP fence: a bus write to a texture waits for the load in flight, a bus read of the framebuffer for the draw (read {seen:X8}, "
            + $"pixels {Px(m, 10, 20):X4} {Px(m, 11, 20):X4}, {m.Rdp.FenceWaits} waits)");

        // the same through the CPU's own load and store paths: sw to the texture, lw from the framebuffer (KSEG0)
        m = LateRdpMachine();
        for (int t = 0; t < 4; t++)
            for (int s = 0; s < 4; s++) BinaryPrimitives.WriteUInt16BigEndian(m.Rdram.AsSpan((int)Tex + (t * 4 + s) * 2), (ushort)(0x2000 + 0x10 * t + s));
        Put(m, 0x1000, [Lui(T0, 0x8018), Sw(0, 0, T0), Lui(T1, 0x8010), Lw(T2, (20 * 64 + 10) * 2, T1), Loop, Nop]);
        Put(m, 0x180, [Loop, Nop]);
        m.Cpu.Status = 0x34000000;
        m.Cpu.Jump(0x80001000);
        Send(m, [ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(2), setTexImage, setTile, loadTile, 0x26UL << 56, texRect0, texRect1, FullSync]);
        RunTo(m, End(4));
        uint t2 = (uint)m.Cpu.R[T2];
        m.Rdp.WaitIdle();
        Check(t2 == 0x20002001 && Px(m, 10, 20) == 0x2000, $"RDP fence: the CPU's store waits for the texture load, its load for the draw (t2 {t2:X8}, pixel {Px(m, 10, 20):X4})");

        // a page the worker does not touch is not waited for: the CPU reads and writes elsewhere while a draw is in flight
        m = LateRdpMachine();
        Send(m, [ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(3), 0x37UL << 56 | 0xF801_F801UL, 0x36UL << 56 | (63UL * 4) << 44 | (63UL * 4) << 32, FullSync]);
        long before = m.Rdp.FenceWaits;
        m.Write32(0x300000, 0x12345678, ~0u);
        uint other = m.Read32(0x300000);
        long waitsElsewhere = m.Rdp.FenceWaits - before;
        uint filled = m.Read32(Image);
        Check(other == 0x12345678 && waitsElsewhere == 0 && filled == 0xF801F801,
            $"RDP fence: other pages need no wait, the framebuffer's does ({waitsElsewhere} waits elsewhere, framebuffer {filled:X8})");

        // a draw marks only the bytes of its own rows: rows 0-1 of the framebuffer are in flight, row 16 on the same page is not
        m = LateRdpMachine();
        m.Rdram.AsSpan((int)Image + 16 * 128, 4).Fill(0x5A);
        Send(m, [ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(3), 0x37UL << 56 | 0xF801_F801UL, 0x36UL << 56 | (63UL * 4) << 44 | (1UL * 4) << 32, FullSync]);
        before = m.Rdp.FenceWaits;
        uint row16 = m.Read32(Image + 16 * 128);
        long waitsRow16 = m.Rdp.FenceWaits - before;
        filled = m.Read32(Image + 128);
        Check(row16 == 0x5A5A5A5A && waitsRow16 == 0 && filled == 0xF801F801,
            $"RDP fence: a read of the framebuffer's page outside the rows in flight needs no wait, one inside them does ({waitsRow16} waits for row 16, "
            + $"row 1 {filled:X8})");

        // a rectangle with the primitive depth (no Z of its own) that updates Z marks its Z rows: the CPU's read of the Z buffer waits
        m = LateRdpMachine();
        const uint zbuf = 0x140000;
        m.Rdram.AsSpan((int)zbuf, 64).Fill(0xFF);
        ulong zModes = 1UL << 2 /* z source prim */ | 1UL << 5 /* z update */;
        Send(m, [ColorImage16(64), 0x3EUL << 56 | zbuf, Scissor(0, 0, 64, 64), OtherModes(0, zModes), CombinePrim, 0x3AUL << 56 | 0xFF0000FFUL,
            0x2EUL << 56 | 0x1000UL << 16, 0x36UL << 56 | (16UL * 4) << 44 | (1UL * 4) << 32, FullSync]);
        uint zSeen = m.Read32(zbuf);
        m.Rdp.WaitIdle();
        uint zFinal = BinaryPrimitives.ReadUInt32BigEndian(m.Rdram.AsSpan((int)zbuf));
        Check(zSeen == zFinal && zFinal != 0xFFFFFFFF,
            $"RDP fence: a Z-updating rectangle with the primitive depth marks its Z rows, the bus read of the Z buffer waits (read {zSeen:X8}, final {zFinal:X8})");

        // the VI shows a buffer the worker is drawing only when it is done; the DP interrupt does not wait for the worker
        m = LateRdpMachine();
        Send(m, [ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(3), 0x37UL << 56 | 0x07C1_07C1UL, 0x36UL << 56 | (63UL * 4) << 44 | (63UL * 4) << 32, FullSync]);
        m.Vi.Write(0x04400000, 2); // 16-bit
        m.Vi.Write(0x04400004, Image);
        m.Vi.Write(0x04400008, 64);
        m.Vi.Write(0x04400024, 0x00000040); // HVideo 0-64
        m.Vi.Write(0x04400028, 0x00000010); // VVideo 0-16 (8 lines)
        m.Vi.Write(0x04400030, 0x400); // XScale 1.0
        m.Vi.Write(0x04400034, 0x400); // YScale 1.0
        bool dpQueued = m.EventAt[N64.EvDp] != long.MaxValue;
        m.Vi.ScanOut();
        uint vi = m.Vi.FrameBuffer[0];
        Check(dpQueued && vi == 0xFF00FF00,
            $"RDP fence: SYNC_FULL schedules the DP interrupt at once, the VI's scan-out of the buffer waits for the draw (pixel {vi:X8})");
    }

    /// <summary>Banjo-Kazooie's start: the game freezes the RDP (DPC_STATUS bit 3) after each DP interrupt, sends the next
    /// frame's commands and only then thaws it. The commands sent while frozen must wait for the thaw, and so must the DP
    /// interrupt of their SYNC_FULL: one raised at once was taken before the game waited for it, and it never drew again.</summary>
    static void FreezeChecks()
    {
        foreach (bool threaded in new[] { false, true })
        {
            var m = new N64();
            m.Rdp.Threaded = threaded;
            m.PowerOn();
            m.Rdp.WriteReg(0x0410000C, 0x08); // freeze
            Send(m, [ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(3), 0x37UL << 56 | 0x07C1_07C1UL, 0x36UL << 56 | (63UL * 4) << 44 | (63UL * 4) << 32, FullSync]);
            bool dpWhileFrozen = m.EventAt[N64.EvDp] != long.MaxValue;
            m.Rdp.WaitIdle();
            ushort frozenPixel = Px(m, 5, 5);
            m.Rdp.WriteReg(0x0410000C, 0x04); // thaw
            bool dpAfter = m.EventAt[N64.EvDp] != long.MaxValue;
            m.Rdp.WaitIdle();
            ushort pixel = Px(m, 5, 5);
            Check(!dpWhileFrozen && frozenPixel == 0 && dpAfter && pixel == 0x07C1,
                $"RDP freeze ({(threaded ? "worker" : "inline")}): commands sent while frozen run, and their DP interrupt comes, only at the thaw "
                + $"(DP while frozen {dpWhileFrozen}, pixel {frozenPixel:X4}, then DP {dpAfter}, pixel {pixel:X4})");
        }
    }

    // ------------------------------------------------------------------ the waiting loops

    static void IdleChecks()
    {
        // a timer interrupt (Compare = Count + 1000) taken out of "beq zero, zero, self; nop": the time, the registers and the
        // handler's record of Count must be those of running every step; 0 to 3 NOPs before the loop give both parities of
        // the loop's remaining steps at the event
        foreach (int d in new[] { 0, 1, 2, 3 })
        {
            var results = new (long Cycles, uint Pc, uint NextPc, ulong T3, uint Stored, long Idle)[2];
            for (int run = 0; run < 2; run++)
            {
                uint[] code = [Mfc0(T0, 9), Addiu(T0, T0, 1000), Mtc0(T0, 11), Lui(T1, 0x3400), Ori(T1, T1, 0x8001), Mtc0(T1, 12), .. new uint[d], Loop, Nop];
                var m = Machine(code);
                Put(m, 0x180, [Mfc0(T3, 9), Lui(T4, 0x8000), Sw(T3, 0x7000, T4), Loop, Nop]);
                m.Cpu.SkipIdle = run == 0;
                while (m.Cycles < 9000)
                {
                    m.Cpu.Run(Math.Min(m.NextEvent, 9000));
                    m.RunEvents();
                }
                results[run] = (m.Cycles, m.Cpu.Pc, m.Cpu.NextPc, m.Cpu.R[T3], BinaryPrimitives.ReadUInt32BigEndian(m.Rdram.AsSpan(0x7000)), m.Cpu.IdleCycles);
            }
            var (on, off) = (results[0], results[1]);
            Check(on.Cycles == off.Cycles && on.Pc == off.Pc && on.NextPc == off.NextPc && on.T3 == off.T3 && on.Stored == off.Stored && on.Stored != 0 && on.Idle > 0 && off.Idle == 0,
                $"VR4300: a waiting loop ({d} NOPs before it) skipped to the timer interrupt ends as when run (Count at the interrupt {on.Stored} / {off.Stored}, "
                + $"PC {on.Pc:X8} / {off.Pc:X8}, {on.Idle} cycles skipped)");
        }
    }

    // ------------------------------------------------------------------ the fast paths give what the slow ones give, on games

    static void AsyncCompare(List<string> roms, int frames, int press)
    {
        foreach (var path in roms)
        {
            string title = Path.GetFileNameWithoutExtension(path);
            var file = File.ReadAllBytes(path);
            var hashes = new uint[2][];
            uint[] states = new uint[2];
            long waits = 0, fences = 0, idle = 0, cycles = 0;
            for (int run = 0; run < 2; run++)
            {
                // run 0: the RDP worker and its fast pixel path, the RSP's SIMD, the idle skip and the decode caches; run 1: none of them
                var core = new Nintendo64();
                bool fast = run == 0;
                core.Machine.Rdp.Threaded = fast;
                core.Machine.Rdp.Fast = fast;
                core.Machine.Rsp.UseSimd = fast && Rsp.SimdSupported;
                core.Machine.Cpu.SkipIdle = fast;
                core.Machine.Cpu.DecodeCache = fast;
                core.Machine.Rsp.DecodeCache = fast;
                core.LoadRom(file);
                hashes[run] = new uint[frames];
                for (int f = 0; f < frames; f++)
                {
                    var input = new InputFrame();
                    if (press > 0 && f >= press)
                    {
                        int phase = (f - press) % 120;
                        if (phase < 10) input[0] = 0x08;
                        else if (phase is >= 60 and < 70) input[0] = 0x01;
                    }
                    core.ApplyInput(input);
                    core.RunFrame();
                    uint h = 2166136261;
                    var fb = core.Machine.Vi.FrameBuffer;
                    int n = core.Machine.Vi.FrameWidth * core.Machine.Vi.FrameHeight;
                    for (int i = 0; i < n; i++) h = (h ^ fb[i]) * 16777619;
                    hashes[run][f] = h;
                }
                states[run] = core.StateHash();
                if (fast)
                {
                    waits = core.Machine.Rdp.Waits; fences = core.Machine.Rdp.FenceWaits;
                    idle = core.Machine.Cpu.IdleCycles; cycles = core.Machine.Cycles;
                }
            }
            int first = -1;
            for (int f = 0; f < frames && first < 0; f++) if (hashes[0][f] != hashes[1][f]) first = f;
            Check(first < 0 && states[0] == states[1], $"Fast paths: {title}: {frames} pictures and the final state the same with the RDP worker "
                + $"and its fast pixel path, the RSP's SIMD, the idle skip and the decode caches as without them ({(first < 0 ? "all equal" : $"first difference at frame {first}")}; "
                + $"{waits} waits for the worker, {fences} at a page in use; {100.0 * idle / Math.Max(1, cycles):0}% of the time skipped in waiting loops)");
        }
    }
}
