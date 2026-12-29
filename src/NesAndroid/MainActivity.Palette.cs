using Android.Content;
using NesCore;

namespace NesAndroid;

/// <summary>Palette selection .pal loading via the document picker, Vs. coin / DIP.</summary>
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

    /// <summary>Selects a built-in palette (or the loaded custom .pal) and remembers it.</summary>
    void SelectPalette(int id)
    {
        if (id == Palettes.Custom && !Palettes.HasCustom) { PickPalFile(); return; }
        Palettes.Select(id);
        SavePalettePrefs();
    }

    /// <summary>The cycle hotkeys (Next / Previous filter, video signal, NES palette, TV frame), as on the desktop: the next choice
    /// of the list, wrapping round, kept in the display settings and named in a toast (NesCore.Display.DisplayChoices).</summary>
    void CycleDisplay(HotkeyAction h)
    {
        int step = h is HotkeyAction.NextFilter or HotkeyAction.NextVideoSignal or HotkeyAction.NextPalette or HotkeyAction.NextTvFrame ? 1 : -1;
        string message;
        if (h is HotkeyAction.NextPalette or HotkeyAction.PreviousPalette)
        {
            int id = NesCore.Display.DisplayChoices.NextPalette(Palettes.ActiveId, step, Palettes.HasCustom);
            SelectPalette(id);
            message = NesCore.Display.DisplayChoices.Message("NES palette", Palettes.Names[id]);
        }
        else
        {
            var o = DisplayPrefs.Load(this);
            if (h is HotkeyAction.NextFilter or HotkeyAction.PreviousFilter)
            {
                o.Filter = NesCore.Display.DisplayChoices.Next(NesCore.Display.DisplayChoices.Filters, o.Filter, step);
                message = NesCore.Display.DisplayChoices.Message("Filter", NesCore.Display.DisplayChoices.FilterName(o.Filter));
            }
            else if (h is HotkeyAction.NextVideoSignal or HotkeyAction.PreviousVideoSignal)
            {
                o.Signal = NesCore.Display.DisplayChoices.Next(NesCore.Display.DisplayChoices.Signals, o.Signal, step);
                message = NesCore.Display.DisplayChoices.Message("Video signal", NesCore.Display.DisplayChoices.SignalName(o.Signal));
            }
            else
            {
                o.TvFrame = NesCore.Display.DisplayChoices.Next(NesCore.Display.DisplayChoices.TvFrames, o.TvFrame, step);
                message = NesCore.Display.DisplayChoices.Message("TV frame", NesCore.Display.TvFrame.Name(o.TvFrame));
            }
            DisplayPrefs.Save(this, o);
            _host.ApplyDisplay(o);
            UpdatePictureArea(); // a handheld frame changes the portrait game area
        }
        Toast.MakeText(this, message, ToastLength.Short)!.Show();
    }

    void PickPalFile()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestPal); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void InsertVsCoin() => _host.Nes.Vs?.InsertCoin(0);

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
            labels[0].Text = $"Hue {cur.Hue:0}°";
            labels[1].Text = $"Saturation {cur.Saturation * 100:0}%";
            Palettes.NtscSettings = cur;
            Palettes.Select(Palettes.Ntsc);
        }
        SeekBar Add(int slot, int max, int value, Action<int> set)
        {
            labels[slot] = new TextView(this);
            var sb = new SeekBar(this) { Max = max, Progress = value };
            UiUtil.StyleSeek(this, sb); // the control tokens (NesCore.Branding.ControlTokens)
            sb.ProgressChanged += (_, e) => { if (e.FromUser) { set(e.Progress); Update(); } };
            layout.AddView(labels[slot]);
            layout.AddView(sb);
            return sb;
        }
        Add(0, 360, (int)Math.Round(cur.Hue) + 180, v => cur.Hue = v - 180);
        Add(1, 200, (int)Math.Round(cur.Saturation * 100), v => cur.Saturation = v / 100.0);
        Update();
        FocusRing.Attach(new AlertDialog.Builder(this)!.SetTitle("NTSC palette")!.SetView(layout)!
            .SetPositiveButton("OK", (_, _) => SavePalettePrefs())!
            .SetNegativeButton("Cancel", (_, _) => { Palettes.NtscSettings = orig; Palettes.Select(prevId); })!
            .Show()!);
    }

    void ShowDipDialog()
    {
        var vs = _host.Nes.Vs;
        if (vs == null) return;
        var names = Enumerable.Range(1, 8).Select(i => "DIP " + i).ToArray();
        var state = Enumerable.Range(0, 8).Select(i => (vs.Dip & (1 << i)) != 0).ToArray();
        new AlertDialog.Builder(this)!.SetTitle("Vs. System DIP switches")!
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
