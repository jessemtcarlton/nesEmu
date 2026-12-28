using NesCore.Systems;
using SmsCore;

namespace MsxCore;

// The layer report of the video chip: the MSX1's TMS9918A (the Sega core's SmsVdp, which logs its modes) or the MSX2's V9938
// (V9938.Layers.cs).
public sealed partial class Msx : ILayerStats
{
    public IReadOnlyList<string> LayerNames => Vdp is V9938 ? V9938.LayerNameList : SmsVdp.LayerNameList;

    public LayerStats? Layers
    {
        get => Vdp switch { V9938 v => v.Layers, TmsVdp t => t.Chip.Layers, _ => null };
        set
        {
            if (Vdp is V9938 v) v.Layers = value;
            else if (Vdp is TmsVdp t) t.Chip.Layers = value;
        }
    }
}
