namespace AtariCore;

/// <summary>16 x 16 library icons drawn in code: plain console shapes, no logos.</summary>
public static class AtariIcons
{
    /// <summary>A low black console with a wood-coloured front strip and a cartridge slot.</summary>
    public static uint[] Console2600()
    {
        var px = new uint[256];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                bool body = y is >= 5 and <= 12 && x is >= 1 and <= 14;
                bool wood = y is >= 10 and <= 12 && x is >= 1 and <= 14;
                bool slot = y is 6 or 7 && x is >= 5 and <= 10;
                bool sw = y == 9 && x is 2 or 4 or 11 or 13;
                px[y * 16 + x] = !body ? 0u : slot ? 0xFF606060 : sw ? 0xFFB0B0B0 : wood ? 0xFF8A5A2B : 0xFF1C1C1C;
            }
        return px;
    }

    /// <summary>A flat black console with a silver stripe and a slot on top.</summary>
    public static uint[] Console7800()
    {
        var px = new uint[256];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                bool body = y is >= 6 and <= 12 && x is >= 1 and <= 14;
                bool stripe = y == 9;
                bool slot = y is 6 or 7 && x is >= 4 and <= 11;
                px[y * 16 + x] = !body ? 0u : slot ? 0xFF505050 : stripe ? 0xFFC0C0C8 : 0xFF181818;
            }
        return px;
    }

    /// <summary>A wide handheld: dark case, a light screen in the middle.</summary>
    public static uint[] Lynx()
    {
        var px = new uint[256];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                bool body = y is >= 4 and <= 11 && x is >= 0 and <= 15 && !((x is 0 or 15) && y is 4 or 11);
                bool screen = y is >= 5 and <= 9 && x is >= 5 and <= 10;
                bool pad = (y == 7 && x is >= 1 and <= 3) || (x == 2 && y is >= 6 and <= 8);
                bool btn = (x == 13 && y == 6) || (x == 12 && y == 8);
                px[y * 16 + x] = !body ? 0u : screen ? 0xFF7FA0B0 : pad || btn ? 0xFF808080 : 0xFF26282C;
            }
        return px;
    }

    /// <summary>A large black console with a silver band and a slot on top.</summary>
    public static uint[] Console5200()
    {
        var px = new uint[256];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                bool body = y is >= 4 and <= 12 && x is >= 0 and <= 15;
                bool band = y is 10 or 11;
                bool slot = y is 5 or 6 && x is >= 4 and <= 11;
                px[y * 16 + x] = !body ? 0u : slot ? 0xFF505050 : band ? 0xFFB8B8C0 : 0xFF141414;
            }
        return px;
    }

    /// <summary>A low black console with a raised cartridge slot at the back and a red light.</summary>
    public static uint[] ConsoleJaguar()
    {
        var px = new uint[256];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                bool body = y is >= 7 and <= 12 && x is >= 1 and <= 14;
                bool hump = y is >= 4 and <= 6 && x is >= 4 and <= 11;
                bool light = y == 10 && x is 3;
                px[y * 16 + x] = light ? 0xFFD02020 : hump ? 0xFF303030 : body ? 0xFF141414 : 0u;
            }
        return px;
    }
}
