using System.Text;
using NesCore.Media;
using A = Asm68k.Ea;

/// <summary>
/// BeamRacer's Sega CD test disc: a cue sheet with a mode 1 data track (the disc header, the IP and SP programs assembled by
/// <see cref="Asm68k"/>, four sectors of a known pattern) and an audio track (a 441 Hz tone after a 2-second pregap), and an
/// .iso of the data track. The sub CPU's program reads sectors through the BIOS (CDCREAD / CDCTRN to program RAM, a DMA to
/// Word RAM), draws a 32x32 picture with the graphics ASIC, plays the PCM chip, writes and verifies a backup RAM file and starts
/// the CD-DA track, then writes its results at program RAM 1F000h and 600Dh to the status word; the main CPU's program hands
/// Word RAM over and back and shows the picture. Used by NesTest segacdtest and the desktop selftest (linked into NesEmu).
/// </summary>
static class SegaCdTestDisc
{
    public const int DataSectors = 64, AudioPregap = 150, AudioSectors = 225;
    /// <summary>Where in program RAM the sub CPU's program leaves its results.</summary>
    public const uint Results = 0x1F000;

    // ---------------------------------------------------------------- the test disc

    /// <summary>The data track's user data (64 sectors of 2048 bytes).</summary>
    public static byte[] UserData()
    {
        var u = new byte[DataSectors * 2048];
        void Text(int at, string s) { var b = Encoding.ASCII.GetBytes(s); b.CopyTo(u, at); }
        void L(int at, uint v) { u[at] = (byte)(v >> 24); u[at + 1] = (byte)(v >> 16); u[at + 2] = (byte)(v >> 8); u[at + 3] = (byte)v; }
        Text(0, "SEGADISCSYSTEM  ");
        Text(0x10, "BRTEST     ");
        Text(0x20, "BRTESTSYS  ");
        var ip = MainProgram();
        var sp = SubProgram();
        L(0x30, 0x200); L(0x34, (uint)(0x584 + ip.Length));
        L(0x40, 0x1000); L(0x44, (uint)sp.Length);
        Text(0x100, "SEGA MEGA DRIVE ");
        Text(0x110, "(C)BEAMRACER    ");
        Text(0x120, "BEAMRACER SEGA CD TEST".PadRight(48));
        Text(0x150, "BEAMRACER SEGA CD TEST".PadRight(48));
        Text(0x180, "GM 00000000-00");
        Text(0x190, "J               ");
        Text(0x1F0, "JUE");
        // the IP: a security-block-sized pad of NOPs (BeamRacer's BIOS starts after it), then the main program
        for (int i = 0; i < 0x584; i += 2) { u[0x200 + i] = 0x4E; u[0x201 + i] = 0x71; }
        ip.CopyTo(u, 0x200 + 0x584);
        sp.CopyTo(u, 0x1000);
        for (int s = 16; s < 20; s++)
            for (int i = 0; i < 2048; i++) u[s * 2048 + i] = (byte)(s * 7 + i * 13 + (i >> 8));
        return u;
    }

    /// <summary>Writes BRTEST.bin (mode 1 / 2352 data track, then the audio track with its 2-second pregap), BRTEST.cue and
    /// BRTEST.iso (the data track alone, 2048-byte sectors).</summary>
    public static void WriteDisc(string dir)
    {
        var user = UserData();
        using (var bin = File.Create(Path.Combine(dir, "BRTEST.bin")))
        {
            var sector = new byte[2352];
            for (int lba = 0; lba < DataSectors; lba++)
            {
                Array.Clear(sector);
                CdImage.MakeHeader(sector, lba, 1);
                Array.Copy(user, lba * 2048, sector, 16, 2048);
                bin.Write(sector);
            }
            for (int s = 0; s < AudioPregap + AudioSectors; s++)
            {
                Array.Clear(sector);
                if (s >= AudioPregap)
                    for (int i = 0; i < 588; i++)
                    {
                        long n = (long)(s - AudioPregap) * 588 + i;
                        short v = (short)(Math.Sin(2 * Math.PI * 441 * n / 44100.0) * 12000);
                        sector[i * 4] = (byte)v; sector[i * 4 + 1] = (byte)(v >> 8);
                        sector[i * 4 + 2] = (byte)v; sector[i * 4 + 3] = (byte)(v >> 8);
                    }
                bin.Write(sector);
            }
        }
        File.WriteAllText(Path.Combine(dir, "BRTEST.cue"),
            "REM BeamRacer segacdtest disc\r\nFILE \"brtest.BIN\" BINARY\r\n  TRACK 01 MODE1/2352\r\n    INDEX 01 00:00:00\r\n"
            + "  TRACK 02 AUDIO\r\n    INDEX 00 00:00:64\r\n    INDEX 01 00:02:64\r\n");
        File.WriteAllBytes(Path.Combine(dir, "BRTEST.iso"), user);
    }

    // ---------------------------------------------------------------- the programs

    const uint CdBios = 0x5F22, Buram = 0x5F16;

    static void Bios(Asm68k s, int fn, uint entry = CdBios) { s.Move('w', A.Imm((uint)fn), A.D(0)); s.Jsr(A.AbsW(entry)); }

    /// <summary>The sub CPU's program (the SP, loaded at 6000h).</summary>
    static byte[] SubProgram()
    {
        var s = new Asm68k(0x6000);
        s.Ascii("MAIN-BRTEST", 11);           // module name, flag
        s.Dc(0x0100, 0).DcL(0).DcL(0x2000).DcL(0x20).DcL(0);
        // 6020h: the user call table, offsets from it
        s.Dc(0x40 - 0x20, 0x60 - 0x20, 0x40 - 0x20, 0);
        while (s.Pc < 0x6040) s.Dc(0);
        s.Rts();                               // 6040h: init (and level 2)
        while (s.Pc < 0x6060) s.Dc(0);
        // 6060h: main, once
        s.Tst('b', A.AbsL(Results + 0xFE)).B("ne", "done");
        s.Move('b', A.Imm(1), A.AbsL(Results + 0xFE));
        // Word RAM to 2M with RET 1 (the main CPU's): BIOSes leave it 1M, and games set the mode they use
        s.Move('b', A.Imm(1), A.AbsL(0xFF8003));
        s.Move('w', A.Imm(1), A.AbsL(0xFF8020));
        // 1: two sectors through CDCREAD / CDCTRN to program RAM at 20000h
        s.Move('b', A.Imm(3), A.AbsL(0xFF8004));
        s.Lea(A.At("read16"), 0);
        Bios(s, 0x20);
        s.Lea(A.AbsL(0x20000), 2).Lea(A.AbsL(0x21000), 3).Moveq(2, 7);
        s.Label("s1");
        Bios(s, 0x8A); s.B("cs", "s1");
        Bios(s, 0x8B); s.B("cs", "s1");
        s.Movea(A.A(2), 0).Movea(A.A(3), 1);
        Bios(s, 0x8C); s.B("cs", "s1");
        s.Movea(A.A(0), 2).Movea(A.A(1), 3);
        Bios(s, 0x8D);
        s.Subq('w', 1, A.D(7)).B("ne", "s1");
        s.Lea(A.AbsL(0x20000), 0).Move('w', A.Imm(4095), A.D(6)).Jsr(A.At("sum")).Move('l', A.D(0), A.AbsL(Results));
        s.Move('l', A.AbsL(0x21000), A.AbsL(Results + 4));
        Bios(s, 0x89);
        // 2: a sector by DMA into Word RAM (given by the main CPU) at 1000h
        s.Move('w', A.Imm(2), A.AbsL(0xFF8020));
        s.Label("w2").Btst(1, A.AbsL(0xFF8003)).B("eq", "w2");
        s.Move('b', A.Imm(7), A.AbsL(0xFF8004));
        s.Move('w', A.Imm(0x1000 >> 3), A.AbsL(0xFF800A));
        s.Lea(A.At("read18"), 0);
        Bios(s, 0x20);
        s.Label("s2");
        Bios(s, 0x8A); s.B("cs", "s2");
        Bios(s, 0x8B); s.B("cs", "s2");
        s.Label("s2e").Btst(7, A.AbsL(0xFF8004)).B("eq", "s2e");
        Bios(s, 0x8D);
        Bios(s, 0x89);
        s.Lea(A.AbsL(0x81000), 0).Move('w', A.Imm(2047), A.D(6)).Jsr(A.At("sum")).Move('l', A.D(0), A.AbsL(Results + 8));
        // 3: the graphics ASIC: stamp 1, a map of stamp 1, a trace table of 32 straight lines, a 32x32 picture
        s.Move('w', A.Imm(3), A.AbsL(0xFF8020));
        s.Lea(A.AbsL(0x80080), 0).Moveq(0, 0).Move('w', A.Imm(127), A.D(6));
        s.Label("st").Move('b', A.D(0), A.PostInc(0)).Addq('b', 1, A.D(0)).Dbra(6, "st");
        s.Lea(A.AbsL(0x88000), 0).Move('w', A.Imm(255), A.D(6));
        s.Label("mp").Move('w', A.Imm(1), A.PostInc(0)).Dbra(6, "mp");
        s.Lea(A.AbsL(0x89000), 0).Moveq(0, 0).Move('w', A.Imm(31), A.D(6));
        s.Label("tv").Move('w', A.Imm(0), A.PostInc(0)).Move('w', A.D(0), A.PostInc(0)).Move('w', A.Imm(0x800), A.PostInc(0))
            .Move('w', A.Imm(0), A.PostInc(0)).Addq('w', 8, A.D(0)).Dbra(6, "tv");
        s.Move('w', A.Imm(0), A.AbsL(0xFF8058));
        s.Move('w', A.Imm(0x8000 >> 2), A.AbsL(0xFF805A));
        s.Move('w', A.Imm(3), A.AbsL(0xFF805C));
        s.Move('w', A.Imm(0xA000 >> 2), A.AbsL(0xFF805E));
        s.Move('w', A.Imm(0), A.AbsL(0xFF8060));
        s.Move('w', A.Imm(32), A.AbsL(0xFF8062));
        s.Move('w', A.Imm(32), A.AbsL(0xFF8064));
        s.Move('w', A.Imm(0x9000 >> 2), A.AbsL(0xFF8066));
        s.Label("g1").Btst(7, A.AbsL(0xFF8058)).B("ne", "g1");
        s.Lea(A.AbsL(0x8A000), 0).Move('w', A.Imm(511), A.D(6)).Jsr(A.At("sum")).Move('l', A.D(0), A.AbsL(Results + 12));
        // 4: PCM: a square wave in bank 0, channel 0 at step 1.0 looping
        s.Move('w', A.Imm(4), A.AbsL(0xFF8020));
        s.Move('b', A.Imm(0x80), A.AbsL(0xFF000F));
        s.Lea(A.AbsL(0xFF2001), 0).Move('w', A.Imm(255), A.D(6));
        s.Label("pw").Move('b', A.Imm(0xC0), A.Ind(0)).Addq('l', 2, A.A(0)).Move('b', A.Imm(0x40), A.Ind(0)).Addq('l', 2, A.A(0)).Dbra(6, "pw");
        s.Move('b', A.Imm(0xFF), A.Ind(0));
        s.Move('b', A.Imm(0xC0), A.AbsL(0xFF000F));
        s.Move('b', A.Imm(0xFF), A.AbsL(0xFF0001));
        s.Move('b', A.Imm(0xFF), A.AbsL(0xFF0003));
        s.Move('b', A.Imm(0x00), A.AbsL(0xFF0005));
        s.Move('b', A.Imm(0x08), A.AbsL(0xFF0007));
        s.Move('b', A.Imm(0x00), A.AbsL(0xFF0009));
        s.Move('b', A.Imm(0x00), A.AbsL(0xFF000B));
        s.Move('b', A.Imm(0x00), A.AbsL(0xFF000D));
        s.Move('b', A.Imm(0xFE), A.AbsL(0xFF0011));
        s.Move('w', A.Imm(20000), A.D(6)).Label("pd").Dbra(6, "pd");
        s.Move('b', A.AbsL(0xFF0023), A.AbsL(Results + 16));
        s.Move('b', A.AbsL(0xFF0021), A.AbsL(Results + 17));
        // 5: backup RAM: BRMINIT, BRMWRITE of a 64-byte file, BRMVERIFY
        s.Move('w', A.Imm(5), A.AbsL(0xFF8020));
        s.Lea(A.AbsL(0x22000), 0).Lea(A.AbsL(0x22800), 1).Moveq(0, 0).Jsr(A.AbsW(Buram));
        s.Lea(A.AbsL(0x23000), 0).Move('w', A.Imm(63), A.D(6)).Moveq(0x5A, 0);
        s.Label("bd").Move('b', A.D(0), A.PostInc(0)).Addq('b', 3, A.D(0)).Dbra(6, "bd");
        s.Lea(A.At("bramfile"), 0).Lea(A.AbsL(0x23000), 1).Moveq(4, 0).Jsr(A.AbsW(Buram)).B("cs", "bfail");
        s.Lea(A.At("bramfile"), 0).Lea(A.AbsL(0x23000), 1).Moveq(8, 0).Jsr(A.AbsW(Buram)).B("cs", "bfail");
        s.Move('l', A.Imm(1), A.AbsL(Results + 20)).B("ra", "bdone");
        s.Label("bfail").Move('l', A.Imm(0xBAD), A.AbsL(Results + 20));
        s.Label("bdone");
        // 6: CD-DA: play track 2
        s.Move('w', A.Imm(6), A.AbsL(0xFF8020));
        s.Lea(A.At("track2"), 0);
        Bios(s, 0x11);
        s.Move('l', A.Imm(1), A.AbsL(Results + 24));
        // 7: Word RAM back to the main CPU, done
        s.Bset(0, A.AbsL(0xFF8003));
        s.Move('w', A.Imm(0x600D), A.AbsL(0xFF8020));
        s.Label("done").Rts();
        // sum: d0 = the sum of d6 + 1 bytes at a0
        s.Label("sum").Moveq(0, 0);
        s.Label("sumlp").Moveq(0, 1).Move('b', A.PostInc(0), A.D(1)).Add('l', A.D(1), 0).Dbra(6, "sumlp").Rts();
        s.Label("read16").DcL(16).DcL(2);
        s.Label("read18").DcL(18).DcL(1);
        s.Label("track2").Dc(2);
        s.Label("bramfile").Ascii("BEAMTEST___", 11).Dc(1);
        return s.Build();
    }

    /// <summary>The main CPU's program (after the IP's security block, at FF0584h).</summary>
    static byte[] MainProgram()
    {
        var m = new Asm68k(0xFF0584);
        m.MoveToSr(0x2700);
        m.Bset(1, A.AbsL(0xA12003));                       // DMNA: Word RAM to the sub CPU
        m.Move('l', A.ImmAt("vint"), A.AbsL(0xFFFD08));
        m.Move('w', A.Imm(0x8164), A.AbsL(0xC00004));
        m.MoveToSr(0x2000);
        m.Label("wait").Cmpi('w', 0x600D, A.AbsL(0xA12020)).B("ne", "wait");
        m.Label("wr").Btst(0, A.AbsL(0xA12003)).B("eq", "wr");
        m.MoveToSr(0x2700);
        // the picture's 16 cells to VRAM 2000h (tiles 256-271), a palette, the cells on screen
        m.Move('l', A.Imm(0x60000000), A.AbsL(0xC00004));
        m.Lea(A.AbsL(0x20A000), 0).Move('w', A.Imm(255), A.D(6));
        m.Label("cp").Move('w', A.PostInc(0), A.AbsL(0xC00000)).Dbra(6, "cp");
        m.Move('l', A.Imm(0xC0000000), A.AbsL(0xC00004));
        m.Lea(A.At("pal"), 0).Move('w', A.Imm(15), A.D(6));
        m.Label("cpal").Move('w', A.PostInc(0), A.AbsL(0xC00000)).Dbra(6, "cpal");
        // plane A cleared (the boot screen's text), then the picture's cells in its middle
        m.Move('l', A.Imm(0x40000003), A.AbsL(0xC00004)).Move('w', A.Imm(64 * 32 - 1), A.D(6));
        m.Label("clr").Move('w', A.Imm(0), A.AbsL(0xC00000)).Dbra(6, "clr");
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
            {
                int addr = 0xC000 + (18 + r) * 128 + (18 + c) * 2;
                uint cmd = (uint)(0x4000 | addr & 0x3FFF) << 16 | (uint)(addr >> 14);
                m.Move('l', A.Imm(cmd), A.AbsL(0xC00004));
                m.Move('w', A.Imm((uint)(256 + c * 4 + r)), A.AbsL(0xC00000));
            }
        // the main CPU's checksum of the picture, for the test to compare
        m.Lea(A.AbsL(0x20A000), 0).Move('w', A.Imm(511), A.D(6)).Moveq(0, 0);
        m.Label("mc").Moveq(0, 1).Move('b', A.PostInc(0), A.D(1)).Add('l', A.D(1), 0).Dbra(6, "mc");
        m.Move('l', A.D(0), A.AbsL(0xA12010));
        m.MoveToSr(0x2000);
        m.Label("idle").B("ra", "idle");
        m.Label("vint").Move('b', A.Imm(1), A.AbsL(0xA12000)).Rte();
        m.Label("pal");
        for (int i = 0; i < 16; i++) m.Dc(i == 0 ? 0 : (i & 7) << 1 | (7 - (i & 7)) << 5 | (i >> 3) << 11 | 0x0200); // colour 0 black
        return m.Build();
    }

    /// <summary>The sum of the ASIC's 32x32 picture as the Hardware Manual's formats give it: map coordinates = picture
    /// coordinates, stamp 1's pixel (x mod 16, y mod 16), stamp cells column by column, the picture's cells 4 high.</summary>
    public static uint ExpectedStampSum()
    {
        var img = new byte[512];
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                int u = x & 15, v = y & 15;
                int b = ((u >> 3) * 2 + (v >> 3)) * 32 + (v & 7) * 4 + ((u & 7) >> 1); // the byte's index in the stamp = its value
                int px = (u & 1) == 0 ? b >> 4 : b & 15;
                int o = ((x >> 3) * 4 + (y >> 3)) * 32 + (y & 7) * 4 + ((x & 7) >> 1);
                img[o] = (x & 1) == 0 ? (byte)(img[o] & 0x0F | px << 4) : (byte)(img[o] & 0xF0 | px);
            }
        uint s = 0;
        foreach (byte b in img) s += b;
        return s;
    }
}
