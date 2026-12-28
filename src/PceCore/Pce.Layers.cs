using NesCore;
using NesCore.Systems;

namespace PceCore;

// The layer report (ILayerStats): per line, what each VDC's background and sprites drew before the VDC chose between them
// (Vdc.LayerCodes), what reached the screen through the VDC and, on the SuperGrafx, through the HuC6202, and the VPC settings
// in use. On the SuperGrafx a VDC 1 sprite pixel that the VPC covers with VDC 2's picture counts as a hole: VDC 1 is the front
// chip, and that is how the documented order of the priority settings showed 1941 Counter Attack.
public sealed partial class Pce : ILayerStats
{
    static readonly string[] LayerNameList = ["VDC1 BG", "VDC1 sprites", "VDC1 sprites (behind BG)", "VDC2 BG", "VDC2 sprites", "VDC2 sprites (behind BG)"];
    [NonState] LayerStats? _layers;
    [NonState] readonly byte[] _layer1 = new byte[512], _layer2 = new byte[512];

    /// <summary>Test switch: mix the SuperGrafx's priority settings 01b and 10b as sgxtech.txt describes them (the order games
    /// show to be swapped, docs/site/errata.md). For the regression test that proves the layer check finds the old bug.</summary>
    [NonState] public bool DocumentedVpcOrder;

    public IReadOnlyList<string> LayerNames => LayerNameList;

    public LayerStats? Layers
    {
        get => _layers;
        set
        {
            _layers = value;
            Vdc1.LayerCodes = value != null ? _layer1 : null;
            Vdc2.LayerCodes = value != null ? _layer2 : null;
        }
    }

    /// <summary>A VPC setting byte with priority settings 01b and 10b exchanged in both nibbles.</summary>
    static int DocumentedOrder(int v)
    {
        static int Nibble(int n) => ((n >> 2) & 3) switch { 1 => (n & 3) | 8, 2 => (n & 3) | 4, _ => n };
        return Nibble(v & 0xF) | Nibble(v >> 4) << 4;
    }

    /// <summary>One VDC's pixel: the layer the VDC showed (0 BG, 1 sprite, 2 sprite behind BG, -1 none) by its code and what it drew.</summary>
    static int VdcLayer(int code, byte drawn)
    {
        if (code == Vdc.Overscan || (code & 0xF) == 0) return -1;
        if ((code & Vdc.SpriteBit) == 0) return 0;
        return (drawn & Vdc.LayerSpriteFront) != 0 ? 1 : 2;
    }

    static void CountVdc(byte[] drawn, int width, Span<int> d)
    {
        d.Clear();
        for (int i = 0; i < width; i++)
        {
            byte b = drawn[i];
            if ((b & Vdc.LayerBg) != 0) d[0]++;
            if ((b & Vdc.LayerSpriteFront) != 0) d[1]++;
            if ((b & Vdc.LayerSpriteBack) != 0) d[2]++;
        }
    }

    void PceLayerLine(int width)
    {
        var s = _layers!;
        s.Line(width);
        Span<int> drawn = stackalloc int[3];
        Span<int> shown = stackalloc int[3];
        CountVdc(_layer1, width, drawn);
        s.Front += drawn[1];
        shown.Clear();
        for (int i = 0; i < width; i++)
        {
            int l = VdcLayer(_codes1[i], _layer1[i]);
            if (l >= 0) shown[l]++;
        }
        AddVdc(s, Vdc1, 0, drawn, shown);
    }

    static void AddVdc(LayerStats s, Vdc vdc, int first, ReadOnlySpan<int> drawn, ReadOnlySpan<int> shown)
    {
        if (!vdc.InDisplay) return;
        if (vdc.BackgroundOn) s.Add(first, drawn[0], shown[0]);
        if (vdc.SpritesOn) { s.Add(first + 1, drawn[1], shown[1]); s.Add(first + 2, drawn[2], shown[2]); }
    }

    void SgxLayerLine(int width, int origin, int w1, int w2, int vpc0, int vpc1)
    {
        var s = _layers!;
        s.Line(width);
        Span<int> drawn1 = stackalloc int[3], drawn2 = stackalloc int[3], shown1 = stackalloc int[3], shown2 = stackalloc int[3];
        CountVdc(_layer1, width, drawn1);
        CountVdc(_layer2, width, drawn2);
        shown1.Clear(); shown2.Clear();
        int used = 0;
        for (int i = 0; i < width; i++)
        {
            int x = origin + i;
            bool in1 = w1 >= 0x40 && x < w1, in2 = w2 >= 0x40 && x < w2;
            int region = (in1 ? 1 : 0) | (in2 ? 2 : 0);
            used |= 1 << region;
            int setting = in1 ? (in2 ? vpc0 & 0xF : vpc1 & 0xF) : (in2 ? vpc0 >> 4 : vpc1 >> 4);
            int c1 = _codes1[i], c2 = _codes2[i];
            int pick = PickVpc(c1, c2, setting);
            int l1 = VdcLayer(c1, _layer1[i]);
            if (l1 == 1 && pick != 3) s.Front++;
            if (pick == 1 && l1 >= 0) shown1[l1]++;
            else if (pick == 2)
            {
                int l2 = VdcLayer(c2, _layer2[i]);
                if (l2 >= 0) shown2[l2]++;
                if (l1 == 1) s.Holes++; // VDC 1's sprite covered by VDC 2's picture
            }
        }
        AddVdc(s, Vdc1, 0, drawn1, shown1);
        AddVdc(s, Vdc2, 3, drawn2, shown2);
        for (int r = 0; r < 4; r++)
        {
            if ((used & 1 << r) == 0) continue;
            int setting = (r & 1) != 0 ? ((r & 2) != 0 ? vpc0 & 0xF : vpc1 & 0xF) : ((r & 2) != 0 ? vpc0 >> 4 : vpc1 >> 4);
            if ((r & 1) != 0) s.Mode("VPC window 1");
            if ((r & 2) != 0) s.Mode("VPC window 2");
            switch ((setting >> 2) & 3)
            {
                case 1: s.Mode("VPC priority 01b"); break;
                case 2: s.Mode("VPC priority 10b"); break;
                case 3: s.Mode("VPC priority 11b"); break;
            }
            if ((setting & 1) == 0) s.Mode("VPC VDC 1 off");
            if ((setting & 2) == 0) s.Mode("VPC VDC 2 off");
        }
    }
}
