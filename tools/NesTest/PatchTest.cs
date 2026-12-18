using System.IO.Compression;
using NesCore;

/// <summary>IPS / UPS / BPS patcher checks with synthetic patches built by tiny encoders. Usage: patchtest</summary>
static class PatchTest
{
    static int _fail;
    static void Check(bool ok, string what)
    {
        if (!ok) { _fail++; Console.WriteLine("FAIL: " + what); }
    }

    static bool Throws(Func<byte[]> f, string? contains = null)
    {
        try { f(); return false; }
        catch (InvalidDataException ex) { return contains == null || ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase); }
    }

    internal static byte[] MakeRom(int n, int seed)
    {
        var r = new byte[n];
        var rng = new Random(seed);
        rng.NextBytes(r);
        return r;
    }

    public static int Run(string[] a)
    {
        TestIps();
        TestUps();
        TestBps();
        TestCartridgeIntegration();
        _fail += PatchedGameTest.Run();
        Console.WriteLine(_fail == 0 ? "patchtest: all checks passed" : $"patchtest: {_fail} FAILURES");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ IPS
    static void Rec(List<byte> p, int off, byte[] data)
    {
        p.Add((byte)(off >> 16)); p.Add((byte)(off >> 8)); p.Add((byte)off);
        p.Add((byte)(data.Length >> 8)); p.Add((byte)data.Length);
        p.AddRange(data);
    }
    static void RleRec(List<byte> p, int off, int count, byte v)
    {
        p.Add((byte)(off >> 16)); p.Add((byte)(off >> 8)); p.Add((byte)off);
        p.Add(0); p.Add(0); p.Add((byte)(count >> 8)); p.Add((byte)count); p.Add(v);
    }
    static List<byte> IpsStart() => new("PATCH"u8.ToArray());
    static void Eof(List<byte> p) { p.AddRange("EOF"u8.ToArray()); }

    static void TestIps()
    {
        var rom = MakeRom(0x1000, 1);

        // plain + RLE
        var p = IpsStart();
        Rec(p, 0x10, new byte[] { 1, 2, 3 });
        RleRec(p, 0x100, 0x20, 0xAB);
        Eof(p);
        var o = RomPatcher.Apply(rom, p.ToArray());
        var exp = (byte[])rom.Clone();
        exp[0x10] = 1; exp[0x11] = 2; exp[0x12] = 3;
        for (int i = 0; i < 0x20; i++) exp[0x100 + i] = 0xAB;
        Check(o.SequenceEqual(exp), "IPS plain+RLE records");

        // growth: record past the end zero-fills the gap
        p = IpsStart(); Rec(p, 0x1010, new byte[] { 9, 8 }); Eof(p);
        o = RomPatcher.Apply(rom, p.ToArray());
        Check(o.Length == 0x1012 && o[0x1010] == 9 && o[0x1011] == 8 && o[0x1005] == 0 && o.AsSpan(0, 0x1000).SequenceEqual(rom), "IPS growth beyond end");

        // RLE growth
        p = IpsStart(); RleRec(p, 0x1000, 0x10, 0x77); Eof(p);
        o = RomPatcher.Apply(rom, p.ToArray());
        Check(o.Length == 0x1010 && o[0x100F] == 0x77, "IPS RLE growth");

        // truncation extension
        p = IpsStart(); Rec(p, 0, new byte[] { 0x55 }); Eof(p); p.AddRange(new byte[] { 0x00, 0x02, 0x00 });
        o = RomPatcher.Apply(rom, p.ToArray());
        Check(o.Length == 0x200 && o[0] == 0x55 && o[1] == rom[1], "IPS truncation extension");

        // truncation value larger than the file is a no-op shrink (does not grow)
        p = IpsStart(); Eof(p); p.AddRange(new byte[] { 0x01, 0x00, 0x00 });
        Check(RomPatcher.Apply(rom, p.ToArray()).Length == 0x1000, "IPS truncation larger than file leaves size");

        // empty patch
        p = IpsStart(); Eof(p);
        Check(RomPatcher.Apply(rom, p.ToArray()).SequenceEqual(rom), "IPS empty patch is identity");

        // payload containing the bytes "EOF" must not end the patch; record at offset where data = 'E','O','F'
        p = IpsStart(); Rec(p, 0x20, "EOF"u8.ToArray()); Rec(p, 0x30, new byte[] { 7 }); Eof(p);
        o = RomPatcher.Apply(rom, p.ToArray());
        Check(o[0x20] == 'E' && o[0x21] == 'O' && o[0x22] == 'F' && o[0x30] == 7, "IPS payload 'EOF' is data");

        // a record whose offset is exactly 0x454F46 is indistinguishable from EOF: terminates the patch
        p = IpsStart(); Rec(p, 0x20, new byte[] { 1 }); p.AddRange("EOF"u8.ToArray());
        o = RomPatcher.Apply(rom, p.ToArray());
        Check(o[0x20] == 1 && o.Length == 0x1000, "IPS offset 0x454F46 is treated as EOF");

        // errors
        p = IpsStart(); Rec(p, 0, new byte[] { 1 });
        Check(Throws(() => RomPatcher.Apply(rom, p.ToArray()), "EOF"), "IPS missing EOF rejected");
        p = IpsStart(); p.AddRange(new byte[] { 0, 0, 1, 0, 5, 1, 2 });
        Check(Throws(() => RomPatcher.Apply(rom, p.ToArray()), "truncated"), "IPS truncated record rejected");
        Check(Throws(() => RomPatcher.Apply(rom, new byte[] { 1, 2, 3, 4, 5, 6 }), "Unknown"), "unknown format rejected");
    }

    // ------------------------------------------------------------------ varint / crc helpers
    static void PutVar(List<byte> o, ulong d)
    {
        while (true)
        {
            byte x = (byte)(d & 0x7F);
            d >>= 7;
            if (d == 0) { o.Add((byte)(0x80 | x)); break; }
            o.Add(x);
            d--;
        }
    }
    static void PutU32(List<byte> o, uint v) { o.Add((byte)v); o.Add((byte)(v >> 8)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 24)); }
    static byte[] Finish(List<byte> p, uint inCrc, uint outCrc)
    {
        PutU32(p, inCrc); PutU32(p, outCrc);
        PutU32(p, RomPatcher.Crc32(p.ToArray()));
        return p.ToArray();
    }

    // ------------------------------------------------------------------ UPS
    internal static byte[] BuildUps(byte[] inp, byte[] outp)
    {
        var p = new List<byte>("UPS1"u8.ToArray());
        PutVar(p, (ulong)inp.Length); PutVar(p, (ulong)outp.Length);
        int pos = 0, n = Math.Max(inp.Length, outp.Length);
        byte In(int i) => i < inp.Length ? inp[i] : (byte)0;
        byte Out(int i) => i < outp.Length ? outp[i] : (byte)0;
        int s = 0;
        while (s < n)
        {
            if (In(s) == Out(s)) { s++; continue; }
            int e = s;
            while (e < n && In(e) != Out(e)) e++;
            PutVar(p, (ulong)(s - pos));
            for (int i = s; i < e; i++) p.Add((byte)(In(i) ^ Out(i)));
            p.Add(0);
            pos = e + 1;
            s = e + 1;
        }
        return Finish(p, RomPatcher.Crc32(inp), RomPatcher.Crc32(outp));
    }

    static void TestUps()
    {
        var rom = MakeRom(0x2000, 2);
        var target = (byte[])rom.Clone();
        target[0] ^= 0xFF; target[1] ^= 0x01; target[0x500] ^= 0x80; target[0x1FFF] ^= 0x33;
        var patch = BuildUps(rom, target); var patch1 = patch;
        Check(RomPatcher.Apply(rom, patch).SequenceEqual(target), "UPS apply");
        Check(RomPatcher.Apply(target, patch).SequenceEqual(rom), "UPS reverse apply");

        // size growth
        var big = new byte[0x2100]; Array.Copy(target, big, target.Length); big[0x20FF] = 0x42; big[0x2050] = 1;
        patch = BuildUps(rom, big);
        Check(RomPatcher.Apply(rom, patch).SequenceEqual(big), "UPS growth");
        // shrink
        var small = new byte[0x1800]; Array.Copy(rom, small, small.Length); small[5] ^= 0x10;
        patch = BuildUps(rom, small);
        Check(RomPatcher.Apply(rom, patch).SequenceEqual(small), "UPS shrink");

        // wrong ROM
        var other = MakeRom(0x2000, 3);
        Check(Throws(() => RomPatcher.Apply(other, patch), "not for this ROM"), "UPS wrong input CRC rejected");
        // corrupt patch body
        var bad = (byte[])patch.Clone(); bad[8] ^= 1;
        Check(Throws(() => RomPatcher.Apply(rom, bad), "patch crc") || Throws(() => RomPatcher.Apply(rom, bad)), "UPS corrupt patch rejected");
        // output CRC mismatch: re-sign a patch whose xor data was altered
        var p = new List<byte>(patch1[..^12]);
        p[p.Count - 2] ^= 0x01;
        var forged = Finish(p, RomPatcher.Crc32(rom), BitConverter.ToUInt32(patch1, patch1.Length - 8));
        try { RomPatcher.Apply(rom, forged); Check(false, "UPS forged accepted"); } catch (InvalidDataException ex) { Check(ex.Message.Contains("output CRC"), "UPS forged: " + ex.Message); }
    }

    // ------------------------------------------------------------------ BPS
    sealed class BpsBuilder
    {
        readonly byte[] _src;
        readonly List<byte> _p = new();
        readonly List<byte> _t = new();
        long _srcRel, _tgtRel;
        public BpsBuilder(byte[] src) { _src = src; }
        void Act(int cmd, int len) => PutVar(_p, (ulong)(((len - 1) << 2) | cmd));
        static void PutSigned(List<byte> p, long d) => PutVar(p, (ulong)((Math.Abs(d) << 1) | (d < 0 ? 1L : 0L)));
        public BpsBuilder SourceRead(int len)
        {
            Act(0, len);
            for (int i = 0; i < len; i++) _t.Add(_src[_t.Count]);
            return this;
        }
        public BpsBuilder TargetRead(params byte[] data)
        {
            Act(1, data.Length); _p.AddRange(data); _t.AddRange(data);
            return this;
        }
        public BpsBuilder SourceCopy(int abs, int len)
        {
            Act(2, len); PutSigned(_p, abs - _srcRel);
            for (int i = 0; i < len; i++) _t.Add(_src[abs + i]);
            _srcRel = abs + len;
            return this;
        }
        public BpsBuilder TargetCopy(int abs, int len)
        {
            Act(3, len); PutSigned(_p, abs - _tgtRel);
            for (int i = 0; i < len; i++) _t.Add(_t[abs + i]); // may overlap the bytes being written
            _tgtRel = abs + len;
            return this;
        }
        public (byte[] patch, byte[] target) Build(string meta = "")
        {
            var head = new List<byte>("BPS1"u8.ToArray());
            PutVar(head, (ulong)_src.Length); PutVar(head, (ulong)_t.Count); PutVar(head, (ulong)meta.Length);
            head.AddRange(System.Text.Encoding.UTF8.GetBytes(meta));
            head.AddRange(_p);
            var tgt = _t.ToArray();
            return (Finish(head, RomPatcher.Crc32(_src), RomPatcher.Crc32(tgt)), tgt);
        }
    }

    static void TestBps()
    {
        var rom = MakeRom(0x400, 4);
        var (patch, target) = new BpsBuilder(rom)
            .SourceRead(0x10)                        // 0: keep
            .TargetRead(1, 2, 3, 4, 5)               // 1: literal
            .SourceCopy(0x200, 0x20)                 // 2: copy from elsewhere in source
            .TargetCopy(0x12, 0x30)                  // 3: copy from earlier target (overlapping: 0x30 > distance)
            .SourceCopy(0x100, 8)                    // negative relative offset (0x100 < 0x220)
            .TargetCopy(2, 5)                        // negative relative offset in target space
            .SourceRead(0x20)
            .Build("test metadata");
        Check(RomPatcher.Apply(rom, patch).SequenceEqual(target), "BPS all four actions");
        Check(target.Length == 0x10 + 5 + 0x20 + 0x30 + 8 + 5 + 0x20, "BPS builder sanity");

        // long run (multi-byte varints)
        var big = MakeRom(0x30000, 5);
        var (p2, t2) = new BpsBuilder(big).SourceRead(0x20000).TargetRead(0xAA).SourceCopy(0x100, 0x10000).Build();
        Check(RomPatcher.Apply(big, p2).SequenceEqual(t2), "BPS large varints");

        var other = MakeRom(0x400, 6);
        Check(Throws(() => RomPatcher.Apply(other, patch), "not for this ROM"), "BPS wrong source CRC rejected");
        var bad = (byte[])patch.Clone(); bad[20] ^= 0x04;
        Check(Throws(() => RomPatcher.Apply(rom, bad), "patch"), "BPS corrupt patch CRC rejected");
        // re-signed patch with wrong target CRC
        var body = new List<byte>(patch[..^12]);
        var forged = Finish(body, RomPatcher.Crc32(rom), 0xDEADBEEF);
        Check(Throws(() => RomPatcher.Apply(rom, forged), "output CRC"), "BPS target CRC mismatch rejected");
        // truncated patch
        Check(Throws(() => RomPatcher.Apply(rom, patch[..10])), "BPS truncated patch rejected");
    }

    // ------------------------------------------------------------------ Cartridge integration (zip, sibling files)
    static void TestCartridgeIntegration()
    {
        var rom = CheatTest.SyntheticRom();
        var ips = IpsStart();
        Rec(ips, 16 + 0x123, new byte[] { 0xDE, 0xAD });   // iNES header is part of the patched file
        Eof(ips);

        var nes = new Nes();
        var c = Cartridge.Load(nes, rom, "game.nes", ips.ToArray(), "x.ips");
        Check(c.PatchedWith == "x.ips" && c.Prg[0x123] == 0xDE && c.Prg[0x124] == 0xAD, "explicit patch applied");

        // patch changing the header: set mapper nibble -> unsupported mapper would throw; instead flip mirroring bit in byte 6
        var hp = IpsStart(); Rec(hp, 6, new byte[] { 1 }); Eof(hp);
        c = Cartridge.Load(nes, rom, "game.nes", hp.ToArray(), "h.ips");
        Check(c.Mirroring == MirrorMode.Vertical, "patch can modify the iNES header");

        // explicit bad patch throws
        var wrong = MakeRom(100, 9);
        var bps = new BpsBuilder(wrong).SourceRead(100).Build().patch;
        bool threw = false;
        try { Cartridge.Load(nes, rom, "game.nes", bps, "bad.bps"); } catch (InvalidDataException) { threw = true; }
        Check(threw, "explicit non-matching patch throws");

        // zip with a patch entry
        byte[] Zip(params (string, byte[])[] entries)
        {
            var ms = new MemoryStream();
            using (var za = new ZipArchive(ms, ZipArchiveMode.Create, true))
                foreach (var (n, d) in entries)
                {
                    var e = za.CreateEntry(n);
                    using var s = e.Open();
                    s.Write(d);
                }
            return ms.ToArray();
        }
        var zip = Zip(("game.nes", rom), ("fix.ips", ips.ToArray()));
        c = Cartridge.Load(nes, zip, "game.zip");
        Check(c.PatchedWith == "fix.ips" && c.Prg[0x123] == 0xDE, "patch entry inside zip auto-applied");

        // auto patch that does not fit -> ROM loads unpatched with a warning
        var zip2 = Zip(("game.nes", rom), ("wrong.bps", bps));
        c = Cartridge.Load(nes, zip2, "game.zip");
        Check(c.PatchedWith == null && c.PatchWarning != null && c.Prg[0x123] == rom[16 + 0x123], "bad auto patch falls back to unpatched ROM with warning");

        // sibling file on disk
        string dir = Path.Combine(Path.GetTempPath(), "nespatchtest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string romPath = Path.Combine(dir, "game.nes");
            File.WriteAllBytes(romPath, rom);
            c = Cartridge.Load(nes, romPath);
            Check(c.PatchedWith == null, "no sibling patch -> unpatched");
            File.WriteAllBytes(Path.Combine(dir, "game.ips"), ips.ToArray());
            c = Cartridge.Load(nes, romPath);
            Check(c.PatchedWith == "game.ips" && c.Prg[0x123] == 0xDE, "sibling game.ips auto-applied");
            File.Delete(Path.Combine(dir, "game.ips"));
            File.WriteAllBytes(Path.Combine(dir, "game.nes.zip"), zip);
            string zipPath = Path.Combine(dir, "pack.zip");
            File.WriteAllBytes(zipPath, Zip(("game.nes", rom)));
            File.WriteAllBytes(Path.Combine(dir, "pack.ips"), ips.ToArray());
            c = Cartridge.Load(nes, zipPath);
            Check(c.PatchedWith == "pack.ips" && c.Prg[0x123] == 0xDE, "sibling patch next to zip applied after unzip");
        }
        finally { Directory.Delete(dir, true); }
    }
}
