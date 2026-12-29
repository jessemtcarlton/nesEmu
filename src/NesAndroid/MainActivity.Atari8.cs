using Android.Content;
using AtariCore;

namespace NesAndroid;

/// <summary>Settings > Atari computers (400 / 800 / XL / XE): the model, video standard, the OS choice and the user's original ROMs
/// (imported with the file picker into the app's files).</summary>
public partial class MainActivity
{
    const int RequestA8Roms = 144;
    const string PrefA8Model = "a8_model", PrefA8Video = "a8_video", PrefA8Firmware = "a8_firmware";

    string A8RomPath => System.IO.Path.Combine(_host.SaveFolder, "atari8-roms.zip");

    void LoadAtari8Prefs()
    {
        _host.A8ModelSetting = Store.GetInt(PrefA8Model, 1) switch { 0 => Atari8Model.Atari800, 2 => Atari8Model.Xe, _ => Atari8Model.Xl };
        _host.A8PalSetting = Store.GetString(PrefA8Video, "auto") switch { "ntsc" => false, "pal" => true, _ => null };
        int fw = Store.GetInt(PrefA8Firmware, 0); // 0 auto, 1 built-in, 2 the library's
        _host.A8PreferOriginal = fw != 1;
        _host.A8Roms = () => fw == 2 ? Atari8RomFiles.LibraryRoms() : Atari8RomFiles.Read(Existing(A8RomPath)) ?? Atari8RomFiles.LibraryRoms();
    }

    void BindAtari8Rows()
    {
        Bind("a8-model", () => Choice(RL, ["400 / 800", "800XL", "130XE"], () => (int)_host.A8ModelSetting,
            i => { Store.Edit()!.PutInt(PrefA8Model, i)!.Apply(); A8Changed(); }), [PrefA8Model]);
        Bind("a8-video", () => Choice(RL, ["Auto", "NTSC (60 Hz)", "PAL (50 Hz)"], () => _host.A8PalSetting switch { false => 1, true => 2, _ => 0 },
            i => { Store.Edit()!.PutString(PrefA8Video, i switch { 1 => "ntsc", 2 => "pal", _ => "auto" })!.Apply(); A8Changed(); }), [PrefA8Video]);
        Bind("a8-os", () =>
        {
            Choice(RL, ["Auto", "Built-in", "From library"], () => Store.GetInt(PrefA8Firmware, 0), i => { Store.Edit()!.PutInt(PrefA8Firmware, i)!.Apply(); A8Changed(); });
            Caption(() => "Auto: your imported OS and BASIC when there, else the ones the library found, else BeamRacer's own OS, which boots disks, tapes, programs and cartridges (no BASIC).");
        }, [PrefA8Firmware]);
        Bind("a8-roms", () =>
        {
            var b = PanelButton("Import Atari OS / BASIC ROMs (zip or file)…", Leave(PickA8Roms));
            OnRefresh(() => b.Text = "Import Atari OS / BASIC ROMs (zip or file)" + (File.Exists(A8RomPath) ? " (set)" : "") + "…");
            Row(b);
        });
        Bind("a8-forget", () => Row(PanelButton(RL, () => { DeleteImported(A8RomPath); A8Changed(); }, () => File.Exists(A8RomPath))));
    }

    void A8Changed()
    {
        LoadAtari8Prefs();
        if (_host.A8 != null) RestartConsole();
    }

    void PickA8Roms()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestA8Roms); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleA8RomResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestA8Roms) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            var bytes = ReadUri(data.Data);
            string tmp = A8RomPath + ".new";
            Directory.CreateDirectory(_host.SaveFolder);
            File.WriteAllBytes(tmp, bytes);
            if (Atari8RomFiles.Read(tmp) == null) { File.Delete(tmp); throw new InvalidDataException("No OS ROM (10 or 16 KB) or BASIC ROM (8 KB) was found in that file"); }
            File.Move(tmp, A8RomPath, true);
            Toast.MakeText(this, "Atari ROMs set", ToastLength.Short)!.Show();
            A8Changed();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "Atari ROMs: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
