using Android.Content;
using FmTownsCore;

namespace NesAndroid;

/// <summary>Menu > FM Towns: the firmware (the user's ROM set imported with the file picker into the app's files as a zip with
/// fmt_sys.rom, fmt_dos.rom, fmt_fnt.rom and optionally fmt_dic.rom) and the touch mouse.</summary>
public partial class MainActivity
{
    const int RequestTownsRoms = 151;
    const string PrefTownsFirmware = "towns_firmware", PrefTownsMouse = "towns_mouse";

    string TownsRomPath => System.IO.Path.Combine(_host.SaveFolder, "fmtowns-roms.zip");

    void LoadTownsPrefs()
    {
        int fw = Store.GetInt(PrefTownsFirmware, 0); // 0 Auto, 1 Original ROMs, 2 From library
        _host.TownsFirmwareSetting = fw is 1 or 2 ? TownsFirmwareChoice.Original : TownsFirmwareChoice.Auto;
        _host.TownsMouseSetting = Store.GetBoolean(PrefTownsMouse, true);
        _host.TownsRomsFor = () => fw switch
        {
            2 => TownsRoms.FromLibrary(), // the ROMs the library scan found (NesCore.Firmware)
            1 => TownsRoms.Read(Existing(TownsRomPath)),
            _ => TownsRoms.Read(Existing(TownsRomPath)) ?? TownsRoms.FromLibrary(),
        };
        _controls.TownsMouse = _host.TownsMouseSetting ? _host.TownsMouseInput : null;
    }

    void BuildTownsRows()
    {
        SectionFor("FM Towns", NesCore.Systems.ConsoleSystem.FmTowns);
        Choice("Firmware", new[] { "Auto", "Original ROMs", "From library" }, () => Math.Clamp(Store.GetInt(PrefTownsFirmware, 0), 0, 2),
            i => { Store.Edit()!.PutInt(PrefTownsFirmware, i)!.Apply(); LoadTownsPrefs(); }, () => !_host.NetplayActive);
        var b = PanelButton("Import FM Towns ROM set (zip)…", Leave(() => PickCbmRoms(RequestTownsRoms)));
        _panelRefresh.Add(() => b.Text = "Import FM Towns ROM set (zip)" + (File.Exists(TownsRomPath) ? " (set)" : "") + "…");
        Row(b);
        Toggle("Mouse in pad port 2 (drag on the picture, tap to click)", () => _host.TownsMouseSetting, v =>
        {
            Store.Edit()!.PutBoolean(PrefTownsMouse, v)!.Apply();
            LoadTownsPrefs();
        });
        Caption(() => "The FM Towns needs the original ROMs, imported here or found in a library folder (BeamRacer has no boot ROM of its own for it yet). Floppy images (.d88, .d77, .hdm) and CD images (.cue, .ccd, .iso, .chd) open here; open a CD from the library folder that holds its track files. Changes apply to the next game.");
    }

    bool HandleTownsRomResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestTownsRoms) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            var bytes = ReadUri(data.Data);
            string path = TownsRomPath, tmp = path + ".new";
            Directory.CreateDirectory(_host.SaveFolder);
            File.WriteAllBytes(tmp, bytes);
            if (TownsRoms.Read(tmp) == null) { File.Delete(tmp); throw new InvalidDataException("No fmt_sys.rom, fmt_dos.rom and fmt_fnt.rom were found in that zip"); }
            File.Move(tmp, path, true);
            Toast.MakeText(this, "FM Towns ROMs set", ToastLength.Short)!.Show();
            LoadTownsPrefs();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "FM Towns ROMs: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
