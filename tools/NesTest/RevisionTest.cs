using NesCore;

/// <summary>Chip revisions applied to every Nes the blargg / shot / accuracycoin runners create (env NES_CPU / NES_PPU).</summary>
static class RevEnv
{
    public static CpuRevision Cpu;
    public static PpuRevision Ppu;
    public static void Apply(Nes nes) => nes.SetRevisions(Cpu, Ppu, false);
}

/// <summary>
/// revisiontest [--accuracycoin &lt;AccuracyCoin.nes&gt;] [--root &lt;test ROM dir, default testroms&gt;]
///
/// Checks every distinguishing behaviour of each console revision (see <see cref="ConsoleRevisions"/>) on a tiny generated NROM
/// program: the CPU idles in a JMP loop and the test drives the PPU/APU registers through real bus cycles (Nes.CpuRead/CpuWrite,
/// one CPU cycle each, between instructions), at chosen scanlines. Then the existing test ROMs that depend on a revision feature
/// (blargg oam_read: $2004 readable; blargg palette_ram: palette readable) are run under a readable and an unreadable PPU, and
/// with --accuracycoin, AccuracyCoin under each revision with a distinct behaviour set (report only; the default must stay 147/147).
/// </summary>
static class RevisionTest
{
    static int _fail, _pass;

    static void Check(string what, bool ok, string detail = "")
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}{(detail.Length > 0 ? "  (" + detail + ")" : "")}");
    }

    /// <summary>NROM-128: reset = SEI, CLD, JMP *; NMI/IRQ = RTI. CHR-ROM all zero. <paramref name="pal"/> sets the iNES PAL bit.</summary>
    static byte[] TinyRom(bool pal)
    {
        var f = new byte[16 + 0x4000 + 0x2000];
        "NES\x1A"u8.CopyTo(f);
        f[4] = 1; f[5] = 1;
        if (pal) f[9] = 1;
        int o = 16;
        byte[] code = { 0x78, 0xD8, 0x4C, 0x02, 0xC0 };
        code.CopyTo(f, o);
        f[o + 0x10] = 0x40; // RTI
        void Vec(int at, ushort v) { f[o + at - 0xC000] = (byte)v; f[o + at - 0xC000 + 1] = (byte)(v >> 8); }
        Vec(0xFFFA, 0xC010); Vec(0xFFFC, 0xC000); Vec(0xFFFE, 0xC010);
        return f;
    }

    static Nes Make(CpuRevision cpu, PpuRevision ppu, bool palRom = false)
    {
        var nes = new Nes();
        nes.SetRevisions(cpu, ppu);
        nes.LoadCartridge(Cartridge.Load(nes, TinyRom(palRom), palRom ? "rev_pal.nes" : "rev.nes"));
        return nes;
    }

    static void W(Nes n, ushort a, byte v) => n.CpuWrite(a, v);
    static byte R(Nes n, ushort a) => n.CpuRead(a);

    /// <summary>Runs instructions until the PPU is at or past (scanline, dot) of the current frame (or the next one).</summary>
    static void RunTo(Nes n, int sl, int dot = 0)
    {
        for (int guard = 0; guard < 200000; guard++)
        {
            if (n.Ppu.Scanline == sl && n.Ppu.Dot >= dot) return;
            n.Cpu.Step();
        }
        throw new Exception($"RunTo({sl},{dot}) did not get there");
    }

    /// <summary>First frame done, then to the start of the next vblank + a few lines (rendering off, registers free).</summary>
    static void ToVblank(Nes n) { n.RunFrame(); RunTo(n, n.Ppu.VblankLine + 2); }

    public static int Run(string[] a, Func<string, int, (bool ok, string text)> runBlargg)
    {
        string? ac = null; string root = "testroms";
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--accuracycoin") ac = a[++i];
            else if (a[i] == "--root") root = a[++i];
        }

        Console.WriteLine("-- names / settings keys");
        foreach (var r in ConsoleRevisions.AllPpu) Check($"ppu key round trip {ConsoleRevisions.Key(r)}", ConsoleRevisions.ParsePpu(ConsoleRevisions.Key(r)) == r);
        foreach (var r in ConsoleRevisions.AllCpu) Check($"cpu key round trip {ConsoleRevisions.Key(r)}", ConsoleRevisions.ParseCpu(ConsoleRevisions.Key(r)) == r);

        PpuChecks();
        CpuChecks();
        TimingChecks();
        PersistenceChecks();
        RomChecks(root, runBlargg);
        if (ac != null) AccuracyCoinMatrix(ac);

        Console.WriteLine($"\nrevisiontest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------------------------------------ PPU
    static void PpuChecks()
    {
        foreach (var rev in ConsoleRevisions.AllPpu)
        {
            var t = ConsoleRevisions.Ppu(rev);
            Console.WriteLine($"-- PPU {ConsoleRevisions.Name(rev)}: {ConsoleRevisions.Describe(rev)}");
            bool swap = t.SwapCtrlMask == true;
            ushort ctrl = (ushort)(swap ? 0x2001 : 0x2000), mask = (ushort)(swap ? 0x2000 : 0x2001);

            // $2000/$2001 swap
            var n = Make(CpuRevision.Auto, rev);
            ToVblank(n);
            W(n, 0x2000, 0x06);
            Check("$2000 write reaches " + (swap ? "PPUMASK (2C05 swap)" : "PPUCTRL"), swap ? n.Ppu.Mask == 0x06 && n.Ppu.Ctrl == 0 : n.Ppu.Ctrl == 0x06 && n.Ppu.Mask == 0);
            W(n, 0x2000, 0); W(n, 0x2001, 0);

            // $2002 identifier: low bits after a write that leaves the opposite pattern on the PPU data latch
            W(n, 0x2003, 0x00);
            byte st = R(n, 0x2002);
            if (t.StatusIdMask != 0) Check($"$2002 identifier ${t.StatusId:X2} (mask ${t.StatusIdMask:X2})", (st & t.StatusIdMask) == t.StatusId, $"read ${st:X2}");
            else Check("$2002 low bits are open bus", (st & 0x1F) == 0, $"read ${st:X2}");

            // $2004 readability: write $5A at OAM $10, leave $10 on the latch via $2003, read back
            W(n, 0x2003, 0x10); W(n, 0x2004, 0x5A); W(n, 0x2003, 0x10);
            byte o = R(n, 0x2004);
            Check(t.OamReadable ? "$2004 reads OAM" : "$2004 not readable (open bus)", t.OamReadable ? o == 0x5A : o == 0x10, $"read ${o:X2}");

            // palette readability: $3F01 = $2A, read it back once
            W(n, 0x2006, 0x3F); W(n, 0x2006, 0x01); R(n, 0x0000); W(n, 0x2007, 0x2A);
            for (int i = 0; i < 4; i++) R(n, 0x0000);
            W(n, 0x2006, 0x3F); W(n, 0x2006, 0x01); R(n, 0x0000); // V is updated ~3 dots after the second $2006 write
            byte p = R(n, 0x2007);
            Check(t.PaletteReadable ? "palette reads return palette RAM" : "palette reads go through the read buffer", t.PaletteReadable ? (p & 0x3F) == 0x2A : (p & 0x3F) != 0x2A, $"read ${p:X2}");

            // OAMADDR >= 8 when rendering starts: OAM $20-$27 copied over OAM 0-7
            n = Make(CpuRevision.Auto, rev);
            ToVblank(n);
            W(n, 0x2003, 0x00);
            for (int i = 0; i < 0x28; i++) W(n, 0x2004, (byte)(i >= 0x20 ? 0xA0 + i : 0));
            W(n, 0x2003, 0x20);
            W(n, mask, 0x18);
            RunTo(n, 0, 20);
            bool copied = n.Ppu.Oam[0] == 0xC0 && n.Ppu.Oam[7] == 0xC7;
            Check(t.OamAddrBug ? "OAMADDR=$20 at render start copies OAM $20-$27 to 0-7" : "OAMADDR=$20 at render start leaves OAM alone",
                copied == t.OamAddrBug, $"OAM[0]=${n.Ppu.Oam[0]:X2}");

            // frame length with rendering on (odd-frame dot skip), and vblank line
            var reg = ConsoleRevisions.EffectiveRegion(CpuRevision.Auto, rev, Region.Ntsc);
            n.RunFrame();
            long c0 = n.CycleCount; long f0 = n.Ppu.FrameCount;
            for (int i = 0; i < 60; i++) n.RunFrame();
            Check($"vblank starts on line {(reg == Region.Dendy ? 291 : 241)}", n.Ppu.Scanline == (reg == Region.Dendy ? 291 : 241));
            double cpuPerDot = reg == Region.Pal ? 5.0 / 16 : 1.0 / 3;
            double dots = (n.CycleCount - c0) / cpuPerDot / (n.Ppu.FrameCount - f0);
            double expect = reg == Region.Ntsc ? (t.SkipOddDot ? 89341.5 : 89342) : 106392;
            Check($"{reg} frame = {expect} dots with rendering on", Math.Abs(dots - expect) < 0.3, $"measured {dots:F2}");
        }

        // 2C07 OAM refresh: PAL vblank lines 265-310 own OAM while rendering is on
        Console.WriteLine("-- RP2C07 OAM refresh (vs. Auto on a PAL cartridge)");
        foreach (var rev in new[] { PpuRevision.Auto, PpuRevision.Rp2C07 })
        {
            bool refresh = rev == PpuRevision.Rp2C07;
            var n = Make(CpuRevision.Auto, rev, palRom: true);
            Check($"{ConsoleRevisions.Name(rev)}: PAL timing", n.Region == Region.Pal);
            n.RunFrame();
            W(n, 0x2001, 0x18);
            n.RunFrame();
            RunTo(n, 250);
            W(n, 0x2003, 0x40); W(n, 0x2004, 0x77);
            Check($"{ConsoleRevisions.Name(rev)}: $2004 write at line 250 lands", n.Ppu.Oam[0x40] == 0x77);
            RunTo(n, 270, 100);
            W(n, 0x2003, 0x50); W(n, 0x2004, 0x66);
            Check($"{ConsoleRevisions.Name(rev)}: $2004 write at line 270 " + (refresh ? "ignored (refresh)" : "lands"), (n.Ppu.Oam[0x50] == 0x66) != refresh);
            W(n, 0x2003, 0x50);
            RunTo(n, 271, 100);
            Check($"{ConsoleRevisions.Name(rev)}: OAMADDR " + (refresh ? "advances during refresh" : "holds in vblank"), (n.Ppu.OamAddr != 0x50) == refresh, $"${n.Ppu.OamAddr:X2}");
            W(n, 0x2001, 0x00);
            RunTo(n, 280, 100);
            W(n, 0x2003, 0x60); W(n, 0x2004, 0x55);
            Check($"{ConsoleRevisions.Name(rev)}: rendering off: $2004 write at line 280 lands", n.Ppu.Oam[0x60] == 0x55);
        }
    }

    // ------------------------------------------------------------------------------------------------ CPU / APU
    static void CpuChecks()
    {
        foreach (var rev in ConsoleRevisions.AllCpu)
        {
            Console.WriteLine($"-- CPU {ConsoleRevisions.Name(rev)}: {ConsoleRevisions.Describe(rev)}");
            bool old = rev == CpuRevision.Rp2A03;
            var reg = ConsoleRevisions.EffectiveRegion(rev, PpuRevision.Auto, Region.Ntsc);
            var n = Make(rev, PpuRevision.Auto);
            Check($"timing {reg}", n.Region == reg);
            n.RunFrame();
            W(n, 0x4015, 0x08);
            W(n, 0x400E, 0x8F);
            int per = reg == Region.Pal ? 3778 : old ? 2046 : 4068;
            Check(old ? "noise mode flag ignored" : "noise mode flag works", n.Apu.NoiseShortMode == !old);
            Check($"noise period $F = {per}", n.Apu.NoisePeriod == per, $"{n.Apu.NoisePeriod}");
            W(n, 0x400E, 0x04);
            int per4 = reg == Region.Pal ? 60 : 64;
            Check($"noise period $4 = {per4} ({(reg == Region.Dendy ? "Dendy uses NTSC tables" : reg.ToString())})", n.Apu.NoisePeriod == per4);

            // reset and the frame counter
            while (n.Apu.FrameCounterCycle < 5000) n.Cpu.Step();
            int before = n.Apu.FrameCounterCycle;
            n.Reset();
            n.Cpu.Step();
            int after = n.Apu.FrameCounterCycle;
            Check(old ? "reset does not restart the frame counter" : "reset restarts the frame counter", old ? after > before : after < 100, $"{before} -> {after}");
        }
    }

    // ------------------------------------------------------------------------------------------------ timing
    static void TimingChecks()
    {
        Console.WriteLine("-- console timing");
        foreach (var (cpu, ppu, reg, cyclesPerFrame) in new[]
        {
            (CpuRevision.Auto, PpuRevision.Auto, Region.Ntsc, 29780.5),
            (CpuRevision.Rp2A07, PpuRevision.Rp2C07, Region.Pal, 33247.5),
            (CpuRevision.Ua6527P, PpuRevision.Ua6538, Region.Dendy, 35464.0),
            (CpuRevision.Ua6527P, PpuRevision.Auto, Region.Dendy, 35464.0),
            (CpuRevision.Rp2A07, PpuRevision.Ua6538, Region.Dendy, 35464.0), // the PPU decides the frame
        })
        {
            var n = Make(cpu, ppu);
            n.RunFrame(); W(n, 0x2001, 0x18); n.RunFrame();
            long c0 = n.CycleCount;
            for (int i = 0; i < 100; i++) n.RunFrame();
            double cpf = (n.CycleCount - c0) / 100.0;
            Check($"{ConsoleRevisions.Name(cpu)} + {ConsoleRevisions.Name(ppu)}: {reg}, {cyclesPerFrame} CPU cycles/frame", n.Region == reg && Math.Abs(cpf - cyclesPerFrame) < 0.6, $"{n.Region} {cpf:F2}");
            // NMI on the vblank line
            W(n, 0x2000, 0x80);
            ushort pc0 = n.Cpu.PC; int nmiLine = -1;
            for (int i = 0; i < 40000 && nmiLine < 0; i++) { n.Cpu.Step(); if (n.Cpu.PC == 0xC010) nmiLine = n.Ppu.Scanline; }
            int vbl = reg == Region.Dendy ? 291 : 241;
            Check($"  NMI taken on line {vbl}", nmiLine == vbl, $"line {nmiLine}");
        }
        // emphasis bit order (red/green swapped on PAL and Dendy): compare against the colour table directly
        foreach (var (ppu, swapped) in new[] { (PpuRevision.Rp2C02G, false), (PpuRevision.Rp2C07, true), (PpuRevision.Ua6538, true) })
        {
            var n = Make(CpuRevision.Auto, ppu);
            ToVblank(n);
            W(n, 0x2006, 0x3F); W(n, 0x2006, 0x00); R(n, 0x0000); W(n, 0x2007, 0x20);
            W(n, 0x2006, 0x20); W(n, 0x2006, 0x00); // V out of palette space: forced blank shows the backdrop
            W(n, 0x2001, 0x20); // "emphasize red" on NTSC
            n.RunFrame(); n.RunFrame();
            uint px = n.Ppu.FrameBuffer[100 * 256 + 100];
            Check($"{ConsoleRevisions.Name(ppu)}: $2001 bit 5 = {(swapped ? "green" : "red")} emphasis", px == n.Ppu.Colorize(0x20, swapped ? 2 : 1), $"{px:X8}");
        }
    }

    // ------------------------------------------------------------------------------------------------ states / movies
    static void PersistenceChecks()
    {
        Console.WriteLine("-- save states / movies");
        var a = Make(CpuRevision.Rp2A03, PpuRevision.Rc2C05_02);
        a.RunFrame();
        var st = a.SaveState();
        var b = Make(CpuRevision.Auto, PpuRevision.Auto);
        b.LoadState(st);
        Check("state restores the revisions", b.CpuRevision == CpuRevision.Rp2A03 && b.PpuRevision == PpuRevision.Rc2C05_02);
        RunTo(b, 245);
        W(b, 0x2000, 0x06);
        Check("state restores the 2C05 register swap", b.Ppu.Mask == 0x06);
        W(b, 0x2000, 0);
        Check("state restores the 2C05 identifier", (R(b, 0x2002) & 0x3F) == 0x3D);
        W(b, 0x4015, 0x08); W(b, 0x400E, 0x8F);
        Check("state restores the letterless APU tables", b.Apu.NoisePeriod == 2046 && !b.Apu.NoiseShortMode);
        // raw states (rewind / run-ahead) across a revision change
        var raw = new MemoryStream();
        b.SaveStateRaw(raw);
        b.SetRevisions(CpuRevision.Auto, PpuRevision.Auto);
        b.LoadStateRaw(raw.ToArray());
        Check("raw state restores the revisions", b.PpuRevision == PpuRevision.Rc2C05_02 && b.Ppu.IsRgb);

        // Dendy state into a console set up as NTSC
        var d = Make(CpuRevision.Ua6527P, PpuRevision.Ua6538);
        d.RunFrame();
        var ds = d.SaveState();
        var e = Make(CpuRevision.Auto, PpuRevision.Auto);
        e.LoadState(ds);
        long c0 = e.CycleCount;
        e.RunFrame(); e.RunFrame();
        long c1 = e.CycleCount; e.RunFrame();
        Check("Dendy state runs Dendy frames", e.Region == Region.Dendy && Math.Abs(e.CycleCount - c1 - 35464) <= 3, $"{e.CycleCount - c1}");

        // movie round trip: revisions stored, applied on playback from power on
        var m = new Movie { RomCrc = a.Cart!.Crc, Region = Region.Ntsc, CpuRevision = CpuRevision.Rp2A03, PpuRevision = PpuRevision.Rp2C02E };
        for (int i = 0; i < 10; i++) m.Frames.Add(default);
        var m2 = Movie.FromBytes(m.ToBytes());
        Check("movie keeps the revisions", m2.CpuRevision == CpuRevision.Rp2A03 && m2.PpuRevision == PpuRevision.Rp2C02E);
        var plain = new Movie { RomCrc = a.Cart.Crc }; plain.Frames.Add(default);
        var plainBytes = plain.ToBytes();
        Check("default movie stays a version 1 file", plainBytes[4] == 1 && Movie.FromBytes(plainBytes).PpuRevision == PpuRevision.Auto);
        var p = Make(CpuRevision.Auto, PpuRevision.Auto);
        var session = new MovieSession();
        session.StartPlayback(p, m2);
        Check("playback applies the movie's revisions", p.CpuRevision == CpuRevision.Rp2A03 && p.PpuRevision == PpuRevision.Rp2C02E && p.Region == Region.Ntsc);
        session.Stop(p);
        var rec = session.StartRecording(p, true);
        Check("recording captures the revisions", rec.CpuRevision == CpuRevision.Rp2A03 && rec.PpuRevision == PpuRevision.Rp2C02E);
        session.Stop(p);

        // suggestions
        Console.WriteLine("-- suggestions");
        var vs = TinyRom(false);
        vs[7] = 0x09; vs[13] = 0x08; // NES 2.0, Vs. System, PPU type 8 = RC2C05-02
        var vn = new Nes();
        var vc = Cartridge.Load(vn, vs, "vs.nes");
        Check("Vs. NES 2.0 PPU type 8 suggests RC2C05-02", ConsoleRevisions.Suggest(vc) is { Ppu: PpuRevision.Rc2C05_02 });
        var dn = TinyRom(false);
        dn[7] = 0x08; dn[12] = 3; // NES 2.0, Dendy timing
        var dc = Cartridge.Load(new Nes(), dn, "dendy.nes");
        Check("NES 2.0 timing 3 suggests the Dendy chips (region stays NTSC by default)", ConsoleRevisions.Suggest(dc) is { Cpu: CpuRevision.Ua6527P, Ppu: PpuRevision.Ua6538 } && dc.Region == Region.Ntsc);
        Check("plain NROM: no suggestion", ConsoleRevisions.Suggest(Cartridge.Load(new Nes(), TinyRom(false), "x.nes")) == null);
    }

    // ------------------------------------------------------------------------------------------------ existing test ROMs
    static void RomChecks(string root, Func<string, int, (bool ok, string text)> runBlargg)
    {
        Console.WriteLine("-- test ROMs under readable / unreadable PPUs");
        var roms = new[] { ("oam_read/oam_read.nes", "OAM"), ("blargg_ppu_tests_2005.09.15b/palette_ram.nes", "palette") };
        foreach (var (rel, what) in roms)
        {
            string path = Path.Combine(root, rel);
            if (!File.Exists(path)) { Console.WriteLine($"  skip {rel} (missing)"); continue; }
            foreach (var rev in new[] { PpuRevision.Auto, PpuRevision.Rp2C02G, PpuRevision.Rp2C02E, PpuRevision.Rp2C03B })
            {
                RevEnv.Ppu = rev;
                bool readable = ConsoleRevisions.Ppu(rev) is var t && (what == "OAM" ? t.OamReadable : t.PaletteReadable);
                var (ok, text) = runBlargg(path, 60 * 30);
                Check($"{Path.GetFileName(rel)} under {ConsoleRevisions.Name(rev)}: {(readable ? "passes" : "fails (" + what + " not readable)")}", ok == readable,
                    text.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "");
            }
            RevEnv.Ppu = PpuRevision.Auto;
        }
    }

    // ------------------------------------------------------------------------------------------------ AccuracyCoin (report)
    static void AccuracyCoinMatrix(string rom)
    {
        Console.WriteLine("-- AccuracyCoin per revision (report; only Auto must be perfect)");
        var runs = new (CpuRevision, PpuRevision)[]
        {
            (CpuRevision.Auto, PpuRevision.Auto),
            (CpuRevision.Rp2A03G, PpuRevision.Rp2C02G),
            (CpuRevision.Rp2A03G, PpuRevision.Rp2C02H),
            (CpuRevision.Rp2A03G, PpuRevision.Rp2C02E),
            (CpuRevision.Rp2A03G, PpuRevision.Rp2C02),
            (CpuRevision.Rp2A03, PpuRevision.Rp2C02),
            (CpuRevision.Rp2A03G, PpuRevision.Rp2C03B),
            (CpuRevision.Rp2A03G, PpuRevision.Rp2C04_0001),
            (CpuRevision.Rp2A03G, PpuRevision.Rc2C05_99),
            (CpuRevision.Rp2A07, PpuRevision.Rp2C07),
            (CpuRevision.Ua6527P, PpuRevision.Ua6538),
        };
        foreach (var (cpu, ppu) in runs)
        {
            RevEnv.Cpu = cpu; RevEnv.Ppu = ppu;
            var res = AccuracyCoinTest.RunAll(rom, 60 * 120, null, out string err);
            RevEnv.Cpu = CpuRevision.Auto; RevEnv.Ppu = PpuRevision.Auto;
            string label = $"{ConsoleRevisions.Name(cpu)} + {ConsoleRevisions.Name(ppu)}";
            if (res == null) { Check(label, cpu != CpuRevision.Auto || ppu != PpuRevision.Auto, err); continue; }
            int scored = res.Count(r => !r.IsDraw), pass = res.Count(r => r.Pass);
            var failed = res.Where(r => !r.IsDraw && !r.Pass).Select(r => $"{r.Name} [{r.Status}]").ToList();
            bool must = cpu == CpuRevision.Auto && ppu == PpuRevision.Auto || cpu == CpuRevision.Rp2A03G && ppu is PpuRevision.Rp2C02G or PpuRevision.Rp2C02H;
            Console.WriteLine($"  {label}: {pass}/{scored}");
            foreach (var f in failed) Console.WriteLine($"      {f}");
            if (must) Check($"AccuracyCoin {label}: {pass}/{scored}", pass == scored);
        }
    }
}
