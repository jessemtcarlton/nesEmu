using Android.Content;
using NesCore.Audio;
using NesCore.Firmware;
using Ps1Core;

namespace NesAndroid;

/// <summary>Settings > PlayStation: the BIOS (BeamRacer has none of its own: the library's for the disc's region, or one file
/// imported into the app's files), fast boot and the sound interpolation.</summary>
public partial class MainActivity
{
    const int RequestPs1Bios = 181;
    const string PrefPs1FastBoot = "ps1_fast_boot", PrefPs1Interp = "ps1_interpolation";

    string Ps1BiosPath => System.IO.Path.Combine(_host.SaveFolder, "ps1-bios.bin");

    void LoadPs1Prefs()
    {
        FirmwareIndex.OpenLocation ??= s => ContentResolver!.OpenInputStream(Android.Net.Uri.Parse(s)!);
        _host.Ps1FastBootSetting = Store.GetBoolean(PrefPs1FastBoot, false);
        Spu.DefaultInterpolation = SampleInterpolator.FromNumber(Store.GetInt(PrefPs1Interp, 0));
        Ps1BiosFile.Chosen = File.Exists(Ps1BiosPath) ? Ps1BiosPath : null; // an imported BIOS runs every region
    }

    /// <summary>Settings > PlayStation: import a BIOS, forget it, fast boot, the sound interpolation.</summary>
    void BindPs1Rows()
    {
        Bind("ps1-bios-set", () =>
        {
            var b = PanelButton("Import a PlayStation BIOS…", Leave(PickPs1Bios));
            OnRefresh(() => b.Text = "Import a PlayStation BIOS" + (File.Exists(Ps1BiosPath) ? " (set)" : "") + "…");
            Row(b);
            Caption(() => "PlayStation discs (.cue with their track files, .ccd, .iso, .chd) open from the library folder and need your BIOS "
                + "(for example SCPH1001.BIN): BeamRacer has none of its own. "
                + (File.Exists(Ps1BiosPath) ? "Imported: " + DescribePs1Bios() + "." : "None imported: a BIOS in a library folder is used, the disc's region first."));
        });
        Bind("ps1-bios-forget", () => Row(PanelButton("Forget the imported BIOS", () => { DeleteImported(Ps1BiosPath); Ps1Changed(); }, () => File.Exists(Ps1BiosPath))));
        Bind("ps1-fastboot", () => Toggle(RL, () => _host.Ps1FastBootSetting, v =>
        {
            Store.Edit()!.PutBoolean(PrefPs1FastBoot, v)!.Apply();
            Ps1Changed();
        }), [PrefPs1FastBoot]);
        Bind("ps1-interp", () => Choice(RL, SampleInterpolator.Names, () => (int)Spu.DefaultInterpolation, i =>
        {
            Store.Edit()!.PutInt(PrefPs1Interp, i)!.Apply();
            Spu.DefaultInterpolation = SampleInterpolator.FromNumber(i); // output only: a running game hears it at once
        }, help: SampleInterpolator.Tip), [PrefPs1Interp],
            reset: () => Spu.DefaultInterpolation = SampleInterpolator.FromNumber(Store.GetInt(PrefPs1Interp, 0)));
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
