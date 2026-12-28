using System.IO.Compression;
using System.Text;
using NesCore;
using NesCore.Mappers;

/// <summary>
/// Famicom Disk System tests.
///   fdstest                                   synthetic tests (parser/converter, mini-BIOS disk read+write, timer IRQ, audio pitch)
///   fdstest scan &lt;dir|file.fds&gt;... [--bios &lt;bios.rom|.nes&gt;] [--frames N] [--out sheet.png] [--cols N] [--press hex@from-to]... [--side n@frame]...
///                                             boots disks with a real BIOS and writes a contact sheet (half-size screenshots)
/// </summary>
static class FdsTest
{
    // ---------------------------------------------------------------- mini assembler
    sealed class Asm
    {
        readonly List<byte> _b = new();
        readonly Dictionary<string, int> _labels = new();
        readonly List<(int at, string label, bool rel)> _fix = new();
        public int Org = 0xE000;
        public Asm L(string n) { _labels[n] = Org + _b.Count; return this; }
        public Asm B(params byte[] x) { _b.AddRange(x); return this; }
        public Asm Imm(byte op, int v) => B(op, (byte)v);
        public Asm Abs(byte op, int a) => B(op, (byte)a, (byte)(a >> 8));
        public Asm Zp(byte op, int a) => B(op, (byte)a);
        public Asm Br(byte op, string l) { _b.Add(op); _fix.Add((_b.Count, l, true)); _b.Add(0); return this; }
        public Asm J(byte op, string l) { _b.Add(op); _fix.Add((_b.Count, l, false)); _b.Add(0); _b.Add(0); return this; }
        public byte[] Build(string reset, string? irq = null)
        {
            foreach (var (at, l, rel) in _fix)
            {
                int target = _labels[l];
                if (rel) _b[at] = (byte)(target - (Org + at + 1));
                else { _b[at] = (byte)target; _b[at + 1] = (byte)(target >> 8); }
            }
            var rom = new byte[0x2000];
            _b.CopyTo(rom);
            void Vec(int off, int a) { rom[off] = (byte)a; rom[off + 1] = (byte)(a >> 8); }
            Vec(0x1FFA, _labels[reset]); Vec(0x1FFC, _labels[reset]); Vec(0x1FFE, irq != null ? _labels[irq] : _labels[reset]);
            return rom;
        }
        // shorthand
        public Asm Sei() => B(0x78); public Asm Cld() => B(0xD8); public Asm Cli() => B(0x58); public Asm Txs() => B(0x9A);
        public Asm Rts() => B(0x60); public Asm Rti() => B(0x40); public Asm Clc() => B(0x18); public Asm Iny() => B(0xC8);
        public Asm Dex() => B(0xCA); public Asm Dey() => B(0x88);
        public Asm Ldx(int v) => Imm(0xA2, v); public Asm Ldy(int v) => Imm(0xA0, v); public Asm Lda(int v) => Imm(0xA9, v);
        public Asm Sta(int a) => Abs(0x8D, a); public Asm LdaA(int a) => Abs(0xAD, a); public Asm And(int v) => Imm(0x29, v);
        public Asm StaZ(int a) => Zp(0x85, a); public Asm Adc(int v) => Imm(0x69, v); public Asm IncZ(int a) => Zp(0xE6, a);
        public Asm Jsr(string l) => J(0x20, l); public Asm Jmp(string l) => J(0x4C, l);
        public Asm Bne(string l) => Br(0xD0, l); public Asm Beq(string l) => Br(0xF0, l);
        public Asm StaIndY(int zp) => Zp(0x91, zp); public Asm CpyZ(int zp) => Zp(0xC4, zp);
        public Asm Ora(int a) => Abs(0x0D, a);
    }

    static int _fail;
    static void Check(string name, bool ok, string detail = "")
    {
        if (!ok) _fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  " + detail : "")}");
    }

    // ---------------------------------------------------------------- synthetic disks
    static byte[] Block1(int side)
    {
        var b = new byte[56];
        b[0] = 1;
        Encoding.ASCII.GetBytes("*NINTENDO-HVC*").CopyTo(b, 1);
        b[15] = 0x01; Encoding.ASCII.GetBytes("TST ").CopyTo(b, 16); b[21] = (byte)side;
        for (int i = 25; i < 56; i++) b[i] = (byte)(i * 3 + side);
        return b;
    }
    static byte[] FileHdr(int num, string name, int size)
    {
        var b = new byte[16];
        b[0] = 3; b[1] = (byte)num; b[2] = (byte)num; Encoding.ASCII.GetBytes(name.PadRight(8)[..8]).CopyTo(b, 3);
        b[11] = 0x00; b[12] = 0x60; b[13] = (byte)size; b[14] = (byte)(size >> 8); b[15] = 2;
        return b;
    }
    static byte[] FileData(int size, int seed)
    {
        var b = new byte[1 + size];
        b[0] = 4;
        for (int i = 0; i < size; i++) b[1 + i] = (byte)(seed + i * 7 + 1);
        return b;
    }
    /// <summary>Compact side: info, file count, then the files {size}.</summary>
    internal static byte[] MakeSide(int side, params int[] sizes)
    {
        var s = new byte[FdsDisk.SideSize];
        int p = 0;
        void Put(byte[] x) { x.CopyTo(s, p); p += x.Length; }
        Put(Block1(side)); Put(new byte[] { 2, (byte)sizes.Length });
        for (int i = 0; i < sizes.Length; i++) { Put(FileHdr(i, "FILE" + i, sizes[i])); Put(FileData(sizes[i], 10 * i + side)); }
        return s;
    }

    // ---------------------------------------------------------------- tests
    public static int Run(string[] a)
    {
        if (a.Length > 1 && a[1] == "scan") return Scan(a);
        if (a.Length > 2 && a[1] == "dump") { Dump(a[2]); return 0; }
        if (a.Length > 3 && a[1] == "trace") return TraceRun(a);
        Console.WriteLine("== FDS parser / converter");
        ParserTests();
        Console.WriteLine("== mini-BIOS disk read via $4030/$4031 (polling)");
        ReadTest();
        Console.WriteLine("== mini-BIOS disk write + side switching + state");
        WriteTest();
        Console.WriteLine("== timer IRQ");
        TimerTest();
        Console.WriteLine("== FDS audio");
        AudioTest();
        Console.WriteLine(_fail == 0 ? "ALL PASS" : $"{_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void ParserTests()
    {
        var sideA = MakeSide(0, 20, 40);
        var sideB = MakeSide(1, 33);
        var withHdr = FdsDisk.Join(new[] { sideA, sideB }, true);
        var noHdr = FdsDisk.Join(new[] { sideA, sideB }, false);
        var p1 = FdsDisk.ParseSides(withHdr); var p2 = FdsDisk.ParseSides(noHdr);
        Check("header detected, 2 sides", p1.Length == 2 && FdsDisk.HasHeader(withHdr));
        Check("headerless: 2 sides, identical content", p2.Length == 2 && p2[0].SequenceEqual(sideA) && p1[1].SequenceEqual(sideB));
        // .qd: 65536-byte sides
        var qd = new byte[65536 * 2]; sideA.CopyTo(qd, 0); sideB.CopyTo(qd, 65536);
        var pq = FdsDisk.ParseSides(qd);
        Check(".qd (65536-byte sides) parsed", pq.Length == 2 && pq[1].SequenceEqual(sideB));
        // raw conversion: structure + CRC + round trip
        int rs = FdsDisk.RawSizeFor(new[] { sideA, sideB });
        var raw = FdsDisk.ToRaw(sideA, rs, null);
        bool gap = raw.Take(FdsDisk.FirstGap).All(x => x == 0) && raw[FdsDisk.FirstGap] == 0x80 && raw[FdsDisk.FirstGap + 1] == 1;
        Check("raw: 3538-byte gap, 0x80 mark, block 1", gap);
        int q = FdsDisk.FirstGap + 1; ushort crc = 0;
        for (int i = 0; i < 56 + 2; i++) crc = FdsDisk.Crc(crc, raw[q + i]);
        Check("raw: CRC over block1 + CRC bytes == 0", crc == 0);
        Check("raw: 122-byte gap before block 2", raw[q + 58 + 121] == 0 && raw[q + 58 + 122] == 0x80 && raw[q + 58 + 123] == 2);
        var back = FdsDisk.FromRaw(raw, 0, rs);
        Check("raw -> compact round trip", back.SequenceEqual(sideA));
        // zip loading picks the .fds entry
        var bios = new byte[0x2000];
        var ms = new MemoryStream();
        using (var za = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var e0 = za.CreateEntry("readme.txt"); using (var w = e0.Open()) w.Write(new byte[5000]);
            var e = za.CreateEntry("Disk Game.fds"); using var w2 = e.Open(); w2.Write(withHdr);
        }
        var nes = new Nes();
        FdsBios.Override = bios;
        try
        {
            var cart = Cartridge.Load(nes, ms.ToArray(), "x/game.zip");
            Check("zip containing .fds loads as FDS (2 sides, mapper 20)", cart.IsFds && cart.FdsSides!.Length == 2 && cart.Mapper is FdsMapper);
        }
        finally { FdsBios.Override = null; }
        bool threw = false;
        try { Cartridge.FromFds(new Nes(), withHdr, null); } catch (FdsBiosMissingException) { threw = true; }
        Check("missing BIOS -> FdsBiosMissingException", threw);
        // BIOS extraction from a GoodNES-style .nes: picks the chunk with the known CRC, else the last 8 KB
        var nesBios = new byte[16 + 0x8000];
        nesBios[0] = (byte)'N'; nesBios[1] = (byte)'E'; nesBios[2] = (byte)'S'; nesBios[3] = 0x1A; nesBios[4] = 2;
        nesBios[16 + 0x6000] = 0x77;
        Check("BIOS from .nes: last 8 KB of PRG", FdsBios.Extract(nesBios)![0] == 0x77 && FdsBios.Extract(nesBios)!.Length == 0x2000);
    }

    static Nes MakeFdsNes(byte[] biosRom, byte[][] sides)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromFds(nes, FdsDisk.Join(sides, true), biosRom));
        return nes;
    }

    internal static byte[] IdleBios() => new Asm().L("r").Sei().L("l").Jmp("l").Build("r");

    /// <summary>Reads block 1..4 through the BIOS-less register interface by polling.</summary>
    static Asm ReadHeader(Asm a)
    {
        a.L("rst").Sei().Cld().Ldx(0xFF).Txs();
        a.Lda(1).Sta(0x4023).Lda(0x2D).Sta(0x4025);
        a.L("w1").LdaA(0x4032).And(2).Bne("w1");
        return a;
    }
    static void ReadBlock(Asm a, int count, int dest)
    {
        a.Jsr("start").Lda(count).StaZ(0x10).Lda(dest & 0xFF).StaZ(0x20).Lda(dest >> 8).StaZ(0x21).Jsr("readn").Jsr("end");
    }
    static void Subs(Asm a)
    {
        a.L("rb").LdaA(0x4030).And(2).Beq("rb").LdaA(0x4031).Rts();
        a.L("readn").Ldy(0).L("rn1").Jsr("rb").StaIndY(0x20).Iny().CpyZ(0x10).Bne("rn1").Rts();
        a.L("start").Lda(0x6D).Sta(0x4025).Rts();
        a.L("end").Lda(0x7D).Sta(0x4025).Jsr("rb").Jsr("rb")
         .LdaA(0x4030).And(0x10).Ora(0x0030).Sta(0x0030).Lda(0x2D).Sta(0x4025).Rts();
    }

    static void ReadTest()
    {
        var a = new Asm();
        ReadHeader(a);
        a.Lda(0).Sta(0x30);
        ReadBlock(a, 56, 0x300); ReadBlock(a, 2, 0x340); ReadBlock(a, 16, 0x350);
        a.Jsr("start").LdaA(0x35D).Clc().Adc(1).StaZ(0x10).Lda(0).StaZ(0x20).Lda(4).StaZ(0x21).Jsr("readn").Jsr("end");
        a.Lda(0xAA).Sta(0x7F0).Lda(0x2E).Sta(0x4025);
        a.L("done").Jmp("done");
        Subs(a);
        var side0 = MakeSide(0, 20, 40);
        var nes = MakeFdsNes(a.Build("rst"), new[] { side0, MakeSide(1, 33) });
        int frames = 0;
        while (nes.Ram[0x7F0] != 0xAA && frames < 1200) { nes.RunFrame(); frames++; }
        Check("mini-BIOS finished reading", nes.Ram[0x7F0] == 0xAA, $"after {frames} frames");
        bool b1 = true; for (int i = 0; i < 56; i++) b1 &= nes.Ram[0x300 + i] == side0[i];
        Check("block 1 (disk info) data matches", b1);
        Console.WriteLine($"      b2={nes.Ram[0x340]:X2} {nes.Ram[0x341]:X2} b3={nes.Ram[0x350]:X2} {nes.Ram[0x351]:X2} {nes.Ram[0x352]:X2} b4={nes.Ram[0x400]:X2} {nes.Ram[0x401]:X2} crc={nes.Ram[0x30]:X2} f={nes.Ram[0x35D]:X2}");
        Check("block 2 (file count) matches", nes.Ram[0x340] == 2 && nes.Ram[0x341] == 2);
        bool b3 = true; for (int i = 0; i < 16; i++) b3 &= nes.Ram[0x350 + i] == side0[58 + i];
        Check("block 3 (file header) matches", b3);
        bool b4 = true; for (int i = 0; i < 21; i++) b4 &= nes.Ram[0x400 + i] == side0[74 + i];
        Check("block 4 (file data, 21 bytes) matches", b4);
        Check("CRC checks passed (no $4030 bit4 after any block)", nes.Ram[0x30] == 0);
        Check("$4025 bit3 mirroring -> horizontal", nes.Mapper.Mirroring == MirrorMode.Horizontal);
    }

    static void WriteTest()
    {
        var a = new Asm();
        ReadHeader(a);
        a.Lda(0).Sta(0x30);
        ReadBlock(a, 56, 0x300);
        // in the gap: switch to write mode with ready off (writes zeros), wait ~25000 cycles, then write a new block 2
        a.Lda(0x29).Sta(0x4025);
        a.Ldy(20).L("d1").Ldx(0).L("d2").Dex().Bne("d2").Dey().Bne("d1");
        a.Lda(0x80).Sta(0x4024).Lda(0x69).Sta(0x4025);
        a.Jsr("wf");
        a.Lda(2).Sta(0x4024).Jsr("wf");
        a.Lda(5).Sta(0x4024).Jsr("wf");
        a.Lda(0x79).Sta(0x4025).Sta(0x4024).Jsr("wf").Sta(0x4024).Jsr("wf");
        a.Lda(0x2D).Sta(0x4025);
        a.Lda(0xAA).Sta(0x7F0).Lda(0x2E).Sta(0x4025);
        a.L("done").Jmp("done");
        a.L("wf").LdaA(0x4030).And(2).Beq("wf").Rts();
        Subs(a);
        var sideA = MakeSide(0, 0);   // block 1 + block 2 (0 files)
        var sideB = MakeSide(1, 10);
        var nes = MakeFdsNes(a.Build("rst"), new[] { sideA, sideB });
        var fds = (FdsMapper)nes.Mapper;
        int frames = 0;
        while (nes.Ram[0x7F0] != 0xAA && frames < 1500) { nes.RunFrame(); frames++; }
        Check("mini-BIOS finished writing", nes.Ram[0x7F0] == 0xAA, $"after {frames} frames");
        Check("disk marked modified", fds.DiskModified);
        var img = FdsDisk.ParseSides(fds.ExportImage());
        Check("exported side A: block 1 intact", img[0].Take(56).SequenceEqual(sideA.Take(56)));
        Check("exported side A: new block 2 = {02, 05}", img[0][56] == 2 && img[0][57] == 5);
        Check("exported side B untouched", img[1].SequenceEqual(sideB));
        // hardware-computed CRC of the written block
        var raw = fds.RawDisk; int q = FdsDisk.FirstGap + 59;
        while (q < raw.Length && raw[q] == 0) q++;
        ushort crc = FdsDisk.Crc(FdsDisk.Crc(0, 2), 5);
        Console.WriteLine($"      raw@q: {raw[q]:X2} {raw[q+1]:X2} {raw[q+2]:X2} {raw[q+3]:X2} {raw[q+4]:X2} {raw[q+5]:X2} expected crc {crc:X4}");
        Check("written block has mark 0x80 and correct CRC bytes", raw[q] == 0x80 && raw[q + 1] == 2 && raw[q + 2] == 5 && raw[q + 3] == (byte)crc && raw[q + 4] == (byte)(crc >> 8));
        // re-import round trip
        var nes2 = MakeFdsNes(IdleBios(), new[] { sideA, sideB });
        var f2 = (FdsMapper)nes2.Mapper;
        Check("ImportImage of the exported image", f2.ImportImage(fds.ExportImage()) && FdsDisk.ParseSides(f2.ExportImage())[0][57] == 5);
        // side switching / eject
        Check("starts with side A inserted", fds.CurrentSide == 0 && (fds.CpuPeek(0x4032) & 1) == 0);
        fds.Eject();
        Check("eject: $4032 bit0 set", (fds.CpuRead(0x4032) & 1) == 1 && fds.CurrentSide == -1);
        fds.SwitchSide(1);
        Check("switch: ejected until timeout", fds.CurrentSide == -1 && fds.PendingSide == 1);
        for (int i = 0; i < 40; i++) nes2.RunFrame();
        for (int i = 0; i < 40; i++) nes.RunFrame();
        Check("switch: side B inserted after delay", fds.CurrentSide == 1 && (fds.CpuRead(0x4032) & 1) == 0);
        // save state including the disk image
        var st = nes.SaveState();
        var cur = fds.ExportImage();
        fds.Eject(); fds.Insert(0);
        // modify the working disk, then restore
        nes.Mapper.CpuWrite(0x6000, 0x99);
        nes.LoadState(st);
        Check("save state restores disk, PRG RAM and drive side", fds.ExportImage().SequenceEqual(cur) && fds.CurrentSide == 1 && nes.Mapper.CpuRead(0x6000) != 0x99);
        var rb = new RewindBuffer(2, 1); rb.Capture(nes); nes.RunFrame(); rb.Capture(nes);
        Check("rewind capture works with FDS", rb.Count == 2);
    }

    static void TimerTest()
    {
        // exact latency: IRQ asserts N+1 cycles after enabling
        foreach (int n in new[] { 0, 1, 100, 1000 })
        {
            var nes = MakeFdsNes(IdleBios(), new[] { MakeSide(0) });
            var m = nes.Mapper;
            m.CpuWrite(0x4020, (byte)n); m.CpuWrite(0x4021, (byte)(n >> 8)); m.CpuWrite(0x4022, 2);
            int c = 0; while (!m.Irq && c < 100000) { m.CpuCycle(); c++; }
            Check($"one-shot reload={n}: IRQ after {n + 1} cycles", c == n + 1, $"got {c}");
            m.CpuRead(0x4030);
            Check($"  $4030 read acks the IRQ", !m.Irq && (m.CpuRead(0x4030) & 1) == 0);
            int c2 = 0; while (!m.Irq && c2 < 3 * (n + 1) + 10) { m.CpuCycle(); c2++; }
            Check($"  one-shot does not repeat", !m.Irq);
        }
        {
            var nes = MakeFdsNes(IdleBios(), new[] { MakeSide(0) });
            var m = nes.Mapper;
            m.CpuWrite(0x4020, 49); m.CpuWrite(0x4021, 0); m.CpuWrite(0x4022, 3);
            int[] hits = new int[3]; int c = 0, k = 0;
            while (k < 3 && c < 10000) { m.CpuCycle(); c++; if (m.Irq) { hits[k++] = c; m.CpuRead(0x4030); } }
            Check("repeat reload=49: IRQ every 50 cycles", hits[0] == 50 && hits[1] == 100 && hits[2] == 150, string.Join(",", hits));
            m.CpuWrite(0x4023, 0); for (int i = 0; i < 200; i++) m.CpuCycle();
            Check("$4023 bit0=0 disables the timer", !m.Irq);
        }
        // CPU-level: IRQ handler counts interrupts; reload 999 repeat -> one per 1000 cycles
        foreach (bool repeat in new[] { true, false })
        {
            var a = new Asm();
            a.L("rst").Sei().Ldx(0xFF).Txs().Lda(0x40).Sta(0x4017).Lda(1).Sta(0x4023).Lda(0xE7).Sta(0x4020).Lda(3).Sta(0x4021).Lda(0).StaZ(0)
             .Lda(repeat ? 3 : 2).Sta(0x4022).Cli().L("l").Jmp("l");
            a.L("irq").IncZ(0).LdaA(0x4030).Rti();
            var nes = MakeFdsNes(a.Build("rst", "irq"), new[] { MakeSide(0) });
            for (int i = 0; i < 8; i++) nes.RunFrame();
            int cnt = nes.Ram[0];
            if (repeat) Check("CPU IRQ handler, repeat period 1000", Math.Abs(cnt - nes.CycleCount / 1000) <= 1, $"{cnt} IRQs in {nes.CycleCount} cycles");
            else Check("CPU IRQ handler, one-shot fires once", cnt == 1, $"{cnt}");
        }
    }

    static void AudioTest()
    {
        const double Cpu = 1789773.0;
        double Measure(float[] s) => AudioTools.EstimateFreq(s, 44100, 4410, s.Length - 1);
        void Freq(string name, double expected, float[] s)
        {
            double got = Measure(s);
            Check($"{name,-44} expected {expected,8:F2} Hz  measured {got,8:F2} Hz", Math.Abs(got - expected) / expected < 0.01);
        }
        void Setup(Nes nes, int freq)
        {
            var m = nes.Mapper;
            m.CpuWrite(0x4089, 0x80);
            for (int i = 0; i < 64; i++) m.CpuWrite((ushort)(0x4040 + i), (byte)Math.Round(31.5 + 31.5 * Math.Sin(2 * Math.PI * i / 64)));
            m.CpuWrite(0x4089, 0x00);               // write-protect, master 100%
            m.CpuWrite(0x4080, 0x80 | 32);          // volume gain 32, no envelope
            m.CpuWrite(0x4082, (byte)freq); m.CpuWrite(0x4083, (byte)(freq >> 8));
        }
        {
            var nes = MakeFdsNes(IdleBios(), new[] { MakeSide(0) });
            Setup(nes, 1024);
            var s = AudioTools.RenderAudio(nes, 30);
            Freq("wave, 64-step sine, pitch 1024", Cpu * 1024 / (65536.0 * 64), s);
            double sq = 0, peak = 0; foreach (var f in s.Skip(4410)) { sq += f * f; peak = Math.Max(peak, Math.Abs(f)); }
            Console.WriteLine($"      level: peak={peak:F3} rms={Math.Sqrt(sq / (s.Length - 4410)):F3}");
        }
        {
            var nes = MakeFdsNes(IdleBios(), new[] { MakeSide(0) });
            Setup(nes, 0x2A0);
            var s = AudioTools.RenderAudio(nes, 30);
            Freq("wave, pitch 0x2A0", Cpu * 0x2A0 / (65536.0 * 64), s);
        }
        {   // static modulation: counter=8, gain=32 -> temp = (8*32)>>4 = 16 -> pitch += 1024*16/64 = 256
            var nes = MakeFdsNes(IdleBios(), new[] { MakeSide(0) });
            Setup(nes, 1024);
            var m = nes.Mapper;
            m.CpuWrite(0x4087, 0x80); m.CpuWrite(0x4084, 0x80 | 32); m.CpuWrite(0x4085, 8);
            var s = AudioTools.RenderAudio(nes, 30);
            Freq("modulated by counter=8 gain=32 (pitch 1280)", Cpu * 1280 / (65536.0 * 64), s);
        }
        {   // running modulator: table of +1 steps; check the mod counter advances (vibrato widens the spectrum; check pitch drift)
            var nes = MakeFdsNes(IdleBios(), new[] { MakeSide(0) });
            Setup(nes, 1024);
            var m = nes.Mapper;
            m.CpuWrite(0x4087, 0x80);
            for (int i = 0; i < 32; i++) m.CpuWrite(0x4088, 0);   // all "no change"
            m.CpuWrite(0x4084, 0x80 | 32); m.CpuWrite(0x4085, 0);
            m.CpuWrite(0x4086, 0x00); m.CpuWrite(0x4087, 0x01);
            var s = AudioTools.RenderAudio(nes, 30);
            Freq("running modulator with a flat table (no change)", Cpu * 1024 / (65536.0 * 64), s);
        }
        {   // volume envelope: increasing, speed 0, master speed 1 -> +1 gain per 8 cycles
            var nes = MakeFdsNes(IdleBios(), new[] { MakeSide(0) });
            var m = nes.Mapper;
            m.CpuWrite(0x408A, 1);
            m.CpuWrite(0x4080, 0x80 | 0); m.CpuWrite(0x4080, 0x40 | 0);
            for (int i = 0; i < 400; i++) m.CpuCycle();
            Check("volume envelope rises and caps at 32 ($4090 = 0x60)", m.CpuRead(0x4090) == 0x60, $"got {m.CpuRead(0x4090):X2}");
            m.CpuWrite(0x4080, 0x00 | 0);
            for (int i = 0; i < 400; i++) m.CpuCycle();
            Check("volume envelope falls to 0 ($4090 = 0x40)", m.CpuRead(0x4090) == 0x40, $"got {m.CpuRead(0x4090):X2}");
            Check("wave RAM write-protected unless $4089 bit7", WaveProtected(m));
        }
        {   // $4023 bit 1 = 0 holds the wavetable unit in reset (NESdev wiki "FDS audio": "0: reset audio")
            var nes = MakeFdsNes(IdleBios(), new[] { MakeSide(0) });
            Setup(nes, 1024);
            var m = nes.Mapper;
            float Peak(int cycles) { float p = 0; for (int i = 0; i < cycles; i++) { m.CpuCycle(); p = Math.Max(p, Math.Abs(m.ExpansionAudio)); } return p; }
            Check("$4023 = $83: the wave sounds", Peak(20000) > 0.05f);
            m.CpuWrite(0x4023, 0x01);
            Peak(20000);
            Check("$4023 bit 1 = 0: silent, volume gain 0 ($4090 = 0x40)", Peak(1000) < 1e-4f && m.CpuRead(0x4090) == 0x40, $"gain {m.CpuRead(0x4090):X2}");
            m.CpuWrite(0x4080, 0x80 | 32); m.CpuCycle();
            Check("  a gain written while held is zeroed again", m.CpuRead(0x4090) == 0x40);
            Check("  wave RAM stays mapped", (m.CpuRead(0x4045) & 0x3F) != 0);
            m.CpuWrite(0x4023, 0x83); m.CpuWrite(0x4080, 0x80 | 32);
            Check("$4023 = $83 again: the wave sounds", Peak(20000) > 0.05f);
        }
    }

    static bool WaveProtected(Mapper m)
    {
        m.CpuWrite(0x4089, 0x80); m.CpuWrite(0x4045, 0x11);
        m.CpuWrite(0x4089, 0x00); m.CpuWrite(0x4045, 0x22);
        return (m.CpuRead(0x4045) & 0x3F) == 0x11;
    }

    // ---------------------------------------------------------------- real-BIOS scan
    /// <summary>fdstest trace &lt;disk&gt; &lt;frames&gt; [maxLines]: logs $4024/$4025 writes in write mode and disk writes (BIOS from NES_FDS_BIOS).</summary>
    static int TraceRun(string[] a)
    {
        var nes = new Nes(); nes.LoadCartridge(Cartridge.Load(nes, a[2]));
        int frames = int.Parse(a[3]), max = a.Length > 4 ? int.Parse(a[4]) : 200, n = 0;
        FdsMapper.Trace = s => { if (n++ < max) Console.WriteLine(s); };
        for (int f = 0; f < frames; f++) nes.RunFrame();
        return 0;
    }

    static void Dump(string path)
    {
        var sides = FdsDisk.ParseSides(File.ReadAllBytes(path));
        for (int s = 0; s < sides.Length; s++)
        {
            var d = sides[s];
            Console.WriteLine($"side {s}: block1={d[0]} files={d[57]}");
            int p = 58;
            for (int f = 0; f < 40 && p + 16 <= d.Length; f++)
            {
                if (d[p] != 3) { Console.WriteLine($"  @{p}: expected block 3, found {d[p]:X2}"); break; }
                int size = d[p + 13] | (d[p + 14] << 8);
                string nm = Encoding.ASCII.GetString(d, p + 3, 8);
                Console.WriteLine($"  @{p}: file {d[p + 1]} id {d[p + 2]:X2} {nm} size {size} type {d[p + 15]} addr {d[p + 11] | (d[p + 12] << 8):X4}; next block id {d[Math.Min(d.Length - 1, p + 16 + 1 + size)]:X2}");
                p += 16 + 1 + size;
            }
        }
    }

    static int Scan(string[] a)
    {
        var files = new List<string>(); string? bios = null, outPng = null; int frames = 900, cols = 6; bool text = false; string? exportDir = null;
        var presses = new List<(byte b, int from, int to)>(); var sides = new List<(int side, int frame)>();
        for (int i = 2; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--bios": bios = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i]); break;
                case "--out": outPng = a[++i]; break;
                case "--cols": cols = int.Parse(a[++i]); break;
                case "--text": text = true; break;
                case "--export": exportDir = a[++i]; break;
                case "--press": { var p = a[++i].Split('@'); var r = p[1].Split('-'); presses.Add((Convert.ToByte(p[0], 16), int.Parse(r[0]), int.Parse(r[1]))); break; }
                case "--side": { var p = a[++i].Split('@'); sides.Add((int.Parse(p[0]), int.Parse(p[1]))); break; }
                default:
                    if (Directory.Exists(a[i])) files.AddRange(Directory.GetFiles(a[i], "*.fds").OrderBy(x => x));
                    else files.Add(a[i]);
                    break;
            }
        }
        if (bios != null) FdsBios.Override = FdsBios.Extract(File.ReadAllBytes(bios)) ?? throw new InvalidDataException("not a BIOS: " + bios);
        int w = 128, h = 120, rows = (files.Count + cols - 1) / cols;
        var sheet = new uint[cols * w * rows * h];
        for (int n = 0; n < files.Count; n++)
        {
            string name = Path.GetFileName(files[n]);
            try
            {
                var nes = new Nes();
                nes.LoadCartridge(Cartridge.Load(nes, files[n]));
                var fm = (FdsMapper)nes.Mapper;
                long distinct = 0;
                for (int f = 0; f < frames; f++)
                {
                    byte b = 0;
                    foreach (var p in presses) if (f >= p.from && f <= p.to) b |= p.b;
                    nes.Pads[0].Buttons = b;
                    foreach (var s in sides) if (s.frame == f) { if (s.side < 0) fm.Eject(); else fm.SwitchSide(s.side); }
                    nes.RunFrame();
                }
                var fdsSides = nes.Cart!.FdsSides!;
                if (text) { var hx = new StringBuilder(); for (int x = 0; x < 32; x++) hx.Append(nes.Mapper.PpuRead((ushort)(0x2000 + 3 * 32 + x)).ToString("X2") + " "); Console.WriteLine("    row3: " + hx); }
                if (text) for (int y = 0; y < 30; y++) { var sb = new StringBuilder(); for (int x = 0; x < 32; x++) { int t = nes.Mapper.PpuRead((ushort)(0x2000 + y * 32 + x)); sb.Append(t >= 0x20 && t < 0x7F ? (char)t : (char)32); } if (sb.ToString().Trim().Length > 0) Console.WriteLine("    | " + sb.ToString().TrimEnd()); }
                if (exportDir != null && fm.DiskModified) { Directory.CreateDirectory(exportDir); var img = fm.ExportImage(); File.WriteAllBytes(Path.Combine(exportDir, name), img); int rs1 = FdsDisk.RawSizeFor(fdsSides); var orig = FdsDisk.Join(fdsSides.Select(sd => FdsDisk.FromRaw(FdsDisk.ToRaw(sd, rs1, null), 0, rs1)).ToArray(), true); int diff = 0; for (int q = 0; q < img.Length; q++) if (img[q] != orig[q]) diff++; Console.WriteLine($"    exported {name}: {diff} bytes differ from the original"); var hist = new int[(img.Length + 4095) / 4096]; for (int q = 0; q < img.Length; q++) if (img[q] != orig[q]) hist[q / 4096]++; Console.WriteLine("    per-4K diffs: " + string.Join(" ", hist)); }
                var fb = nes.Ppu.FrameBuffer;
                distinct = fb.Distinct().Count();
                int rtLost = 0; { int rs0 = FdsDisk.RawSizeFor(fdsSides); foreach (var sd in fdsSides) { var rr = FdsDisk.ToRaw(sd, rs0, null); var bk = FdsDisk.FromRaw(rr, 0, rs0); for (int q = 0; q < sd.Length; q++) if (sd[q] != bk[q]) rtLost++; } }
                Console.WriteLine($"{n,3} {name,-60} PC={nes.Cpu.PC:X4} colors={distinct,3} side={fm.CurrentSide} modified={fm.DiskModified} roundtripLoss={rtLost}");
                int ox = (n % cols) * w, oy = (n / cols) * h;
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) sheet[(oy + y) * cols * w + ox + x] = fb[(y * 2) * 256 + x * 2];
            }
            catch (Exception e) { Console.WriteLine($"{n,3} {name,-60} ERROR {e.GetType().Name}: {e.Message}"); }
        }
        if (outPng != null) WritePng(sheet, cols * w, rows * h, outPng);
        return 0;
    }

    static void WritePng(uint[] argb, int w, int h, string path)
    {
        var raw = new byte[h * (w * 3 + 1)]; int o = 0;
        for (int y = 0; y < h; y++)
        {
            raw[o++] = 0;
            for (int x = 0; x < w; x++) { uint c = argb[y * w + x]; raw[o++] = (byte)(c >> 16); raw[o++] = (byte)(c >> 8); raw[o++] = (byte)c; }
        }
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(raw);
        using var fs = File.Create(path);
        fs.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13]; BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 2;
        Chunk(fs, "IHDR", ihdr); Chunk(fs, "IDAT", ms.ToArray()); Chunk(fs, "IEND", Array.Empty<byte>());
        static void BE(byte[] b, int i, uint v) { b[i] = (byte)(v >> 24); b[i + 1] = (byte)(v >> 16); b[i + 2] = (byte)(v >> 8); b[i + 3] = (byte)v; }
        static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
            var td = new byte[4 + data.Length]; Encoding.ASCII.GetBytes(type).CopyTo(td, 0); data.CopyTo(td, 4);
            s.Write(td);
            uint c = 0xFFFFFFFF;
            foreach (var b in td) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
            var crc = new byte[4]; BE(crc, 0, ~c); s.Write(crc);
        }
    }
}
