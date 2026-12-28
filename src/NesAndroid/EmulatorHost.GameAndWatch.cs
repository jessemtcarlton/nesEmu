using NesCore;
using NesCore.GameAndWatch;

namespace NesAndroid;

// The Game & Watch's artwork: the unit's pictures from the user's .mgw package (NesCore.GameAndWatch.GwArtwork), opened through
// the document provider by the name its built-in map gives: beside the game in its library folder, or in a library folder.
public sealed partial class EmulatorHost
{
    /// <summary>Opens an .mgw package by file name for the next game started (null: none found); set by the activity before a
    /// load (MainActivity.GameAndWatch.cs). Any thread.</summary>
    public volatile Func<string, (Stream Stream, string Where)?>? GwArtworkOpener;

    /// <summary>What the last Game &amp; Watch start did about artwork, for the activity.</summary>
    public string GwArtworkStatus { get; private set; } = "";
    /// <summary>The last Game &amp; Watch game started has an artwork map.</summary>
    public bool GwArtworkMapped { get; private set; }

    /// <summary>The artwork for a Game &amp; Watch program (null: the segment grid), found before the game starts (outside the
    /// emulation lock).</summary>
    GwArtwork? FindGwArtwork(byte[] image)
    {
        uint crc = Cartridge.Crc32Of(image);
        GwArtworkMapped = GwArtMap.For(crc, GwCore.GwInputLayout.Buttons).Any();
        var open = GwArtworkOpener;
        var art = GwArtwork.Find(crc, GwCore.GwInputLayout.Buttons, name => open?.Invoke(name), out string status);
        GwArtworkStatus = status;
        return art;
    }
}
