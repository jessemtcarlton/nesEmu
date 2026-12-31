using Android.Content;
using NesCore.Firmware;
using Ps1Core;

namespace NesAndroid;

/// <summary>Settings > PlayStation: the BIOS (BeamRacer has none of its own: the library's for the disc's region, or one file
/// imported into the app's files), fast boot, the memory card in slot 2 and the pads' analog mode at start.</summary>
public partial class MainActivity
{
    const int RequestPs1Bios = 181;
    const string PrefPs1FastBoot = "ps1_fast_boot";
    const string PrefPs1Card2 = "ps1_card2", PrefPs1Analog = "ps1_analog", PrefPs1BuiltIn = "ps1_builtin_bios";

    string Ps1BiosPath => System.IO.Path.Combine(_host.SaveFolder, "ps1-bios.bin");

    void LoadPs1Prefs()
    {
        FirmwareIndex.OpenLocation ??= s => ContentResolver!.OpenInputStream(Android.Net.Uri.Parse(s)!);
        _host.Ps1FastBootSetting = Store.GetBoolean(PrefPs1FastBoot, false);
        _host.Ps1Card2Setting = Store.GetBoolean(PrefPs1Card2, false);
        _host.Ps1AnalogSetting = Store.GetBoolean(PrefPs1Analog, false);
        Ps1BiosFile.Chosen = File.Exists(Ps1BiosPath) ? Ps1BiosPath : null; // an imported BIOS runs every region
        Ps1BiosFile.UseBuiltIn = Store.GetBoolean(PrefPs1BuiltIn, false);
    }

    /// <summary>Settings > PlayStation: import a BIOS, forget it, fast boot, the slot 2 card, the analog start.</summary>
    void BindPs1Rows()
    {
        Bind("ps1-bios", () =>
        {
            Choice(RL, ["Your BIOS file", "BeamRacer's built-in"], () => Ps1BiosFile.UseBuiltIn ? 1 : 0, i =>
            {
                Store.Edit()!.PutBoolean(PrefPs1BuiltIn, i == 1)!.Apply();
                Ps1Changed();
            });
            Caption(() => "Your BIOS is recommended. BeamRacer's built-in BIOS needs no file, but fewer games run on it so far.");
        }, [PrefPs1BuiltIn]);
        Bind("ps1-bios-set", () =>
        {
            var b = PanelButton("Import a PlayStation BIOS…", Leave(PickPs1Bios));
            OnRefresh(() => b.Text = "Import a PlayStation BIOS" + (File.Exists(Ps1BiosPath) ? " (set)" : "") + "…");
            Row(b);
            Caption(() => "PlayStation discs (.cue with their track files, .ccd, .iso, .chd) open from the library folder and need your BIOS "
                + "(for example SCPH1001.BIN), or BeamRacer's built-in one (BIOS above). "
                + (File.Exists(Ps1BiosPath) ? "Imported: " + DescribePs1Bios() + "." : "None imported: a BIOS in a library folder is used, the disc's region first."));
        });
        Bind("ps1-bios-forget", () => Row(PanelButton("Forget the imported BIOS", () => { DeleteImported(Ps1BiosPath); Ps1Changed(); }, () => File.Exists(Ps1BiosPath))));
        Bind("ps1-fastboot", () => Toggle(RL, () => _host.Ps1FastBootSetting, v =>
        {
            Store.Edit()!.PutBoolean(PrefPs1FastBoot, v)!.Apply();
            Ps1Changed();
        }), [PrefPs1FastBoot]);
        Bind("ps1-card2", () => Toggle(RL, () => _host.Ps1Card2Setting, v =>
        {
            Store.Edit()!.PutBoolean(PrefPs1Card2, v)!.Apply();
            LoadPs1Prefs();
            _host.ApplyPs1Pads();
        }), [PrefPs1Card2]);
        Bind("ps1-analog", () => Toggle(RL, () => _host.Ps1AnalogSetting, v =>
        {
            Store.Edit()!.PutBoolean(PrefPs1Analog, v)!.Apply();
            LoadPs1Prefs();
            _host.ApplyPs1Pads();
        }), [PrefPs1Analog]);
    }

    string DescribePs1Bios()
    {
        try { return Ps1Bios.FromFile(Ps1BiosPath).Model; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return "unreadable"; }
    }

    /// <summary>The BIOS or fast boot changed: a running PlayStation game starts again with it.</summary>
    void Ps1Changed()
    {
        LoadPs1Prefs();
        if (_host.IsLoaded && _host.RunningSystem == NesCore.Systems.ConsoleSystem.PlayStation) RestartConsole();
    }

    void PickPs1Bios()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestPs1Bios); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandlePs1BiosResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestPs1Bios) return false;
        if (resultCode != Result.Ok || data?.Data is not { } uri) return true;
        try
        {
            var bios = Ps1Bios.FromImage(ReadUri(uri)); // checks the size
            Directory.CreateDirectory(_host.SaveFolder);
            File.WriteAllBytes(Ps1BiosPath, bios.Image);
            Toast.MakeText(this, "PlayStation BIOS set: " + bios.Model, ToastLength.Short)!.Show();
            Ps1Changed();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "PlayStation BIOS: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
