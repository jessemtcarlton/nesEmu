using NesCore;

namespace NesEmu;

// The Datach barcode reader (NesCore.DatachBarcode): the swipe the Barcode dialogs and the hotkey ask for, and the recent numbers
// kept in settings.json.
public sealed partial class EmulatorHost
{
    /// <summary>The running game is a Datach game (it has a barcode reader).</summary>
    public bool HasBarcodeReader { get { lock (EmuLock) return NesActive && Nes.Barcode != null; } }

    /// <summary>Swipes a barcode number (13 or 8 digits; 12 or 7 get their check digit); the message for the user. A swipe that
    /// starts goes first in <see cref="Settings.RecentBarcodes"/> (the caller saves the settings).</summary>
    public string SwipeBarcode(string? text, Settings settings, out bool ok)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string msg, code = "";
        ok = false;
        lock (EmuLock)
            msg = NesActive ? DatachSwipe.Swipe(Nes, text, Netplay != null, out ok, out code) : "This game has no barcode reader (only Datach games do).";
        if (ok) settings.RecentBarcodes = DatachSwipe.AddRecent(settings.RecentBarcodes, code);
        return msg;
    }
}
