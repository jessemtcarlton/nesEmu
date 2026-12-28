using NesCore.Systems;
using SmsCore;

namespace MsxCore;

// The layer switches of the video chip: the MSX1's TMS9918A (SmsVdp.View.cs, without mode 4's tile priority) or the MSX2's
// V9938 (V9938.View.cs).
public sealed partial class Msx : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => Vdp is V9938 ? V9938.ViewLayerList : SmsVdp.ViewLayerList;
    public uint OnTopLayers => 3;
    public IReadOnlyList<string> PriorityOptions => Array.Empty<string>();

    public LayerView LayerView
    {
        get => Vdp switch { V9938 v => v.View, TmsVdp t => t.Chip.View, _ => default };
        set
        {
            if (Vdp is V9938 v) v.View = value with { Options = 0 };
            else if (Vdp is TmsVdp t) t.Chip.View = value with { Options = 0 };
        }
    }
}
