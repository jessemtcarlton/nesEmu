using NesCore;
using NesCore.Systems;

namespace CommodoreCore;

// The layer switch (ILayerControl on Vic20): the characters left out of the picture, every cell in the screen's background
// colour (the border stays). The chip has one layer, so there is no priority to change.
public sealed partial class Vic6560
{
    internal static readonly string[] ViewLayerList = ["characters"];

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;

    internal LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, 0, 0); _viewEdit = !_view.IsDefault; }
    }
}
