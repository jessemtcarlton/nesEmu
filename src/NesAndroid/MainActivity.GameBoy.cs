using Android.Content;
using GbCore;

namespace NesAndroid;

/// <summary>Settings > Game Boy: which model runs Game Boy games (Auto / Game Boy / Game Boy Color) and the optional boot ROMs,
/// copied into the app's files when picked. A change re-inserts a running Game Boy game.</summary>
public partial class MainActivity
{
    const int RequestBootDmg = 96, RequestBootCgb = 97;
    const string PrefGbModel = "gb_model", PrefGbBootIntro = "gb_boot_intro";

    string BootRomPath(bool color) => System.IO.Path.Combine(FilesDir!.AbsolutePath, color ? "gb_boot_cgb.bin" : "gb_boot_dmg.bin");

    void LoadGameBoyPrefs()
    {
        _host.GbModelSetting = Store.GetString(PrefGbModel, "auto") switch { "dmg" => GbModel.Dmg, "cgb" => GbModel.Cgb, _ => GbModel.Auto };
        _host.GbBootRomDmg = File.Exists(BootRomPath(false)) ? BootRomPath(false) : null;
        _host.GbBootRomCgb = File.Exists(BootRomPath(true)) ? BootRomPath(true) : null;
        _host.GbBootIntro = Store.GetBoolean(PrefGbBootIntro, false);
    }

    void SetGbBootIntro(bool on)
    {
        _host.GbBootIntro = on;
        Store.Edit()!.PutBoolean(PrefGbBootIntro, on)!.Apply();
        if (_host.GbActive) RestartConsole();
    }

    void SetGbModel(GbModel m)
    {
        _host.GbModelSetting = m;
        Store.Edit()!.PutString(PrefGbModel, m switch { GbModel.Dmg => "dmg", GbModel.Cgb => "cgb", _ => "auto" })!.Apply();
        if (_host.GbActive) RestartConsole();
    }

    /// <summary>Settings > Game Boy: the model, the start-up, the original boot ROMs, the camera and tilt (MainActivity.GameBoySensors.cs).</summary>
    void BindGameBoyRows()
    {
        Bind("gb-model", () =>
        {
            Choice(RL, ["Auto", "Game Boy", "Game Boy Color"], () => (int)_host.GbModelSetting, i => SetGbModel((GbModel)i));
            Caption(() => "Auto: the Game Boy Color for games made for it, the original Game Boy for the rest.");
        }, [PrefGbModel]);
        Bind("gb-boot", () =>
        {
            Choice(RL, ["Start the game", "BeamRacer intro"], () => _host.GbBootIntro ? 1 : 0, i => SetGbBootIntro(i == 1));
            Caption(() => "Start the game: games start directly. BeamRacer intro: a short start-up of BeamRacer's own first. "
                + "A console's own boot ROM, when set below, runs instead for its games.");
        }, [PrefGbBootIntro]);
        Bind("gb-boot-dmg", () =>
        {
            var dmg = PanelButton("Original Game Boy boot ROM…", Leave(() => PickBootRom(false)));
            OnRefresh(() => dmg.Text = "Original Game Boy boot ROM" + (_host.GbBootRomDmg != null ? " (set)" : "") + "…");
            Row(dmg);
        });
        Bind("gb-boot-cgb", () =>
        {
            var cgb = PanelButton("Original Game Boy Color boot ROM…", Leave(() => PickBootRom(true)));
            OnRefresh(() => cgb.Text = "Original Game Boy Color boot ROM" + (_host.GbBootRomCgb != null ? " (set)" : "") + "…");
            Row(cgb);
            Row(PanelButton("Forget the original boot ROMs", ClearBootRoms, () => _host.GbBootRomDmg != null || _host.GbBootRomCgb != null));
        });
        BindSensorRows(); // camera and tilt (MainActivity.GameBoySensors.cs)
    }

    void PickBootRom(bool color)
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, color ? RequestBootCgb : RequestBootDmg); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void ClearBootRoms()
    {
        foreach (bool c in new[] { false, true })
            try { File.Delete(BootRomPath(c)); }
            catch (IOException ex) { Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show(); }
        LoadGameBoyPrefs();
        if (_host.GbActive) RestartConsole();
    }

    bool HandleBootRomResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestBootDmg && requestCode != RequestBootCgb) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        bool color = requestCode == RequestBootCgb;
        try
        {
            using var s = ContentResolver!.OpenInputStream(data.Data) ?? throw new IOException("Cannot open file");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            if (ms.Length != (color ? 0x900 : 0x100))
            {
                Toast.MakeText(this, $"Not a boot ROM: this file has {ms.Length} bytes, a {(color ? "Game Boy Color boot ROM has 2304" : "Game Boy boot ROM has 256")}.", ToastLength.Long)!.Show();
                return true;
            }
            File.WriteAllBytes(BootRomPath(color), ms.ToArray());
            LoadGameBoyPrefs();
            Toast.MakeText(this, (color ? "Game Boy Color" : "Game Boy") + " boot ROM set", ToastLength.Short)!.Show();
            if (_host.GbActive) RestartConsole();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "Boot ROM: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
