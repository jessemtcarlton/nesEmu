namespace NesCore.Systems;

/// <summary>
/// How a core's picture is mixed for viewing (<see cref="ILayerControl"/>): the layers hidden, one layer forced in front of the
/// others and the priority options on. The default (nothing hidden, nothing forced, no option) is the real console's picture.
/// A display choice, never emulated state: it is not in save states, and sprite 0 hit, collision, overflow and every other flag
/// still follow the hardware. Bits and indexes are those of the core's <see cref="ILayerControl.LayerSwitches"/> and
/// <see cref="ILayerControl.PriorityOptions"/>.
/// </summary>
public readonly record struct LayerView
{
    readonly int _top;

    /// <summary>Bit i set: layer i of <see cref="ILayerControl.LayerSwitches"/> is hidden.</summary>
    public uint Hidden { get; init; }

    /// <summary>Bit i set: option i of <see cref="ILayerControl.PriorityOptions"/> is on.</summary>
    public uint Options { get; init; }

    /// <summary>The layer drawn in front of every other wherever it has a pixel (an index into
    /// <see cref="ILayerControl.LayerSwitches"/>), or -1 for none (the hardware's order).</summary>
    public int OnTop
    {
        get => _top - 1;
        init => _top = value < 0 ? 0 : value + 1;
    }

    /// <summary>The real console's picture.</summary>
    public static LayerView Default => default;

    /// <summary>Nothing is changed from the real console's picture.</summary>
    public bool IsDefault => Hidden == 0 && Options == 0 && _top == 0;

    /// <summary>Layer <paramref name="layer"/> is hidden.</summary>
    public bool Hides(int layer) => (uint)layer < 32 && (Hidden >> layer & 1) != 0;

    /// <summary>Option <paramref name="option"/> is on.</summary>
    public bool Has(int option) => (uint)option < 32 && (Options >> option & 1) != 0;

    /// <summary>This view with layer <paramref name="layer"/> shown or hidden.</summary>
    public LayerView WithLayer(int layer, bool shown) =>
        (uint)layer >= 32 ? this : this with { Hidden = shown ? Hidden & ~(1u << layer) : Hidden | 1u << layer };

    /// <summary>This view with option <paramref name="option"/> on or off.</summary>
    public LayerView WithOption(int option, bool on) =>
        (uint)option >= 32 ? this : this with { Options = on ? Options | 1u << option : Options & ~(1u << option) };

    /// <summary>This view kept to what a core with <paramref name="layers"/> layers, <paramref name="options"/> options and the
    /// on-top layers <paramref name="topMask"/> has (a view from another system or from Lua may name more).</summary>
    public LayerView Within(int layers, int options, uint topMask)
    {
        uint lm = layers >= 32 ? uint.MaxValue : (1u << layers) - 1, om = options >= 32 ? uint.MaxValue : (1u << options) - 1;
        int top = OnTop >= 0 && OnTop < 32 && (topMask >> OnTop & 1) != 0 ? OnTop : -1;
        return new LayerView { Hidden = Hidden & lm, Options = Options & om, OnTop = top };
    }
}
