using NesCore;

namespace PceCore;

// The picture: each shown line is drawn at its own dot clock into a staging row (256 dots at 5.37 MHz, 342 at 7.16 MHz, 512 at
// 10.74 MHz: the same stretch of the television's line), mixed through the SuperGrafx's VPC, coloured by the VCE, and at the end
// of the frame the rows are put together at the widest width any of them used.
public sealed partial class Pce
{
    /// <summary>The picture: 0xAARRGGBB rows of <see cref="FrameWidth"/>, <see cref="Height"/> rows.</summary>
    [field: NonState] public uint[] FrameBuffer { get; private set; }
    /// <summary>Width of the last frame: 256, 342 or 512.</summary>
    [field: NonState] public int FrameWidth { get; private set; } = 256;
    /// <summary>Height of the picture.</summary>
    public static int FrameHeight => Height;

    [NonState] readonly uint[] _rows = new uint[512 * Height];
    [NonState] readonly int[] _rowWidth = new int[Height];
    [NonState] readonly ushort[] _codes1 = new ushort[512], _codes2 = new ushort[512];

    /// <summary>The window of dots shown on a line for each dot clock: from the sync, where the standard 256 / 336 / 512 modes begin.</summary>
    static (int Start, int Width) Window(int clocksPerDot) => clocksPerDot switch
    {
        4 => (48, 256),
        3 => (64, 342),
        _ => (120, 512),
    };

    void RenderLine(int line)
    {
        int row = line - FirstLine;
        bool shown = (uint)row < Height;
        var (start, width) = Window(Vce.ClocksPerDot);
        // the VDCs render every line (their counters and flags run regardless); only shown rows are coloured
        Vdc1.RenderLine(_codes1, start, width);
        if (SuperGrafx) Vdc2.RenderLine(_codes2, start, width);
        if (!shown) return;
        var colours = Vce.Colours;
        var dest = _rows.AsSpan(row * 512, width);
        _rowWidth[row] = width;
        if (!SuperGrafx)
        {
            for (int i = 0; i < width; i++)
            {
                int c = _codes1[i];
                dest[i] = colours[c == Vdc.Overscan ? 0x100 : (c & 0xF) == 0 ? 0 : c & 0x1FF];
            }
            if (Layers != null) PceLayerLine(width);
            if (_hdTiles != null) HdLine(row, width, 0, 0, 0, 0, 0); // Pce.Hd.cs
            return;
        }
        int origin = start - Vdc1.DisplayStartDot + 0x40; // the windows count from the screen's left edge; the display starts at 40h
        int w1 = _vpc[2] | (_vpc[3] & 3) << 8, w2 = _vpc[4] | (_vpc[5] & 3) << 8;
        int vpc0 = _vpc[0], vpc1 = _vpc[1];
        if (DocumentedVpcOrder) { vpc0 = DocumentedOrder(vpc0); vpc1 = DocumentedOrder(vpc1); }
        int vpcView = _viewVpc; // the layer switches' VDC in front (Pce.View.cs), 0 for the HuC6202's choice
        for (int i = 0; i < width; i++)
        {
            int x = origin + i;
            bool in1 = w1 >= 0x40 && x < w1, in2 = w2 >= 0x40 && x < w2;
            int setting = in1 ? (in2 ? vpc0 & 0xF : vpc1 & 0xF) : (in2 ? vpc0 >> 4 : vpc1 >> 4);
            dest[i] = colours[vpcView == 0 ? MixVpc(_codes1[i], _codes2[i], setting) : ViewMixVpc(_codes1[i], _codes2[i], setting, vpcView)];
        }
        if (Layers != null) SgxLayerLine(width, origin, w1, w2, vpc0, vpc1);
        if (_hdTiles != null) HdLine(row, width, origin, w1, w2, vpc0, vpc1); // Pce.Hd.cs
    }

    /// <summary>The HuC6202's choice between the two VDCs' pixels for one window setting (bit 0 / 1: VDC 1 / 2 shown; bits 2-3
    /// the priority mode), as a colour index (sgxtech.txt).</summary>
    static int MixVpc(int c1, int c2, int setting)
    {
        int pick = PickVpc(c1, c2, setting);
        return pick == 1 ? c1 & 0x1FF : pick == 2 ? c2 & 0x1FF : pick == 3 ? 0x100 : 0;
    }

    /// <summary>Which VDC's pixel the HuC6202 shows: 1 or 2, 0 for the background colour, 3 for the border.</summary>
    static int PickVpc(int c1, int c2, int setting)
    {
        bool border = c1 == Vdc.Overscan && c2 == Vdc.Overscan;
        if (border) return 3;
        bool o1 = (setting & 1) != 0 && c1 != Vdc.Overscan && (c1 & 0xF) != 0;
        bool o2 = (setting & 2) != 0 && c2 != Vdc.Overscan && (c2 & 0xF) != 0;
        bool s1 = (c1 & Vdc.SpriteBit) != 0, s2 = (c2 & Vdc.SpriteBit) != 0;
        int mode = (setting >> 2) & 3;
        int pick;
        // sgxtech.txt lists 01b as "VDC 1's sprites behind VDC 2's background" and 10b as "VDC 2's sprites over VDC 1's
        // background", but games show the two are the other way round: 1941 Counter Attack runs in 01b throughout with its
        // player plane, score and status bar as VDC 1 sprites over VDC 2's sea, and its enemies (VDC 2 sprites) over VDC 1's clouds
        if (mode == 1)
            pick = o1 && s1 ? 1 : o2 && s2 ? 2 : o1 ? 1 : o2 ? 2 : 0; // VDC 2's sprites over VDC 1's background
        else if (mode == 2)
            pick = o1 && !s1 ? 1 : o2 ? 2 : o1 ? 1 : 0; // VDC 1's sprites behind VDC 2's background
        else
            pick = o1 ? 1 : o2 ? 2 : 0;
        return pick;
    }

    /// <summary>Puts the frame's rows together at the widest width used (a narrower row is stretched to it).</summary>
    void ComposeFrame()
    {
        int w = 0;
        for (int r = 0; r < Height; r++) if (_rowWidth[r] > w) w = _rowWidth[r];
        if (w == 0) w = 256;
        FrameWidth = w;
        var fb = FrameBuffer;
        for (int r = 0; r < Height; r++)
        {
            int rw = _rowWidth[r];
            var src = _rows.AsSpan(r * 512, Math.Max(rw, 1));
            var dst = fb.AsSpan(r * w, w);
            if (rw == w) src.CopyTo(dst);
            else if (rw == 0) dst.Clear();
            else for (int x = 0; x < w; x++) dst[x] = src[x * rw / w];
        }
    }
}
