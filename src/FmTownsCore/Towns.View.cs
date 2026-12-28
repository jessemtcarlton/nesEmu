using NesCore;
using NesCore.Systems;

namespace FmTownsCore;

// The layer switches (ILayerControl on FmTowns): either video layer left out of the picture (the sprites are drawn into layer 1),
// or one layer put in front of the other whatever the output controller's priority register says. Applied when the frame is
// composed from VRAM, which stays as the machine has it.
public sealed partial class Towns
{
    internal static readonly string[] ViewLayerList = ["layer 0", "layer 1 (and sprites)"];

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;

    internal LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, 0, 3); _viewEdit = !_view.IsDefault; }
    }
}
