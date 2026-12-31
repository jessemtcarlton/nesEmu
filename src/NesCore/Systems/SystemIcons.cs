namespace NesCore.Systems;

/// <summary>
/// Original 32 x 32 pictures of each system for the library's Systems view (both apps): a plain drawing of the kind of machine
/// (a console box, a handheld, a computer keyboard, the Virtual Boy's visor) in colours of its own, made here from rectangles. No
/// maker's logo or artwork is used. A plugin platform shows its own 16 x 16 icon at twice the size, or a cartridge.
/// </summary>
public static class SystemIcons
{
    /// <summary>Width and height of every icon.</summary>
    public const int Size = 32;

    static readonly Dictionary<ConsoleSystem, uint[]> _cache = new();
    static readonly object _lock = new();

    /// <summary>The icon of a system as 0xAARRGGBB pixels, row by row (transparent around the drawing). Shared: do not modify.</summary>
    public static uint[] For(ConsoleSystem system)
    {
        lock (_lock)
        {
            if (_cache.TryGetValue(system, out var px)) return px;
            px = Draw(system);
            _cache[system] = px;
            return px;
        }
    }

    // a small palette: bodies, accents, screens
    const uint Grey = 0xFFB9B9C2, DarkGrey = 0xFF4A4A55, Black = 0xFF16161C, Red = 0xFFD8343C, Purple = 0xFF6E5AB0, Lilac = 0xFFB8AEDC,
        Blue = 0xFF2F6FD0, Teal = 0xFF2BB3A6, Yellow = 0xFFE8C23A, White = 0xFFEDEDF2, Lcd = 0xFF9DB86A, LcdDark = 0xFF3F5A2C,
        Screen = 0xFF20283A, Cream = 0xFFE3DCC6, Brown = 0xFF7A5A3C, Orange = 0xFFE77A2E, Gold = 0xFFCFA64A;

    static uint[] Draw(ConsoleSystem s)
    {
        var c = new Canvas();
        switch (s)
        {
            case ConsoleSystem.Nes: c.Console(Grey, DarkGrey, Red); break;
            case ConsoleSystem.SuperNes: c.Console(Grey, Lilac, Purple); c.Fill(11, 9, 10, 2, Purple); break;
            case ConsoleSystem.Sg1000: c.Console(White, Black, Red); break;
            case ConsoleSystem.MasterSystem: c.Console(Black, Red, Red); break;
            case ConsoleSystem.MegaDrive: c.Console(Black, DarkGrey, Red); c.Disc(16, 16, 4, DarkGrey, Black); break;
            case ConsoleSystem.Sega32X: c.Console(Black, DarkGrey, Red); c.Fill(10, 4, 12, 6, DarkGrey); c.Fill(12, 5, 8, 2, Yellow); break;
            case ConsoleSystem.SegaCd: c.Console(Black, DarkGrey, Blue); c.Disc(22, 9, 6, Grey, DarkGrey); break;
            case ConsoleSystem.PcEngine: c.Fill(7, 10, 18, 14, White); c.Outline(7, 10, 18, 14, DarkGrey); c.Fill(9, 12, 14, 3, DarkGrey); c.Fill(10, 18, 12, 3, Orange); break;
            case ConsoleSystem.SuperGrafx: c.Console(Black, DarkGrey, Orange); c.Fill(6, 20, 20, 2, Grey); break;
            case ConsoleSystem.PcEngineCd: c.Fill(7, 10, 18, 14, White); c.Outline(7, 10, 18, 14, DarkGrey); c.Disc(16, 17, 5, Grey, DarkGrey); break;
            case ConsoleSystem.GameBoy: c.Portrait(Grey, Lcd, LcdDark, Purple); break;
            case ConsoleSystem.GameBoyColor: c.Portrait(Teal, Screen, Yellow, Yellow); break;
            case ConsoleSystem.PokemonMini: c.Fill(10, 8, 12, 17, Blue); c.Outline(10, 8, 12, 17, Black); c.Fill(12, 10, 8, 7, Lcd); c.Fill(14, 19, 4, 3, Black); break;
            case ConsoleSystem.GameBoyAdvance: c.Landscape(Purple, Screen, Lilac); break;
            case ConsoleSystem.GameGear: c.Landscape(Black, Screen, Red); break;
            case ConsoleSystem.GameAndWatch: c.Landscape(Gold, Lcd, Red); c.Fill(13, 12, 6, 1, LcdDark); c.Fill(12, 15, 2, 2, LcdDark); break;
            case ConsoleSystem.VirtualBoy:
                c.Fill(4, 9, 24, 10, Black); c.Fill(7, 11, 7, 6, Red); c.Fill(18, 11, 7, 6, Red); c.Fill(14, 19, 4, 6, DarkGrey); c.Fill(9, 25, 14, 2, DarkGrey);
                break;
            case ConsoleSystem.Vic20: c.Computer(Cream, Brown, Orange); break;
            case ConsoleSystem.Commodore64: c.Computer(0xFF8C7F6A, Brown, DarkGrey); break;
            case ConsoleSystem.FmTowns: c.Computer(DarkGrey, Black, Blue); break;
            case ConsoleSystem.PlayStation: c.Console(Grey, DarkGrey, Blue); c.Disc(16, 14, 5, White, DarkGrey); break;
            case ConsoleSystem.Nintendo64: // the console with a cartridge in its slot and the four colours of its logo
                c.Console(DarkGrey, Black, Red); c.Fill(11, 6, 10, 5, Grey);
                c.Fill(12, 20, 2, 2, Red); c.Fill(15, 20, 2, 2, 0xFF3FA34D); c.Fill(18, 20, 2, 2, Blue); c.Fill(21, 20, 2, 2, Yellow);
                break;
            case ConsoleSystem.Saturn: c.Console(DarkGrey, Black, Blue); c.Disc(16, 14, 5, Grey, Black); break;
            case ConsoleSystem.Atari8Bit: c.Computer(Grey, Black, Gold); c.Fill(10, 9, 12, 3, DarkGrey); break; // a cartridge slot above the keys
            case ConsoleSystem.Music: // an eighth note
                c.Fill(19, 6, 2, 16, White); c.Fill(21, 6, 4, 2, White); c.Fill(23, 8, 3, 3, White);
                c.Fill(12, 20, 8, 5, Teal); c.Fill(13, 19, 6, 7, Teal); break;
            default:
                if (Platforms.Find(s)?.Info?.Icon is { Count: 256 } icon) c.Scaled(icon);
                else c.Cartridge(DarkGrey, Teal);
                break;
        }
        return c.Px;
    }

    sealed class Canvas
    {
        public readonly uint[] Px = new uint[Size * Size];

        public void Fill(int x, int y, int w, int h, uint color)
        {
            for (int j = Math.Max(0, y); j < Math.Min(Size, y + h); j++)
                for (int i = Math.Max(0, x); i < Math.Min(Size, x + w); i++) Px[j * Size + i] = color;
        }

        public void Outline(int x, int y, int w, int h, uint color)
        {
            Fill(x, y, w, 1, color); Fill(x, y + h - 1, w, 1, color);
            Fill(x, y, 1, h, color); Fill(x + w - 1, y, 1, h, color);
        }

        public void Disc(int cx, int cy, int r, uint color, uint hole)
        {
            for (int j = -r; j <= r; j++)
                for (int i = -r; i <= r; i++)
                {
                    int d = i * i + j * j;
                    if (d <= r * r) Fill(cx + i, cy + j, 1, 1, d <= 2 ? hole : color);
                }
        }

        /// <summary>A home console: a box with a cartridge slot on top, a stripe and two controller ports.</summary>
        public void Console(uint body, uint trim, uint accent)
        {
            Fill(3, 10, 26, 15, body);
            Outline(3, 10, 26, 15, Black);
            Fill(9, 12, 14, 3, trim); // the slot
            Fill(5, 18, 22, 1, trim);
            Fill(6, 21, 3, 2, accent); // power light
            Fill(18, 21, 3, 2, trim); Fill(22, 21, 3, 2, trim); // ports
        }

        /// <summary>An upright handheld: screen above, d-pad and two buttons below.</summary>
        public void Portrait(uint body, uint screen, uint screenInk, uint buttons)
        {
            Fill(8, 2, 16, 28, body);
            Outline(8, 2, 16, 28, Black);
            Fill(10, 4, 12, 11, DarkGrey);
            Fill(11, 5, 10, 9, screen);
            Fill(13, 8, 3, 3, screenInk);
            Fill(10, 20, 5, 1, Black); Fill(12, 18, 1, 5, Black); // d-pad
            Fill(18, 20, 2, 2, buttons); Fill(21, 18, 2, 2, buttons);
        }

        /// <summary>A wide handheld: screen in the middle, d-pad left, buttons right.</summary>
        public void Landscape(uint body, uint screen, uint buttons)
        {
            Fill(2, 9, 28, 15, body);
            Outline(2, 9, 28, 15, Black);
            Fill(9, 11, 14, 11, DarkGrey);
            Fill(10, 12, 12, 9, screen);
            Fill(3, 16, 5, 1, Black); Fill(5, 14, 1, 5, Black);
            Fill(24, 17, 2, 2, buttons); Fill(27, 14, 2, 2, buttons);
        }

        /// <summary>A home computer: a keyboard wedge with rows of keys.</summary>
        public void Computer(uint body, uint keys, uint function)
        {
            Fill(1, 12, 30, 13, body);
            Outline(1, 12, 30, 13, Black);
            for (int row = 0; row < 4; row++)
                for (int k = 0; k < 9; k++) Fill(3 + row % 2 + k * 2 + (k > 6 ? 1 : 0), 14 + row * 2, 1, 1, keys);
            Fill(25, 14, 3, 7, function);
            Fill(8, 22, 12, 1, keys); // space bar
        }

        public void Cartridge(uint body, uint label)
        {
            Fill(7, 5, 18, 23, body);
            Outline(7, 5, 18, 23, Black);
            Fill(10, 8, 12, 10, label);
            for (int i = 0; i < 6; i++) Fill(9 + i * 3, 25, 2, 3, Gold);
        }

        public void Scaled(IReadOnlyList<uint> icon16)
        {
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++) Fill(x * 2, y * 2, 2, 2, icon16[y * 16 + x]);
        }
    }
}
