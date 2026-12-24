namespace NesCore.Inspect;

/// <summary>
/// A console's background layers (tile maps that scroll, and windows): each layer as a whole-map image with where the console shows
/// it. Optional and side-effect free, as <see cref="ISpriteInspector"/>.
/// </summary>
public interface ILayerInspector
{
    /// <summary>Layers the console has now (the Game Boy: background and window).</summary>
    int LayerCount { get; }

    /// <summary>Describes layer <paramref name="layer"/> (0 .. LayerCount - 1) as the console has it set up now.</summary>
    void GetLayer(int layer, out LayerInfo info);

    /// <summary>Renders the whole map of layer <paramref name="layer"/> into <paramref name="dest"/>: MapWidth x MapHeight pixels,
    /// row-major, 0xAARRGGBB, colours as the console would show them (a transparent colour in the map is drawn as its palette's
    /// colour 0). <paramref name="dest"/> must hold MapWidth x MapHeight pixels.</summary>
    void RenderLayer(int layer, Span<uint> dest);

    /// <summary>A line for the viewer's hover: what the map cell at (<paramref name="x"/>, <paramref name="y"/>) of layer
    /// <paramref name="layer"/> holds (tile, attribute, address). Reads only; called from the UI thread under the emulator lock.</summary>
    string DescribeMapPosition(int layer, int x, int y);
}
