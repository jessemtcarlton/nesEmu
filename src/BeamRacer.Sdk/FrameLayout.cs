namespace BeamRacer.Sdk;

/// <summary>Where a frame puts the screen in a view (<see cref="IFramePainter.Layout"/>): <paramref name="Screen"/> is the
/// opening the picture is fitted into (the app keeps the picture's aspect and integer scaling inside it), <paramref name="Body"/>
/// the case around it (for the pointer and the app's own checks). An empty screen means "no frame at this size".</summary>
public readonly record struct FrameLayout(PixelRect Screen, PixelRect Body)
{
    public bool IsEmpty => Screen.IsEmpty;
}
