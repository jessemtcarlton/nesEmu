namespace NesCore.Media;

/// <summary>A core with removable media: its <see cref="MediaBay"/> (slots, the game's images, what is inserted). The apps build
/// the Media menu from it, queue changes as input (<see cref="MediaQueue"/>) and keep the images' write overlays
/// (<see cref="MediaOverlay"/>).</summary>
public interface IMediaCore
{
    /// <summary>The bay, or null while the loaded game has no media (a cartridge).</summary>
    MediaBay? Media { get; }
}
