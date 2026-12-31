namespace NesCore.Systems;

/// <summary>
/// A core that can draw an extra picture at a multiple of its own resolution (<see cref="Enhancements.HiResAffine"/>: the Super
/// NES's Mode 7, the GBA's rotated and scaled layers; the PlayStation's internal resolution). The console's own picture (<see cref="IConsoleCore.FrameBuffer"/>) and
/// its state are never changed by it; the hosts show this picture in its place when there is one.
/// </summary>
public interface IHiResPictureCore
{
    /// <summary>The last completed frame at <see cref="HiResScale"/> times the console's resolution (rows of
    /// <see cref="HiResWidth"/>, 0xAARRGGBB), or null when that frame has none (the switch is off, or the frame could not be
    /// drawn so: a Super NES hi-res or interlaced frame, an HD pack attached). Read on the emulation thread or under its lock,
    /// between frames.</summary>
    uint[]? HiResFrame { get; }

    /// <summary>Width of <see cref="HiResFrame"/>: <see cref="IConsoleCore.FrameWidth"/> times <see cref="HiResScale"/>.</summary>
    int HiResWidth { get; }

    /// <summary>Height of <see cref="HiResFrame"/>: <see cref="IConsoleCore.FrameHeight"/> times <see cref="HiResScale"/>.</summary>
    int HiResHeight { get; }

    /// <summary>2, 3 or 4 (the PlayStation: 2 to 8).</summary>
    int HiResScale { get; }
}
