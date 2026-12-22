namespace PceCore;

/// <summary>
/// BeamRacer's own PC Engine test program (written here, free to share): an 8 KB HuCard that sets up the VCE and VDC, shows fifteen
/// colour bars scrolling sideways, plays a tone on PSG channel 1 (panned by the pad: Left / Right), and turns the border white while
/// button I is held. The selftests, the Android check and the speed measurement run it where no game may be used.
/// </summary>
public static class PceTestCard
{
    /// <summary>The card image (8 KB, mirrored over the whole HuCard area).</summary>
    public static byte[] Build()
    {
        var a = new Asm(0xE000);
        a.Op(0x78); a.Op(0xD4); a.Op(0xD8);              // SEI, CSH, CLD
        a.Op(0xA2, 0xFF); a.Op(0x9A);                    // LDX #$FF, TXS
        a.Op(0xA9, 0xFF); a.Op(0x53, 0x01);              // TAM #$01: I/O at 0000h
        a.Op(0xA9, 0xF8); a.Op(0x53, 0x02);              // TAM #$02: RAM at 2000h
        a.Op(0xA9, 0x07); a.Op(0x8D); a.W(0x1402);       // all interrupts off at the controller
        a.Op(0x9C); a.W(0x0400);                         // STZ $0400: 5.37 MHz dots, 262 lines
        // palette: 32 entries (background colour 0, then palette 0's 15 colours, then sprite palette 0's)
        a.Op(0x9C); a.W(0x0402); a.Op(0x9C); a.W(0x0403);
        a.Op(0xA2, 0x00);                                // LDX #0
        int pal = a.Here;
        a.Op(0xBD); a.Ref("paltab");                     // LDA paltab,X
        a.Op(0x8D); a.W(0x0404); a.Op(0xE8);             // STA $0404, INX
        a.Op(0xBD); a.Ref("paltab");
        a.Op(0x8D); a.W(0x0405); a.Op(0xE8);
        a.Op(0xE0, 64); a.Branch(0xD0, pal);             // CPX #64, BNE
        // VDC: 256 x 224 (an 8-line border above and below), a 32 x 32 map
        void Reg(int r, int v) { a.Op(0x03, (byte)r); a.Op(0x13, (byte)v); a.Op(0x23, (byte)(v >> 8)); }
        Reg(0x09, 0x0000); Reg(0x0A, 0x0202); Reg(0x0B, 0x041F); Reg(0x0C, 0x1702); Reg(0x0D, 0x00DF); Reg(0x0E, 0x000C);
        Reg(0x07, 0); Reg(0x08, 0); Reg(0x05, 0x0000);
        // tiles 257-271 (VRAM 1010h-10FFh): solid colour 1-15
        Reg(0x00, 0x1010); a.Op(0x03, 0x02);             // MAWR, then the data register
        a.Op(0xA0, 0x01);                                // LDY #1 (the colour)
        int tile = a.Here;
        // planes 0 / 1 (8 words) then 2 / 3 (8 words): each byte FFh where the colour has the bit
        a.Op(0x98); a.Op(0x29, 0x01); a.Branch(0xF0, 0, "p0"); a.Op(0xA9, 0xFF); a.Label("p0"); a.Op(0x85, 0x00); // $00 = plane 0
        a.Op(0x98); a.Op(0x29, 0x02); a.Branch(0xF0, 0, "p1"); a.Op(0xA9, 0xFF); a.Label("p1"); a.Op(0x85, 0x01);
        a.Op(0x98); a.Op(0x29, 0x04); a.Branch(0xF0, 0, "p2"); a.Op(0xA9, 0xFF); a.Label("p2"); a.Op(0x85, 0x02);
        a.Op(0x98); a.Op(0x29, 0x08); a.Branch(0xF0, 0, "p3"); a.Op(0xA9, 0xFF); a.Label("p3"); a.Op(0x85, 0x03);
        a.Op(0xA2, 0x08);
        int w01 = a.Here;
        a.Op(0xA5, 0x00); a.Op(0x8D); a.W(0x0002); a.Op(0xA5, 0x01); a.Op(0x8D); a.W(0x0003);
        a.Op(0xCA); a.Branch(0xD0, w01);
        a.Op(0xA2, 0x08);
        int w23 = a.Here;
        a.Op(0xA5, 0x02); a.Op(0x8D); a.W(0x0002); a.Op(0xA5, 0x03); a.Op(0x8D); a.W(0x0003);
        a.Op(0xCA); a.Branch(0xD0, w23);
        a.Op(0xC8); a.Op(0xC0, 16); a.Branch(0xD0, tile); // INY, CPY #16, BNE
        // the map: row after row of 32 entries, each column pair a bar: tile 257 + (x / 2) % 15
        Reg(0x00, 0x0000); a.Op(0x03, 0x02);
        a.Op(0xA0, 32);                                  // 32 rows
        int row = a.Here;
        a.Op(0xA2, 0x00);
        int col = a.Here;
        a.Op(0x8A); a.Op(0x4A);                          // TXA, LSR
        a.Op(0xC9, 15); a.Branch(0x90, 0, "lt"); a.Op(0xE9, 15); a.Label("lt"); // CMP #15, BCC, SBC #15 (carry set)
        a.Op(0x18); a.Op(0x69, 0x01);                    // CLC, ADC #1 -> 1-15
        a.Op(0x8D); a.W(0x0002); a.Op(0xA9, 0x01); a.Op(0x8D); a.W(0x0003); // tile 256 + n, palette 0
        a.Op(0xE8); a.Op(0xE0, 32); a.Branch(0xD0, col);
        a.Op(0x88); a.Branch(0xD0, row);
        Reg(0x05, 0x0080);                               // background on
        // PSG: channel 0, a square wave at about 440 Hz, centred
        a.Op(0xA9, 0xFF); a.Op(0x8D); a.W(0x0801);       // main balance
        a.Op(0x9C); a.W(0x0800);                         // channel 0
        a.Op(0x9C); a.W(0x0804);                         // off, wave pointer reset
        a.Op(0xA2, 0x00);
        int wave = a.Here;
        a.Op(0x8A); a.Op(0x29, 0x10); a.Branch(0xF0, 0, "lo"); a.Op(0xA9, 0x1F); a.Label("lo"); // 0 or 1Fh
        a.Op(0x8D); a.W(0x0806); a.Op(0xE8); a.Op(0xE0, 32); a.Branch(0xD0, wave);
        a.Op(0xA9, 0xFE); a.Op(0x8D); a.W(0x0802); a.Op(0x9C); a.W(0x0803); // frequency 0FEh
        a.Op(0xA9, 0xFF); a.Op(0x8D); a.W(0x0805);       // balance
        a.Op(0xA9, 0x9A); a.Op(0x8D); a.W(0x0804);       // on, volume 1Ah
        // the frame loop: wait for vertical blanking (status bit 5), scroll, read the pad
        a.Op(0x64, 0x10);                                // STZ $10 (scroll)
        Reg(0x05, 0x0088);                               // vertical blanking flag on (the interrupt stays off at the controller)
        int loop = a.Here;
        a.Op(0xAD); a.W(0x0000); a.Op(0x29, 0x20); a.Branch(0xF0, loop); // LDA status, AND #$20, BEQ
        a.Op(0xE6, 0x10);                                // INC $10
        a.Op(0x03, 0x07); a.Op(0xA5, 0x10); a.Op(0x8D); a.W(0x0002); a.Op(0x9C); a.W(0x0003); // BXR = scroll
        // the pad: SEL high (directions), then low (buttons)
        a.Op(0xA9, 0x01); a.Op(0x8D); a.W(0x1000); a.Op(0xA9, 0x03); a.Op(0x8D); a.W(0x1000); a.Op(0xA9, 0x01); a.Op(0x8D); a.W(0x1000);
        a.Op(0xAD); a.W(0x1000); a.Op(0x85, 0x11);       // directions (active low)
        a.Op(0x9C); a.W(0x1000);
        a.Op(0xAD); a.W(0x1000); a.Op(0x85, 0x12);       // buttons
        // Left: balance to the left; Right: to the right; else centred
        a.Op(0xA0, 0xFF);                                // LDY #$FF
        a.Op(0xA5, 0x11); a.Op(0x29, 0x08); a.Branch(0xD0, 0, "nl"); a.Op(0xA0, 0xF0); a.Label("nl");
        a.Op(0xA5, 0x11); a.Op(0x29, 0x02); a.Branch(0xD0, 0, "nr"); a.Op(0xA0, 0x0F); a.Label("nr");
        a.Op(0x8C); a.W(0x0805);                         // STY balance
        // button I held: the border (colour 100h, shown outside the display area) white, else dark blue
        a.Op(0x9C); a.W(0x0402); a.Op(0xA9, 0x01); a.Op(0x8D); a.W(0x0403);
        a.Op(0xA5, 0x12); a.Op(0x29, 0x01); a.Branch(0xD0, 0, "up");
        a.Op(0xA9, 0xFF); a.Op(0x8D); a.W(0x0404); a.Op(0xA9, 0x01); a.Op(0x8D); a.W(0x0405); a.Op(0x4C); a.Ref("loop");
        a.Label("up");
        a.Op(0xA9, 0x03); a.Op(0x8D); a.W(0x0404); a.Op(0x9C); a.W(0x0405);
        a.Op(0x4C); a.W((ushort)loop);
        a.Label("loop", loop);
        a.Label("rti"); a.Op(0x40);
        a.Label("paltab");
        // GGGRRRBBB: background, then 15 bar colours
        ushort[] colours = [0x003, 0x1FF, 0x038, 0x1C0, 0x007, 0x1F8, 0x03F, 0x1C7, 0x0FF, 0x124, 0x092, 0x049, 0x0E0, 0x007, 0x150, 0x1A3];
        foreach (var c in colours) { a.B((byte)c); a.B((byte)(c >> 8)); }
        for (int i = 0; i < 16; i++) { a.B(0); a.B(0); }
        var img = a.Finish(0x2000);
        // vectors at FFF6h-FFFFh: IRQ2, IRQ1, timer, NMI to the RTI; reset to the start
        int rti = a.Address("rti");
        for (int v = 0x1FF6; v < 0x1FFE; v += 2) { img[v] = (byte)rti; img[v + 1] = (byte)(rti >> 8); }
        img[0x1FFE] = 0x00; img[0x1FFF] = 0xE0;
        return img;
    }

    /// <summary>A small two-pass assembler for the test card: bytes, words, label references and relative branches.</summary>
    sealed class Asm(int origin)
    {
        readonly List<byte> _b = [];
        readonly Dictionary<string, int> _labels = [];
        readonly List<(int At, string Label, bool Relative)> _fix = [];
        public int Here => origin + _b.Count;
        public void B(byte v) => _b.Add(v);
        public void W(int v) { _b.Add((byte)v); _b.Add((byte)(v >> 8)); }
        public void Op(byte op) => _b.Add(op);
        public void Op(byte op, byte v) { _b.Add(op); _b.Add(v); }
        public void Ref(string label) { _fix.Add((_b.Count, label, false)); W(0); }
        public void Label(string name) => _labels[name] = Here;
        public void Label(string name, int at) => _labels[name] = at;
        public int Address(string name) => _labels[name];
        /// <summary>A branch to <paramref name="target"/>, or forward to <paramref name="label"/>.</summary>
        public void Branch(byte op, int target, string? label = null)
        {
            _b.Add(op);
            if (label != null) { _fix.Add((_b.Count, label, true)); _b.Add(0); return; }
            int d = target - (Here + 1);
            if (d is < -128 or > 127) throw new InvalidOperationException("branch out of range");
            _b.Add((byte)d);
        }
        public byte[] Finish(int size)
        {
            var img = new byte[size];
            _b.CopyTo(img);
            foreach (var (at, label, rel) in _fix)
            {
                int t = _labels[label];
                if (rel)
                {
                    int d = t - (origin + at + 1);
                    if (d is < -128 or > 127) throw new InvalidOperationException("branch out of range: " + label);
                    img[at] = (byte)d;
                }
                else { img[at] = (byte)t; img[at + 1] = (byte)(t >> 8); }
            }
            return img;
        }
    }
}
