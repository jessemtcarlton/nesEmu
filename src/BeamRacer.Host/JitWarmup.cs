using NesCore;

namespace NesEmu;

/// <summary>
/// Runs the emulator core for a few hundred frames on a low-priority background thread at start-up, using a tiny built-in
/// cartridge (rendering on, NMI + OAM DMA every frame, pulse/triangle/noise playing). .NET first runs each method as quick
/// unoptimised code that gathers profile data, then swaps in optimised code; during that phase single frames took up to
/// ~18 ms instead of ~2 ms, so the first second of a game produced audio late and dropped out 5-17 times. Warmed up, the
/// first game frames already run optimised code (and keep the profile-guided speed: ~575 fps vs ~395 with PGO off).
/// </summary>
static class JitWarmup
{
    public static void Start() =>
        new Thread(Run) { IsBackground = true, Name = "JIT warm-up", Priority = ThreadPriority.BelowNormal }.Start();

    static void Run()
    {
        try
        {
            var nes = new Nes();
            nes.LoadCartridge(Cartridge.FromBytes(nes, BuildRom()));
            var buf = new float[8192];
            // ~400 frames: enough calls for every hot method to be promoted (30 calls, then the 100 ms call-counting
            // delay, then the optimised compile); the sleeps leave the tier-up compiler room and keep this light
            for (int f = 0; f < 400; f++)
            {
                nes.RunFrame();
                nes.Apu.ReadSamples(buf);
                if ((f & 15) == 15) Thread.Sleep(10);
            }
        }
        catch { } // a warm-up failure must never affect the app
    }

    static byte[] BuildRom()
    {
        var rom = new byte[16 + 16384 + 8192];
        "NES\x1A"u8.CopyTo(rom); rom[4] = 1; rom[5] = 1; // NROM-128, 8 KB CHR-ROM
        for (int i = 0; i < 8192; i++) rom[16 + 16384 + i] = (byte)(i * 37); // non-blank tiles
        byte[] code =
        [
            0x78, 0xD8, 0xA2, 0xFF, 0x9A,                   // SEI CLD LDX #$FF TXS
            0xA9, 0x0F, 0x8D, 0x15, 0x40,                   // LDA #$0F STA $4015  (pulse1/2, triangle, noise on)
            0xA9, 0xBF, 0x8D, 0x00, 0x40,                   // pulse 1: duty/volume
            0xA9, 0x40, 0x8D, 0x02, 0x40, 0xA9, 0x08, 0x8D, 0x03, 0x40,
            0xA9, 0xFF, 0x8D, 0x08, 0x40, 0x8D, 0x0A, 0x40, 0xA9, 0x08, 0x8D, 0x0B, 0x40, // triangle
            0xA9, 0x3F, 0x8D, 0x0C, 0x40, 0xA9, 0x04, 0x8D, 0x0E, 0x40, 0x8D, 0x0F, 0x40, // noise
            0xA9, 0x80, 0x8D, 0x00, 0x20,                   // NMI on
            0xA9, 0x1E, 0x8D, 0x01, 0x20,                   // background + sprites on
            0xE6, 0x00, 0xA5, 0x00, 0x8D, 0x02, 0x40,       // loop ($C03D): INC $00 LDA $00 STA $4002
            0x4C, 0x3D, 0xC0,                               // JMP loop ($C03D)
            0xA9, 0x00, 0x8D, 0x03, 0x20, 0xA9, 0x02, 0x8D, 0x14, 0x40, // NMI ($C047): OAM DMA from $0200
            0xAD, 0x02, 0x20, 0x40,                         // LDA $2002 RTI
        ];
        code.CopyTo(rom, 16);
        for (int i = 0; i < 256; i++) rom[16 + 0x1000 + i] = (byte)(i * 13); // not used as code; keeps PRG non-uniform
        void Vec(int at, int target) { rom[16 + at - 0xC000] = (byte)target; rom[16 + at - 0xC000 + 1] = (byte)(target >> 8); }
        Vec(0xFFFA, 0xC047); Vec(0xFFFC, 0xC000); Vec(0xFFFE, 0xC047);
        return rom;
    }
}
