using System.Runtime.InteropServices;
using NesCore;
using NesCore.HdPacks;
using NesCore.Systems;

namespace PceCore;

/// <summary>
/// HD packs (<see cref="HdTileCapture"/>) on the PC Engine, the CD-ROM² and the SuperGrafx: each VDC notes per dot the tile it
/// drew (<see cref="Vdc.HdSrc"/>), and per line the pixel's winner is recorded (on the SuperGrafx the VDC the HuC6202 shows). A
/// tile's key is its 32 bytes (<see cref="Vdc.HdTileData"/>: a background character, or a quarter of a 16x16 sprite cell in the
/// same layout); its palette is the 16 VCE colour words of the tile's palette (background palettes 0-15, sprite palettes
/// 256-511; 2 bytes each, low byte first). The capture is the frame at its dot clock's width (256, 342 or 512); a frame whose
/// lines change dot clock, and lines with layer switches on, are not composed / recorded.
/// </summary>
public sealed partial class Pce : IHdTileCore
{
    [NonState] HdTileCapture? _hdTiles;
    [NonState] readonly int[] _hdSrc1 = new int[512], _hdSrc2 = new int[512];
    [NonState] readonly byte[] _hdData = new byte[32];
    const int HdVdc2 = 1 << 25;

    /// <inheritdoc/>
    public HdTileCapture? HdTiles
    {
        get => _hdTiles;
        set
        {
            _hdTiles = value;
            Vdc1.HdSrc = value != null ? _hdSrc1 : null;
            Vdc2.HdSrc = value != null ? _hdSrc2 : null;
        }
    }

    /// <inheritdoc/>
    public string HdPackSystem => "pce";

    /// <summary>Shown row <paramref name="row"/> was drawn <paramref name="width"/> dots wide: records each dot's winning tile. On the
    /// SuperGrafx the HuC6202's window values are passed as <see cref="RenderLine"/> used them.</summary>
    void HdLine(int row, int width, int origin, int w1, int w2, int vpc0, int vpc1)
    {
        var hd = _hdTiles!;
        if (row == 0) hd.BeginFrame(width, Height);
        hd.NextLine();
        if (width != hd.W) hd.Spoil();
        if (_viewVpc != 0 || Vdc1.ViewEdit || (SuperGrafx && Vdc2.ViewEdit) || (uint)row >= (uint)hd.H) return;
        for (int i = 0; i < width; i++)
        {
            int src;
            if (!SuperGrafx) src = _hdSrc1[i];
            else
            {
                int x = origin + i;
                bool in1 = w1 >= 0x40 && x < w1, in2 = w2 >= 0x40 && x < w2;
                int setting = in1 ? (in2 ? vpc0 & 0xF : vpc1 & 0xF) : (in2 ? vpc0 >> 4 : vpc1 >> 4);
                int pick = PickVpc(_codes1[i], _codes2[i], setting);
                src = pick == 1 ? _hdSrc1[i] : pick == 2 && _hdSrc2[i] >= 0 ? _hdSrc2[i] | HdVdc2 : -1;
            }
            if (src < 0) continue;
            int t = hd.Find(src);
            var vdc = (src & HdVdc2) != 0 ? Vdc2 : Vdc1;
            if (t < 0)
            {
                vdc.HdTileData(src & ~HdVdc2, _hdData);
                int pal = ((src & Vdc.HdSprite) != 0 ? 256 : 0) + (src >> 12 & 0xF) * 16;
                t = hd.Add(src, _hdData, MemoryMarshal.AsBytes(Vce.Palette.AsSpan(pal, 16)));
            }
            hd.Set(i, row, t, vdc.HdOfs[i]);
        }
    }
}
