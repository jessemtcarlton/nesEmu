using SnesCore;

// sneschips [--verbose]
//   Super NES enhancement chips: unit checks of the DSP-1 replacement (SnesDsp1) through its data / status registers, against
//   the equations of the SNES Development Manual book II section 3 and the geometry of its figures (docs/cleanroom/SNESCHIPS.md).
//   Exit code 1 on a failure.
// sneschips cx4rom <file>
//   compares the Cx4 data ROM built from formulas (SnesCx4) with a dump of the chip's; prints only counts per table.
// sneschips sweep <dir> <outdir> [--seconds S] [--jobs N] [--chip name] [--pngs every]
//   boots every game in a folder of zips that asks for an enhancement chip (header chipset byte; with --chip only that one, a
//   SnesChip name such as Sa1), with Start / A presses, for S seconds (default 60); prints which load and writes a picture at
//   the end of each (<outdir>/<name>.png), and with --pngs one every n frames too.
// sneschips trace <rom> <frame> [--span frames] [--count N] [--png out.png] [--pngs every] [--idle] [--hold <buttons hex> <from>]
//                 [--script frame:buttons,...] [--m7] [--raw] [--ops] [--sa1] [--statecheck]
//   runs a chip game with the sweep's input (or the script: buttons in hex, B=1 Y=2 Select=4 Start=8 Up=10 Down=20 Left=40
//   Right=80 A=100 X=200 L=400 R=800, held from each frame on) to <frame>, then prints the next N (default 200) DSP-1 commands
//   with their parameters and results (with --m7 the mode 7 registers per line, with --raw every DR / SR access, with --ops a count of the Cx4's instructions by kind, with --sa1 the first N SA-1 port writes of either side, a count per port and
//   where both CPUs are); --statecheck saves a state at the end, loads it into a second
//   console and checks both run on alike; --pngs writes
//   a picture every n frames.
static class SnesChipTest
{
    public static int Run(string[] a)
    {
        if (a.Length > 3 && a[1] == "sweep") return Sweep(a);
        if (a.Length > 3 && a[1] == "trace") return Trace(a);
        if (a.Length > 2 && a[1] == "cx4rom") return CompareCx4Rom(a[2]);
        bool verbose = a.Contains("--verbose");
        int failed = 0, total = 0;
        void Check(string name, bool ok, string detail)
        {
            total++;
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"{(ok ? "pass" : "FAIL")} {name}  {detail}");
        }
        void Eq(string name, int[] got, params int[] want) =>
            Check(name, got.SequenceEqual(want), $"got {string.Join(' ', got.Select(v => ((short)v).ToString()))} want {string.Join(' ', want.Select(v => ((short)v).ToString()))}");
        void Near(string name, int[] got, int tolerance, params int[] want) =>
            Check(name, got.Length == want.Length && got.Zip(want).All(p => Math.Abs((short)p.First - (short)p.Second) <= tolerance),
                $"got {string.Join(' ', got.Select(v => ((short)v).ToString()))} want {string.Join(' ', want.Select(v => ((short)v).ToString()))} (±{tolerance})");

        var d = new SnesDsp1();
        int[] Cmd(int code, int outputs, params int[] inputs)
        {
            d.Write(0, (byte)code);
            foreach (int v in inputs) { d.Write(0, (byte)v); d.Write(0, (byte)(v >> 8)); }
            var r = new int[outputs];
            for (int i = 0; i < outputs; i++)
            {
                if ((d.Read(SnesDsp1.StatusRegister, 0) & 0x80) == 0) Check("RQM set while results are read", false, "");
                int lo = d.Read(0, 0), hi = d.Read(0, 0);
                r[i] = (short)(lo | hi << 8);
            }
            return r;
        }

        // the register protocol (manual chapter 4, fullsnes): ready, DR = 80h after a command, 8-bit mode between commands
        Check("SR: RQM set at reset", (d.Read(SnesDsp1.StatusRegister, 0) & 0x80) != 0, $"{d.Read(SnesDsp1.StatusRegister, 0):X2}");
        Eq("multiply 0.5 * 0.5", Cmd(0x00, 1, 0x4000, 0x4000), 0x2000);
        Check("DR = 80h after the results", d.Read(0, 0) == 0x80, $"{d.Read(0, 0):X2}");
        Check("SR: 8-bit mode between commands", (d.Read(SnesDsp1.StatusRegister, 0) & 0x04) != 0, $"{d.Read(SnesDsp1.StatusRegister, 0):X2}");
        for (int i = 0; i < 4; i++) d.Write(0, 0x80);
        Check("80h is not a command (games write it to resynchronise)", (d.Read(SnesDsp1.StatusRegister, 0) & 0x04) != 0 && d.Read(0, 0) == 0x80, $"{d.Read(SnesDsp1.StatusRegister, 0):X2}");
        Eq("a command after 80h", Cmd(0x00, 1, 0x4000, 0x2000), 0x1000);
        Eq("multiply integers -> H2", Cmd(0x00, 1, 300, 200), 300 * 200 >> 15);
        Eq("multiply -0.5 * 0.5", Cmd(0x00, 1, -0x4000, 0x4000), -0x2000);
        Eq("multiply mirror 20h", Cmd(0x20, 1, 0x4000, 0x4000), 0x2000);
        Eq("ROM version (DSP-1B)", Cmd(0x2F, 1, 0), 0x0101);
        Eq("memory test", Cmd(0x0F, 1, 0), 0);

        // Inverse: 1 / (a * 2^b) = A * 2^B, |A| in [0.5, 1)
        Eq("inverse of 0.5", Cmd(0x10, 2, 0x4000, 0), 0x4000, 2);
        Eq("inverse of 0.5 * 2^3", Cmd(0x10, 2, 0x4000, 3), 0x4000, -1);
        Eq("inverse of -0.5", Cmd(0x10, 2, -0x4000, 0), -0x4000, 2);
        var inv = Cmd(0x10, 2, 0x6000, 0); // 1 / 0.75 = 1.3333 = 0.6667 * 2
        Near("inverse of 0.75", inv, 1, 0x5555, 1);
        Eq("inverse of 0.25 (not normalised)", Cmd(0x10, 2, 0x2000, 0), 0x4000, 3);

        // Triangle: r sin, r cos
        Eq("triangle 90°", Cmd(0x04, 2, 0x4000, 100), 100, 0);
        Eq("triangle 180°", Cmd(0x04, 2, -0x8000, 100), 0, -100);
        Near("triangle 30°", Cmd(0x04, 2, 0x1555, 0x7FFF), 2, 0x4000, 0x6EDA);

        // vectors
        Eq("radius (3,4,12) -> 2 * 169 (D2)", Cmd(0x08, 2, 3, 4, 12), 338, 0);
        Eq("radius 3 * 300^2 spans the high word", Cmd(0x08, 2, 300, 300, 300), (270000 << 1) & 0xFFFF, (270000 << 1) >> 16);
        Eq("range: inside the sphere", Cmd(0x18, 1, 0x1000, 0x1000, 0x1000, 0x4000), (3 * 0x1000 * 0x1000 - 0x4000 * 0x4000) >> 15);
        Eq("distance (2,3,6) = 7", Cmd(0x28, 1, 2, 3, 6), 7);
        Eq("distance (100,100,100)", Cmd(0x28, 1, 100, 100, 100), 173);

        // Rotate: counterclockwise (manual figure 3-5-5)
        Eq("rotate (10,0) by 90°", Cmd(0x0C, 2, 0x4000, 10, 0), 0, 10);
        Eq("rotate (0,10) by 90°", Cmd(0x0C, 2, 0x4000, 0, 10), -10, 0);

        // Polar: positive Z turns Y towards X, X turns Z towards Y, Y turns X towards Z (manual 5.3.2)
        Eq("polar about Z: Y -> X", Cmd(0x1C, 3, 0x4000, 0, 0, 0, 100, 0), 100, 0, 0);
        Eq("polar about X: Z -> Y", Cmd(0x1C, 3, 0, 0x4000, 0, 0, 0, 100), 0, 100, 0);
        Eq("polar about Y: X -> Z", Cmd(0x1C, 3, 0, 0, 0x4000, 100, 0, 0), 0, 0, 100);
        Eq("polar, no turn", Cmd(0x1C, 3, 0, 0, 0, 12, -34, 56), 12, -34, 56);

        // attitude matrices and the three products
        Eq("attitude A identity", Cmd(0x01, 0, 0x7FFF, 0, 0, 0));
        Eq("subjective A identity: (F,L,U) 2I -> XYZ", Cmd(0x03, 3, 50, -20, 10), 100 - 1, -40, 20 - 1);
        Eq("objective A identity: XYZ -> 2I", Cmd(0x0D, 3, 100, -40, 20), 49, -20, 9);
        Eq("scalar A identity", Cmd(0x0B, 1, 100, 50, 25), 99);
        Cmd(0x11, 0, 0x7FFF, 0x4000, 0, 0); // matrix B: 90° about Z
        var fwd = Cmd(0x13, 3, 100, 0, 0);    // forward unit vector in global coordinates
        Near("subjective B 90° about Z: forward turns", fwd, 1, 0, 200, 0);
        var back = Cmd(0x1D, 3, fwd[0], fwd[1], fwd[2]);
        Near("objective B inverts subjective B", back, 1, 100, 0, 0);
        Cmd(0x21, 0, 0x4000, 0, 0, 0);       // matrix C: m = 0.5
        Eq("scalar C uses m", Cmd(0x2B, 1, 1000, 0, 0), 500);
        Eq("scalar A unchanged by B, C", Cmd(0x0B, 1, 100, 50, 25), 99);

        // Gyrate: no displacement keeps the angles; a U turn with level wings adds to θ
        Eq("gyrate, no change", Cmd(0x14, 3, 0x1000, 0x0800, 0x0400, 0, 0, 0), 0x1000, 0x0800, 0x0400);
        Eq("gyrate, level, dθ", Cmd(0x14, 3, 0x1000, 0, 0, 0x0100, 0, 0), 0x1100, 0, 0);
        Eq("gyrate, level, dφ", Cmd(0x14, 3, 0x1000, 0, 0, 0, 0, 0x0100), 0x1000, 0, 0x0100);

        // projection (game coordinates: X right, Y down the map, Z up; Aas 0 looks up the map (-Y) and 90° towards +X, as Super
        // Mario Kart shows): a viewpoint 100 up looking towards +X and 45° down (zenith angle 45°); with Lfe = 0 the viewpoint is
        // the base point itself
        int az45 = 0x2000, east = 0x4000;
        Eq("parameter, Aas 0: the centre ray meets the ground 100 up the map (-Y)", Cmd(0x02, 4, 0, 0, 100, 0, 256, 0, az45), 0, -256, 0, -100);
        Eq("parameter, Aas 180°: down the map (+Y)", Cmd(0x02, 4, 0, 0, 100, 0, 256, -0x8000, az45), 0, -256, 0, 100);
        Eq("parameter, Lfe: the viewpoint is Lfe from the base point, the centre ray meets it", Cmd(0x02, 4, 100, 0, 0, 141, 256, east, az45), 0, -256, 100, 0);
        var par = Cmd(0x02, 4, 0, 0, 100, 0, 256, east, az45);
        Eq("parameter: centre ray meets the ground 100 east, horizon 256 above the centre", par, 0, -256, 100, 0);
        var tgt = Cmd(0x0E, 2, 0, 0);
        Eq("target at the centre = (Cx, Cy)", tgt, 100, 0);
        var tgt2 = Cmd(0x0E, 2, 40, 60);
        Check("target: right of the screen is +Y when looking towards +X", tgt2[1] > 0, $"{tgt2[0]} {tgt2[1]}");
        var prj = Cmd(0x06, 3, tgt2[0], tgt2[1], 0);
        Near("project inverts target (H, V)", prj[..2], 1, 40, 60);
        var prjc = Cmd(0x06, 3, 100, 0, 0);
        Near("project the centre point: (0, 0), M = Les / depth", prjc, 1, 0, 0, (int)Math.Round(256 * 256 / (100 * Math.Sqrt(2))));
        // Raster: per raster, (Cx, Cy) + [A B; C D] (h, v - Vof) is the ground point seen at (h, v)
        d.Write(0, 0x0A); d.Write(0, 30); d.Write(0, 0);
        bool rasterOk = true;
        string rasterDetail = "";
        for (int v = 30; v < 34; v++)
        {
            int Read16() { int lo = d.Read(0, 0), hi = d.Read(0, 0); return (short)(lo | hi << 8); }
            int ra = Read16(), rb = Read16(), rc = Read16(), rd = Read16();
            var gt = Cmd2(d, v);
            double gx = 100 + (ra * 50 + rb * (v - 0)) / 256.0, gy = 0 + (rc * 50 + rd * (v - 0)) / 256.0;
            var g50 = Cmd2(d, v, 50);
            if (Math.Abs(gx - g50[0]) > 1.5 || Math.Abs(gy - g50[1]) > 1.5) { rasterOk = false; rasterDetail = $"raster {v}: matrix gives ({gx:F1},{gy:F1}), target ({g50[0]},{g50[1]})"; }
            _ = gt;
        }
        Check("raster matrices agree with target", rasterOk, rasterDetail);
        // a word written in place of A, B or C is taken as read; 8000h in place of D ends the command (manual 5.4.2). Super
        // Mario Kart writes 8000h four times after a full line, so that one of them is D.
        d.Write(0, 0x00); d.Write(0, 0x80);
        Check("raster: 8000h in place of A does not end it", (d.Read(SnesDsp1.StatusRegister, 0) & 0x04) == 0, $"{d.Read(SnesDsp1.StatusRegister, 0):X2}");
        for (int i = 0; i < 3; i++) { d.Write(0, 0x00); d.Write(0, 0x80); }
        Check("raster ended by 8000h in place of D", d.Read(0, 0) == 0x80 && (d.Read(SnesDsp1.StatusRegister, 0) & 0x04) != 0, "");
        Eq("a command right after the raster", Cmd(0x00, 1, 0x4000, 0x4000), 0x2000);

        Cx4Checks(Check);
        Dsp2Checks(Check);
        St010Checks(Check);

        Console.WriteLine($"sneschips: {total} checks, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>The DSP-2's commands from their public descriptions (docs/cleanroom/SNESCHIPS.md), through DR.</summary>
    static void Dsp2Checks(Action<string, bool, string> check)
    {
        var cart = SnesCartridge.Parse(TestRom("DUNGEON MASTER", 0x05, 0, 5));
        check("dsp2: detected by title", cart.Chip == SnesChip.Dsp2, cart.Chip.ToString());
        var d = new SnesDsp2();
        byte[] Run(int results, params int[] bytes)
        {
            foreach (int b in bytes) d.Write(0, (byte)b);
            var r = new byte[results];
            for (int i = 0; i < results; i++) r[i] = d.Read(0, 0);
            return r;
        }
        // a tile whose rows are pixels 0..7 (as 01 23 45 67): plane k of each row has bit (7 - x) set when pixel x has bit k
        var bitmap = new int[33];
        bitmap[0] = 0x01;
        for (int row = 0; row < 8; row++) { bitmap[1 + row * 4] = 0x01; bitmap[2 + row * 4] = 0x23; bitmap[3 + row * 4] = 0x45; bitmap[4 + row * 4] = 0x67; }
        var tile = Run(32, bitmap);
        check("dsp2 01 bitmap to tile", tile[0] == 0x55 && tile[1] == 0x33 && tile[16] == 0x0F && tile[17] == 0x00 && tile[14] == 0x55,
            $"{tile[0]:X2} {tile[1]:X2} {tile[16]:X2} {tile[17]:X2}");
        var mirrored = Run(3, 0x06, 3, 0x12, 0x34, 0x56);
        check("dsp2 06 mirror", mirrored is [0x65, 0x43, 0x21], Convert.ToHexString(mirrored));
        Run(0, 0x03, 0x0F);
        var overlay = Run(2, 0x05, 2, 0x12, 0x34, 0xF5, 0x6F);
        check("dsp2 03/05 transparent colour shows the bitmap below", overlay is [0x15, 0x64], Convert.ToHexString(overlay));
        var product = Run(4, 0x09, 0x00, 0x40, 0x00, 0x20); // 4000h * 2000h
        check("dsp2 09 multiply", product is [0x00, 0x00, 0x00, 0x08], Convert.ToHexString(product));
        var scaled = Run(2, 0x0D, 2, 4, 0xAB);
        check("dsp2 0D scale 2 pixels to 4", scaled is [0xAA, 0xBB], Convert.ToHexString(scaled));
        check("dsp2 SR ready", d.Read(SnesDsp1.StatusRegister, 0) == 0x84, "");
    }

    /// <summary>The ST010's commands from their public descriptions, through its RAM (parameters, command at 0020h, bit 7 of
    /// 0021h), and the ST011 still refused by name.</summary>
    static void St010Checks(Action<string, bool, string> check)
    {
        var cart = SnesCartridge.Parse(TestRom("F1 ROC II", 0xF6, 0x01));
        check("st010: detected, 4 KiB battery RAM", cart.Chip == SnesChip.St010 && cart.Sram.Length == 0x1000 && cart.HasBattery, cart.Chip.ToString());
        try { SnesCartridge.Parse(TestRom("2DAN MORITA SHOUGI", 0xF6, 0x01)); check("st011 refused", false, "loaded"); }
        catch (SnesUnsupportedChipException e) { check("st011 refused by name", e.Message.Contains("ST011", StringComparison.Ordinal), e.Message); }
        var c = new SnesSt010(cart);
        void W(int a, int v) { c.Write(a, (byte)v); c.Write(a + 1, (byte)(v >> 8)); }
        int R(int a) => (short)(c.Read(a, 0) | c.Read(a + 1, 0) << 8);
        int R32(int a) => R(a) & 0xFFFF | R(a + 2) << 16;
        void Run(int cmd) { c.Write(0x20, (byte)cmd); c.Write(0x21, 0x80); }
        W(0, 0x4000); W(2, -0x2000); Run(6);
        check("st010 06 multiply", R32(0x10) == 0x4000 * -0x2000 << 1 && (c.Read(0x21, 0) & 0x80) == 0, $"{R32(0x10):X8}");
        W(0, 1000); W(2, 0); W(4, 0x4000); Run(8);
        check("st010 08 rotate (1000, 0) by 90°", R(0x10) == 0 && R(0x12) == -999, $"{R(0x10)} {R(0x12)}");
        foreach (var (x, y, want) in new[] { (0, 10, 0x0000), (10, 0, 0x4000), (10, 10, 0x2000), (-10, 0, 0xC000), (0, -10, 0x8000), (300, -300, 0x6000) })
        {
            W(0, x); W(2, y); Run(1);
            check($"st010 01 angle of ({x}, {y})", (R(0x10) & 0xFFFF) == want, $"{R(0x10) & 0xFFFF:X4}");
        }
        W(0x24, 4); int[] places = [5, 9, 1, 7];
        for (int i = 0; i < 4; i++) { W(0x40 + i * 2, places[i]); W(0x80 + i * 2, i); }
        Run(2);
        check("st010 02 sort drivers by place, high first", R(0x40) == 9 && R(0x42) == 7 && R(0x44) == 5 && R(0x46) == 1 && R(0x80) == 1 && R(0x82) == 3 && R(0x84) == 0 && R(0x86) == 2,
            $"{R(0x40)} {R(0x42)} {R(0x44)} {R(0x46)} / {R(0x80)} {R(0x82)} {R(0x84)} {R(0x86)}");
        W(0, 0); Run(7);
        check("st010 07 raster at 0: scale 380h on the first line, 2Bh on the last, no sine", R(0xF0) == 0x37F && R(0xF0 + 175 * 2) == 0x2A && R(0x250) == 0 && R(0x510) == R(0xF0),
            $"{R(0xF0):X} {R(0xF0 + 350):X} {R(0x250):X}");
    }

    /// <summary>A 1 MiB LoROM image whose header asks for <paramref name="chipset"/> (and sub-type <paramref name="subType"/>), with
    /// <paramref name="title"/>; the rest of the ROM is free for test programs and data.</summary>
    internal static byte[] TestRom(string title, byte chipset, byte subType, byte ramSize = 0)
    {
        var rom = new byte[0x100000];
        int h = 0x7FC0;
        for (int i = 0; i < 21; i++) rom[h + i] = (byte)(i < title.Length ? title[i] : ' ');
        rom[h + 0x15] = 0x20; rom[h + 0x16] = chipset; rom[h + 0x17] = 0x0A; rom[h + 0x18] = ramSize; rom[h + 0x19] = 0x01;
        rom[h - 1] = subType;
        rom[h + 0x1C] = 0xFF; rom[h + 0x1D] = 0xFF; // checksum 0000, complement FFFF
        rom[h + 0x3C] = 0x00; rom[h + 0x3D] = 0x80; // reset vector 8000
        rom[0] = 0x78;                               // sei
        return rom;
    }

    /// <summary>The Cx4: the data ROM built from fullsnes's formulas (the end points fullsnes lists), and small programs run
    /// through the I/O ports from a test ROM (multiply, data ROM, flags and skip, call and return, data RAM bytes, sign
    /// extension, DMA).</summary>
    static void Cx4Checks(Action<string, bool, string> check)
    {
        var t = SnesCx4.DataTable;
        foreach (var (i, want) in new[] { (0x000, 0xFFFFFF), (0x0FF, 0x008080), (0x1FF, 0xFF7FDF), (0x200, 0), (0x27F, 0xFFFB10), (0x2FF, 0x75CEB4),
            (0x37F, 0x517BB5), (0x380, 0xFFFFFF), (0x3FF, 0x03243A) })
            check($"cx4 data ROM [{i:X3}]", t[i] == want, $"got {t[i]:X6} want {want:X6}");

        var rom = TestRom("CX4 TEST", 0xF3, 0x10);
        int pc = 0x10000; // 02:8000
        void Code(int at, params int[] words) { for (int k = 0; k < words.Length; k++) { rom[pc + at * 2 + k * 2] = (byte)words[k]; rom[pc + at * 2 + k * 2 + 1] = (byte)(words[k] >> 8); } }
        // 00: R0:R3 = R1 * R2
        Code(0x00, 0x6061, 0x9862, 0x0000, 0x6002, 0xE060, 0x6001, 0xE063, 0xFC00);
        // 10: R0 = data ROM[A = FFh]
        Code(0x10, 0x64FF, 0x7000, 0x6008, 0xE060, 0xFC00);
        // 20: A = 5; cmp A, 5; skip if Z; (A = 77h); call 30h; R1 = A; stop.   30: A = 42h; ret
        Code(0x20, 0x6405, 0x5405, 0x2601, 0x6477, 0x2830, 0xE061, 0xFC00);
        Code(0x30, 0x6442, 0x3C00);
        // 40: ram_ptr = 100h; ram_dta = ABh; ram[ram_ptr + 2] = ram_dta.lsb; ram_dta.mid = ram[ram_ptr + 2]; R2 = ram_dta; stop
        Code(0x40, 0x6401, 0xDC08, 0xE01C, 0x64AB, 0xE00C, 0xEC02, 0x6D02, 0x600C, 0xE062, 0xFC00);
        // 50: A = 80h; sign-extend from 8 bits; R3 = A; A = A - 1 (sets C: no borrow); skip if no carry (not taken); R4 = A; stop
        Code(0x50, 0x6480, 0x5900, 0xE063, 0x9401, 0x2500, 0xE064, 0xFC00);
        // DMA source data at 03:8000
        for (int k = 0; k < 16; k++) rom[0x18000 + k] = (byte)(0xA0 + k);
        var cart = SnesCartridge.Parse(rom);
        check("cx4 header: chip detected and mapped", cart.Chip == SnesChip.Cx4, cart.Chip.ToString());
        var c = new SnesCx4(cart);
        void W(int reg, int v, int bytes) { for (int k = 0; k < bytes; k++) c.Write(reg + k, (byte)(v >> (8 * k))); }
        int R(int reg) => c.Read(reg, 0) | c.Read(reg + 1, 0) << 8 | c.Read(reg + 2, 0) << 16;
        const int Io = 0x1F00;
        W(Io + 0x49, 0x028000, 3); W(Io + 0x4D, 0, 2);
        void Run(int start) => c.Write(Io + 0x4F, (byte)start);

        W(Io + 0x83, 300, 3); W(Io + 0x86, -2000 & 0xFFFFFF, 3); Run(0x00);
        long product = (long)(R(Io + 0x89) << 8 >> 8) << 24 | (uint)R(Io + 0x80);
        check("cx4 smul 300 * -2000 -> MH:ML", product == -600000, $"{product}");
        W(Io + 0x83, -5000000 & 0xFFFFFF, 3); W(Io + 0x86, 4000000, 3); Run(0x00);
        product = (long)(R(Io + 0x89) << 8 >> 8) << 24 | (uint)R(Io + 0x80);
        check("cx4 smul 48-bit", product == -5000000L * 4000000, $"{product}");
        Run(0x10);
        check("cx4 mov rom_dta, data ROM[FFh]", R(Io + 0x80) == 0x008080, $"{R(Io + 0x80):X6}");
        Run(0x20);
        check("cx4 cmp, skip on Z, call / ret", R(Io + 0x83) == 0x42, $"{R(Io + 0x83):X6}");
        Run(0x40);
        check("cx4 movb to and from the data RAM at ram_ptr + imm", c.Read(0x102, 0) == 0xAB && R(Io + 0x86) == 0xABAB, $"{c.Read(0x102, 0):X2} {R(Io + 0x86):X6}");
        Run(0x50);
        check("cx4 sign-extend from 8 bits", R(Io + 0x89) == 0xFFFF80, $"{R(Io + 0x89):X6}");
        check("cx4 sub sets carry when there is no borrow (skip nc not taken)", R(Io + 0x8C) == 0xFFFF7F, $"{R(Io + 0x8C):X6}");
        W(Io + 0x40, 0x038000, 3); W(Io + 0x43, 16, 2); W(Io + 0x45, 0x6200, 2); c.Write(Io + 0x47, 0);
        check("cx4 DMA from ROM into the data RAM", c.Read(0x200, 0) == 0xA0 && c.Read(0x20F, 0) == 0xAF, $"{c.Read(0x200, 0):X2} {c.Read(0x20F, 0):X2}");
        check("cx4 data RAM visible at 6000-6BFF", c.Read(0x20F, 0) == 0xAF && c.Read(0x1F5E, 0) == 0, "");
    }

    /// <summary>Target (h, v) on a second chip with the same view (the first is in the middle of a Raster command).</summary>
    static int[] Cmd2(SnesDsp1 _, int v, int h = 0)
    {
        var e = new SnesDsp1();
        void W(int x) { e.Write(0, (byte)x); e.Write(0, (byte)(x >> 8)); }
        e.Write(0, 0x02); foreach (int x in new[] { 0, 0, 100, 0, 256, 0x4000, 0x2000 }) W(x);
        for (int i = 0; i < 8; i++) e.Read(0, 0);
        e.Write(0, 0x0E); W(h); W(v);
        int R() { int lo = e.Read(0, 0), hi = e.Read(0, 0); return (short)(lo | hi << 8); }
        return [R(), R()];
    }

    static int Trace(string[] a)
    {
        int frame = int.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture), count = 200, span = 1;
        (int Buttons, int From) hold = (0, int.MaxValue);
        string? png = null;
        (int Frame, int Buttons)[]? script = null;
        int pngEvery = 0;
        for (int i = 4; i < a.Length; i++)
        {
            if (a[i] == "--count") count = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--png") png = a[++i];
            else if (a[i] == "--hold") hold = (Convert.ToInt32(a[++i], 16), int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture));
            else if (a[i] == "--span") span = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--script") script = ParseScript(a[++i]);
            else if (a[i] == "--pngs") pngEvery = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
        }
        bool idle = a.Contains("--idle");
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(SnesTest.LoadRomFile(a[2]));
        var dsp = s.Coprocessor as SnesDsp1;
        int f = 0;
        void Frame()
        {
            f++;
            int ph = f % 120;
            int pad = idle ? 0 : f > 180 && ph < 6 ? 0x0008 : f > 180 && ph is >= 60 and < 66 ? 0x0100 : 0;
            if (script != null)
            {
                pad = 0;
                foreach (var (from, buttons) in script) if (f >= from) pad = buttons;
            }
            s.SetButtons(0, (ushort)(f >= hold.From ? hold.Buttons : pad));
            s.RunFrame();
            if (pngEvery > 0 && png != null && f % pngEvery == 0)
                PaletteTest.WritePng(s.FrameBuffer, s.FrameWidth, s.FrameHeight, png.Replace(".png", $"_{f:D5}.png", StringComparison.Ordinal));
        }
        while (f < frame) Frame();
        int left = count;
        int rawLeft = a.Contains("--raw") ? count * 20 : 0;
        if (dsp != null && rawLeft > 0)
            dsp.PortLog = (reg, v, w) => { if (rawLeft-- > 0) Console.Write($"{(w ? 'W' : 'R')}{(reg < SnesDsp1.StatusRegister ? "" : "s")}{v:X2} "); };
        if (s.Coprocessor is SnesDsp2 dsp2 && rawLeft > 0)
            dsp2.PortLog = (reg, v, w) => { if (rawLeft-- > 0) Console.Write($"{(w ? 'W' : 'R')}{(reg < SnesDsp1.StatusRegister ? "" : "s")}{v:X2} "); };
        if (dsp != null) dsp.Log = (c, p, r) =>
        {
            if (left-- <= 0) return;
            Console.WriteLine($"f{f} {c:X2}  in {string.Join(' ', p.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)))}  out {string.Join(' ', r.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)))}");
        };
        var lines = new SortedDictionary<int, string>();
        if (a.Contains("--m7"))
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var ppuType = s.Ppu.GetType();
            var vField = typeof(Snes).GetField("_v", flags)!;
            string[] names = ["M7A", "M7B", "M7C", "M7D", "M7X", "M7Y", "M7Hofs", "M7Vofs"];
            var fields = names.Select(n => ppuType.GetField(n, flags)!).ToArray();
            s.StepHook = () =>
            {
                int line = (int)vField.GetValue(s)!;
                if (!lines.ContainsKey(line))
                    lines[line] = string.Join(' ', fields.Select((fi, k) => $"{names[k]}={Convert.ToInt32(fi.GetValue(s.Ppu), System.Globalization.CultureInfo.InvariantCulture)}"));
            };
        }
        var ops = new long[256];
        var unknownSel = new SortedDictionary<int, long>();
        int[] known = [0x00, 0x01, 0x02, 0x03, 0x08, 0x0C, 0x13, 0x1C, 0x2E, .. Enumerable.Range(0x50, 0x20)];
        if (s.Coprocessor is SnesCx4 cx4 && a.Contains("--ops"))
            cx4.Trace = (_, _, op) =>
            {
                ops[op >> 8]++;
                int kind = op >> 10;
                // the register-operand forms (the immediate forms have bit 10 set)
                bool regForm = kind is 0x12 or 0x14 or 0x18 or 0x1A or 0x1C or 0x1E or 0x20 or 0x22 or 0x24 or 0x26 or 0x28 or 0x2A or 0x2C
                    or 0x2E or 0x30 or 0x32 or 0x34 or 0x36 or 0x38 or 0x3A or 0x3C;
                if (regForm && !known.Contains(op & 0xFF)) unknownSel[op & 0xFF] = unknownSel.GetValueOrDefault(op & 0xFF) + 1;
            };
        var sa1Counts = new SortedDictionary<int, int>();
        if (s.Coprocessor is SnesSa1 sa1 && a.Contains("--sa1"))
        {
            int shown = 0;
            sa1.PortLog = (port, v, bySa1) =>
            {
                int key = port | (bySa1 ? 0x10000 : 0);
                sa1Counts[key] = sa1Counts.GetValueOrDefault(key) + 1;
                if (shown++ < count) Console.WriteLine($"f{f} {(bySa1 ? "SA-1" : "SNES")} {port:X4} = {v:X2}");
            };
        }
        for (int i = 0; i < span; i++) Frame();
        if (s.Coprocessor is SnesSa1 sa1b && sa1b.PortLog != null)
        {
            sa1b.PortLog = null;
            Console.WriteLine("port writes: " + string.Join(' ', sa1Counts.Select(p => $"{((p.Key & 0x10000) != 0 ? "c" : "s")}{p.Key & 0xFFFF:X4}:{p.Value}")));
            Console.WriteLine($"SNES CPU {s.Cpu.PBR:X2}:{s.Cpu.PC:X4}{(s.Cpu.Waiting ? " (WAI)" : "")}, SA-1 CPU {sa1b.Cpu.PBR:X2}:{sa1b.Cpu.PC:X4}{(sa1b.Cpu.Waiting ? " (WAI)" : "")}{(sa1b.Cpu.Stopped ? " (STP)" : "")}");
        }
        if (s.Coprocessor is SnesCx4 cx4b && cx4b.Trace != null)
        {
            cx4b.Trace = null;
            Console.WriteLine("Cx4 instructions by the opcode's upper byte: " + string.Join(' ', ops.Select((n, k) => (n, k)).Where(p => p.n > 0).Select(p => $"{p.k:X2}:{p.n}")));
            Console.WriteLine("operand selectors without a known register: " + string.Join(' ', unknownSel.Select(p => $"{p.Key:X2}:{p.Value}")));
        }
        s.StepHook = null;
        if (dsp != null) { dsp.Log = null; dsp.PortLog = null; }
        foreach (var kv in lines) Console.WriteLine($"line {kv.Key}: {kv.Value}");
        if (png != null) PaletteTest.WritePng(s.FrameBuffer, s.FrameWidth, s.FrameHeight, png);
        if (a.Contains("--statecheck"))
        {
            // the save state carries the chip: a second console loaded from it runs on identically
            var b = new Snes();
            b.Apu.DiscardOutput = true;
            b.Load(SnesTest.LoadRomFile(a[2]));
            b.LoadState(s.SaveState());
            for (int i = 0; i < 300; i++) { s.SetButtons(0, 0); b.SetButtons(0, 0); s.RunFrame(); b.RunFrame(); }
            bool same = s.StateHash() == b.StateHash() && s.FrameBuffer.AsSpan().SequenceEqual(b.FrameBuffer);
            Console.WriteLine($"{(same ? "PASS" : "FAIL")} save state into a second console, 300 frames on");
            return same ? 0 : 1;
        }
        return 0;
    }

    /// <summary>Compares the Cx4 data ROM BeamRacer builds from formulas with a dump of the chip's (a file the user has), and
    /// prints only aggregate figures per table: how many entries are equal, how many differ by one, the largest difference.
    /// The dump's contents are not printed or kept.</summary>
    static int CompareCx4Rom(string path)
    {
        var dump = File.ReadAllBytes(path);
        if (dump.Length != 3072) { Console.WriteLine($"expected 3072 bytes, got {dump.Length}"); return 1; }
        var mine = SnesCx4.DataTable;
        foreach (var (name, from, to) in new[] { ("div", 0, 256), ("sqrt", 256, 512), ("sin", 512, 640), ("asin", 640, 768), ("tan", 768, 896), ("cos", 896, 1024) })
        {
            int equal = 0, off1 = 0, max = 0;
            for (int i = from; i < to; i++)
            {
                int theirs = dump[i * 3] | dump[i * 3 + 1] << 8 | dump[i * 3 + 2] << 16;
                int d = Math.Abs(theirs - mine[i]);
                if (d == 0) equal++;
                else if (d == 1) off1++;
                max = Math.Max(max, d);
            }
            Console.WriteLine($"{name,-5} {to - from} entries: {equal} equal, {off1} off by one, largest difference {max}");
        }
        return 0;
    }

    /// <summary>"frame:buttons,frame:buttons,..." (buttons in hex, held from that frame until the next entry).</summary>
    static (int Frame, int Buttons)[] ParseScript(string text) =>
        [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(e =>
        {
            var parts = e.Split(':');
            return (int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), Convert.ToInt32(parts[1], 16));
        })];

    // ---------------------------------------------------------------- library sweep

    static int Sweep(string[] a)
    {
        string dir = a[2], outDir = a[3];
        int seconds = 60, jobs = 1, pngEvery = 0;
        string? only = null;
        for (int i = 4; i < a.Length; i++)
        {
            if (a[i] == "--seconds") seconds = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--jobs") jobs = Math.Min(Limits.MaxThreads, int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture));
            else if (a[i] == "--chip") only = a[++i];
            else if (a[i] == "--pngs") pngEvery = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
        }
        Directory.CreateDirectory(outDir);
        var games = new List<(string Path, string Chip)>();
        foreach (var f in Directory.GetFiles(dir, "*.zip").Order(StringComparer.OrdinalIgnoreCase))
        {
            byte[] rom;
            try { rom = SnesTest.LoadRomFile(f); }
            catch (InvalidDataException) { continue; }
            if ((rom.Length & 0x3FF) == 0x200) rom = rom[0x200..];
            string? chip = ChipByte(rom);
            if (chip != null && (only == null || chip == only)) games.Add((f, chip));
        }
        var results = new string[games.Count];
        Limits.ForEach(Enumerable.Range(0, games.Count), jobs, i =>
        {
            var (path, chip) = games[i];
            string name = Path.GetFileNameWithoutExtension(path);
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            try { s.Load(SnesTest.LoadRomFile(path)); }
            catch (SnesUnsupportedChipException e) { results[i] = $"refused\t{chip}\t{name}\t{e.Message}"; return; }
            catch (InvalidDataException e) { results[i] = $"not loaded\t{chip}\t{name}\t{e.Message}"; return; }
            string png = Path.Combine(outDir, string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".png");
            for (int f = 1; f <= seconds * 60; f++)
            {
                int ph = f % 120;
                s.SetButtons(0, (ushort)(f > 180 && ph < 6 ? 0x0008 : f > 180 && ph is >= 60 and < 66 ? 0x0100 : 0));
                s.RunFrame();
                if (pngEvery > 0 && f % pngEvery == 0)
                    PaletteTest.WritePng(s.FrameBuffer, s.FrameWidth, s.FrameHeight, png.Replace(".png", $"_{f:D5}.png", StringComparison.Ordinal));
            }
            PaletteTest.WritePng(s.FrameBuffer, s.FrameWidth, s.FrameHeight, png);
            results[i] = $"runs\t{chip}\t{name}\t{png}";
        });
        foreach (var r in results) Console.WriteLine(r);
        Console.WriteLine($"sneschips sweep: {results.Count(r => r.StartsWith("runs", StringComparison.Ordinal))} run, {results.Count(r => r.StartsWith("refused", StringComparison.Ordinal))} refused of {results.Length}");
        return 0;
    }

    /// <summary>The enhancement chip the header of a zipped ROM asks for, or null (none, or not a ROM).</summary>
    internal static string? ChipOf(string zip)
    {
        byte[] rom;
        try { rom = SnesTest.LoadRomFile(zip); }
        catch (InvalidDataException) { return null; }
        if ((rom.Length & 0x3FF) == 0x200) rom = rom[0x200..];
        return ChipByte(rom);
    }

    /// <summary>The enhancement chip a ROM's header asks for (the chipset byte), or null for none.</summary>
    static string? ChipByte(byte[] rom)
    {
        foreach (int h in new[] { 0x7FC0, 0xFFC0, 0x40FFC0 })
        {
            if (h + 0x40 > rom.Length) continue;
            int sum = rom[h + 0x1E] | rom[h + 0x1F] << 8, comp = rom[h + 0x1C] | rom[h + 0x1D] << 8;
            if ((sum ^ comp) != 0xFFFF) continue;
            var c = SnesCartridge.DetectChip(rom, h);
            return c == SnesChip.None ? null : c.ToString();
        }
        return null;
    }
}
