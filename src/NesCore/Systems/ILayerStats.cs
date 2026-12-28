namespace NesCore.Systems;

/// <summary>
/// A core whose video chip mixes layers (backgrounds, sprites, windows, a second chip) and can report per frame what each layer
/// drew and what of it reached the screen (<see cref="LayerStats"/>). Off by default and free when off: the renderers test
/// <see cref="Layers"/> once a line (or once a pixel where the chip draws pixel by pixel) and do nothing else. The compatibility
/// sweep turns it on for sampled frames to find layers hidden behind others, sprite-shaped holes and layers that draw nothing
/// (`NesTest compat`, `NesTest layertest`). Same threading as <see cref="IConsoleCore"/>.
/// </summary>
public interface ILayerStats
{
    /// <summary>The names of the layers the core reports, in the index order of <see cref="LayerStats.Drawn"/>. A part of a layer
    /// that shares its switch is named after it with the part in brackets ("sprites (behind BG)" is part of "sprites"): the
    /// layer-missing check looks at the whole layer.</summary>
    IReadOnlyList<string> LayerNames { get; }

    /// <summary>The report the core adds to while it draws, or null (the default) for none. Set it to a
    /// <see cref="LayerStats"/> made with <see cref="LayerNames"/> before the frames to observe.</summary>
    LayerStats? Layers { get; set; }
}
