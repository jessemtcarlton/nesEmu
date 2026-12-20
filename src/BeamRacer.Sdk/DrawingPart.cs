namespace BeamRacer.Sdk;

/// <summary>One body part of a <see cref="ControllerDrawing"/>, in design units.</summary>
public readonly record struct DrawingPart(DrawingPartKind Kind, float X, float Y, float W, float H, float R = 0);
