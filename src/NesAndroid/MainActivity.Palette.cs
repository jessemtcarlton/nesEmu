using Android.App;
using Android.Content;
using Android.Views;
using Android.Widget;
using NesCore;

namespace NesAndroid;

/// <summary>Palette selection (menu ids 40-49, submenu children 400-499), .pal loading via the document picker, Vs. coin / DIP.</summary>
public partial class MainActivity
{
    const int RequestPal = 40;
    const string PrefPalette = "palette", PrefNtsc = "ntsc_params";

    string CustomPalPath => System.IO.Path.Combine(FilesDir!.AbsolutePath, "custom.pal");

    /// <summary>Restores the saved palette selection (call once from OnCreate).</summary>
    void ApplySavedPalette()
    {
        var p = GetSharedPreferences(Prefs, FileCreationMode.Private)!;
        var parts = (p.GetString(PrefNtsc, "") ?? "").Split(',');
        if (parts.Length == 5 && parts.All(x => double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)))
        {
            double[] v = parts.Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            Palettes.NtscSettings = new NtscParams { Hue = v[0], Saturation = v[1], Brightness = v[2], Contrast = v[3], Gamma = v[4] };
        }
        int id = p.GetInt(PrefPalette, Palettes.Default);
        if (id == Palettes.Custom)
        {
            try { Palettes.LoadPal(System.IO.File.ReadAllBytes(CustomPalPath)); } catch { id = Palettes.Default; }
        }
        Palettes.Select(id);
    }

    void SavePalettePrefs()
    {
        var n = Palettes.NtscSettings;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!
            .PutInt(PrefPalette, Palettes.ActiveId)!
            .PutString(PrefNtsc, string.Join(",", new[] { n.Hue, n.Saturation, n.Brightness, n.Contrast, n.Gamma }.Select(x => x.ToString("R", inv))))!
            .Apply();
    }

    void BuildPaletteMenu(IMenu m)
    {
        var pm = m.AddSubMenu(0, 40, 8, "Palette…")!;
        for (int i = 0; i < Palettes.Custom; i++)
            pm.Add(1, 400 + i, i, Palettes.Names[i])!.SetCheckable(true)!.SetChecked(Palettes.ActiveId == i);
        pm.Add(1, 400 + Palettes.Custom, Palettes.Custom, Palettes.Names[Palettes.Custom])!.SetCheckable(true)!
            .SetChecked(Palettes.ActiveId == Palettes.Custom)!.SetEnabled(Palettes.HasCustom);
        pm.SetGroupCheckable(1, true, true);
        pm.Add(0, 410, 20, "Load .pal file…");
        pm.Add(0, 411, 21, "NTSC adjust…");
        if (_host.Nes.Vs != null)
        {
            m.Add(0, 41, 9, "Insert coin (Vs.)");
            m.Add(0, 42, 9, "Vs. DIP switches…");
        }
    }

    void HandlePaletteMenu(int id)
    {
        if (id >= 400 && id <= 400 + Palettes.Custom) { Palettes.Select(id - 400); SavePalettePrefs(); return; }
        switch (id)
        {
            case 410:
                var intent = new Intent(Intent.ActionOpenDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType("*/*");
                try { StartActivityForResult(intent, RequestPal); }
                catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
                break;
            case 411: ShowNtscDialog(); break;
            case 41: _host.Nes.Vs?.InsertCoin(0); break;
            case 42: ShowDipDialog(); break;
        }
    }

    bool HandlePaletteResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestPal) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            using var s = ContentResolver!.OpenInputStream(data.Data)!;
            using var ms = new System.IO.MemoryStream();
            s.CopyTo(ms);
            var bytes = ms.ToArray();
            Palettes.LoadPal(bytes);
            System.IO.File.WriteAllBytes(CustomPalPath, bytes);
            Palettes.Select(Palettes.Custom);
            SavePalettePrefs();
        }
        catch (Exception ex) { Toast.MakeText(this, "Palette: " + ex.Message, ToastLength.Long)!.Show(); }
        return true;
    }

    void ShowNtscDialog()
    {
        var orig = Palettes.NtscSettings;
        int prevId = Palettes.ActiveId;
        var cur = orig;
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        layout.SetPadding(40, 20, 40, 0);
        var labels = new TextView[2];
        void Update()
        {
            labels[0].Text = $"Hue {cur.Hue:0} deg";
            labels[1].Text = $"Saturation {cur.Saturation * 100:0}%";
            Palettes.NtscSettings = cur;
            Palettes.Select(Palettes.Ntsc);
        }
        SeekBar Add(int slot, int max, int value, Action<int> set)
        {
            labels[slot] = new TextView(this);
            var sb = new SeekBar(this) { Max = max, Progress = value };
            sb.ProgressChanged += (_, e) => { if (e.FromUser) { set(e.Progress); Update(); } };
            layout.AddView(labels[slot]);
            layout.AddView(sb);
            return sb;
        }
        Add(0, 360, (int)Math.Round(cur.Hue) + 180, v => cur.Hue = v - 180);
        Add(1, 200, (int)Math.Round(cur.Saturation * 100), v => cur.Saturation = v / 100.0);
        Update();
        new AlertDialog.Builder(this)!.SetTitle("NTSC palette")!.SetView(layout)!
            .SetPositiveButton("OK", (_, _) => SavePalettePrefs())!
            .SetNegativeButton("Cancel", (_, _) => { Palettes.NtscSettings = orig; Palettes.Select(prevId); })!
            .Show();
    }

    void ShowDipDialog()
    {
        var vs = _host.Nes.Vs;
        if (vs == null) return;
        var names = Enumerable.Range(1, 8).Select(i => "DIP " + i).ToArray();
        var state = Enumerable.Range(0, 8).Select(i => (vs.Dip & (1 << i)) != 0).ToArray();
        new AlertDialog.Builder(this)!.SetTitle("Vs. DIP switches")!
            .SetMultiChoiceItems(names, state, (_, e) => state[e.Which] = e.IsChecked)!
            .SetPositiveButton("OK", (_, _) =>
            {
                byte d = 0;
                for (int i = 0; i < 8; i++) if (state[i]) d |= (byte)(1 << i);
                vs.Dip = d;
            })!
            .SetNegativeButton("Cancel", (_, _) => { })!
            .Show();
    }
}
