using Android.Content;
using SnesCore;

namespace NesAndroid;

/// <summary>Menu &gt; Super NES: the Sufami Turbo / Satellaview BIOS (Auto / built-in / the user's imported cartridge images) and
/// the Sufami Turbo's slot B game (picked with the file picker, kept as a copy in the app's files).</summary>
public partial class MainActivity
{
    const int RequestSufamiBios = 86, RequestBsxBios = 87, RequestSlotB = 88;
    const string PrefAddOnBios = "snes_addon_bios";

    void LoadAddOnPrefs() => SnesAddOnBios.Mode = (SnesAddOnBiosMode)Math.Clamp(Store.GetInt(PrefAddOnBios, 0), 0, 3);

    /// <summary>The rows under "Super NES" in the console settings.</summary>
    void BuildAddOnRows()
    {
        Choice("Sufami Turbo / Satellaview BIOS", new[] { "Auto", "Built-in", "Original", "Library" }, () => (int)SnesAddOnBios.Mode, i => { if (LibraryFirmwareOk(i == 3, "snes-addon")) SetAddOnBiosMode(i); },
            () => !_host.NetplayActive);
        var st = PanelButton("Import Sufami Turbo BIOS…", Leave(() => Pick(RequestSufamiBios)));
        var bs = PanelButton("Import BS-X BIOS…", Leave(() => Pick(RequestBsxBios)));
        _panelRefresh.Add(() =>
        {
            st.Text = "Import Sufami Turbo BIOS" + (_host.HasAddOnBios(SnesAddOn.SufamiTurbo) ? " (set)" : "") + "…";
            bs.Text = "Import BS-X BIOS" + (_host.HasAddOnBios(SnesAddOn.Satellaview) ? " (set)" : "") + "…";
        });
        Row(st);
        Row(bs);
        var slot = PanelButton("Sufami Turbo slot B…", Leave(() => Pick(RequestSlotB)));
        var empty = PanelButton("Empty slot B", Leave(() =>
        {
            _host.SetSlotB(null, null);
            if (_host.SnesActive && _host.Snes.AddOn == SnesAddOn.SufamiTurbo) _host.ApplyConsoleSettings();
        }));
        _panelRefresh.Add(() =>
        {
            slot.Text = "Sufami Turbo slot B: " + (_host.SlotBName ?? "empty") + "…";
            empty.Enabled = _host.SlotBName != null;
        });
        Row(slot);
        Row(empty);
        Caption(() => "Sufami Turbo (.st) and Satellaview (.bs) games run through a BIOS cartridge. Built-in: BeamRacer's own, which starts "
            + "the game at once. Original: your imported copy (the Satellaview town and the Sufami Turbo text font need it). Slot B holds a "
            + "second Sufami Turbo game for games that link (not used in netplay).");
    }

    void SetAddOnBiosMode(int i)
    {
        var m = (SnesAddOnBiosMode)i;
        SnesAddOnBios.Mode = m;
        Store.Edit()!.PutInt(PrefAddOnBios, i)!.Apply();
        if (_host.SnesActive && _host.Snes.AddOn != SnesAddOn.None) _host.ApplyConsoleSettings();
    }

    void Pick(int request)
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, request); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleAddOnResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode is not (RequestSufamiBios or RequestBsxBios or RequestSlotB)) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            if (requestCode == RequestSlotB)
            {
                _host.SetSlotB(ReadUri(data.Data), DisplayName(data.Data));
                Toast.MakeText(this, "Slot B: " + _host.SlotBName, ToastLength.Short)!.Show();
                if (_host.SnesActive && _host.Snes.AddOn == SnesAddOn.SufamiTurbo) _host.ApplyConsoleSettings();
            }
            else
            {
                var kind = requestCode == RequestSufamiBios ? SnesAddOn.SufamiTurbo : SnesAddOn.Satellaview;
                _host.SetAddOnBios(kind, ReadUri(data.Data));
                Toast.MakeText(this, SnesAddOnBios.Name(kind) + " BIOS set", ToastLength.Short)!.Show();
                if (_host.SnesActive && _host.Snes.AddOn == kind && SnesAddOnBios.Mode != SnesAddOnBiosMode.BuiltIn) _host.ApplyConsoleSettings();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
