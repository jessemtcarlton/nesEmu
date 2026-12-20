using GbCore.Mbcs;
using NesCore.Display;
using NesEmu.Video;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's camera and tilt pass: lists the webcams without opening any, then runs a small generated camera cartridge
    /// (its program takes pictures in a loop) through the main window and checks that the pictures are the test pattern (the
    /// selftest's camera setting) and that the webcam stayed off; then a generated MBC7 cartridge whose program copies the
    /// accelerometer to work RAM reads level. Never opens the real camera.
    /// </summary>
    static int SensorSelfTest(MainForm form, EmulatorHost host, string outDir)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: sensors: FAIL " + what); } }
        try { Console.WriteLine($"selftest: webcams listed (none opened): {MfCamera.Devices().Count}"); }
        catch (IOException e) { Console.WriteLine("selftest: webcams could not be listed: " + e.Message); }

        string camRom = Path.Combine(outDir, "selftest-camera.gb"), tiltRom = Path.Combine(outDir, "selftest-tilt.gbc");
        File.WriteAllBytes(camRom, SensorRom(0xFC, 0x04, CameraLoop()));
        File.WriteAllBytes(tiltRom, SensorRom(0x22, 0x00, TiltLoop()));

        host.Paused = false;
        host.SpeedPercent = 0;
        if (!form.OpenRom(camRom)) { Console.Error.WriteLine("selftest: sensors: could not open the camera cartridge"); return 30; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long start = Interlocked.Read(ref host.FramesRun);
        while (Interlocked.Read(ref host.FramesRun) - start < 30 && sw.Elapsed.TotalSeconds < 20) Pump(20);
        host.Paused = true;
        Pump(100);
        byte[] picture;
        lock (host.EmuLock)
        {
            Check(host.Gb.Cart is PocketCamera, "camera cartridge loaded");
            picture = host.Gb.Cart!.Ram.AsSpan(PocketCamera.PictureOffset, 16 * 14 * 16).ToArray();
        }
        Check(!host.CameraInUse, "the webcam stayed off");
        // what the test pattern looks like through the program's settings (exposure 0x1000, positive, thresholds 0x70/0x80/0x90)
        var scene = new byte[PocketCamera.Width * PocketCamera.Height];
        NesCore.Sensors.CameraTestPattern.Fill(scene, PocketCamera.Width, PocketCamera.Height);
        var regs = new byte[PocketCamera.RegisterCount];
        regs[0] = 3; regs[2] = 0x10;
        for (int i = 0; i < 16; i++) { regs[6 + i * 3] = 0x70; regs[7 + i * 3] = 0x80; regs[8 + i * 3] = 0x90; }
        var want = new byte[16 * 14 * 16];
        GbCameraSensor.Process(scene, regs, want);
        Check(picture.AsSpan().SequenceEqual(want), "the camera took the test pattern");
        SavePicture(want, Path.Combine(outDir, "camera-test-pattern.png"));

        host.Paused = false;
        if (!form.OpenRom(tiltRom)) { Console.Error.WriteLine("selftest: sensors: could not open the tilt cartridge"); return 31; }
        start = Interlocked.Read(ref host.FramesRun);
        sw.Restart();
        while (Interlocked.Read(ref host.FramesRun) - start < 10 && sw.Elapsed.TotalSeconds < 20) Pump(20);
        host.Paused = true;
        Pump(100);
        lock (host.EmuLock)
        {
            int x = host.Gb.Peek(GbCore.GbMemoryRegion.Wram, 0) | host.Gb.Peek(GbCore.GbMemoryRegion.Wram, 1) << 8;
            Check(host.Gb.HasTilt && x is >= 0x8000 and < 0x8400, $"tilt cartridge reads the accelerometer ({x:X4})");
        }
        return fail == 0 ? 0 : 32;
    }

    /// <summary>The camera's tiles as a 128 x 112 picture (white to black), for looking at.</summary>
    static void SavePicture(byte[] tiles, string path)
    {
        var px = new uint[128 * 112];
        uint[] shades = [0xFFFFFFFF, 0xFFAAAAAA, 0xFF555555, 0xFF000000];
        for (int y = 0; y < 112; y++)
            for (int x = 0; x < 128; x++)
            {
                int o = ((y >> 3) * 16 + (x >> 3)) * 16 + (y & 7) * 2, bit = 7 - (x & 7);
                px[y * 128 + x] = shades[(tiles[o] >> bit & 1) | (tiles[o + 1] >> bit & 1) << 1];
            }
        PngWriter.Save(path, px, 128, 112);
    }

    static byte[] SensorRom(byte type, byte ramCode, byte[] program)
    {
        var rom = new byte[64 * 0x4000];
        rom[0x100] = 0x00; rom[0x101] = 0xC3; rom[0x102] = 0x50; rom[0x103] = 0x01; // NOP; JP 0x0150
        "SENSORTEST"u8.CopyTo(rom.AsSpan(0x134));
        if (type == 0x22) rom[0x143] = 0x80;
        rom[0x147] = type; rom[0x148] = 0x05; rom[0x149] = ramCode;
        byte hc = 0;
        for (int i = 0x134; i <= 0x14C; i++) hc = (byte)(hc - rom[i] - 1);
        rom[0x14D] = hc;
        program.CopyTo(rom, 0x150);
        return rom;
    }

    /// <summary>Exposure 0x1000, thresholds 0x70/0x80/0x90 everywhere, then capture in a loop.</summary>
    static byte[] CameraLoop()
    {
        var p = new List<byte>
        {
            0x3E, 0x10, 0xEA, 0x00, 0x40, // registers at 0xA000
            0x3E, 0x10, 0xEA, 0x02, 0xA0, // exposure 0x1000
            0x21, 0x06, 0xA0, 0x06, 0x10, // LD HL,0xA006; LD B,16
            0x36, 0x70, 0x23, 0x36, 0x80, 0x23, 0x36, 0x90, 0x23, 0x05, 0x20, 0xF4,
        };
        int loop = p.Count;
        p.AddRange([0x3E, 0x03, 0xEA, 0x00, 0xA0]);
        int wait = p.Count;
        p.AddRange([0xFA, 0x00, 0xA0, 0xE6, 0x01, 0x20, 0x00]);
        p[^1] = (byte)(wait - p.Count);
        p.AddRange([0x18, 0x00]);
        p[^1] = (byte)(loop - p.Count);
        return p.ToArray();
    }

    /// <summary>Enables the MBC7 registers, then latches and copies X and Y to 0xC000-0xC003 in a loop.</summary>
    static byte[] TiltLoop()
    {
        var p = new List<byte> { 0x3E, 0x0A, 0xEA, 0x00, 0x00, 0x3E, 0x40, 0xEA, 0x00, 0x40 };
        int loop = p.Count;
        p.AddRange([0x3E, 0x55, 0xEA, 0x00, 0xA0, 0x3E, 0xAA, 0xEA, 0x10, 0xA0]);
        foreach (var (src, dst) in new[] { (0x20, 0), (0x30, 1), (0x40, 2), (0x50, 3) }) p.AddRange([0xFA, (byte)src, 0xA0, 0xEA, (byte)dst, 0xC0]);
        p.AddRange([0x18, 0x00]);
        p[^1] = (byte)(loop - p.Count);
        return p.ToArray();
    }
}
