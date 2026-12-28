using System.Text;
using CommodoreCore;

// What the VIC-20's and the C64's video chips show, for the compat sweep's READY. check, and whether a loader is at work.
static partial class CompatTest
{
    /// <summary>The text the video chip shows, or null with the reason when it shows no text screen BASIC could have written.
    /// C64 (VIC-II, Bauer 3.3 and 3.7.3): the display on (DEN, D011h bit 4), standard text mode (no BMM, ECM or MCM), the video
    /// matrix at its D018h address in the bank CIA 2's port A selects (DD00h bits 0-1, inverted), and the character generator: the
    /// character ROM at 1000h or 1800h of an even bank (in the Ultimax mode the cartridge's ROMH at 3000h); any other character
    /// set is read by its glyphs, compared with the character ROM's (a program's copy of the font still shows text). A character
    /// in the background colour (D021h) or under a set pixel of a sprite in front of it is not shown. VIC-20 (6560 / 6561): the
    /// matrix at its register 5 / 2 address, the character ROM (register 5 bits 0-3 below 4 KB of the chip's map; a set in RAM
    /// is read by its glyphs), 8-line characters, and its own columns and rows; a character in the background colour is not
    /// shown. Characters are given as <see cref="CbmTest.Screen"/> gives them, one line a row.</summary>
    internal static (string? Text, string Why) Shown(CbmMachine m) => m is C64 c ? ShownVicII(c) : ShownVic((Vic20)m);

    static (string? Text, string Why) ShownVicII(C64 c)
    {
        var v = c.Vic;
        int d011 = v.Peek(0x11), d016 = v.Peek(0x16), d018 = v.Peek(0x18);
        if ((d011 & 0x10) == 0) return (null, "display off (D011h)");
        if ((d011 & 0x20) != 0) return (null, "bitmap mode");
        if ((d011 & 0x40) != 0) return (null, "extended colour mode");
        if ((d016 & 0x10) != 0) return (null, "multicolour mode");
        int bank = 3 - (c.Cia2.PortAOut & 3), chars = (d018 & 0x0E) << 10, matrix = (d018 & 0xF0) << 6;
        // the character ROM is at 1000h-1FFFh of banks 0 and 2; in the Ultimax mode the VIC-II sees no character ROM, but the
        // cartridge's ROMH at 3000h-3FFFh of every bank (a MAX Machine cartridge's own font, which its BASIC prints READY. with)
        // any other character set: each character is read by its glyph (a program's copy of the ROM's font still shows text)
        bool font = c.Cart is { Ultimax: true } ? (chars & 0x3000) == 0x3000 : (bank & 1) == 0 && chars is 0x1000 or 0x1800;
        var glyphs = font ? null : Glyphs(c.CharacterRom);
        int bg = v.Peek(0x21) & 15, yScroll = d011 & 7, xScroll = d016 & 7;
        var sb = new StringBuilder();
        for (int r = 0; r < 25; r++)
        {
            for (int col = 0; col < 40; col++)
            {
                int i = r * 40 + col;
                int code = c.VicRead(matrix + i);
                if (glyphs != null) code = Lookup(glyphs, code, n => c.VicRead(chars + n));
                bool hidden = (c.ColorRead(i) & 15) == bg || UnderSprite(c, matrix, 24 + col * 8 + xScroll, 48 + r * 8 + yScroll);
                sb.Append(hidden ? ' ' : Char(code));
            }
            sb.Append('\n');
        }
        return (sb.ToString(), "");
    }

    // whether a set pixel of an enabled sprite in front of the text (D01Bh bit clear) falls in the 8 x 8 cell at (x, y), in the
    // sprites' coordinates (the text's first column at X 24, its first line at Y 51 with YSCROLL 3, Bauer 3.8)
    static bool UnderSprite(C64 c, int matrix, int x, int y)
    {
        var v = c.Vic;
        int on = v.Peek(0x15) & ~v.Peek(0x1B), msb = v.Peek(0x10), xx = v.Peek(0x1D), yx = v.Peek(0x17);
        for (int n = 0; n < 8; n++)
        {
            if ((on >> n & 1) == 0) continue;
            int sx = v.Peek(n * 2) | (msb >> n & 1) << 8, sy = v.Peek(n * 2 + 1);
            int w = (xx >> n & 1) != 0 ? 2 : 1, h = (yx >> n & 1) != 0 ? 2 : 1;
            if (x + 8 <= sx || x >= sx + 24 * w || y + 8 <= sy || y >= sy + 21 * h) continue;
            int data = c.VicRead(matrix + 0x3F8 + n) << 6;
            for (int py = Math.Max(y, sy); py < Math.Min(y + 8, sy + 21 * h); py++)
                for (int px = Math.Max(x, sx); px < Math.Min(x + 8, sx + 24 * w); px++)
                {
                    int bx = (px - sx) / w, by = (py - sy) / h;
                    if ((c.VicRead(data + by * 3 + (bx >> 3)) >> (7 - (bx & 7)) & 1) != 0) return true;
                }
        }
        return false;
    }

    static (string? Text, string Why) ShownVic(Vic20 m)
    {
        var regs = m.Vic.Regs;
        int cols = regs[2] & 0x7F, rows = regs[3] >> 1 & 0x3F;
        if (cols == 0 || rows == 0) return (null, "no columns or rows");
        if ((regs[3] & 1) != 0) return (null, "double-height characters");
        int chars = (regs[5] & 15) << 10, matrix = (regs[5] >> 4) << 10 | (regs[2] & 0x80) << 2;
        // a character set in RAM (at or above 1000h in the chip's map): each character is read by its glyph
        var glyphs = chars >= 0x1000 ? Glyphs(m.CharacterRom) : null;
        int bg = regs[15] >> 4;
        var sb = new StringBuilder();
        for (int r = 0; r < rows; r++)
        {
            for (int col = 0; col < cols; col++)
            {
                int a = matrix + r * cols + col & 0x3FFF;
                int fg = m.ColorRead(a) & 15;
                // a multicolour cell (colour bit 3) is not text; a hires cell in the background colour shows nothing
                bool hidden = (fg & 8) != 0 || (fg & 7) == bg;
                int code = m.VicRead(a);
                if (glyphs != null) code = Lookup(glyphs, code, n => m.VicRead(chars + n & 0x3FFF));
                sb.Append(hidden ? ' ' : Char(code));
            }
            sb.Append('\n');
        }
        return (sb.ToString(), "");
    }

    // the character ROM's glyphs (8 bytes each) by their code: the upper-case set first, then the lower-case set's own glyphs
    static Dictionary<ulong, int> Glyphs(ReadOnlySpan<byte> rom)
    {
        var d = new Dictionary<ulong, int>();
        for (int n = 0; n + 8 <= Math.Min(rom.Length, 0x1000); n += 8)
            d.TryAdd(BitConverter.ToUInt64(rom.Slice(n, 8)), n >> 3 & 0xFF);
        return d;
    }

    // the code of the ROM character whose glyph the cell's character shows in a character set of the program's own, or a space
    static int Lookup(Dictionary<ulong, int> glyphs, int code, Func<int, byte> read)
    {
        ulong g = 0;
        for (int row = 0; row < 8; row++) g |= (ulong)read(code * 8 + row) << row * 8;
        return glyphs.TryGetValue(g, out int rom) ? rom : 0x20;
    }

    static char Char(int code)
    {
        code &= 0x7F;
        return code switch { 0 => '@', < 27 => (char)('A' + code - 1), < 32 => "[£]^_"[code - 27], < 64 => (char)code, _ => '#' };
    }

    /// <summary>Watches the CPU while the sweep runs: the frame of the last instruction run outside the firmware's ROMs (C64: below
    /// A000h or C000h-DFFFh; VIC-20: below C000h), the program's code on the interrupt or in a loop while BASIC waits; and the frame the
    /// CPU last came to the reset routine (the address in FFFCh) after the power-on's start.</summary>
    internal sealed class CpuWatch
    {
        /// <summary>The frame (CbmMachine.Frames) the CPU last ran an instruction outside the ROMs, or -1.</summary>
        public long LastOutside = -1;

        /// <summary>The frame the CPU last reached the reset routine, or a JMP to it (JMP to its address, JMP (FFFCh)), after the
        /// power-on's first frame (a loader's error exit jumps there), or -1.</summary>
        public long ResetAt = -1;

        /// <summary>The frame the datasette's tape last moved on (its pulse position changed), or -1.</summary>
        public long TapeMoved = -1;

        /// <summary>Hooks the machine's instruction hook (and keeps any hook already there).</summary>
        public void Attach(CbmMachine m)
        {
            var before = m.BeforeInstruction;
            bool c64 = m.Kind == CbmKind.C64;
            int reset = m.Peek(0xFFFC) | m.Peek(0xFFFD) << 8;
            long from = m.Frames + 1;
            int tape = m.Tape.Position;
            m.BeforeInstruction = x =>
            {
                before?.Invoke(x);
                if (x.Tape.Position != tape) { tape = x.Tape.Position; TapeMoved = x.Frames; }
                int pc = x.Cpu.PC;
                if (c64 ? pc < 0xA000 || pc is >= 0xC000 and < 0xE000 : pc < 0xC000) LastOutside = x.Frames;
                // the power-on's own start at the reset routine (the first frame: the hook may see it after another instruction)
                if (x.Frames < from) return;
                // the reset routine itself (the original KERNAL's), or a jump to it: the built-in firmware's routine runs as a trap
                // before this hook sees its address
                if (pc == reset) ResetAt = x.Frames;
                else if (x.Peek((ushort)pc) is 0x4C or 0x6C && (x.Peek((ushort)(pc + 1)) | x.Peek((ushort)(pc + 2)) << 8) is var t
                    && (x.Peek((ushort)pc) == 0x4C ? t == reset : t == 0xFFFC)) ResetAt = x.Frames;
            };
        }
    }

    /// <summary>Why the machine is not idle at BASIC's READY. though READY. is shown, or null: a loader or program still at work. The
    /// cassette read line's interrupt enabled (C64: CIA 1's FLAG, ICR bit 4; VIC-20: VIA 2's CA1), the true 1541's motor on, the IRQ
    /// or NMI vector (0314h, 0318h) not the bare machine's and pointing outside the firmware (a handler of the program's own, see
    /// OutsideFirmware; not checked when <paramref name="bare"/> is null), or the CPU outside the ROMs within the last second (see <see cref="CpuWatch"/>). BASIC waiting at READY.
    /// runs only the ROMs' code. The datasette's motor is no sign: the KERNAL's interrupt turns it on whenever PLAY is down and no
    /// load holds it (6510 port bit 5), so it runs at READY. with a tape in.</summary>
    internal static string? LoaderAtWork(CbmMachine m, byte[]? bare, CpuWatch? watch)
    {
        if (m is C64 { Cia1.Mask: var mask } && (mask & Cia6526.IcrFlag) != 0) return "the cassette read line's interrupt (CIA 1 FLAG) is on";
        if (m is Vic20 { Via2.Ier: var ier } && (ier & Via6522.IfrCA1) != 0) return "the cassette read line's interrupt (VIA 2 CA1) is on";
        if (m is C64 { TrueDrive.MotorOn: true }) return "the 1541's motor is on";
        foreach (int a in (ReadOnlySpan<int>)[0x0314, 0x0318])
        {
            if (bare == null) break;
            int off = 2 + a - 0x0300;
            int to = m.Ram[a] | m.Ram[a + 1] << 8;
            if ((m.Ram[a] != bare[off] || m.Ram[a + 1] != bare[off + 1]) && OutsideFirmware(m, to)) return $"the {(a == 0x0314 ? "IRQ" : "NMI")} vector ({a:X4}h) points to {to:X4}h";
        }
        if (watch is { LastOutside: >= 0 } && m.Frames - watch.LastOutside <= (long)Math.Round(m.FrameRate))
            return "the CPU ran code outside the ROMs in the last second";
        return null;
    }
}
