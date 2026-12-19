namespace GbCore;

/// <summary>
/// The DMG's OAM corruption bug (Pan Docs "OAM Corruption Bug"): an access to 0xFE00-0xFEFF, or the CPU's 16-bit
/// increment/decrement unit putting such a value on the address bus, while the PPU scans OAM (mode 2) corrupts the row of 8
/// bytes the PPU reads in that M-cycle. CGB hardware does not have it (the callers check).
/// </summary>
public sealed partial class GbPpu
{
    /// <summary>The PPU is scanning OAM, so an OAM access now corrupts a row.</summary>
    public bool OamBugRowActive => LcdOn && _line < Height && _dot < 76 && !_firstLine;

    /// <summary>The OAM row (1-19) the scan reads in the current M-cycle: the scan is one row ahead of the dot count, so the
    /// first M-cycle of a line corrupts row 1 and the 19th the last row (blargg oam_bug 4-scanline_timing).</summary>
    int OamBugRow => (_dot >> 2) + 1;

    ushort Word(int row, int w) => (ushort)(Oam[row * 8 + w * 2] | Oam[row * 8 + w * 2 + 1] << 8);

    void SetWord(int row, int w, int v)
    {
        Oam[row * 8 + w * 2] = (byte)v;
        Oam[row * 8 + w * 2 + 1] = (byte)(v >> 8);
    }

    void CopyLastThree(int from, int to)
    {
        for (int i = 2; i < 8; i++) Oam[to * 8 + i] = Oam[from * 8 + i];
    }

    /// <summary>A glitched write: first word = ((a ^ c) &amp; (b ^ c)) ^ c, the other three copied from the row before.</summary>
    internal void OamBugWrite()
    {
        int row = OamBugRow;
        if (row == 0) return;
        int a = Word(row, 0), b = Word(row - 1, 0), c = Word(row - 1, 2);
        SetWord(row, 0, ((a ^ c) & (b ^ c)) ^ c);
        CopyLastThree(row - 1, row);
    }

    /// <summary>A glitched read: first word = b | (a &amp; c), the other three copied from the row before.</summary>
    internal void OamBugRead()
    {
        int row = OamBugRow;
        if (row == 0) return;
        int a = Word(row, 0), b = Word(row - 1, 0), c = Word(row - 1, 2);
        SetWord(row, 0, b | (a & c));
        CopyLastThree(row - 1, row);
    }

    /// <summary>A read in the same M-cycle as an increment or decrement of the address register.</summary>
    internal void OamBugReadIncDec()
    {
        int row = OamBugRow;
        if (row >= 4 && row < 19)
        {
            int a = Word(row - 2, 0), b = Word(row - 1, 0), c = Word(row, 0), d = Word(row - 1, 2);
            SetWord(row - 1, 0, (b & (a | c | d)) | (a & c & d));
            for (int i = 0; i < 8; i++)
            {
                byte v = Oam[(row - 1) * 8 + i];
                Oam[row * 8 + i] = v;
                Oam[(row - 2) * 8 + i] = v;
            }
        }
        OamBugRead();
    }
}
