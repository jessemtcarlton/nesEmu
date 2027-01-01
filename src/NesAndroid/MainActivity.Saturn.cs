using Android.Content;
using SaturnCore;

namespace NesAndroid;

/// <summary>Settings &gt; Saturn: the BIOS (BeamRacer has none of its own: the library's for the disc's region, or one file
/// imported into the app's files), the region and the clock set at power on (a change restarts a running Saturn game).</summary>
public partial class MainActivity
{
    const int RequestSaturnBios = 182;
    const string PrefSaturnRegion = "saturn_region", PrefSaturnClock = "saturn_clock";

    string SaturnBiosPath => System.IO.Path.Combine(_host.SaveFolder, "saturn-bios.bin");

    void LoadSaturnPrefs()
    {
        string region = Store.GetString(PrefSaturnRegion, "auto") ?? "auto";
        _host.SaturnRegionSetting = SaturnRegion.Of(region) == '?' ? "auto" : region;
        _host.SaturnClockSetting = Store.GetBoolean(PrefSaturnClock, true);
        SaturnBiosFile.Chosen = File.Exists(SaturnBiosPath) ? SaturnBiosPath : null; // an imported BIOS runs every region
    }

    void BindSaturnRows()
    {
        Bind("saturn-bios-set", () =>
        {
            var b = PanelButton("Import a Saturn BIOS…", Leave(PickSaturnBios));
            OnRefresh(() => b.Text = "Import a Saturn BIOS" + (File.Exists(SaturnBiosPath) ? " (set)" : "") + "…");
            Row(b);
            Caption(() => "Saturn discs (.cue with their track files, .ccd, .iso, .chd) open from the library folder and need your BIOS "
                + "(for example sega_101.bin or mpr-17933.bin). "
                + (File.Exists(SaturnBiosPath) ? "Imported: " + DescribeSaturnBios() + "." : "None imported: a BIOS in a library folder is used, the disc's region first."));
        });
        Bind("saturn-bios-forget", () => Row(PanelButton("Forget the imported BIOS", () => { DeleteImported(SaturnBiosPath); SaturnChanged(); }, () => File.Exists(SaturnBiosPath))));
        Bind("saturn-region", () => Choice(RL, [.. SaturnRegion.Choices.Select(c => c.Label)],
            () => Math.Max(0, Array.FindIndex(SaturnRegion.Choices, c => c.Value == _host.SaturnRegionSetting)),
            i => { Store.Edit()!.PutString(PrefSaturnRegion, SaturnRegion.Choices[i].Value)!.Apply(); SaturnChanged(); },
            help: "The console's region. Automatic takes the disc's; Europe runs at 50 Hz."), [PrefSaturnRegion]);
        Bind("saturn-clock", () => Toggle(RL, () => _host.SaturnClockSetting, v => { Store.Edit()!.PutBoolean(PrefSaturnClock, v)!.Apply(); SaturnChanged(); },
            help: "The clock starts at the phone's time; off, the BIOS asks for the date and time."), [PrefSaturnClock]);
    }

    string DescribeSaturnBios()
    {
        try { return SaturnBios.FromFile(SaturnBiosPath).Model ?? "an image BeamRacer does not know"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return "unreadable"; }
    }

    /// <summary>The BIOS, the region or the clock changed: a running Saturn game starts again with it.</summary>
    void SaturnChanged()
    {
        LoadSaturnPrefs();
        if (_host.IsLoaded && _host.RunningSystem == NesCore.Systems.ConsoleSystem.Saturn) RestartConsole();
    }

    void PickSaturnBios()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestSaturnBios); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleSaturnBiosResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestSaturnBios) return false;
        if (resultCode != Result.Ok || data?.Data is not { } uri) return true;
        try
        {
            var bios = SaturnBios.FromImage(ReadUri(uri)); // checks the size
            Directory.CreateDirectory(_host.SaveFolder);
            File.WriteAllBytes(SaturnBiosPath, bios.Image);
            Toast.MakeText(this, "Saturn BIOS set: " + (bios.Model ?? "an image BeamRacer does not know"), ToastLength.Short)!.Show();
            SaturnChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "Saturn BIOS: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
