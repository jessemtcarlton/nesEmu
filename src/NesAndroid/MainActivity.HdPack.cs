using Android.Content;
using Android.Widget;

namespace NesAndroid;

/// <summary>Menu > Display: "Use HD pack" and "Load HD pack (zip)…" (copied into the app's HdPacks folder for the running game).</summary>
public partial class MainActivity
{
    const int RequestHdPack = 81;

    void SetHdPacks(bool on)
    {
        Store.Edit()!.PutBoolean(PrefHdPacks, on)!.Apply();
        _host.SetHdPacks(on);
        if (_host.HdPackStatus is { } s) Toast.MakeText(this, s, ToastLength.Short)!.Show();
    }

    void PickHdPack()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestHdPack); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleHdPackResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestHdPack) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            using var s = ContentResolver!.OpenInputStream(data.Data) ?? throw new IOException("Cannot open file");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            _host.InstallHdPackZip(ms.ToArray());
            Store.Edit()!.PutBoolean(PrefHdPacks, true)!.Apply();
            Toast.MakeText(this, (_host.HdPackStatus ?? "HD pack installed") + (_host.HdPack?.Pack.Patches.Count > 0 ? " (reload the game to apply its patch)" : ""), ToastLength.Long)!.Show();
        }
        catch (Exception ex) { Toast.MakeText(this, "HD pack: " + ex.Message, ToastLength.Long)!.Show(); }
        return true;
    }
}
