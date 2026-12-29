using Android.Text;
using NesCore;

namespace NesAndroid;

// Menu > Input > Datach barcode: type a 13- or 8-digit barcode number (or pick one swiped before, or make one up) and swipe it
// through the Datach reader (EmulatorHost.SwipeBarcode); the recent numbers are kept in the preferences.
public partial class MainActivity
{
    const string PrefBarcodes = "recentBarcodes";

    List<string> RecentBarcodes() =>
        (GetSharedPreferences(Prefs, Android.Content.FileCreationMode.Private)!.GetString(PrefBarcodes, "") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Where(DatachSwipe.IsValid).ToList();

    void BuildBarcodeRows()
    {
        Row(PanelButton("Datach barcode…", Leave(ShowBarcodeDialog), () => _host.HasBarcodeReader));
        Caption(() => _host.HasBarcodeReader ? "" : "Only Datach games have a barcode reader.");
    }

    void ShowBarcodeDialog()
    {
        if (!_host.HasBarcodeReader) { Toast.MakeText(this, "This game has no barcode reader (only Datach games do)", ToastLength.Short)!.Show(); return; }
        var recent = RecentBarcodes();
        var box = new EditText(this) { InputType = InputTypes.ClassNumber, Hint = "13 or 8 digits" };
        box.SetFilters([new InputFilterLengthFilter(13)]);
        if (recent.Count > 0) box.Text = recent[0];
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        int pad = (int)(16 * Resources!.DisplayMetrics!.Density);
        layout.SetPadding(pad, pad / 2, pad, 0);
        layout.AddView(box);
        if (recent.Count > 0)
        {
            var list = new ListView(this) { Adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleListItem1, recent) };
            list.ItemClick += (_, e) => box.Text = recent[e.Position];
            layout.AddView(list, new LinearLayout.LayoutParams(-1, (int)(160 * Resources.DisplayMetrics.Density)));
        }
        var dlg = new AlertDialog.Builder(this)!
            .SetTitle("Datach barcode")!
            .SetView(layout)!
            .SetPositiveButton("Swipe", (_, _) => { })!
            .SetNeutralButton("Made-up number", (_, _) => { })!
            .SetNegativeButton("Close", (_, _) => { })!
            .Create()!;
        dlg.Show();
        // Swipe and Made-up number keep the dialog open (the game may ask again)
        dlg.GetButton((int)Android.Content.DialogButtonType.Positive)!.Click += (_, _) =>
        {
            string msg = _host.SwipeBarcode(box.Text, out bool ok, out string code);
            if (ok)
            {
                GetSharedPreferences(Prefs, Android.Content.FileCreationMode.Private)!.Edit()!
                    .PutString(PrefBarcodes, string.Join(",", DatachSwipe.AddRecent(RecentBarcodes(), code)))!.Apply();
                box.Text = code;
            }
            Toast.MakeText(this, msg, ToastLength.Short)!.Show();
        };
        dlg.GetButton((int)Android.Content.DialogButtonType.Neutral)!.Click += (_, _) => box.Text = DatachSwipe.Random(Random.Shared);
        FocusRing.Attach(dlg);
    }
}
