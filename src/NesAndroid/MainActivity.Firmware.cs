using NesCore.Firmware;

namespace NesAndroid;

// The BIOS settings' "Library" choice (NesCore.Firmware): refused with a note while the library folders hold no usable copy of the
// platform's firmware (for the 32X: not all three files). The library screen scans for it (LibraryActivity.Firmware.cs).
public partial class MainActivity
{
    /// <summary>True unless <paramref name="library"/> is chosen while the library holds none of the platform's firmware (then a toast says so).</summary>
    bool LibraryFirmwareOk(bool library, string platform)
    {
        FirmwareIndex.OpenLocation ??= s => ContentResolver!.OpenInputStream(Android.Net.Uri.Parse(s)!);
        if (!library || FirmwareReport.HasUsable(platform, FirmwareIndex.Current)) return true;
        var p = FirmwareCatalog.Platform(platform);
        var idx = FirmwareIndex.Current;
        string why = p != null && idx.For(platform).Count > 0 && idx.Missing(p) is { Count: > 0 } missing
            ? "The library holds an incomplete set: missing " + string.Join(", ", missing.Select(m => m.Name)) + "."
            : "No copy was found in the library folders. Open the library to scan them.";
        Toast.MakeText(this, why, ToastLength.Long)!.Show();
        return false;
    }
}
