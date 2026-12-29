using NesCore;

namespace PceCore;

/// <summary>
/// HD packs: while <see cref="HdSrc"/> is set, <see cref="RenderLine"/> notes per dot the tile it drew there (the console's
/// <see cref="Pce"/> records the winner). A background character is one tile; a 16x16 sprite cell is four 8x8 tiles (its
/// quarters). Characters and sprites drawn in the two-plane dot width modes (MWR CG modes) are left out.
/// </summary>
public sealed partial class Vdc
{
    /// <summary>Per dot of the line: the tile source drawn (<see cref="HdSprite"/> | sprite cell &lt;&lt; 2 | quarter, or the character
    /// number; | palette &lt;&lt; 12), -1 none; null = off.</summary>
    [NonState] public int[]? HdSrc;
    /// <summary>Per dot: column (bits 0-2) and row (bits 3-5) in the 8x8 tile, horizontal flip (bit 6), vertical flip (bit 7).</summary>
    [NonState] public readonly byte[] HdOfs = new byte[512];
    /// <summary>The bit of <see cref="HdSrc"/> that marks a sprite quarter.</summary>
    public const int HdSprite = 1 << 24;

    // per sprite unit of the line, for HdSrc: its cell, row in the cell and flips
    [NonState] readonly int[] _sprCell = new int[MaxUnits];
    [NonState] readonly byte[] _sprRow = new byte[MaxUnits];
    [NonState] readonly bool[] _sprHFlip = new bool[MaxUnits], _sprVFlip = new bool[MaxUnits];
    /// <summary>The line's sprites are in a two-plane mode (no tiles recorded).</summary>
    [NonState] bool _sprCg;

    /// <summary>Dot <paramref name="i"/> shows sprite unit <paramref name="unit"/> at <paramref name="dx"/> (0-15) from its left.</summary>
    void HdSpritePixel(int i, int unit, int dx)
    {
        bool hf = _sprHFlip[unit];
        int c = hf ? 15 - dx : dx, r = _sprRow[unit];
        HdSrc![i] = HdSprite | (_sprCell[unit] & 0x3FF) << 2 | (r >> 3) << 1 | c >> 3 | (_sprAttr[unit] & 0xF) << 12;
        HdOfs[i] = (byte)((c & 7) | (r & 7) << 3 | (hf ? 0x40 : 0) | (_sprVFlip[unit] ? 0x80 : 0));
    }

    /// <summary>The 32 bytes of the tile <paramref name="src"/> names (an <see cref="HdSrc"/> value), laid out as a background
    /// character holds them in VRAM, low byte of each word first: rows of planes 0 and 1, then rows of planes 2 and 3 (a byte a
    /// plane and row, bit 7 the left pixel).</summary>
    public void HdTileData(int src, Span<byte> data)
    {
        if ((src & HdSprite) == 0)
        {
            int addr = (src & 0xFFF) << 4;
            for (int r = 0; r < 16; r++)
            {
                ushort w = ReadVram(addr + r);
                data[r * 2] = (byte)w; data[r * 2 + 1] = (byte)(w >> 8);
            }
            return;
        }
        int cell = src >> 2 & 0x3FF, half = src & 1, rows = (src >> 1 & 1) * 8;
        for (int p = 0; p < 4; p++)
            for (int r = 0; r < 8; r++)
            {
                ushort w = ReadVram((cell << 6) + p * 16 + rows + r);
                data[(p >> 1) * 16 + r * 2 + (p & 1)] = (byte)(half == 0 ? w >> 8 : w);
            }
    }
}
