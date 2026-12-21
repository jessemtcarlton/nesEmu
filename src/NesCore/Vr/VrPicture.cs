namespace NesCore.Vr;

/// <summary>A copy of a published picture on the VR thread's side (<see cref="VrFeed.TakeLatest"/>).</summary>
public sealed class VrPicture
{
    /// <summary>The left eye's picture (both eyes' when not <see cref="Stereo"/>), 0xAARRGGBB, rows of <see cref="Width"/>.</summary>
    public uint[] Left { get; set; } = [];
    /// <summary>The right eye's picture when <see cref="Stereo"/>.</summary>
    public uint[] Right { get; set; } = [];
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>Shown width / height.</summary>
    public double Aspect { get; set; } = 4.0 / 3;
    /// <summary>Each eye has its own picture.</summary>
    public bool Stereo { get; set; }
    /// <summary>The feed's count when it was taken (0: nothing yet).</summary>
    public long Version { get; set; }
}
