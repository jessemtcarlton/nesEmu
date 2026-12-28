using NesCore;

namespace NesAndroid;

// The Datach barcode reader (NesCore.DatachBarcode): the swipe the menu's Barcode dialog asks for (shared rules: NesCore.DatachSwipe).
public sealed unsafe partial class EmulatorHost
{
    /// <summary>The running game is a Datach game (it has a barcode reader).</summary>
    public bool HasBarcodeReader { get { lock (EmuLock) return NesActive && Nes.Barcode != null; } }

    /// <summary>Swipes a barcode number (13 or 8 digits; 12 or 7 get their check digit); the message for the user and, when the
    /// swipe started, the number made whole in <paramref name="code"/>.</summary>
    public string SwipeBarcode(string? text, out bool ok, out string code)
    {
        ok = false; code = "";
        lock (EmuLock)
            return NesActive ? DatachSwipe.Swipe(Nes, text, Netplay != null, out ok, out code) : "This game has no barcode reader (only Datach games do).";
    }
}
