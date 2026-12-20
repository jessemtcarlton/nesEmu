using NesCore;

// Unit checks of the built-in BIOS: the build check, the documented behaviour of the calls, and (when the original BIOS is
// available through NES_FDS_BIOS) a black-box comparison of every call with the original on the same inputs.
static partial class FdsBiosTest
{
    static int _fail;
    static int _diffs;
    static string? _only;

    static void Check(string name, bool ok, string detail = "")
    {
        if (!ok) _fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  " + detail : "")}");
    }

    // ---------------------------------------------------------------- disks

    /// <summary>One file: ID, load address, data, type (0 PRG, 1 CHR, 2 nametable).</summary>
    sealed record DiskFile(int Id, int Addr, byte[] Data, int Type = 0, string Name = "FILE");

    static byte[] Side(int side, int bootId, int count, params DiskFile[] files) => SideWithId(side, bootId, count, null, files);

    /// <summary>A compact side: block 1 (game "TST", maker 1, side/disk numbers), block 2 with <paramref name="count"/>, the files.</summary>
    static byte[] SideWithId(int side, int bootId, int count, byte[]? id, params DiskFile[] files)
    {
        var s = new byte[FdsDisk.SideSize];
        int p = 0;
        s[p++] = 1;
        foreach (char c in "*NINTENDO-HVC*") s[p++] = (byte)c;
        var diskId = id ?? [0x01, (byte)'T', (byte)'S', (byte)'T', 0x20, 0x00, (byte)side, 0x00, 0x00, 0x00];
        diskId.CopyTo(s, p); p += 10;
        s[p++] = (byte)bootId;
        for (int i = 0; i < 5; i++) s[p++] = 0xFF;
        while (p < 56) s[p++] = 0;
        s[p++] = 2; s[p++] = (byte)count;
        for (int f = 0; f < files.Length; f++)
        {
            var fl = files[f];
            s[p++] = 3; s[p++] = (byte)f; s[p++] = (byte)fl.Id;
            foreach (char c in (fl.Name + f).PadRight(8)[..8]) s[p++] = (byte)c;
            s[p++] = (byte)fl.Addr; s[p++] = (byte)(fl.Addr >> 8);
            s[p++] = (byte)fl.Data.Length; s[p++] = (byte)(fl.Data.Length >> 8);
            s[p++] = (byte)fl.Type;
            s[p++] = 4;
            fl.Data.CopyTo(s, p); p += fl.Data.Length;
        }
        return s;
    }

    static byte[] Bytes(int n, int seed)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b);
        return b;
    }

    static readonly byte[] AnyId = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
    static readonly byte[] TstId = [0x01, (byte)'T', (byte)'S', (byte)'T', 0x20, 0x00, 0x00, 0x00, 0x00, 0x00];

    // ---------------------------------------------------------------- the comparison

    static byte[]? _original;

    /// <summary>Runs <paramref name="call"/> on both BIOSes after the same <paramref name="setup"/>; reports what differs.</summary>
    static void Same(string name, byte[][] sides, Action<Rig> setup, Func<Rig, Outcome> call, string regs, int[]? scratch = null,
        bool io = true, bool cycles = false)
    {
        if (_original == null || (_only != null && !name.Contains(_only, StringComparison.OrdinalIgnoreCase))) return;
        var rs = new Rig(_original, sides); var ro = new Rig(Ours(), sides);
        setup(rs); setup(ro);
        var a = call(rs); var b = call(ro);
        var d = Differences(a, b, regs, scratch, io, cycles);
        if (d.Count == 0) Console.WriteLine($"SAME  {name}");
        else { _diffs++; Console.WriteLine($"DIFF  {name}\n        " + string.Join("\n        ", d)); }
    }

    static readonly int[] Zp0to0F = Enumerable.Range(0, 16).ToArray();
    static int[] Zp(params int[] a) => a;

    static void FillRam(Rig r, int seed)
    {
        var rnd = new Random(seed);
        for (int i = 0x200; i < 0x800; i++) r.Nes.Poke((ushort)i, (byte)rnd.Next(256));
        for (int i = 0x10; i < 0xF0; i++) r.Nes.Poke((ushort)i, (byte)rnd.Next(256));
    }

    static void Compare()
    {
        byte[][] blank = [Side(0, 0, 0)];
        // ---- timing and mask helpers
        Same("Delay131", blank, _ => { }, r => r.Call(0xE149, 1, 2, 3), "AXYCZN", cycles: true);
        foreach (int y in new[] { 1, 7, 0 })
            Same($"Delayms Y={y}", blank, _ => { }, r => r.Call(0xE153, 0x55, 0, (byte)y), "AXYCZ", cycles: true);
        foreach (var (n, a) in new[] { ("DisPFObj", 0xE161), ("EnPFObj", 0xE16B), ("DisObj", 0xE171), ("EnObj", 0xE178), ("DisPF", 0xE17E), ("EnPF", 0xE185) })
            foreach (int m in new[] { 0x00, 0x1E, 0x7F })
                Same($"{n} $FE={m:X2}", blank, r => r.Poke(0xFE, m), r => r.Call(a, 0x11, 0x22, 0x33), "AXY", cycles: true);
        Same("VINTWait", blank, r => { r.Poke(0xFF, 0x10); r.Poke(0x100, 0xC0, 0x80); }, r => r.Call(0xE1B2, 0x5A, 0x6B, 0x7C), "AXYI");
        Same("SpriteDMA", blank, r => FillRam(r, 1), r => r.Call(0xE9C8, 9, 8, 7), "XY", cycles: true);
        Same("SetScroll", blank, r => r.Poke(0xFC, 0x12, 0x34, 0x06, 0x91), r => r.Call(0xEAEA, 1, 2, 3), "XY", cycles: true);
        Same("JumpEngine", blank, _ => { }, r => r.Call(0xEAFD, 1, 0, 0, [0x00, 0x70, 0x09, 0x60, 0x00, 0x70]), "", Zp(0, 1));
        // ---- controllers
        foreach (int seed in new[] { 1, 2, 3 })
        {
            byte p1 = (byte)(seed * 0x35), p2 = (byte)(seed * 0x5B);
            void Pads(Rig r) { FillRam(r, seed); r.Nes.Pads[0].Buttons = p1; r.Nes.Pads[1].Buttons = p2; r.Poke(0xFB, 0); }
            foreach (var (n, a) in new[] { ("ReadPads", 0xE9EB), ("OrPads", 0xEA0D), ("ReadDownPads", 0xEA1A), ("ReadOrDownPads", 0xEA1F),
                ("ReadDownVerifyPads", 0xEA36), ("ReadOrDownVerifyPads", 0xEA4C), ("ReadDownExpPads", 0xEA68) })
                Same($"{n} #{seed}", blank, Pads, r => r.Call(a, 0x44, 0x55, 0x66), "Y");
        }
        // ---- numbers
        foreach (int seed in new[] { 1, 2, 3, 4 })
            foreach (int y in new[] { 2, 3 })
                Same($"Random seed {seed} Y={y}", blank, r => FillRam(r, seed), r => r.Call(0xE9B1, 0, 0x40, (byte)y), "", Zp(0));
        foreach (int seed in new[] { 1, 2, 3 })
            Same($"CounterLogic #{seed}", blank, r => { var rnd = new Random(seed); for (int i = 0x20; i < 0x26; i++) r.Poke(i, rnd.Next(seed == 1 ? 1 : 10)); },
                r => r.Call(0xE9D3, 0x23, 0x20, 0x25), "AXY", Zp(0));
        foreach (var (y, x) in new[] { (0, 0), (0x37, 0x95), (0xEF, 0xFF), (0x80, 0x08) })
            Same($"Pixel2NamConv Y={y:X2} X={x:X2}", blank, r => r.Poke(2, y, x), r => r.Call(0xE97D, 1, 2, 3), "XY");
        foreach (var (h, l) in new[] { (0x20, 0x00), (0x21, 0x5A), (0x23, 0xBF), (0x22, 0xE1) })
            Same($"Nam2PixelConv {h:X2}{l:X2}", blank, r => r.Poke(0, h, l), r => r.Call(0xE997, 1, 2, 3), "XY");
        // ---- fills
        foreach (var (v, x, y) in new[] { (0x00, 0x04, 0x05), (0xA5, 0x02, 0x02), (0x3C, 0x06, 0x07) })
            Same($"MemFill A={v:X2} pages {x:X2}-{y:X2}", blank, r => FillRam(r, 5), r => r.Call(0xEAD2, (byte)v, (byte)x, (byte)y), "", Zp(0, 1));
        foreach (var (a, x, y) in new[] { (0x20, 0x24, 0x55), (0x24, 0x00, 0xAA), (0x28, 0x7E, 0x01), (0x00, 0xFF, 0x02), (0x10, 0x5A, 0x01) })
            Same($"VRAMFill A={a:X2} X={x:X2} Y={y:X2}", blank, r => r.Poke(0xFF, 0x14), r => r.Call(0xEA84, (byte)a, (byte)x, (byte)y), "AXYCZN", Zp(0, 1, 2));
        // ---- VRAM structures and the buffer
        byte[] sub = [0x24, 0x00, 0xDE, 0xAA, 0x60];
        byte[] main = [0x20, 0x00, 0x04, 0x1D, 0x0E, 0x1C, 0x1D, 0x4C, 0x40, 0x61, 0x20, 0x40, 0x40, 0x77, 0x21, 0x00, 0x00,
            .. Enumerable.Range(0, 64).Select(i => (byte)i), 0x3F, 0x00, 0x84, 0x0F, 0x30, 0x21, 0x11, 0xFF];
        Same("VRAMStructWrite with sub-structure, fill, +32, length 0", blank,
            r => { r.PokeBytes(0x6140, sub); r.PokeBytes(0x6200, main); r.Poke(0xFF, 0x10); }, r => r.Call(0xE7BB, 0, 0, 0, [0x00, 0x62]), "AYCZN", Zp(0, 1));
        Same("FetchDirectPtr from a game routine", blank, r => r.Poke(0x6100, 0x20, 0x44, 0xE8, 0x60), r => r.Call(0x6100, 0, 0, 0, [0x34, 0x12]), "", Zp(5, 6));
        foreach (int seed in new[] { 1, 2 })
            Same($"WriteVRAMBuffer #{seed}", blank, r =>
            {
                var rnd = new Random(seed); int p = 0x302;
                for (int s = 0; s < 3; s++)
                {
                    int len = rnd.Next(1, 20);
                    r.Poke(p, 0x20 + rnd.Next(4), rnd.Next(256), len); p += 3;
                    for (int i = 0; i < len; i++) r.Poke(p++, rnd.Next(256));
                }
                r.Poke(p, 0xFF); r.Poke(0x300, 0x7D, p - 0x302); r.Poke(0xFF, 0x14);
            }, r => r.Call(0xE86A, 1, 2, 3), "");
        foreach (int fill in new[] { 0, 0x50, 0x70, 0x76, 0x77, 0x78 })
            Same($"PrepareVRAMString with $0301={fill:X2}", blank,
                r => { FillRam(r, fill); r.Poke(0x300, 0x7D, fill); r.Poke(0x6300, Enumerable.Range(1, 9).ToArray()); },
                r => r.Call(0xE8D2, 0x21, 0x40, 6, [0x00, 0x63]), "", Zp0to0F);
        foreach (int fill in new[] { 0, 0x60, 0x70 })
            Same($"PrepareVRAMStrings 3x4 with $0301={fill:X2}", blank,
                r => { FillRam(r, fill); r.Poke(0x300, 0x7D, fill); r.Poke(0x6300, [0x34, .. Enumerable.Range(1, 12)]); },
                r => r.Call(0xE8E1, 0x22, 0x08, 0, [0x00, 0x63]), "", Zp0to0F);
        foreach (int fill in new[] { 0, 0x76 })
            Same($"E8DB (PrepareVRAMString from $00-$04) with $0301={fill:X2}", blank,
                r => { FillRam(r, fill); r.Poke(0x300, 0x7D, fill); r.Poke(0x6300, Enumerable.Range(1, 9).ToArray()); r.Poke(0, 0x00, 0x63, 0x40, 0x21, 6); },
                r => r.Call(0xE8DB), "AXY", Zp0to0F.Except([0, 1, 2, 3, 4]).ToArray());
        Same("ReadVRAMBuffer", blank, r =>
        {
            for (int i = 0; i < 32; i++) r.Vram(0x2100 + i, (byte)(i * 7));
            r.Poke(0x340, 0x21, 0x03, 0, 0x21, 0x1F, 0, 0x21, 0x10, 0);
        }, r => r.Call(0xE8B3, 0, 0x40, 3), "", Zp0to0F);
        foreach (var (hi, lo) in new[] { (0x21, 0x1F), (0x22, 0x00) })
            Same($"GetVRAMBufferByte {hi:X2}{lo:X2}", blank, r => { r.Poke(0x340, 0x21, 0x03, 0x99, 0x21, 0x1F, 0x88, 0, 0, 0); r.Poke(0, hi, lo); },
                r => r.Call(0xE94F, 0, 0x40, 3), "ACXYZN", Zp0to0F.Skip(2).ToArray());
        foreach (int y in new[] { 1, 2 })
            Same($"GetVRAMBufferByte entry {y}", blank, r => { r.Poke(0x340, 0x21, 0x03, 0x99, 0x21, 0x1F, 0x88, 0, 0, 0); r.Poke(0, 0x21, 0x1F); },
                r => r.Call(0xE94F, 0, 0x40, (byte)y), "ACXYZN", Zp0to0F.Skip(2).ToArray());
        // ---- tiles and objects
        foreach (int flags in new[] { 0x00, 0x10, 0x04, 0x05, 0x08, 0x09, 0x0C, 0x0D, 0x02, 0x06, 0x0A, 0x0E, 0x0F })
            Same($"LoadTileset flags {flags:X2}", blank, r =>
            {
                r.PokeBytes(0x6400, Bytes(64, flags));
                for (int i = 0; i < 64; i++) r.Vram(0x1100 + i, (byte)(i * 13));
            }, r => r.Call(0xEBAF, (byte)(flags | 0x40), 3, 0x11, [0x00, 0x64]), "", Zp0to0F);
        foreach (var (draw, size, ptr, frame, flip) in new[] { (0, 0x33, 0x0010, 1, 0), (0, 0x32, 0x6500, 2, 0), (0, 0x23, 0x0040, 0, 0x10),
            (0, 0x22, 0x0040, 0, 0x01), (0, 0x22, 0x6500, 1, 0x11), (0x80, 0x22, 0x0040, 0, 0), (0x05, 0x22, 0x0040, 0, 0) })
            Same($"UploadObject draw {draw:X2} size {size:X2} tiles {ptr:X4} frame {frame} flips {flip:X2}", blank, r =>
            {
                FillRam(r, size + frame);
                r.Poke(0x6500, Enumerable.Range(0x30, 32).ToArray());
                r.Poke(0x6600, draw, 0x40, 0x99, 0x60, 0x77, frame, ptr >> 8, ptr & 0xFF, flip, 0x02, size, 0x10, 0x5A, 0xA5);
                r.Poke(0, 0x00, 0x66);
            }, r => r.Call(0xEC22, 1, 2, 3), "X", Zp0to0F.Append(0x0C).ToArray());

        // ---- disk
        var f0 = new DiskFile(0, 0x6000, Bytes(300, 1));
        var f1 = new DiskFile(1, 0x0400, Bytes(40, 2));
        var f2 = new DiskFile(2, 0x1000, Bytes(64, 3), 1);
        var f3 = new DiskFile(5, 0x2400, Bytes(80, 4), 2);
        var f4 = new DiskFile(7, 0x6800, Bytes(16, 5));
        byte[][] disk = [Side(0, 2, 5, f0, f1, f2, f3, f4), Side(1, 0, 1, new DiskFile(0, 0x7000, Bytes(20, 6)))];
        void Prep(Rig r) { FillRam(r, 9); r.Poke(0xFF, 0x10); r.Poke(0x100, 0xC0, 0x80); r.PokeBytes(0x6F00, TstId); r.PokeBytes(0x6F10, AnyId); }
        Outcome Load(Rig r, byte[] list, int idAddr = 0x6F00) { r.PokeBytes(0x6F20, list); return r.Call(0xE1F8, 0, 0, 0, [(byte)idAddr, (byte)(idAddr >> 8), 0x20, 0x6F], diskIo: false); }
        Same("LoadFiles boot list ($FF)", disk, Prep, r => Load(r, [0xFF]), "AY", Zp0to0F, io: false);
        Same("LoadFiles IDs 1,5,7", disk, Prep, r => Load(r, [1, 5, 7, 0xFF]), "AY", Zp0to0F, io: false);
        Same("LoadFiles ID 2 (CHR)", disk, Prep, r => Load(r, [2, 0xFF]), "AY", Zp0to0F, io: false);
        Same("LoadFiles missing ID", disk, Prep, r => Load(r, [9, 0xFF]), "AY", Zp0to0F, io: false);
        Same("LoadFiles any disk ID", disk, Prep, r => Load(r, [0, 0xFF], 0x6F10), "AY", Zp0to0F, io: false);
        for (int field = 0; field < 10; field++)
        {
            int fi = field;
            Same($"LoadFiles disk ID byte {fi} wrong", disk, r => { Prep(r); r.Poke(0x6F00 + fi, TstId[fi] ^ 0x41); }, r => Load(r, [0, 0xFF]), "AY", Zp0to0F, io: false);
        }
        Same("LoadFiles no disk", disk, r => { Prep(r); r.Fds.Eject(); }, r => Load(r, [0, 0xFF]), "AY", Zp0to0F, io: false);
        foreach (int addr in new[] { 0x0100, 0x0200, 0x07E0, 0x0800, 0x0A00, 0x11F0, 0x1200, 0x17E0, 0x1800, 0x1A00, 0x1D80, 0x1FF0, 0x5FF0, 0xFFF0, 0xFFE0 })
        {
            byte[][] d1 = [Side(0, 0, 1, new DiskFile(0, addr, Bytes(32, addr)))];
            Same($"LoadFiles to ${addr:X4} (32 bytes)", d1, Prep, r => Load(r, [0, 0xFF]), "AY", Zp0to0F, io: false);
        }
        byte[][] hidden = [Side(0, 0, 1, f0, f4)];
        Same("LoadFiles hidden file past the count", hidden, Prep, r => Load(r, [7, 0xFF]), "AY", Zp0to0F, io: false);
        Same("GetDiskInfo", disk, Prep, r => r.Call(0xE32A, 0, 0, 0, [0x00, 0x05]), "A", Zp0to0F, io: false);
        var hdr = new byte[] { 0x09, (byte)'S', (byte)'A', (byte)'V', (byte)'E', (byte)'D', (byte)'A', (byte)'T', (byte)'A', 0x00, 0x68, 0x20, 0x00, 0x00, 0x00, 0x65, 0x00 };
        void PrepW(Rig r) { Prep(r); r.PokeBytes(0x6F40, hdr); r.PokeBytes(0x6500, Bytes(32, 77)); }
        Same("AppendFile", disk, PrepW, r => r.Call(0xE237, 0, 0, 0, [0x00, 0x6F, 0x40, 0x6F]), "A", Zp0to0F, io: false);
        Same("WriteFile at 2", disk, PrepW, r => r.Call(0xE239, 2, 0, 0, [0x00, 0x6F, 0x40, 0x6F]), "A", Zp0to0F, io: false);
        Same("WriteFile at 5", disk, PrepW, r => r.Call(0xE239, 5, 0, 0, [0x00, 0x6F, 0x40, 0x6F]), "A", Zp0to0F, io: false);
        Same("WriteFile from VRAM", disk, r => { PrepW(r); r.Poke(0x6F50, 0x01); for (int i = 0; i < 32; i++) r.Vram(0x2000 + i, (byte)(i + 3)); r.Poke(0x6F4E, 0x00, 0x20); },
            r => r.Call(0xE239, 1, 0, 0, [0x00, 0x6F, 0x40, 0x6F]), "A", Zp0to0F, io: false);
        Same("WriteFile wrong disk", disk, r => { PrepW(r); r.Poke(0x6F01, 0x58); }, r => r.Call(0xE239, 1, 0, 0, [0x00, 0x6F, 0x40, 0x6F]), "A", Zp0to0F, io: false);
        foreach (var (n, a, v) in new[] { ("CheckFileCount 3", 0xE2B7, 3), ("CheckFileCount 6", 0xE2B7, 6), ("AdjustFileCount 2", 0xE2BB, 2),
            ("AdjustFileCount 6", 0xE2BB, 6), ("SetFileCount1 3", 0xE301, 3), ("SetFileCount 1", 0xE305, 1) })
            Same(n, disk, Prep, r => r.Call(a, (byte)v, 0, 0, [0x00, 0x6F]), "A", Zp0to0F, io: false);
        // the undocumented entries Tobidase Daisakusen's own loader uses (the whole loader is covered by fdsbiostest compat)
        Same("FetchDiskPtrs (E3E7) from a loader", disk, r => r.Poke(0x6110, 0x20, 0xE7, 0xE3, 0x60), r => r.Call(0x6110, 0xFF, 0x33, 0x77, [0x11, 0x22, 0x33, 0x44]), "AXY", Zp(4, 5, 6));
        foreach (int fa in new[] { 0x2E, 0x26, 0x6D })
            Same($"DiskEnd (E778) with $FA={fa:X2}", disk, r => r.Poke(0xFA, fa), r => r.Call(0xE778, 0x55, 0x33, 0x77), "AXYZNI");
    }

    // ---------------------------------------------------------------- documented behaviour of ours

    static void Documented()
    {
        var bios = FdsBios.BuiltIn;
        Check("vectors: NMI $E18B, reset $EE24, IRQ $E1C7", bios[0x1FFA] == 0x8B && bios[0x1FFB] == 0xE1 && bios[0x1FFC] == 0x24 && bios[0x1FFD] == 0xEE
            && bios[0x1FFE] == 0xC7 && bios[0x1FFF] == 0xE1);
        var f0 = new DiskFile(0, 0x6000, Bytes(300, 1));
        var f1 = new DiskFile(1, 0x0400, Bytes(40, 2));
        var f2 = new DiskFile(2, 0x1000, Bytes(64, 3), 1);
        byte[][] disk = [Side(0, 1, 3, f0, f1, f2)];
        {
            var r = new Rig(bios, disk);
            r.Poke(0x100, 0xC0, 0x80); r.PokeBytes(0x6F00, TstId); r.Poke(0x6F20, 1, 2, 0xFF); r.Poke(0xFF, 0x10);
            var o = r.Call(0xE1F8, 0, 0, 0, [0x00, 0x6F, 0x20, 0x6F]);
            Check("LoadFiles: A = 0, Y = 2 files", o.A == 0 && o.Y == 2 && (o.P & 2) != 0, $"A={o.A:X2} Y={o.Y}");
            Check("LoadFiles: PRG file in RAM", o.Ram.AsSpan(0x400, 40).SequenceEqual(f1.Data));
            Check("LoadFiles: CHR file in VRAM", o.Vram.AsSpan(0x1000, 64).SequenceEqual(f2.Data));
            Check("LoadFiles: file 0 not asked for, not loaded", !o.PrgRam.AsSpan(0, 300).SequenceEqual(f0.Data));
            Check("LoadFiles: $0101 kept", o.Ram[0x101] == 0x80);
        }
        {
            var r = new Rig(bios, disk);
            r.Poke(0x100, 0xC0, 0x80); r.PokeBytes(0x6F00, TstId); r.Poke(0x6F05, 0x03); r.Poke(0x6F20, 1, 0xFF);
            var o = r.Call(0xE1F8, 0, 0, 0, [0x00, 0x6F, 0x20, 0x6F]);
            Check("LoadFiles: wrong game version -> error $06", o.A == 0x06, $"A={o.A:X2}");
        }
        {
            var r = new Rig(bios, disk);
            r.Poke(0x100, 0xC0, 0x80); r.PokeBytes(0x6F00, TstId); r.Poke(0x6F20, 0xFF);
            var o = r.Call(0xE1F8, 0, 0, 0, [0x00, 0x6F, 0x20, 0x6F]);
            Check("LoadFiles: $FF list loads IDs up to the boot code", o.A == 0 && o.Y == 2 && o.PrgRam.AsSpan(0, 300).SequenceEqual(f0.Data), $"A={o.A:X2} Y={o.Y}");
        }
        {
            var r = new Rig(bios, disk);
            var hdr = new byte[] { 0x09, (byte)'S', (byte)'A', (byte)'V', (byte)'E', (byte)'D', (byte)'A', (byte)'T', (byte)'A', 0x00, 0x68, 0x20, 0x00, 0x00, 0x00, 0x65, 0x00 };
            var data = Bytes(32, 7);
            r.Poke(0x100, 0xC0, 0x80); r.PokeBytes(0x6F00, TstId); r.PokeBytes(0x6F40, hdr); r.PokeBytes(0x6500, data);
            var o = r.Call(0xE237, 0, 0, 0, [0x00, 0x6F, 0x40, 0x6F]);
            var side = FdsDisk.ParseSides(o.Disk)[0];
            Check("AppendFile: A = 0, file count 4", o.A == 0 && side[57] == 4, $"A={o.A:X2} count={side[57]}");
            r.Poke(0x6F20, 9, 0xFF);
            var o2 = r.Call(0xE1F8, 0, 0, 0, [0x00, 0x6F, 0x20, 0x6F]);
            Check("AppendFile: the file loads back", o2.A == 0 && o2.Y == 1 && o2.PrgRam.AsSpan(0x800, 32).SequenceEqual(data), $"A={o2.A:X2} Y={o2.Y}");
        }
        {
            var r = new Rig(bios, disk);
            r.Poke(0x6200, 0x20, 0x00, 0x43, 0x0B, 0x21, 0x00, 0x82, 0x01, 0x02, 0xFF);
            r.Poke(0xFF, 0x10);
            var o = r.Call(0xE7BB, 0, 0, 0, [0x00, 0x62]);
            Check("VRAMStructWrite: fill and +32 copy", o.Vram[0x2000] == 0x0B && o.Vram[0x2002] == 0x0B && o.Vram[0x2100] == 1 && o.Vram[0x2120] == 2);
        }
        {
            var r = new Rig(bios, disk);
            r.Poke(0x10, 0x05, 0x03, 0x07, 0x00);
            var o = r.Call(0xE9D3, 0x11, 0x10, 0x13);
            Check("CounterLogic: first and X+1..A counters step, A+1..Y kept", o.Ram[0x10] == 4 && o.Ram[0x11] == 2 && o.Ram[0x12] == 7 && o.Ram[0x13] == 0);
            r.Poke(0x10, 0x00, 0x03, 0x07, 0x00);
            o = r.Call(0xE9D3, 0x11, 0x10, 0x13);
            Check("CounterLogic: 0 -> 9 steps A+1..Y too, stopping at 0", o.Ram[0x10] == 9 && o.Ram[0x11] == 2 && o.Ram[0x12] == 6 && o.Ram[0x13] == 0);
        }
        {
            var r = new Rig(bios, disk);
            r.Poke(2, 0x37, 0x95);
            var o = r.Call(0xE97D);
            Check("Pixel2NamConv: (x 95, y 37) -> $20D2", o.Ram[0] == 0x20 && o.Ram[1] == 0xD2, $"{o.Ram[0]:X2}{o.Ram[1]:X2}");
        }
        {
            var r = new Rig(bios, disk);
            var o = r.Call(0xE153, 0, 0, 10);
            Check("Delayms: about 1790 cycles per Y", Math.Abs(o.Cycles - 17900) < 60, $"{o.Cycles} cycles for Y=10");
        }
    }

    static int Unit(string[] a)
    {
        _fail = 0; _diffs = 0;
        _only = Opt(a, "--only");
        var built = AssembleBios(out _);
        Check("fdsbios.bin is the assembled source (run fdsbiostest build after editing the .s files)", built.AsSpan().SequenceEqual(FdsBios.BuiltIn));
        Documented();
        try { _original = OriginalBios(a); } catch (FileNotFoundException) { _original = null; }
        if (_original != null) { Console.WriteLine("== the same inputs through the original BIOS and ours"); Compare(); Console.WriteLine($"{_diffs} calls behave differently"); }
        else Console.WriteLine("(no original BIOS: set NES_FDS_BIOS to compare with it)");
        Console.WriteLine(_fail == 0 ? "ALL PASS" : $"{_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }
}
