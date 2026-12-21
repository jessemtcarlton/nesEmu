namespace NesCore.Systems;

/// <summary>Which eye a frame's picture was made for (<see cref="IStereoCore"/>).</summary>
public enum StereoEye
{
    /// <summary>An ordinary frame: the game is not showing two eyes.</summary>
    None = 0,
    /// <summary>A frame for the left eye (shutter glasses: the left lens is open).</summary>
    Left = 1,
    /// <summary>A frame for the right eye.</summary>
    Right = 2,
    /// <summary>A frame with a picture for each eye (the Virtual Boy's two displays).</summary>
    Both = 3,
}
