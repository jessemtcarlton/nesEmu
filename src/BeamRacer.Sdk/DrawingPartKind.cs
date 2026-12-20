namespace BeamRacer.Sdk;

/// <summary>Body parts of a <see cref="ControllerDrawing"/> (see <see cref="DrawingPart"/>).</summary>
public enum DrawingPartKind
{
    /// <summary>A rectangle with rounded corners at X, Y, W x H.</summary>
    Case,
    /// <summary>A capsule: a thick line with round ends from (X, Y) to (W, H), R thick.</summary>
    Capsule,
    /// <summary>A screen (a darker rectangle) at X, Y, W x H.</summary>
    Screen,
    /// <summary>The cross behind a d-pad's arms, centred on X, Y, arm W.</summary>
    Cross,
}
