using GbCore;

// The Game Boy part of statecompat: states written by earlier builds' GbCore (fixtures/States/gb) load and run on.
static partial class StateCompatTest
{
    /// <summary>A small Game Boy program (ROM only, Color compatible): fills VRAM with a pattern, sets BGP and the Color's
    /// background palettes, then each frame counts in $C000 and scrolls by the count in vblank (no writes in mode 3, so earlier
    /// builds draw it as this one does).</summary>
    public static byte[] MakeGbRom()
    {
        var rom = new byte[0x8000];
        new byte[] { 0x00, 0xC3, 0x50, 0x01 }.CopyTo(rom, 0x100);       // NOP, JP $0150
        "BRSTATE"u8.CopyTo(rom.AsSpan(0x134));
        rom[0x143] = 0x80;                                              // Color compatible
        byte[] code =
        [
            0xF3, 0x31, 0xFE, 0xFF,                                     // DI, LD SP,$FFFE
            0xF0, 0x44, 0xFE, 0x90, 0x20, 0xFA,                         // wait for LY 144
            0xAF, 0xE0, 0x40,                                           // LCD off
            0x21, 0x00, 0x80,                                           // LD HL,$8000
            0x7D, 0xAC, 0x22, 0x7C, 0xFE, 0xA0, 0x20, 0xF8,             // fill $8000-$9FFF with L xor H
            0x3E, 0xE4, 0xE0, 0x47,                                     // BGP $E4
            0x3E, 0x80, 0xE0, 0x68, 0x06, 0x40,                         // BCPS from 0, auto increment; B = 64
            0x78, 0xCB, 0x37, 0xA8, 0xE0, 0x69, 0x05, 0x20, 0xF7,       // BCPD = swap(B) xor B, 64 times
            0x3E, 0x91, 0xE0, 0x40,                                     // LCD on
            0xF0, 0x44, 0xFE, 0x90, 0x20, 0xFA,                         // main: wait for LY 144
            0x21, 0x00, 0xC0, 0x34, 0x7E, 0xE0, 0x43, 0xE0, 0x42,       // INC ($C000); SCX = SCY = count
            0xF0, 0x44, 0xFE, 0x90, 0x28, 0xFA,                         // wait for LY to leave 144
            0x18, 0xE9,                                                 // JR main
        ];
        code.CopyTo(rom, 0x150);
        byte sum = 0;
        for (int i = 0x134; i <= 0x14C; i++) sum = (byte)(sum - rom[i] - 1);
        rom[0x14D] = sum;
        return rom;
    }

    /// <summary>Game Boy states made by earlier builds (fixtures/States/gb/&lt;commit&gt;-dmg.ss and -cgb.ss, the program above at
    /// frame 100 on a DMG and a Color) load, and run on as this build's own run from power on: the same picture and work RAM
    /// 30 frames later.</summary>
    static void GbStates(string fixtures)
    {
        string dir = Path.Combine(fixtures, "gb");
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.ss") : [];
        Check("Game Boy fixtures found", files.Length >= 2, dir);
        var rom = MakeGbRom();
        foreach (var f in files)
        {
            string name = Path.GetFileNameWithoutExtension(f);
            var model = name.EndsWith("-cgb", StringComparison.Ordinal) ? GbModel.Cgb : GbModel.Dmg;
            var own = new GameBoy { RequestedModel = model };
            own.Load(rom, null);
            for (int i = 0; i < 130; i++) own.RunFrame();
            var gb = new GameBoy { RequestedModel = model };
            gb.Load(rom, null);
            string? err = Error(() => gb.LoadState(File.ReadAllBytes(f)));
            for (int i = 0; err == null && i < 30; i++) gb.RunFrame();
            bool same = err == null && gb.FrameBuffer.AsSpan().SequenceEqual(own.FrameBuffer) && SameWram(gb, own);
            Check("Game Boy state of an earlier build loads and runs on as here: " + name, same, $"({err ?? "loaded"})");
        }

        // this build's named states: they run on as the console did, and bad ones are refused with the console unchanged
        var src = new GameBoy { RequestedModel = GbModel.Cgb };
        src.Load(rom, null);
        for (int i = 0; i < 100; i++) src.RunFrame();
        byte[] st = src.SaveState();
        for (int i = 0; i < 30; i++) src.RunFrame();
        var re = new GameBoy { RequestedModel = GbModel.Cgb };
        re.Load(rom, null);
        string? rerr = Error(() => re.LoadState(st));
        for (int i = 0; rerr == null && i < 30; i++) re.RunFrame();
        Check("Game Boy: a state of this build is the named format and runs on identically", rerr == null && BitConverter.ToInt32(st, 4) == 2
            && re.FrameBuffer.AsSpan().SequenceEqual(src.FrameBuffer) && SameWram(re, src), $"({rerr ?? "loaded"}, {st.Length} bytes)");
        void Refused(string what, byte[] bad, string says)
        {
            byte[] before = re.SaveStateRaw();
            string? e = Error(() => re.LoadState(bad));
            Check($"Game Boy: {what} is refused, the game unchanged", e != null && e.Contains(says, StringComparison.Ordinal)
                && re.SaveStateRaw().AsSpan().SequenceEqual(before), $"({e ?? "loaded"})");
        }
        var newer = (byte[])st.Clone(); newer[4] = 3;
        Refused("a state of a later format version", newer, "newer version");
        Refused("a cut state", st[..^7], "corrupt");
        var v1 = (byte[])st.Clone(); v1[4] = 1;
        Refused("a version 1 state of a build whose layout is not kept", v1, "incompatible");
    }

    static bool SameWram(GameBoy a, GameBoy b)
    {
        int n = a.RegionSize(GbMemoryRegion.Wram);
        for (int i = 0; i < n; i++)
            if (a.Peek(GbMemoryRegion.Wram, i) != b.Peek(GbMemoryRegion.Wram, i)) return false;
        return true;
    }
}
