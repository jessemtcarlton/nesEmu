using Ps1Core;

static partial class InspectTest
{
    /// <summary>A PlayStation on the debugger's stand-in boot ROM (CpuDebugTest.Ps1StandIn: it only loops; BeamRacer has no BIOS
    /// of its own and the console's is the user's), with a scene the test sets up itself: a pattern in VRAM, the display on,
    /// a 4-bit texture drawn through a CLUT, and SPU voice 1 playing a looped square wave.</summary>
    static void AddPs1(List<ViewerGame> games) => games.Add(new ViewerGame("ps1 stand-in", Ps1Scene, 30, 0xB4F8387Au));

    static Playstation Ps1Scene()
    {
        var bios = CpuDebugTest.Ps1StandIn();
        var p = new Playstation { BiosFor = _ => bios };
        p.LoadBiosOnly();
        var m = p.Machine;
        var vram = m.Gpu.Vram;
        for (int y = 0; y < 512; y++)
            for (int x = 0; x < 1024; x++) vram[y * 1024 + x] = (ushort)((x / 8 & 0x1F) | (y / 8 & 0x1F) << 5 | ((x + y) / 16 & 0x1F) << 10);
        // a CLUT of 16 colours at (0, 480), the texture page 4-bit at (640, 0) holding the indexes 0-15 in turn, texel by texel
        for (int i = 0; i < 16; i++) vram[480 * 1024 + i] = (ushort)(i * 2 | (31 - i * 2) << 5 | 0x8000);
        for (int y = 0; y < 256; y++)
            for (int x = 0; x < 64; x++) vram[y * 1024 + 640 + x] = (ushort)((x * 4 & 15) | (x * 4 + 1 & 15) << 4 | (x * 4 + 2 & 15) << 8 | (x * 4 + 3 & 15) << 12);
        void Gp0(uint w) => m.Write32(0x1F801810, w);
        void Gp1(uint w) => m.Write32(0x1F801814, w);
        Gp1(0x08000001); // 320 x 240
        Gp1(0x05000000); // the display area at (0, 0)
        Gp1(0x03000000); // the display on
        Gp0(0xE3000000); Gp0(0xE4000000 | 239 << 10 | 319); // the drawing area
        Gp0(0xE1000000 | 10); // the texture page at (640, 0), 4-bit
        Gp0(0x64808080); Gp0(0x00200020); Gp0((480u << 6) << 16); Gp0(0x00400040); // a 64 x 64 textured rectangle
        // SPU: one ADPCM block (start, end and repeat) of a square wave at 1000h, voice 1 at full volume keyed on
        var ram = m.Spu.Ram;
        ram[0x1000] = 0x00; ram[0x1001] = 0x07;
        for (int i = 0; i < 14; i++) ram[0x1002 + i] = (byte)(i < 7 ? 0x77 : 0x99);
        void Spu(uint o, ushort v) => m.Write16(0x1F801C00 + o, v);
        Spu(0x180, 0x3FFF); Spu(0x182, 0x3FFF); // the main volume
        Spu(0x000, 0x3FFF); Spu(0x002, 0x3FFF); // voice 1's volume
        Spu(0x004, 0x0800); // its pitch (22 kHz)
        Spu(0x006, 0x1000 / 8); Spu(0x00E, 0x1000 / 8); // its start and repeat addresses
        Spu(0x008, 0x00FF); Spu(0x00A, 0x0000); // fastest attack, sustain at full
        Spu(0x1AA, 0xC000); // the SPU on, unmuted
        Spu(0x188, 0x0001); // key on voice 1
        return p;
    }
}
