using GbCore;
using GbCore.Mbcs;
using NesCore;
using NesCore.Display;
using NesCore.Sensors;
using NesCore.Systems;

// gbsensortest   Game Boy Camera (type 0xFC) and MBC7 tilt cartridge (type 0x22) checks on synthetic ROMs (also part of gbtest):
//   camera registers, capture timing, pause and resume, the sensor processing against values worked out from the documented
//   formulas, MBC7 enables, accelerometer latch and the 93LC56 EEPROM protocol, state round trips mid-capture, and determinism of
//   movies that carry tilt input and camera pictures.
// gbsensorshot <rom|zip> <script> <outdir> [--model dmg|cgb] [--picture <image.png>]
//   Runs a game with a scripted input and writes screenshots. Script lines: "<frames> [buttons] [tilt x,y in g] [shot <name>]",
//   buttons as letters A B s(elect) S(tart) U D L R or "-"; for example "120 S", "60 - 0.5,0", "1 - 0,0 shot title".
//   Camera games see the test pattern (or --picture).
static class GbSensorTest
{
    delegate void CheckFn(string name, bool ok, string detail = "");
    delegate void EqFn(string name, int got, int expected);

    public static int Run(string[] a)
    {
        var res = Checks();
        int failed = 0;
        foreach (var (name, ok, detail) in res)
        {
            if (!ok) failed++;
            if (!ok || a.Contains("--verbose")) Console.WriteLine($"   {(ok ? "pass" : "FAIL")} {name}  {detail}");
        }
        Console.WriteLine($"gbsensortest: {res.Count} checks, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Every check: (name, pass, detail).</summary>
    public static List<(string Name, bool Ok, string Detail)> Checks()
    {
        var res = new List<(string, bool, string)>();
        CheckFn check = (name, ok, detail) => res.Add((name, ok, ok ? "" : detail));
        EqFn eq = (name, got, exp) => check(name, got == exp, $"expected {exp:X2}, got {got:X2}");
        CameraRegisters(check, eq);
        CameraProcessing(check);
        Mbc7Checks(check, eq);
        StateChecks(check);
        MovieChecks(check);
        PictureChecks(check);
        return res;
    }

    // ---------------------------------------------------------------- synthetic ROMs

    /// <summary>A ROM of <paramref name="banks"/> banks with <paramref name="program"/> at 0x0150 (entered from 0x0100).</summary>
    static byte[] Rom(int banks, byte type, byte ramCode, byte[] program)
    {
        var rom = new byte[banks * 0x4000];
        for (int b = 1; b < banks; b++) rom[b * 0x4000] = (byte)b;
        rom[0x100] = 0x00; rom[0x101] = 0xC3; rom[0x102] = 0x50; rom[0x103] = 0x01; // NOP; JP 0x0150
        rom[0x147] = type; rom[0x148] = 0x05; rom[0x149] = ramCode;
        program.CopyTo(rom, 0x150);
        return rom;
    }

    /// <summary>Sets up the camera (exposure 0x1000, a fixed matrix) and captures forever, waiting for each to finish.</summary>
    static byte[] CameraProgram()
    {
        var p = new List<byte>
        {
            0x3E, 0x0A, 0xEA, 0x00, 0x00, // LD A,0x0A; LD (0x0000),A   RAM writes on
            0x3E, 0x10, 0xEA, 0x00, 0x40, // LD A,0x10; LD (0x4000),A   registers
            0x3E, 0x10, 0xEA, 0x02, 0xA0, // exposure 0x1000 (scene as it is)
            0x21, 0x06, 0xA0,             // LD HL,0xA006
            0x06, 0x10,                   // LD B,16
            0x36, 0x70, 0x23, 0x36, 0x80, 0x23, 0x36, 0x90, 0x23, // thresholds 0x70 0x80 0x90
            0x05, 0x20, 0xF4,             // DEC B; JR NZ (back to the first LD (HL))
        };
        int loop = p.Count;
        p.AddRange([0x3E, 0x03, 0xEA, 0x00, 0xA0]); // LD A,3; LD (0xA000),A   capture, positive
        int wait = p.Count;
        p.AddRange([0xFA, 0x00, 0xA0, 0xE6, 0x01]); // LD A,(0xA000); AND 1
        p.AddRange([0x20, (byte)(wait - (p.Count + 2))]); // JR NZ wait
        p.AddRange([0x18, (byte)(loop - (p.Count + 2))]); // JR loop
        return p.ToArray();
    }

    /// <summary>Enables the MBC7 registers, then latches the accelerometer and copies X and Y to 0xC000-0xC003, forever.</summary>
    static byte[] TiltProgram()
    {
        var p = new List<byte> { 0x3E, 0x0A, 0xEA, 0x00, 0x00, 0x3E, 0x40, 0xEA, 0x00, 0x40 };
        int loop = p.Count;
        p.AddRange([0x3E, 0x55, 0xEA, 0x00, 0xA0, 0x3E, 0xAA, 0xEA, 0x10, 0xA0]);
        foreach (var (src, dst) in new[] { (0x20, 0), (0x30, 1), (0x40, 2), (0x50, 3) })
            p.AddRange([0xFA, (byte)src, 0xA0, 0xEA, (byte)dst, 0xC0]);
        p.AddRange([0x18, (byte)(loop - (p.Count + 2))]);
        return p.ToArray();
    }

    // ---------------------------------------------------------------- camera

    static void CameraRegisters(CheckFn check, EqFn eq)
    {
        var rom = Rom(64, 0xFC, 0x04, []);
        var h = GbCartridgeHeader.Parse(rom);
        check("camera header", h.Mapper == GbMapperKind.Camera && h.HasBattery && h.RamSize == 128 << 10, $"{h.Mapper} {h.RamSize}");
        var c = (PocketCamera)Mbc.Create(rom, h);
        eq("camera power-on bank", c.ReadRom(0x4000), 1);
        c.WriteRom(0x2000, 0x3F); eq("camera bank 63", c.ReadRom(0x4000), 63);
        c.WriteRom(0x2000, 0x00); eq("camera bank 0 maps bank 0", c.ReadRom(0x4000), 0);
        c.WriteRom(0x2000, 0x41); eq("camera bank is 6 bits", c.ReadRom(0x4000), 1);
        c.WriteRam(0xA000, 0x12); eq("camera RAM write needs enable", c.ReadRam(0xA000), 0xFF);
        c.WriteRom(0x0000, 0x0A); c.WriteRam(0xA000, 0x12); eq("camera RAM write enabled", c.ReadRam(0xA000), 0x12);
        c.WriteRom(0x4000, 0x0F); c.WriteRam(0xA000, 0x34); eq("camera RAM bank 15", c.ReadRam(0xA000), 0x34);
        c.WriteRom(0x0000, 0x00); c.WriteRom(0x4000, 0x00); eq("camera RAM reads while writes are off", c.ReadRam(0xA000), 0x12);
        c.WriteRom(0x4000, 0x10);
        eq("camera A000 reads 0 at power on", c.ReadRam(0xA000), 0);
        c.WriteRam(0xA001, 0xFF); eq("camera A001 reads 0", c.ReadRam(0xA001), 0);
        c.WriteRam(0xA000, 0x06); eq("camera A000 keeps bits 1-2", c.ReadRam(0xA000), 0x06);
        c.WriteRam(0xA080, 0xF8); eq("camera A000 mirrored at A080, upper bits dropped", c.ReadRam(0xA000), 0x00);
        c.WriteRom(0x4000, 0x1F); eq("camera any bank with bit 4 maps registers", c.ReadRam(0xA000), 0x00);
        check("camera registers stored", c.Register(1) == 0xFF, $"A001 = {c.Register(1):X2}");

        // capture length: 32446 + 512 (N = 0) + 16 x exposure PHI cycles, one per M-cycle
        c.WriteRam(0xA001, 0x00); c.WriteRam(0xA002, 0x00); c.WriteRam(0xA003, 0x30);
        int cycles = 32446 + 512 + 16 * 0x30;
        eq("camera capture cycles", PocketCamera.CaptureCycles([0, 0x00, 0x00, 0x30]), cycles);
        eq("camera capture cycles with N", PocketCamera.CaptureCycles([0, 0x80, 0x00, 0x30]), cycles - 512);
        c.WriteRam(0xA000, 0x03);
        eq("camera busy after trigger", c.ReadRam(0xA000), 0x03);
        c.WriteRom(0x4000, 0x00);
        eq("camera RAM reads 0 while capturing", c.ReadRam(0xA000), 0x00);
        c.WriteRom(0x0000, 0x0A); c.WriteRam(0xA001, 0x55); c.WriteRom(0x0000, 0x00);
        c.WriteRom(0x4000, 0x10);
        for (int i = 0; i < 1000; i++) c.MCycle(4);
        c.WriteRam(0xA000, 0x02); // pause
        eq("camera paused", c.ReadRam(0xA000), 0x02);
        c.WriteRom(0x4000, 0x00); eq("camera RAM readable while paused", c.ReadRam(0xA001), 0xFF);
        c.WriteRom(0x4000, 0x10);
        c.WriteRam(0xA003, 0xFF); // changed while paused: the capture keeps its own parameters
        c.WriteRam(0xA000, 0x03);
        for (int i = 0; i < cycles - 1000 - 1; i++) c.MCycle(4);
        eq("camera busy one cycle before the end", c.ReadRam(0xA000) & 1, 1);
        c.MCycle(4);
        eq("camera done after its cycles (old parameters)", c.ReadRam(0xA000), 0x02);
        c.WriteRom(0x4000, 0x00); eq("camera write during capture ignored", c.ReadRam(0xA001), 0xFF);
        // the picture is the test pattern (no source), processed: compare with the same processing done here
        var scene = new byte[128 * 112];
        CameraTestPattern.Fill(scene, 128, 112);
        var regs = new byte[PocketCamera.RegisterCount];
        regs[0] = 3; regs[3] = 0x30;
        var want = new byte[16 * 14 * 16];
        GbCameraSensor.Process(scene, regs, want);
        bool same = true;
        for (int i = 0; i < want.Length; i++) same &= c.Ram[PocketCamera.PictureOffset + i] == want[i];
        check("camera picture written to RAM bank 0 at 0x0100", same);
        c.PowerOn();
        eq("camera power cycle: RAM bank 0 mapped", c.ReadRam(0xA000), 0x12);
    }

    /// <summary>Converter code worked out from the write-up's numbers directly: the signal (-128..127) spans 0.9-4.0 V; the
    /// converter reads 0x00 at 0.8 V and 0xFF at 4.1 V.</summary>
    static int ExpectedCode(int signal) => Math.Clamp((int)((900 + (signal + 128) * 3100 / 255 - 800) * 255 / 3300), 0, 255);

    static void CameraProcessing(CheckFn check)
    {
        const int W = 128, H = 112;
        var scene = new byte[W * H];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) scene[y * W + x] = (byte)(x < 64 ? 60 : 200); // a vertical edge
        var regs = new byte[PocketCamera.RegisterCount];
        var sig = new int[W * H];

        // positive image (A000 bits 1-2 = 01: P 1, M 0), no edge kernel, exposure = the unit: signal = scene - 128
        regs[0] = 3; regs[2] = 0x10; regs[3] = 0x00;
        GbCameraSensor.Signal(scene, regs, sig);
        check("sensor positive", sig[10] == 60 - 128 && sig[100] == 200 - 128, $"{sig[10]} {sig[100]}");
        // exposure doubles the charge, clipped at full scale
        regs[2] = 0x20;
        GbCameraSensor.Signal(scene, regs, sig);
        check("sensor exposure x2", sig[10] == 120 - 128 && sig[100] == 255 - 128, $"{sig[10]} {sig[100]}");
        regs[2] = 0x10;
        // negative (bits 1-2 = 00: P 0, M 1): -(scene - 128)
        regs[0] = 1;
        GbCameraSensor.Signal(scene, regs, sig);
        check("sensor negative", sig[10] == 68 && sig[100] == -72, $"{sig[10]} {sig[100]}");
        // invert bit with the negative filter gives the positive picture again (write-up 3.1.4)
        regs[4] = 0x08;
        GbCameraSensor.Signal(scene, regs, sig);
        check("sensor invert + negative = positive", sig[10] == 60 - 128 + 1 && sig[100] == 200 - 128 + 1, $"{sig[10]} {sig[100]}");
        regs[4] = 0;
        // edge extraction 1-D (bits 1-2 = 1x: P 1, M 2): this line minus the next; a vertical edge has none
        regs[0] = 5;
        GbCameraSensor.Signal(scene, regs, sig);
        check("sensor 1-D extraction of a vertical edge is flat", sig.All(v => v == 0), $"{sig.Max()}");

        // horizontal enhancement (N 0, VH 01, E3 0), ratio 100 %: P + (2P - W - E)
        regs[0] = 3; regs[1] = 0x20; regs[4] = 0x20;
        GbCameraSensor.Signal(scene, regs, sig);
        int l = 60 - 128, r = 200 - 128;
        check("sensor horizontal enhancement, flat", sig[5 * W + 10] == l && sig[5 * W + 100] == r, $"{sig[5 * W + 10]} {sig[5 * W + 100]}");
        check("sensor horizontal enhancement, dark side of the edge", sig[5 * W + 63] == Math.Clamp(l + (l - r), -128, 127), $"{sig[5 * W + 63]}");
        check("sensor horizontal enhancement, light side", sig[5 * W + 64] == Math.Clamp(r + (r - l), -128, 127), $"{sig[5 * W + 64]}");
        // horizontal extraction, ratio 50 %: (2P - W - E) / 2
        regs[4] = 0x80;
        GbCameraSensor.Signal(scene, regs, sig);
        check("sensor horizontal extraction", sig[5 * W + 10] == 0 && sig[5 * W + 63] == (l - r) / 2 && sig[5 * W + 64] == (r - l) / 2,
            $"{sig[5 * W + 10]} {sig[5 * W + 63]} {sig[5 * W + 64]}");
        // vertical enhancement (N 1, VH 10): a vertical edge is untouched and no 1-D filter runs, whatever A000 says
        regs[0] = 1; regs[1] = 0xC0; regs[4] = 0x20;
        GbCameraSensor.Signal(scene, regs, sig);
        check("sensor vertical enhancement ignores a vertical edge, no 1-D", sig[5 * W + 63] == l && sig[5 * W + 64] == r, $"{sig[5 * W + 63]} {sig[5 * W + 64]}");
        // 2D enhancement (N 1, VH 11), ratio 200 %: P + (4P - N - S - W - E) x 2
        regs[1] = 0xE0; regs[4] = 0x40;
        GbCameraSensor.Signal(scene, regs, sig);
        check("sensor 2D enhancement", sig[5 * W + 63] == Math.Clamp(l + (l - r) * 2, -128, 127) && sig[5 * W + 64] == Math.Clamp(r + (r - l) * 2, -128, 127),
            $"{sig[5 * W + 63]} {sig[5 * W + 64]}");

        // the matrix: a ramp through the converter and one cell's thresholds, against the comparisons of the write-up
        for (int s = -128; s < 128; s++)
            if (GbCameraSensor.Code(s) != ExpectedCode(s)) { check("sensor converter code", false, $"signal {s}"); break; }
        regs = new byte[PocketCamera.RegisterCount];
        regs[0] = 3; regs[2] = 0x10;
        for (int i = 0; i < 16; i++) { regs[6 + i * 3] = 0x80; regs[7 + i * 3] = 0x90; regs[8 + i * 3] = 0xA0; }
        regs[6 + 5 * 3] = 0xFF; regs[7 + 5 * 3] = 0xFF; regs[8 + 5 * 3] = 0xFF; // cell (1, 1): always black
        var ramp = new byte[W * H];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) ramp[y * W + x] = (byte)(x * 2);
        var tiles = new byte[16 * 14 * 16];
        GbCameraSensor.Process(ramp, regs, tiles);
        bool ok = true;
        string bad = "";
        for (int y = 0; y < H && ok; y++)
            for (int x = 0; x < W && ok; x++)
            {
                int code = ExpectedCode(x * 2 - 128);
                int cell = 6 + ((y & 3) * 4 + (x & 3)) * 3;
                int shade = code < regs[cell] ? 3 : code < regs[cell + 1] ? 2 : code < regs[cell + 2] ? 1 : 0;
                int o = ((y >> 3) * 16 + (x >> 3)) * 16 + (y & 7) * 2, bit = 7 - (x & 7);
                int got = (tiles[o] >> bit & 1) | (tiles[o + 1] >> bit & 1) << 1;
                if (got != shade) { ok = false; bad = $"({x},{y}) code {code:X2} expected {shade} got {got}"; }
            }
        check("sensor matrix shades and tile layout", ok, bad);
    }

    // ---------------------------------------------------------------- MBC7

    static void Mbc7Checks(CheckFn check, EqFn eq)
    {
        var rom = Rom(64, 0x22, 0x00, []);
        var h = GbCartridgeHeader.Parse(rom);
        check("mbc7 header", h.Mapper == GbMapperKind.Mbc7 && h.HasBattery && h.RamSize == 256, $"{h.Mapper} {h.RamSize}");
        var c = (Mbc7)Mbc.Create(rom, h);
        c.WriteRom(0x2000, 0x3F); eq("mbc7 bank 63", c.ReadRom(0x4000), 63);
        c.WriteRom(0x2000, 0x05); eq("mbc7 bank 5", c.ReadRom(0x4000), 5);
        eq("mbc7 registers off", c.ReadRam(0xA020), 0xFF);
        c.WriteRom(0x0000, 0x0A); eq("mbc7 first enable alone", c.ReadRam(0xA020), 0xFF);
        c.WriteRom(0x4000, 0x40);
        eq("mbc7 X before a latch", c.ReadRam(0xA020) | c.ReadRam(0xA030) << 8, 0x8000);
        eq("mbc7 Ax6x", c.ReadRam(0xA060), 0x00);
        eq("mbc7 Ax7x", c.ReadRam(0xA070), 0xFF);
        eq("mbc7 B000", c.ReadRam(0xB020), 0xFF);
        c.SetTilt(4096, -2048); // 1 g to the right, 0.5 g towards the top
        c.WriteRam(0xA010, 0xAA); eq("mbc7 latch needs an erase first", c.ReadRam(0xA020) | c.ReadRam(0xA030) << 8, 0x8000);
        c.WriteRam(0xA000, 0x55); c.WriteRam(0xA010, 0xAA);
        eq("mbc7 X latched: right is lower", c.ReadRam(0xA020) | c.ReadRam(0xA030) << 8, 0x81D0 - 0x70);
        eq("mbc7 Y latched: top is higher", c.ReadRam(0xA040) | c.ReadRam(0xA050) << 8, 0x81D0 + 0x38);
        eq("mbc7 address bits 0-3 and 8-11 ignored", c.ReadRam(0xAF2F) | c.ReadRam(0xA03A) << 8, 0x81D0 - 0x70);
        c.SetTilt(0, 0);
        c.WriteRam(0xA010, 0xAA); eq("mbc7 no second latch without an erase", c.ReadRam(0xA020) | c.ReadRam(0xA030) << 8, 0x81D0 - 0x70);
        c.WriteRam(0xA000, 0x55); eq("mbc7 erase resets to 0x8000", c.ReadRam(0xA020) | c.ReadRam(0xA030) << 8, 0x8000);
        c.WriteRam(0xA010, 0xAA); eq("mbc7 level", c.ReadRam(0xA040) | c.ReadRam(0xA050) << 8, 0x81D0);

        // 93LC56 by bit-banging Ax8x: bit 7 CS, bit 6 CLK, bit 1 DI, bit 0 DO
        void Pins(int v) => c.WriteRam(0xA080, (byte)v);
        void Bit(bool di) { Pins(0x80 | (di ? 2 : 0)); Pins(0xC0 | (di ? 2 : 0)); }
        int Do() => c.ReadRam(0xA080) & 1;
        void Command(int bits10) { Pins(0); Pins(0x80); Bit(false); Bit(true); for (int i = 9; i >= 0; i--) Bit((bits10 >> i & 1) != 0); }
        void Data(int word) { for (int i = 15; i >= 0; i--) Bit((word >> i & 1) != 0); }
        void End() { Pins(0x00); Pins(0x80); } // CS falls (programming starts), then rises to show ready
        int Read(int addr, out int dummy)
        {
            Command(0b10_0000_0000 | addr);
            dummy = Do();
            int w = 0;
            for (int i = 0; i < 16; i++) { Bit(false); w = w << 1 | Do(); }
            return w;
        }
        eq("eeprom new chip reads FFFF", Read(3, out int dummy), 0xFFFF);
        eq("eeprom dummy zero before the data", dummy, 0);
        Pins(0);
        Command(0b01_0000_0011); Data(0x1234); End();
        eq("eeprom write without EWEN refused", Read(3, out _), 0xFFFF);
        Pins(0);
        Command(0b00_1100_0000); End(); // EWEN
        Command(0b01_0000_0011); Data(0x1234); End();
        eq("eeprom ready after a write", Do(), 1);
        Command(0b01_1000_0100); Data(0xBEEF); End(); // address bit 7 is ignored: word 4
        eq("eeprom read word 3", Read(3, out _), 0x1234);
        int next = 0;
        for (int i = 0; i < 16; i++) { Bit(false); next = next << 1 | Do(); }
        eq("eeprom sequential read word 4", next, 0xBEEF);
        Pins(0);
        eq("eeprom byte order: bits 15-8 first", c.Ram[6] << 8 | c.Ram[7], 0x1234);
        Command(0b11_0000_0011); End(); // ERASE 3
        eq("eeprom erase", Read(3, out _), 0xFFFF);
        Pins(0);
        Command(0b01_0000_0011); Data(0x1234); Pins(0x80); Bit(false); Pins(0); // a write cut short of CS falling at the right time still counts
        Command(0b00_0100_0000); Data(0x5A5A); End(); // WRAL
        eq("eeprom write all", Read(100, out _), 0x5A5A);
        Pins(0);
        Command(0b00_0000_0000); End(); // EWDS
        Command(0b00_1000_0000); End(); // ERAL refused
        eq("eeprom EWDS protects", Read(0, out _), 0x5A5A);
        Pins(0);
        Command(0b00_1100_0000); End();
        Command(0b00_1000_0000); End(); // ERAL
        check("eeprom erase all", c.Ram.All(b => b == 0xFF), "");
        Pins(0);
        Command(0b01_0000_0000); Data(0x00AA); Pins(0x80); Data(0); // CS never fell: nothing written yet
        eq("eeprom write waits for CS to fall", c.Ram[1], 0xFF);
        Pins(0); eq("eeprom write done when CS falls", c.Ram[1], 0xAA);
        c.PowerOn();
        eq("eeprom kept over a power cycle", c.Ram[1], 0xAA);
        var saved = c.SaveBattery();
        check("mbc7 battery is the EEPROM", saved.Length == 256 && saved[1] == 0xAA, $"{saved.Length}");
    }

    // ---------------------------------------------------------------- states and determinism on a running console

    sealed class Scenes(int seed) : ICameraSource
    {
        int _n = seed;
        public int Calls;
        public bool TryCapture(Span<byte> luminance, int width, int height)
        {
            Calls++;
            _n++;
            for (int i = 0; i < width * height; i++) luminance[i] = (byte)(i % width * 2 + _n * 37);
            return true;
        }
    }

    static string Hash(GameBoy gb) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(gb.SaveStateRaw()))[..16];

    static void StateChecks(CheckFn check)
    {
        var rom = Rom(64, 0xFC, 0x04, CameraProgram());
        var gb = new GameBoy { CameraSource = new Scenes(1) };
        gb.Apu.DiscardOutput = true;
        gb.Load(rom, null);
        int frames = 0;
        while (!((PocketCamera)gb.Cart!).Capturing && frames < 10) { gb.RunFrame(); frames++; }
        check("camera program starts a capture", ((PocketCamera)gb.Cart!).Capturing, "");
        var state = gb.SaveState();
        // a capture takes 32446 + 512 + 16 * 0x1000 M-cycles, about 5.6 frames: within 8 frames this one ends and the next does not
        for (int i = 0; i < 8; i++) gb.RunFrame();
        var picture = gb.Cart!.Ram.AsSpan(PocketCamera.PictureOffset, 3584).ToArray();
        // a fresh console with another source loads the state mid-capture and finishes the same picture
        var gb2 = new GameBoy { CameraSource = new Scenes(500) };
        gb2.Apu.DiscardOutput = true;
        gb2.Load(rom, null);
        gb2.LoadState(state);
        for (int i = 0; i < 8; i++) gb2.RunFrame();
        check("camera state round trip mid-capture", gb2.Cart!.Ram.AsSpan(PocketCamera.PictureOffset, 3584).SequenceEqual(picture), "");
        check("camera picture is not blank", picture.Any(b => b != 0) && picture.Any(b => b != 0xFF), "");

        var trom = Rom(64, 0x22, 0x00, TiltProgram());
        var t = new GameBoy();
        t.Apu.DiscardOutput = true;
        t.Load(trom, null);
        var f = new InputFrame();
        GbInputLayout.SetTilt(ref f, new TiltReading(-0.5f, 1f));
        t.ApplyInput(f);
        t.RunFrame(); t.RunFrame();
        int x = t.Peek(GbMemoryRegion.Wram, 0) | t.Peek(GbMemoryRegion.Wram, 1) << 8, y = t.Peek(GbMemoryRegion.Wram, 2) | t.Peek(GbMemoryRegion.Wram, 3) << 8;
        check("tilt input reaches the game", x == 0x81D0 + 0x38 && y == 0x81D0 - 0x70, $"{x:X4} {y:X4}");
        var ts = t.SaveState();
        var t2 = new GameBoy();
        t2.Load(trom, null);
        t2.LoadState(ts);
        check("tilt state round trip", Hash(t2) == Hash(t), "");
    }

    static void MovieChecks(CheckFn check)
    {
        // record a movie of each cartridge with changing tilt and live pictures, save it, play it back with other sources
        foreach (var (name, rom) in new[] { ("camera", Rom(64, 0xFC, 0x04, CameraProgram())), ("tilt", Rom(64, 0x22, 0x00, TiltProgram())) })
        {
            string? recorded = null, played = null;
            byte[]? file = null;
            int pictures = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                var gb = new GameBoy();
                gb.Apu.DiscardOutput = true;
                gb.Load(rom, null);
                var session = new MovieSession();
                var feed = new CameraFeed { Kind = CameraSourceKind.Camera, Device = new Scenes(pass * 1000), Movies = session, Core = gb };
                gb.CameraSource = feed;
                if (pass == 0) session.StartRecording(gb, true);
                else session.StartPlayback(gb, Movie.FromBytes(file!));
                for (int i = 0; i < 240; i++)
                {
                    var live = new InputFrame();
                    live[0] = (byte)(i / 20 % 2 == 0 ? 0x01 : 0);
                    GbInputLayout.SetTilt(ref live, new TiltReading(MathF.Sin(i / 10f) * (1 - pass), 0.3f * (1 - pass)));
                    var applied = session.Process(live);
                    gb.ApplyInput(applied);
                    gb.RunFrame();
                    session.AfterFrame(gb);
                }
                if (pass == 0) { recorded = Hash(gb); file = session.Movie!.ToBytes(); pictures = session.Movie.Pictures.Count; }
                else played = Hash(gb);
            }
            check($"movie of the {name} cartridge replays with other live input", recorded == played, $"{recorded} vs {played}");
            if (name == "camera") check("movie keeps the camera pictures", pictures > 10, $"{pictures} pictures");
        }

        // netplay: the feed gives the test pattern whatever the camera shows
        var feedNp = new CameraFeed { Device = new Scenes(7), Netplay = true };
        string? notice = null;
        feedNp.Notice += m => notice = m;
        var buf = new byte[128 * 112];
        check("netplay camera uses the test pattern", !feedNp.TryCapture(buf, 128, 112) && notice != null, "");
    }

    // ---------------------------------------------------------------- device pictures and tilt maths

    static void PictureChecks(CheckFn check)
    {
        // a 4 x 2 luminance plane: row 0 = 10 20 30 40, row 1 = 50 60 70 80 (pixel stride 2: bytes between are junk)
        byte[] src = [10, 0, 20, 0, 30, 0, 40, 0, 50, 0, 60, 0, 70, 0, 80, 0];
        var d = new byte[8];
        CameraPicture.FromLuma(src, 4, 2, 8, 2, false, 0, d, 4, 2);
        check("picture as it is", d.AsSpan().SequenceEqual(new byte[] { 10, 20, 30, 40, 50, 60, 70, 80 }), string.Join(' ', d));
        CameraPicture.FromLuma(src, 4, 2, 8, 2, true, 0, d, 4, 2);
        check("picture mirrored", d.AsSpan().SequenceEqual(new byte[] { 40, 30, 20, 10, 80, 70, 60, 50 }), string.Join(' ', d));
        // turned 90 degrees clockwise: 2 wide, 4 high; the old bottom-left (50) is the new top-left
        CameraPicture.FromLuma(src, 4, 2, 8, 2, false, 90, d, 2, 4);
        check("picture turned 90", d.AsSpan().SequenceEqual(new byte[] { 50, 10, 60, 20, 70, 30, 80, 40 }), string.Join(' ', d));
        CameraPicture.FromLuma(src, 4, 2, 8, 2, false, 180, d, 4, 2);
        check("picture turned 180", d.AsSpan().SequenceEqual(new byte[] { 80, 70, 60, 50, 40, 30, 20, 10 }), string.Join(' ', d));
        CameraPicture.FromLuma(src, 4, 2, 8, 2, false, 270, d, 2, 4);
        check("picture turned 270", d.AsSpan().SequenceEqual(new byte[] { 40, 80, 30, 70, 20, 60, 10, 50 }), string.Join(' ', d));
        // a wide picture is cropped in the middle to the destination's shape, then averaged
        var one = new byte[1];
        CameraPicture.FromLuma(src, 4, 2, 8, 2, false, 0, one, 1, 1);
        check("picture centre crop and average", one[0] == (20 + 30 + 60 + 70) / 4, one[0].ToString());
        // BGRA rows: blue, green, red, alpha
        byte[] bgra = [0, 0, 255, 255, 0, 255, 0, 255];
        var two = new byte[2];
        CameraPicture.FromBgra32(bgra, 2, 1, 8, false, two, 2, 1);
        check("picture from BGRA (red, green)", two[0] == CameraPicture.Luma(255, 0, 0) && two[1] == CameraPicture.Luma(0, 255, 0), $"{two[0]} {two[1]}");
        check("picture short source refused", Throws(() => CameraPicture.FromLuma(src, 4, 3, 8, 2, false, 0, d, 4, 2)), "");

        // tilt: Android readings point away from gravity (device axes: x right, y top)
        const float G = TiltMath.StandardGravity;
        var flat = TiltMath.Screen(0, 0, 0);
        check("tilt flat is level", flat.X == 0 && flat.Y == 0, $"{flat}");
        var rightDown = TiltMath.Screen(-G / 2, 0, 0);
        check("tilt right side down is +X", Math.Abs(rightDown.X - 0.5f) < 1e-4f && rightDown.Y == 0, $"{rightDown}");
        var bottomDown = TiltMath.Screen(0, G / 2, 0);
        check("tilt bottom down is +Y", Math.Abs(bottomDown.Y - 0.5f) < 1e-4f && bottomDown.X == 0, $"{bottomDown}");
        // the screen turned a quarter counter-clockwise (landscape, the device's top on the left): the device's right is up
        var land = TiltMath.Screen(G / 2, 0, 1);
        check("tilt landscape: device x is the screen's up", Math.Abs(land.Y - 0.5f) < 1e-4f && land.X == 0, $"{land}");
        var land3 = TiltMath.Screen(0, G / 2, 3);
        check("tilt landscape 270: device y is the screen's right", Math.Abs(land3.X + 0.5f) < 1e-4f && Math.Abs(land3.Y) < 1e-4f, $"{land3}");
        var cal = TiltMath.Input(0, G / 2, 0, new TiltReading(0, 0.5f), 2f);
        check("tilt calibrated level", Math.Abs(cal.X) < 1e-4f && Math.Abs(cal.Y) < 1e-4f, $"{cal}");
        var sens = TiltMath.Input(-G / 4, G / 2, 0, new TiltReading(0, 0.5f), 2f);
        check("tilt sensitivity", Math.Abs(sens.X - 0.5f) < 1e-4f, $"{sens}");
        check("tilt units round trip", TiltReading.Encode(TiltReading.Decode(TiltReading.Encode(0.3f))) == TiltReading.Encode(0.3f) && TiltReading.Encode(10f) == short.MaxValue, "");
    }

    static bool Throws(Action a)
    {
        try { a(); return false; }
        catch (ArgumentException) { return true; }
    }

    // ---------------------------------------------------------------- scripted screenshots

    public static int Shot(string[] a)
    {
        if (a.Length < 4) { Console.WriteLine("gbsensorshot <rom|zip> <script> <outdir> [--model dmg|cgb] [--picture <png>]"); return 1; }
        var file = GbRomFile.Read(File.ReadAllBytes(a[1]), a[1]);
        int mi = Array.IndexOf(a, "--model");
        var gb = new GameBoy { RequestedModel = mi > 0 && a[mi + 1] == "dmg" ? GbModel.Dmg : mi > 0 && a[mi + 1] == "cgb" ? GbModel.Cgb : GbModel.Auto };
        gb.Apu.DiscardOutput = true;
        int pi = Array.IndexOf(a, "--picture");
        if (pi > 0)
        {
            var px = PngReader.Decode(File.ReadAllBytes(a[pi + 1]), out int w, out int h);
            var still = new byte[128 * 112];
            var argb = new int[px.Length];
            for (int i = 0; i < px.Length; i++) argb[i] = (int)px[i];
            CameraPicture.FromArgb(argb, w, h, false, still, 128, 112);
            gb.CameraSource = new CameraFeed { Kind = CameraSourceKind.ImageFile, Still = still, StillWidth = 128, StillHeight = 112 };
        }
        gb.Load(file.Image, null);
        Directory.CreateDirectory(a[3]);
        int frame = 0;
        foreach (var raw in File.ReadAllLines(a[2]))
        {
            var line = raw.Split('#')[0].Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int n = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
            byte buttons = 0;
            if (parts.Length > 1)
                foreach (char ch in parts[1])
                    buttons |= ch switch { 'A' => 1, 'B' => 2, 's' => 4, 'S' => 8, 'U' => 16, 'D' => 32, 'L' => 64, 'R' => 128, _ => 0 };
            var tilt = TiltReading.Level;
            if (parts.Length > 2)
            {
                var xy = parts[2].Split(',');
                tilt = new TiltReading(float.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture));
            }
            for (int i = 0; i < n; i++)
            {
                var f = new InputFrame();
                f[0] = buttons;
                GbInputLayout.SetTilt(ref f, tilt);
                gb.ApplyInput(f);
                gb.RunFrame();
                frame++;
            }
            int si = Array.IndexOf(parts, "shot");
            if (si > 0 && si + 1 < parts.Length)
            {
                string path = Path.Combine(a[3], parts[si + 1] + ".png");
                PngWriter.Save(path, gb.FrameBuffer, GameBoy.ScreenWidth, GameBoy.ScreenHeight);
                Console.WriteLine($"frame {frame}: {Path.GetFullPath(path)}");
            }
        }
        if (((NesCore.Systems.IConsoleCore)gb).BatteryRam is { } bat) Console.WriteLine($"battery: {bat.Length} bytes, {bat.Count(b => b != 0xFF)} not FF, {bat.Count(b => b != 0)} not 0");
        return 0;
    }
}
