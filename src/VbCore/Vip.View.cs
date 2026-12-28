using NesCore;
using NesCore.Systems;

namespace VbCore;

// The layer switches (ILayerControl on Vb): the normal, H-bias and affine worlds and the object worlds left out of the picture,
// the object worlds drawn last (in front), and the worlds drawn in the reverse of the VIP's fixed order (0 up to 31). The VIP
// draws into frame buffers the game can read, so the frame buffers keep the console's picture: with a view on, each group of
// rows is drawn a second time with the view into a copy (not state), and the display shows the copy.
public sealed partial class Vip
{
    internal static readonly string[] ViewLayerList = ["normal worlds", "H-bias worlds", "affine worlds", "object worlds"];
    internal static readonly string[] ViewOptionList = ["reverse world order (0 in front)"];

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;
    /// <summary>The frame buffers as the view draws them (both eyes, both buffers, at their VRAM offsets).</summary>
    [NonState] readonly byte[] _viewFb = new byte[0x20000];

    internal LayerView View
    {
        get => _view;
        set
        {
            var v = value.Within(ViewLayerList.Length, ViewOptionList.Length, 8);
            if (!_viewEdit && !v.IsDefault) Array.Copy(Vram, _viewFb, _viewFb.Length); // until the view has drawn a frame
            _view = v;
            _viewEdit = !v.IsDefault;
        }
    }

    /// <summary>Group <paramref name="y0"/> of eye <paramref name="eye"/> drawn again with the view into <see cref="_viewFb"/>.</summary>
    void ViewGroup(int eye, int y0, int fb)
    {
        var v = _view;
        Span<int> worlds = stackalloc int[32], groups = stackalloc int[32];
        int n = 0, objGroup = 3;
        for (int w = 31; w >= 0; w--)
        {
            int h0 = R16(0x3D800 + w * 32);
            if ((h0 & 0x40) != 0) break;
            if ((h0 & 0xC000) == 0) continue;
            int bgm = (h0 >> 12) & 3;
            groups[n] = bgm == 3 ? objGroup : -1;
            if (bgm == 3) objGroup = (objGroup - 1) & 3; // the object groups go to the object worlds in the VIP's order
            worlds[n++] = w;
        }
        var owner = _owner;
        _owner = null; // the layer report counts the console's picture only
        Array.Fill(_strip, (byte)_bkcolLatched);
        bool reverse = v.Has(0), objTop = v.OnTop == 3;
        for (int pass = 0; pass < (objTop ? 2 : 1); pass++)
            for (int k = 0; k < n; k++)
            {
                int i = reverse ? n - 1 - k : k;
                int w = worlds[i], attr = 0x3D800 + w * 32, h0 = R16(attr), bgm = (h0 >> 12) & 3;
                if (v.Hides(bgm) || (objTop && (bgm == 3) != (pass == 1))) continue;
                if (bgm == 3) DrawObjects(eye, y0, groups[i]);
                else if ((h0 & (eye == 0 ? 0x8000 : 0x4000)) != 0) DrawWorld(eye, y0, attr, h0, bgm);
            }
        _owner = owner;
        Pack(_viewFb, fb);
    }
}
