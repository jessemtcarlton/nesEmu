namespace BeamRacer.Sdk;

/// <summary>
/// A simple vector drawing of one controller, used by the controller setup screen (each button with its binding beside it) and
/// by the input display (pressed buttons lit). Design units: 1 unit is a game pixel at the medium input display size; a drawing
/// is typically 60-90 units wide. A button of the layout that has no place in the drawing is drawn as a labelled pill under it,
/// so a partial drawing still works. Draw your own design: no logos, no trademarks.
/// </summary>
public sealed record ControllerDrawing(float Width, float Height, IReadOnlyList<DrawingPart> Parts, IReadOnlyList<ButtonPlace> Buttons)
{
    /// <summary>Top-left of the player number ("P1"); NaN for none (a single-player handheld).</summary>
    public float LabelX { get; init; } = float.NaN;
    public float LabelY { get; init; } = float.NaN;
}
