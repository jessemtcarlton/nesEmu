namespace NesCore.Systems;

/// <summary>
/// A core whose picture may be shown wider than the console's own aspect (the PlayStation's widescreen enhancement draws its
/// 3D narrower so that a picture shown 4/3 as wide, 16:9 instead of 4:3, has the right proportions). The hosts multiply the
/// picture's width by <see cref="PictureWiden"/> (<see cref="Display.DisplayOptions.Widened"/>).
/// </summary>
public interface IWidePictureCore
{
    /// <summary>How many times as wide as the console's own the picture is shown: 1 normally, 4/3 for 16:9. Read on the UI or the
    /// emulation thread; it changes only when the setting does.</summary>
    double PictureWiden { get; }
}
