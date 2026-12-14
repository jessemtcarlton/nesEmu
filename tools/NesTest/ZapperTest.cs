using NesCore;

/// <summary>Synthetic 6502 program draws a white 32x32 box (x/y 80..111) on black and polls $4017 for light.</summary>
static class ZapperTest
{
    const int BoxX = 80, BoxY = 80, BoxSize = 32;

    static Nes Build(out ushort lightAddr)
    {
        var p = new List<byte>();
        ushort Org() => (ushort)(0x8000 + p.Count);
        void B(params byte[] b) => p.AddRange(b);
        void Sta(ushort a) => B(0x8D, (byte)a, (byte)(a >> 8));
        void Lda(byte v) => B(0xA9, v);
        void Wait() => B(0x2C, 0x02, 0x20, 0x10, 0xFB); // BIT $2002 / BPL -5
        B(0x78, 0xD8, 0xA2, 0xFF, 0x9A);          // SEI CLD LDX #$FF TXS
        Lda(0); Sta(0x2000); Sta(0x2001);
        Wait(); Wait();
        Lda(0x3F); Sta(0x2006); Lda(0); Sta(0x2006);
        Lda(0x0F); Sta(0x2007); Sta(0x2007); Sta(0x2007); Lda(0x30); Sta(0x2007); // black x3, white
        for (int row = 0; row < BoxSize / 8; row++)
        {
            int addr = 0x2000 + (BoxY / 8 + row) * 32 + BoxX / 8;
            Lda((byte)(addr >> 8)); Sta(0x2006); Lda((byte)addr); Sta(0x2006);
            Lda(1); for (int i = 0; i < BoxSize / 8; i++) Sta(0x2007);
        }
        Lda(0); Sta(0x2006); Sta(0x2006); Sta(0x2005); Sta(0x2005); Sta(0x2000);
        Lda(0x0A); Sta(0x2001);
        ushort poll = Org();
        B(0xAD, 0x17, 0x40, 0x29, 0x08);          // LDA $4017 / AND #$08
        int beqAt = p.Count; B(0xF0, 0x00);       // BEQ light (patched)
        B(0x4C, (byte)poll, (byte)(poll >> 8));   // JMP poll
        lightAddr = Org();
        p[beqAt + 1] = (byte)(lightAddr - (0x8000 + beqAt + 2));
        Sta(0x0010);
        Wait();
        B(0x4C, (byte)poll, (byte)(poll >> 8));

        var rom = new byte[16 + 0x8000 + 0x2000];
        rom[0] = (byte)'N'; rom[1] = (byte)'E'; rom[2] = (byte)'S'; rom[3] = 0x1A; rom[4] = 2; rom[5] = 1;
        p.CopyTo(rom, 16);
        for (int v = 0x7FFA; v <= 0x7FFF; v += 2) { rom[16 + v] = 0x00; rom[16 + v + 1] = 0x80; }
        for (int i = 0; i < 16; i++) rom[16 + 0x8000 + 16 + i] = 0xFF; // tile 1 = solid colour 3
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, rom));
        return nes;
    }

    /// <summary>Runs two whole frames; returns the scanline at which the program first saw light in the second (-1 = never).</summary>
    static int FirstLightScanline(Nes nes, ushort lightAddr)
    {
        int hit = -1;
        for (int f = 0; f < 2; f++)
        {
            hit = -1;
            long fc = nes.Ppu.FrameCount;
            while (nes.Ppu.FrameCount == fc)
            {
                if (nes.Cpu.PC == lightAddr && nes.Ppu.Scanline < 240 && hit < 0) hit = nes.Ppu.Scanline;
                nes.Cpu.Step();
            }
        }
        return hit;
    }

    static void StepToScanline(Nes nes, int sl)
    {
        while (nes.Ppu.Scanline != sl) nes.Cpu.Step();
    }

    public static int Run()
    {
        int fail = 0;
        void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {extra}"); if (!ok) fail++; }

        var nes = Build(out var light);
        for (int i = 0; i < 4; i++) nes.RunFrame(); // let init finish
        var z = nes.Zapper;

        // Zapper disabled: bits 3/4 of $4017 stay clear and the program sees "light" (bit3 == 0) on every poll.
        nes.ZapperPort = 0; z.AimX = 96; z.AimY = 96; z.Fire(3);
        Check("disabled: $4017 bits 3/4 clear", (nes.Peek(0x4017) & 0x18) == 0 && (nes.Peek(0x4016) & 0x18) == 0);

        nes.ZapperPort = 2;
        z.Release();
        z.AimX = 96; z.AimY = 96;
        int h = FirstLightScanline(nes, light);
        Check("inside box: light at scanline ~94", h >= 94 && h <= 95, $"(got {h})");
        z.AimX = 96; z.AimY = 78;
        h = FirstLightScanline(nes, light);
        Check("just above box (radius 2): light at scanline ~80", h >= 80 && h <= 81, $"(got {h})");
        z.AimX = 96; z.AimY = 60;
        h = FirstLightScanline(nes, light);
        Check("above box: no light", h == -1, $"(got {h})");
        z.AimX = 200; z.AimY = 200;
        h = FirstLightScanline(nes, light);
        Check("outside box: no light", h == -1, $"(got {h})");
        z.AimX = -1; z.AimY = -1;
        h = FirstLightScanline(nes, light);
        Check("offscreen: no light", h == -1, $"(got {h})");
        z.AimX = 40; z.AimY = 96;
        h = FirstLightScanline(nes, light);
        Check("left of box: no light", h == -1, $"(got {h})");

        // decay, checked statically while stepping through a frame
        z.AimX = 96; z.AimY = 96;
        StepToScanline(nes, 50);
        Check("beam above aim: no light", (nes.Peek(0x4017) & 0x08) != 0);
        StepToScanline(nes, 100);
        Check("beam just past aim: light sensed", (nes.Peek(0x4017) & 0x08) == 0);
        StepToScanline(nes, 130);
        Check("beam 30+ lines past aim: light decayed", (nes.Peek(0x4017) & 0x08) != 0);

        // trigger
        Check("trigger idle: bit4 clear", (nes.Peek(0x4017) & 0x10) == 0);
        z.Fire(3);
        Check("trigger fired: bit4 set", (nes.Peek(0x4017) & 0x10) != 0);
        nes.RunFrame(); nes.RunFrame();
        Check("trigger still held after 2 frames", (nes.Peek(0x4017) & 0x10) != 0);
        nes.RunFrame(); nes.RunFrame();
        Check("trigger released after hold", (nes.Peek(0x4017) & 0x10) == 0);

        // port 1 selection: $4016 gets the gun, $4017 is the pad again
        nes.ZapperPort = 1; z.Fire(3);
        Check("port 1: $4016 shows trigger", (nes.Peek(0x4016) & 0x10) != 0);
        Check("port 1: $4017 is the pad", (nes.Peek(0x4017) & 0x18) == 0);

        // aiming through the GPU renderers' geometry: flat filters map linearly; the curved CRT maps through the shader's warp
        {
            var o = new NesCore.Display.DisplayOptions { Aspect = NesCore.Display.AspectMode.Square, IntegerScaling = true, Filter = NesCore.Display.FilterMode.Crt };
            int vw = 1280, vh = 1000; // dest rect 1024x960 at (128, 20)
            bool c0 = NesCore.Display.DisplayGeometry.ViewToNes(o, vw, vh, 128 + 512, 20 + 480, out int cx, out int cy, crtWarp: true);
            Check("crt warp: centre maps to centre", c0 && cx == 128 && cy == 120, $"({cx},{cy})");
            bool f1 = NesCore.Display.DisplayGeometry.ViewToNes(o, vw, vh, 128 + 100, 20 + 100, out int fx, out int fy);
            bool w1 = NesCore.Display.DisplayGeometry.ViewToNes(o, vw, vh, 128 + 100, 20 + 100, out int wx, out int wy, crtWarp: true);
            Check("flat: linear mapping", f1 && fx == 25 && fy == 25, $"({fx},{fy})");
            Check("crt warp: corner region pushed outwards", w1 && wx < fx && wy < fy, $"({wx},{wy}) vs ({fx},{fy})");
            bool w2 = NesCore.Display.DisplayGeometry.ViewToNes(o, vw, vh, 128 + 1, 20 + 1, out _, out _, crtWarp: true);
            Check("crt warp: extreme corner is off the tube", !w2);
            // same function as the shader's Warp(): (0.25, 0.25) -> pos (-0.5, -0.5) * (1 + 0.25 * 0.031, 1 + 0.25 * 0.041) * 0.5 + 0.5
            var (u, v) = NesCore.Display.DisplayGeometry.CrtWarp(0.25, 0.25, 1);
            Check("crt warp matches shader formula", Math.Abs(u - 0.2480625) < 1e-9 && Math.Abs(v - 0.2474375) < 1e-9, $"{u:0.0000000},{v:0.0000000}");
        }

        Console.WriteLine(fail == 0 ? "zappertest: all passed" : $"zappertest: {fail} FAILED");
        return fail == 0 ? 0 : 1;
    }
}
