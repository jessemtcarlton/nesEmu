namespace NesCore;

/// <summary>
/// One button of a <see cref="BindingDiagram"/>: its label box beside the controller drawing (<see cref="X"/>, <see cref="Y"/>,
/// <see cref="W"/> x <see cref="H"/>, on the <see cref="Right"/> or left side), the point inside the button, near its edge facing the
/// box, where its leader line ends
/// (<see cref="AnchorX"/>, <see cref="AnchorY"/>) and the button as drawn (<see cref="ButtonX"/>..; <see cref="Round"/>: a face button,
/// the circle inside that square), all in pixels of the diagram.
/// <see cref="Button"/> is the button's index in the list the diagram was built from.
/// </summary>
public sealed record BindingCallout(int Button, string Name, bool Right, float X, float Y, float W, float H,
    float AnchorX, float AnchorY, float ButtonX, float ButtonY, float ButtonW, float ButtonH, bool Round)
{
    /// <summary>Where the leader line leaves the label box (its edge facing the drawing).</summary>
    public float LeaderX => Right ? X : X + W;
    /// <summary>See <see cref="LeaderX"/>.</summary>
    public float LeaderY => Y + H / 2;

    /// <summary>The label box contains the point.</summary>
    public bool BoxContains(float x, float y) => x >= X && x < X + W && y >= Y && y < Y + H;
    /// <summary>The drawn button contains the point.</summary>
    public bool ButtonContains(float x, float y)
    {
        if (!Round) return x >= ButtonX && x < ButtonX + ButtonW && y >= ButtonY && y < ButtonY + ButtonH;
        float r = ButtonW / 2, dx = x - (ButtonX + r), dy = y - (ButtonY + r);
        return dx * dx + dy * dy <= r * r;
    }
}
