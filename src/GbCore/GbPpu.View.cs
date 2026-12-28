using NesCore;
using NesCore.Systems;

namespace GbCore;

// The layer switches (ILayerControl on GameBoy): the background, the window or the objects left out of the picture, one of them
// drawn in front, or the priority bits ignored (the objects' behind-background bit, the Color's background tile priority).
// Applied where a pixel reaches the LCD (Mix): the FIFOs, the object scan, mode 3's length and STAT stay as the console has them.
public sealed partial class GbPpu
{
    internal static readonly string[] ViewLayerList = ["BG", "window", "OBJ"];
    internal static readonly string[] ViewOptionList = ["ignore OBJ behind-BG bit", "ignore Color BG tile priority"];

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;

    internal LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, ViewOptionList.Length, 7); _viewEdit = !_view.IsDefault; }
    }

    /// <summary><see cref="Mix"/> of the pixel as the view has it: a hidden layer gives colour 0 (what the console shows where a
    /// layer has no pixel), a layer on top wins where it has one.</summary>
    uint ViewMix(byte bg, byte ob, int x)
    {
        var v = _view;
        int bgLayer = x >= _layerWinX ? 1 : 0;
        if (v.Hides(bgLayer)) bg = 0;
        if (v.Hides(2)) ob = 0;
        if (v.Has(0)) ob = (byte)(ob & 0x7F);
        if (v.Has(1)) bg = (byte)(bg & 0x7F);
        if (v.OnTop == 2) { ob = (byte)(ob & 0x7F); bg = (byte)(bg & 0x7F); }
        else if (v.OnTop == bgLayer && (bg & 3) != 0) ob = 0;
        return Mix(bg, ob);
    }
}
