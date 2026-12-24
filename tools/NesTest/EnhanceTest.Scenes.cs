using MsxCore;
using NesCore.Systems;

/// <summary>The sprite limit on each video chip, on a scene built by hand (no ROM: the program in each synthetic ROM only spins).
/// Each scene puts more sprites on one line than the chip draws, once with the option off and once with it on. With the option on
/// the sprites past the limit are drawn (their pixels appear in the picture: exactly their count times the pixels of a sprite when
/// they are opaque and do not overlap what the chip draws), and the state hash equals the option-off run on every frame, and so do
/// the chip's flags where the chip has them (overflow, fifth sprite, collision, time over).
/// Sprites the chip draws but that show nothing (tile 0 is empty) count toward its limit, so an extra sprite can lie over one
/// without hiding behind it.
/// </summary>
static partial class EnhanceTest
{
    /// <summary>One sprite scene: the chip, how to build it, the sprites past its line limit, the pixels each one adds (-1: not
    /// counted exactly), and the chip's flags (null: the chip has none that are readable). <paramref name="ExpectFlagsOr"/>: the
    /// flags the option-off run must show over the whole scene (null: not checked). <paramref name="SamePicture"/>: the last
    /// picture must equal the option-off run's (a scene whose sprites past the limit must not be drawn).</summary>
    sealed record SpriteScene(string Name, Func<IConsoleCore> Make, Action<IConsoleCore> Build, Func<IConsoleCore, ulong>? Flags, int Extra, int PixelsEach,
        ulong? ExpectFlagsOr = null, bool SamePicture = false);

    /// <summary>What one run of a scene shows: after every frame, the state hash, the chip's flags and the picture's hash, and the
    /// last picture; the flags' OR over the run (the scene must reach the limit, so some flag must show).</summary>
    sealed class SpriteRun
    {
        public uint[] States = [], Pictures = [];
        public ulong[] Flags = [];
        public uint[] Last = [];
        public ulong FlagsOr;
    }

    const int SceneFrames = 3;

    static SpriteRun RunScene(SpriteScene sc, bool sprites)
    {
        var core = sc.Make();
        ((IEnhancedCore)core).Enhancements = sprites ? new Enhancements(true, 0, false) : Enhancements.Off;
        // a warm-up first (a BIOS clears the video memory when it starts), the same in both runs
        for (int w = 0; w < (core is MsxCore.Msx ? 120 : 4); w++) { core.ApplyInput(default); core.RunFrame(); while (core.ReadSamples(Drain) > 0) { } }
        sc.Build(core);
        var run = new SpriteRun { States = new uint[SceneFrames], Flags = new ulong[SceneFrames], Pictures = new uint[SceneFrames] };
        for (int f = 0; f < SceneFrames; f++)
        {
            core.ApplyInput(default);
            core.RunFrame();
            while (core.ReadSamples(Drain) > 0) { }
            run.States[f] = core.StateHash();
            run.Flags[f] = sc.Flags?.Invoke(core) ?? 0;
            run.FlagsOr |= run.Flags[f];
            run.Pictures[f] = PictureHash(core);
        }
        run.Last = core.FrameBuffer.AsSpan(0, core.FrameWidth * core.FrameHeight).ToArray();
        return run;
    }

    static void SpriteSceneCheck(SpriteScene sc)
    {
        var off = RunScene(sc, sprites: false);
        var on = RunScene(sc, sprites: true);
        if (sc.Extra != 0) // 0: the scene adds no pixel (its check is the flags), -1: some pixels, the count not known
        {
            int px = 0;
            for (int i = 0; i < off.Last.Length && i < on.Last.Length; i++) if (off.Last[i] != on.Last[i]) px++;
            int want = sc.Extra * sc.PixelsEach;
            bool drawn = px > 0 && (sc.PixelsEach < 0 || px == want);
            Check(drawn, $"    {sc.Name}: the sprites past the limit are drawn ({px} pixels differ on the last frame{(sc.PixelsEach >= 0 ? $", want {want}" : "")})");
        }
        int d = FirstDiff(off.States, on.States);
        Check(d < 0, $"    {sc.Name}: the state hash equals the option-off run on every frame{(d >= 0 ? $" (differs from frame {d})" : "")}");
        if (sc.Flags != null)
        {
            bool flags = off.Flags.SequenceEqual(on.Flags) && off.FlagsOr != 0;
            Check(flags, $"    {sc.Name}: the chip's flags equal the option-off run's on every frame (flags {off.FlagsOr:X2}{(off.Flags.SequenceEqual(on.Flags) ? "" : ", " + Describe(off.Flags, on.Flags))})");
        }
        if (sc.ExpectFlagsOr is ulong expected)
            Check(off.FlagsOr == expected, $"    {sc.Name}: the chip's flags over the run are {expected:X2} (off: {off.FlagsOr:X2})");
        if (sc.SamePicture)
        {
            int px = 0;
            for (int i = 0; i < off.Last.Length && i < on.Last.Length; i++) if (off.Last[i] != on.Last[i]) px++;
            Check(px == 0 && off.Last.Length == on.Last.Length, $"    {sc.Name}: the last picture equals the option-off run's ({px} pixels differ)");
        }
    }

    static string Describe(ulong[] off, ulong[] on)
    {
        for (int i = 0; i < off.Length; i++) if (off[i] != on[i]) return $"frame {i}: off {off[i]:X2} on {on[i]:X2}";
        return "same";
    }

    static void SpriteScenes()
    {
        Console.WriteLine("enhancetest: sprite limits on the video chips");
        foreach (var sc in SpriteSceneList()) SpriteSceneCheck(sc);
    }

    static IEnumerable<SpriteScene> SpriteSceneList()
    {
        yield return SmsMode4Scene();
        yield return SmsMode4Scene(overlap: true);
        yield return SgTmsScene();
        yield return SgTmsScene(overlap: true);
        yield return MdScene(overlap: false);
        yield return MdScene(overlap: true);
        yield return MdLimitMeantScene();
        yield return PceScene();
        yield return PceScene(overlap: true);
        yield return GameBoyScene();
        yield return SnesScene();
        yield return SnesTimeOverScene();
        yield return GbaScene();
        yield return MsxScene();
        yield return MsxScene(overlap: true);
        yield return MsxGraphic3Scene();
        yield return MsxGraphic3Scene(overlap: true);
        yield return MsxGraphic3Scene(collide: true);
    }

    // ---------------------------------------------------------------- Sega 8-bit (the VDP's ports as the CPU writes them)

    static IConsoleCore SegaMachine(ConsoleSystem sys)
    {
        var sms = new SmsCore.Sms { SampleRate = 48000 };
        sms.Load(new byte[0x8000], SmsTest.ModelOf(sys), "scene.sms");
        return sms;
    }

    static void SegaReg(SmsCore.SmsVdp v, int reg, byte value) { v.WriteControl(value); v.WriteControl((byte)(0x80 | reg)); }

    static void SegaVram(SmsCore.SmsVdp v, int addr, params byte[] data)
    {
        v.WriteControl((byte)addr); v.WriteControl((byte)(0x40 | (addr >> 8) & 0x3F));
        foreach (var b in data) v.WriteData(b);
    }

    static void SegaCram(SmsCore.SmsVdp v, int index, byte value)
    {
        v.WriteControl((byte)index); v.WriteControl(0xC0);
        v.WriteData(value);
    }

    /// <summary>Master System, mode 4: 12 sprites on a line (8 a line). The sprite palette's colour 15 is white. With
    /// <paramref name="overlap"/> the four extra sprites lie over four of the chip's opaque ones: no pixel is added, and the
    /// collision flag must stay the chip's (none).</summary>
    static SpriteScene SmsMode4Scene(bool overlap = false) => new(overlap
        ? "Master System, mode 4: 4 extra sprites over the chip's (the collision flag stays the chip's)"
        : "Master System, mode 4: 12 sprites on a line (8 a line)",
        () => SegaMachine(ConsoleSystem.MasterSystem),
        core =>
        {
            var v = ((SmsCore.Sms)core).Vdp;
            SegaReg(v, 0, 0x04); SegaReg(v, 1, 0x40); SegaReg(v, 5, 0x7E); SegaReg(v, 6, 0x00);
            SegaCram(v, 31, 0x3F);
            var tile = new byte[32];
            Array.Fill(tile, (byte)0xFF); // tile 1: colour 15 everywhere
            SegaVram(v, 32, tile);
            for (int i = 0; i < 12; i++)
            {
                SegaVram(v, 0x3F00 + i, 39);                      // Y: the top at line 40
                SegaVram(v, 0x3F80 + i * 2, (byte)(8 + (overlap && i >= 8 ? i - 8 : i) * 16), 1); // X, tile 1
            }
            SegaVram(v, 0x3F00 + 12, 0xD0); // the end of the list
        },
        core => ((SmsCore.Sms)core).Vdp.ReadStatus(long.MaxValue - 1), overlap ? 0 : 4, 64);

    /// <summary>SG-1000, the TMS9918 mode: 6 sprites on a line (4 a line). The colour 15 sprite is white on a blue backdrop.</summary>
    static SpriteScene SgTmsScene(bool overlap = false) => new(overlap ? "SG-1000, TMS9918 mode: 2 extra sprites over the chip's (the collision flag stays the chip's)" : "SG-1000, TMS9918 mode: 6 sprites on a line (4 a line)",
        () => SegaMachine(ConsoleSystem.Sg1000),
        core =>
        {
            var v = ((SmsCore.Sms)core).Vdp;
            SegaReg(v, 0, 0x00); SegaReg(v, 1, 0x40); SegaReg(v, 5, 0x7E); SegaReg(v, 6, 0x01); SegaReg(v, 7, 0x04);
            var pattern = new byte[8];
            Array.Fill(pattern, (byte)0xFF);
            SegaVram(v, 0x800 + 8, pattern); // pattern base 0x800 (R6 = 1), tile 1
            for (int i = 0; i < 6; i++) SegaVram(v, 0x3F00 + i * 4, 39, (byte)(8 + (overlap && i >= 4 ? i - 4 : i) * 16), 1, 0x0F);
            SegaVram(v, 0x3F00 + 24, 0xD0);
        },
        core => ((SmsCore.Sms)core).Vdp.ReadStatus(long.MaxValue - 1), overlap ? 0 : 2, 64);

    // ---------------------------------------------------------------- Mega Drive

    static void MdWrite(MdCore.MdVdp v, ushort w) => v.WriteControl(w, 0);

    static void MdVram(MdCore.MdVdp v, int addr, params ushort[] words)
    {
        MdWrite(v, (ushort)(0x4000 | (addr & 0x3FFF)));
        MdWrite(v, (ushort)((addr >> 14) & 3));
        foreach (var w in words) v.WriteData(w, 0);
    }

    static void MdCram(MdCore.MdVdp v, int index, ushort colour)
    {
        MdWrite(v, (ushort)(0xC000 | (index * 2 & 0x3FFF)));
        MdWrite(v, 0);
        v.WriteData(colour, 0);
    }

    /// <summary>Mega Drive: 24 one-cell sprites on a line (the chip draws 20), the extra four on the screen's first columns, every
    /// sprite a colour-1 cell. With <paramref name="overlap"/> the four extra ones lie over four of the chip's opaque sprites: they
    /// add no pixel, and the collision flag must stay the chip's (none), since only the sprites the chip draws can collide.</summary>
    static SpriteScene MdScene(bool overlap) => overlap
        ? new("Mega Drive: 4 extra sprites over the chip's (the collision flag stays the chip's)", MdMachine, core => MdBuild(core, true), MdFlags, 0, -1)
        : new("Mega Drive: 24 sprites on a line (20 a line)", MdMachine, core => MdBuild(core, false), MdFlags, 4, 64);

    static IConsoleCore MdMachine()
    {
        var md = new MdCore.Md { SampleRate = 48000 };
        md.Load(MdTest.TinyRom(), "scene");
        return md;
    }

    static ulong MdFlags(IConsoleCore core) => ((MdCore.Md)core).Vdp.ReadStatus(0) & 0x60u;

    /// <summary>Mega Drive: ten 32-dot sprites left of the picture (off the screen, four cells each), then an opaque one-cell sprite on
    /// the same lines. The line has 320 dots: the chip's rule (MdVdp.LimitMeant) finds that the game cuts the line on purpose (the
    /// sprites it can see are off the screen), so the sprite past the dot limit is not drawn with the option on either. The picture
    /// must equal the option-off run's; <see cref="MdScene"/> is the case where the extra sprites are drawn.</summary>
    static SpriteScene MdLimitMeantScene() => new("Mega Drive: ten 32-dot sprites off the left edge, then an opaque sprite on the picture (the dot limit cuts it on purpose)",
        MdMachine, MdLimitMeantBuild, MdFlags, 0, 0, SamePicture: true);

    static void MdLimitMeantBuild(IConsoleCore core)
    {
        var v = ((MdCore.Md)core).Vdp;
        MdWrite(v, 0x8004);             // register 0: no interrupts
        MdWrite(v, 0x8144);             // display on, mode 5
        MdWrite(v, 0x8C81);             // H40, no interlace
        MdWrite(v, 0x8F02);             // auto-increment 2
        MdWrite(v, 0x857C);             // SAT at 0xF800
        MdCram(v, 1, 0x0EEE);           // palette 0, colour 1: white
        var cell = new ushort[16];
        Array.Fill(cell, (ushort)0x1111); // tile 1: colour 1 everywhere
        MdVram(v, 32, cell);
        const int n = 11;
        for (int i = 0; i < n; i++)
        {
            bool offscreen = i < 10;
            int screenX = offscreen ? -64 : 100;    // the 32-dot ones end at -33: off the picture's left edge
            int size = offscreen ? 0x0C00 : 0;      // word 1: width 4 cells (bits 11-10 = 3), height 1; the link is below
            int link = i + 1 < n ? i + 1 : 0;
            MdVram(v, 0xF800 + i * 8, (ushort)(128 + 40), (ushort)(size | link), 1, (ushort)(128 + screenX));
        }
    }

    static void MdBuild(IConsoleCore core, bool overlap)
    {
        var v = ((MdCore.Md)core).Vdp;
        MdWrite(v, 0x8004);             // register 0: no interrupts
        MdWrite(v, 0x8144);             // display on, mode 5
        MdWrite(v, 0x8C81);             // H40, no interlace
        MdWrite(v, 0x8F02);             // auto-increment 2
        MdWrite(v, 0x857C);             // SAT at 0xF800
        MdCram(v, 1, 0x0EEE);           // palette 0, colour 1: white
        var cell = new ushort[16];
        Array.Fill(cell, (ushort)0x1111); // tile 1: colour 1 everywhere
        MdVram(v, 32, cell);
        const int n = 24;
        for (int i = 0; i < n; i++)
        {
            // the chip's 20 sprites at 16 + 12i; the extra four at the first four of those columns (overlap), or further on (no overlap)
            bool extra = i >= 20;
            int screenX = overlap && extra ? 16 + (i - 20) * 12 : 16 + i * 12;
            int link = i + 1 < n ? i + 1 : 0;
            MdVram(v, 0xF800 + i * 8, (ushort)(128 + 40), (ushort)link, 1, (ushort)(128 + screenX));
        }
    }

    // ---------------------------------------------------------------- PC Engine

    /// <summary>PC Engine: 20 sprites on a line (16 a line). The 16 the chip draws are empty; the four extra ones are opaque 16 x 16 cells
    /// in the first four columns (the chip's list is full before them).</summary>
    /// <summary>With <paramref name="overlap"/>: sprite 0 is opaque, and the first extra sprite lies over it. The chip's collision
    /// flag (CR bit 0 on) must stay the chip's: only the sprites the chip draws (the first 16) can collide.</summary>
    static SpriteScene PceScene(bool overlap = false) => new(overlap
        ? "PC Engine: an extra sprite over the chip's opaque sprite 0 (the collision flag stays the chip's)"
        : "PC Engine: 20 sprites on a line (16 a line)",
        () =>
        {
            var pce = new PceCore.Pce { SampleRate = 48000 };
            var image = new byte[0x8000];
            image[0] = 0x80; image[1] = 0xFE; // BRA *
            pce.Load(image, false, "scene");
            return pce;
        },
        core =>
        {
            var pce = (PceCore.Pce)core;
            var vdc = pce.Vdc1;
            WritePce(pce, 5, (ushort)(overlap ? 0x00C3 : 0x00C2)); // CR: sprites on, sprite overflow enabled (the chip sets its flag only then), collisions (overlap)
            pce.Vce.Write(2, 0x0F); pce.Vce.Write(3, 0x01); // sprite palette 0, colour 15 (index 0x10F)
            pce.Vce.Write(4, 0xFF); pce.Vce.Write(5, 0x01); // white
            for (int i = 0; i < 64; i++) vdc.Vram[64 + i] = 0xFFFF; // cell 1: all four planes, 16 rows
            for (int i = 0; i < 20; i++)
            {
                int b = i * 4;
                vdc.Sat[b] = 64 + 40;                       // Y: the list's origin is 64, the top at line 40
                vdc.Sat[b + 1] = (ushort)(32 + (i < 16 ? i : i - 16) * 16); // X: the screen's left edge is 32
                vdc.Sat[b + 2] = (ushort)(i < 16 && !(overlap && i == 0) ? 0 : 1 << 1); // the chip's sprites are empty (cell 0; sprite 0 opaque with overlap); the extra ones cell 1
                vdc.Sat[b + 3] = 0;                        // 16 x 16, palette 0
            }
        },
        core => (uint)(((PceCore.Pce)core).Vdc1.Status & 0x03), overlap ? 0 : 4, 256);

    static void WritePce(PceCore.Pce pce, int reg, ushort value)
    {
        pce.Vdc1.WritePort(0, (byte)reg);
        pce.Vdc1.WritePort(2, (byte)value);
        pce.Vdc1.WritePort(3, (byte)(value >> 8));
    }

    // ---------------------------------------------------------------- Game Boy

    /// <summary>Game Boy: 12 sprites on a line (10 a line), colour 3 (black) on a white screen.</summary>
    static SpriteScene GameBoyScene() => new("Game Boy: 12 sprites on a line (10 a line)",
        SpinningGameBoy,
        core =>
        {
            var ppu = ((GbCore.GameBoy)core).Ppu;
            for (int i = 0; i < 16; i++) ppu.Vram[16 + i] = 0xFF; // tile 1: colour 3 everywhere
            ppu.WriteObp0(0xE4); ppu.WriteBgp(0xE4);
            Array.Clear(ppu.Oam, 0, ppu.Oam.Length);
            for (int i = 0; i < 12; i++)
            {
                ppu.Oam[i * 4] = 56;                          // Y: the top at line 40
                ppu.Oam[i * 4 + 1] = (byte)(8 + i * 12);      // X
                ppu.Oam[i * 4 + 2] = 1;                       // tile 1
            }
            ppu.WriteLcdc(0x80 | 0x02); // LCD on, sprites on, background off
        },
        null, 2, 64);

    // ---------------------------------------------------------------- Super NES

    /// <summary>Super NES: 36 sprites on a line (32 a line, 34 tiles). The first 32 are empty (tile 0); the last four are opaque
    /// 8 x 8 tiles, in columns that do not overlap, so each adds its 64 pixels. The range-over and time-over flags are STAT77's.</summary>
    static SpriteScene SnesScene() => new("Super NES: 36 sprites on a line (32 a line, 34 tiles)",
        () =>
        {
            var image = new byte[0x100000];
            const int h = 0x7FC0;
            for (int i = 0; i < 21; i++) image[h + i] = (byte)' ';
            image[h + 0x15] = 0x20; image[h + 0x19] = 0x01;
            image[h + 0x1C] = 0xFF; image[h + 0x1D] = 0xFF; // checksum complement FFFF
            image[h + 0x3C] = 0x00; image[h + 0x3D] = 0x80; // reset vector 8000
            image[0] = 0x78; image[1] = 0x80; image[2] = 0xFE; // sei; BRA *
            var snes = new SnesCore.Snes();
            ((IConsoleCore)snes).SampleRate = 48000;
            snes.Load(image);
            return snes;
        },
        core =>
        {
            var snes = (SnesCore.Snes)core;
            var ppu = snes.Ppu;
            snes.Write(0x2100, 0x0F); // screen on, full brightness
            snes.Write(0x212C, 0x10); // sprites on the main screen
            for (int i = 0; i < 32; i++) ppu.Vram[32 + i] = 0xFF; // OBJ tile 1 (4bpp, 32 bytes): colour 15 on every row; tile 0 stays empty
            ppu.Cgram[(128 + 15) * 2] = 0xFF; ppu.Cgram[(128 + 15) * 2 + 1] = 0x7F; // OBJ palette 0, colour 15: white
            Array.Clear(ppu.Oam, 0, ppu.Oam.Length);
            for (int i = 0; i < 36; i++)
            {
                bool extra = i >= 32;
                ppu.Oam[i * 4] = (byte)(extra ? 8 + (i - 32) * 8 : 4 + i * 6); // X (the empty ones spread over the line)
                ppu.Oam[i * 4 + 1] = 40;                                       // Y
                ppu.Oam[i * 4 + 2] = (byte)(extra ? 1 : 0);                     // tile
                ppu.Oam[i * 4 + 3] = 0x30;                                      // priority 3, palette 0
            }
        },
        core => (uint)((SnesCore.Snes)core).Read(0x00213E) & 0xC0u, 4, 64);

    /// <summary>Super NES: 18 sprites of 16 x 16 on a line: 36 tiles, past the chip's 34 (and 18 sprites, under the range's 32). The
    /// chip stops at its 34th tile, so the last sprite's tiles are the enhancement's. That sprite is in a second palette (red), so
    /// its pixels show. The other 110 sprites sit off the screen, so the time-over flag (0x80, STAT77) is the only one set and the
    /// range-over flag (0x40) stays clear.</summary>
    static SpriteScene SnesTimeOverScene() => new("Super NES: 18 16 x 16 sprites on a line (36 tiles, 34 a line)",
        SnesScene().Make,
        core =>
        {
            var snes = (SnesCore.Snes)core;
            var ppu = snes.Ppu;
            snes.Write(0x2100, 0x0F); // screen on, full brightness
            snes.Write(0x212C, 0x10); // sprites on the main screen
            for (int i = 0; i < 64; i++) ppu.Vram[32 + i] = 0xFF; // OBJ tiles 1 and 2 (4bpp): colour 15
            ppu.Cgram[(128 + 15) * 2] = 0xFF; ppu.Cgram[(128 + 15) * 2 + 1] = 0x7F; // palette 0, colour 15: white
            ppu.Cgram[(128 + 16 + 15) * 2] = 0x1F; ppu.Cgram[(128 + 16 + 15) * 2 + 1] = 0x00; // palette 1, colour 15: red
            Array.Clear(ppu.Oam, 0, ppu.Oam.Length);
            for (int i = 0; i < 18; i++)
            {
                ppu.Oam[i * 4] = (byte)(i * 14);                                   // X: 16 wide, two a sprite apart
                ppu.Oam[i * 4 + 1] = 40;                                           // Y
                ppu.Oam[i * 4 + 2] = 1;                                            // tile 1 (and 2 to its right)
                ppu.Oam[i * 4 + 3] = (byte)(0x30 | (i == 0 ? 2 : 0));              // priority 3; sprite 0 in palette 1
                ppu.Oam[0x200 + (i >> 2)] |= (byte)(2 << ((i & 3) * 2));           // large (16 x 16)
            }
            for (int i = 18; i < 128; i++) ppu.Oam[i * 4 + 1] = 0xF0;              // the rest off the screen: not on the line
        },
        core => (uint)((SnesCore.Snes)core).Read(0x00213E) & 0xC0u, -1, -1, ExpectFlagsOr: 0x80u);

    // ---------------------------------------------------------------- Game Boy Advance

    /// <summary>Game Boy Advance: 128 sprites on a line (the time a line has for its sprites). Whether the budget is over is the
    /// chip's; the scene checks that the option draws something the chip does not and that the state stays the same.</summary>
    static SpriteScene GbaScene() => new("Game Boy Advance: 128 sprites on a line (the time budget of a line)",
        () =>
        {
            var g = new GbaCore.Gba { RtcStartTime = 0 };
            ((IConsoleCore)g).SampleRate = 48000;
            g.Load(GbaTest.SyntheticRom());
            return g;
        },
        core =>
        {
            var g = (GbaCore.Gba)core;
            var ppu = g.Ppu;
            g.Write16(0x04000000, 0x1040, false); // mode 0, OBJ on, one-dimensional mapping
            for (int i = 0; i < 128; i++) ppu.Vram[0x10080 + i] = 0x11; // OBJ tiles 4-7 (a 16 x 16 sprite): colour 1; tiles 0-3 stay empty
            ppu.Palette[0x202] = 0xFF; ppu.Palette[0x203] = 0x7F;     // OBJ palette 0, colour 1: white
            Array.Clear(ppu.Oam, 0, ppu.Oam.Length);
            for (int i = 0; i < 128; i++)
            {
                int x = i % 30 * 8; // 16 x 16 sprites: 128 of them need 2048 cycles of the 1210 a line has
                ppu.Oam[i * 8] = 40;                 // attr0: Y 40, 8 x 8
                ppu.Oam[i * 8 + 2] = (byte)x;        // attr1: X
                ppu.Oam[i * 8 + 3] = (byte)((x >> 8) | 0x40); // size 1: 16 x 16
                ppu.Oam[i * 8 + 4] = (byte)(i < 80 ? 0 : 4);  // the first 80 are empty (they use up the time); the rest show
            }
        },
        null, -1, -1);

    // ---------------------------------------------------------------- MSX2 (V9938)

    /// <summary>MSX2 (V9938), graphic I: 6 sprites on a line (the chip draws 4). The colour 15 sprite is white on a dark-blue backdrop.</summary>
    static SpriteScene MsxScene(bool overlap = false) => new(overlap ? "MSX2 (V9938), graphic I: 2 extra sprites over the chip's (the collision flag stays the chip's)" : "MSX2 (V9938), graphic I: 6 sprites on a line (4 a line)",
        () => MsxTest.Machine(MsxModel.Msx2),
        core =>
        {
            var vdp = ((MsxCore.Msx)core).Vdp;
            vdp.WriteControl(0x00, 0); vdp.WriteControl(0x80, 0); // R0: graphic I
            vdp.WriteControl(0x40, 0); vdp.WriteControl(0x81, 0); // R1: display on, 8 x 8 sprites
            vdp.WriteControl(0x00, 0); vdp.WriteControl(0x85, 0); // R5: the sprite table at 0
            vdp.WriteControl(0x01, 0); vdp.WriteControl(0x86, 0); // R6: the sprite patterns at 0x800
            vdp.WriteControl(0x04, 0); vdp.WriteControl(0x87, 0); // R7: backdrop colour 4
            var vram = vdp.Vram;
            Array.Clear(vram, 0, 0x1000);
            for (int i = 0; i < 8; i++) vram[0x808 + i] = 0xFF; // pattern 1: every row full
            for (int i = 0; i < 6; i++)
            {
                vram[i * 4] = 39;                     // Y: the top at line 40
                vram[i * 4 + 1] = (byte)(8 + (overlap && i >= 4 ? i - 4 : i) * 16); // X (overlap: the extra two over the chip's first two)
                vram[i * 4 + 2] = 1;                  // pattern 1
                vram[i * 4 + 3] = 0x0F;               // colour 15
            }
            vram[6 * 4] = 0xD0;
        },
        MsxFlags, overlap ? 0 : 2, 64);

    /// <summary>The chip's flags, whole: S#0 (F, the fifth or ninth sprite flag, the collision flag and the sprite number in bits 0 to 4),
    /// then S#3, S#4, S#6 and S#5 through R15 (R15 back to 0 after). S#5 comes last: reading it clears the collision coordinates.</summary>
    static ulong MsxFlags(IConsoleCore core)
    {
        var vdp = ((MsxCore.Msx)core).Vdp;
        ulong v = vdp.ReadStatus(0);
        int shift = 8;
        foreach (byte r in new byte[] { 3, 4, 6, 5 })
        {
            vdp.WriteControl(r, 0); vdp.WriteControl(0x8F, 0);
            v |= (ulong)vdp.ReadStatus(0) << shift;
            shift += 8;
        }
        vdp.WriteControl(0x00, 0); vdp.WriteControl(0x8F, 0);
        return v;
    }

    /// <summary>MSX2 (V9938), graphic 3 (the sprite mode of graphics 3 to 7): 10 sprites on a line (8 a line). The colour comes from
    /// the colour table (16 bytes a sprite), the ninth sprite flag shows the chip's limit. <paramref name="overlap"/>: the ninth sprite
    /// sits over the first, so it must neither collide nor be drawn over it (the count of new pixels is not fixed: only that some are
    /// drawn); <paramref name="collide"/>: the chip's own sprites 0 and 1 overlap, so the collision coordinates are not zero.</summary>
    static SpriteScene MsxGraphic3Scene(bool overlap = false, bool collide = false) => new(overlap ? "MSX2 (V9938), graphic 3: a ninth sprite over the first (it neither collides nor sets the coordinates)"
        : collide ? "MSX2 (V9938), graphic 3: the chip's own sprites 0 and 1 collide (the coordinates are not zero), 2 extra sprites drawn"
        : "MSX2 (V9938), graphic 3 (sprite mode 2): 10 sprites on a line (8 a line)",
        () => MsxTest.Machine(MsxModel.Msx2),
        core =>
        {
            var vdp = ((MsxCore.Msx)core).Vdp;
            vdp.WriteControl(0x04, 0); vdp.WriteControl(0x80, 0); // R0: graphic 3 (M3)
            vdp.WriteControl(0x40, 0); vdp.WriteControl(0x81, 0); // R1: display on, 8 x 8 sprites
            vdp.WriteControl(0x0E, 0); vdp.WriteControl(0x82, 0); // R2: the name table at 0x3800
            vdp.WriteControl(0x00, 0); vdp.WriteControl(0x85, 0); // R5: the sprite attribute table at 0 (its colour table at 0x1FE00)
            vdp.WriteControl(0x01, 0); vdp.WriteControl(0x86, 0); // R6: the sprite patterns at 0x800
            vdp.WriteControl(0x04, 0); vdp.WriteControl(0x87, 0); // R7: backdrop colour 4
            var vram = vdp.Vram;
            Array.Clear(vram, 0, vram.Length);
            for (int i = 0; i < 8; i++) vram[0x800 + 8 + i] = 0xFF; // pattern 1: every row full
            for (int i = 0; i < 10; i++)
            {
                vram[i * 4] = 39;                       // Y: the top at line 40
                int x = 8 + i * 16;
                if (collide && i == 1) x = 12;          // over sprite 0
                if (overlap && i == 8) x = 8;           // over sprite 0
                vram[i * 4 + 1] = (byte)x;              // X
                vram[i * 4 + 2] = 1;                    // pattern 1
                for (int row = 0; row < 8; row++) vram[0x1FE00 + i * 16 + row] = 0x0F; // colour 15, no colour-table bits
            }
            vram[10 * 4] = 216; // the end of the list
        },
        MsxFlags, overlap ? -1 : 2, overlap ? -1 : 64);
}
