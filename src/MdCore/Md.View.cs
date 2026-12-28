using NesCore;
using NesCore.Systems;

namespace MdCore;

// The layer switches of the VDP (MdVdp.View.cs) and, on a 32X, of the 32X's picture over it: hidden, in front of the Mega
// Drive's picture or behind it, whatever its PRI bit says.
public sealed partial class Md : ILayerControl
{
    static readonly string[] MarsLayerList = [.. MdVdp.ViewLayerList, "32X"];
    static readonly string[] MarsOptionList = [.. MdVdp.ViewOptionList, "32X behind the Mega Drive"];
    const int MarsLayer = 7, MarsOption = 2;

    [NonState] LayerView _view;

    public IReadOnlyList<string> LayerSwitches => Mars != null ? MarsLayerList : MdVdp.ViewLayerList;
    public uint OnTopLayers => Mars != null ? MdVdp.ViewTopMask | 1u << MarsLayer : MdVdp.ViewTopMask;
    public IReadOnlyList<string> PriorityOptions => Mars != null ? MarsOptionList : MdVdp.ViewOptionList;

    public LayerView LayerView
    {
        get => _view;
        set
        {
            _view = value.Within(LayerSwitches.Count, PriorityOptions.Count, OnTopLayers);
            Vdp.View = _view.OnTop == MarsLayer ? _view with { OnTop = -1 } : _view;
            if (Mars != null)
                Mars.ViewOrder = _view.Hides(MarsLayer) ? 1 : _view.OnTop == MarsLayer ? 2 : _view.Has(MarsOption) ? 3 : 0;
        }
    }
}
