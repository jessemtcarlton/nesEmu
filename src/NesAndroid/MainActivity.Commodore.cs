using Android.Content;
using CommodoreCore;

namespace NesAndroid;

/// <summary>Settings > Commodore (VIC-20 / C64): video standard, firmware (the user's ROM sets imported with the file picker into
/// the app's files: a [BIOS] zip per machine and the 1541's), the C64's SID and joystick port, the VIC-20's memory, the border.</summary>
public partial class MainActivity
{
    const int RequestCbmVic20Roms = 141, RequestCbmC64Roms = 142, RequestCbm1541Rom = 143;
    const string PrefCbmVideo = "cbm_video", PrefCbmFirmware = "cbm_firmware", PrefC64Sid = "c64_sid", PrefVic20Memory = "vic20_memory",
        PrefCbmBorder = "cbm_border", PrefC64Swap = "c64_swap";
    static readonly string[] Vic20MemoryKeys = ["auto", "none", "3k", "8k", "16k", "24k", "32k"];

    string CbmRomPath(int request) => System.IO.Path.Combine(_host.SaveFolder, request switch
    {
        RequestCbmVic20Roms => "vic20-roms.zip", RequestCbmC64Roms => "c64-roms.zip", _ => "1541-rom.zip",
    });

    void LoadCommodorePrefs()
    {
        _host.CbmPalSetting = Store.GetString(PrefCbmVideo, "auto") switch { "ntsc" => false, "pal" => true, _ => null };
        _host.CbmFirmwareSetting = (CbmFirmwareChoice)Math.Clamp(Store.GetInt(PrefCbmFirmware, 0), 0, 2);
        _host.C64SidSetting = Store.GetInt(PrefC64Sid, 0) == 1 ? SidModel.Mos8580 : SidModel.Mos6581;
        _host.Vic20MemorySetting = Store.GetString(PrefVic20Memory, "auto") switch
        {
            "none" => Vic20Memory.None, "3k" => Vic20Memory.Ram3K, "8k" => Vic20Memory.Ram8K, "16k" => Vic20Memory.Ram16K,
            "24k" => Vic20Memory.Ram24K, "32k" => Vic20Memory.Ram32K, _ => null,
        };
        _host.CbmBorderSetting = Math.Clamp(Store.GetInt(PrefCbmBorder, 0), 0, 2);
        _host.C64SwapJoysticksSetting = Store.GetBoolean(PrefC64Swap, false);
        _host.CbmRomsFor = kind => CbmRomFiles.Read(Existing(CbmRomPath(kind == CbmKind.Vic20 ? RequestCbmVic20Roms : RequestCbmC64Roms)), kind,
            Existing(CbmRomPath(RequestCbm1541Rom)));
    }

    static string? Existing(string path) => File.Exists(path) ? path : null;

    /// <summary>Settings > Commodore: video standard, firmware and the imported ROM sets, the SID, the VIC-20's memory, the border and
    /// the C64's joystick port.</summary>
    void BindCommodoreRows()
    {
        Bind("cbm-video", () => Choice(RL, ["Auto", "NTSC (60 Hz)", "PAL (50 Hz)"], () => _host.CbmPalSetting switch { false => 1, true => 2, _ => 0 },
            i => { Store.Edit()!.PutString(PrefCbmVideo, i switch { 1 => "ntsc", 2 => "pal", _ => "auto" })!.Apply(); CbmChanged(); }), [PrefCbmVideo]);
        Bind("cbm-firmware", () =>
        {
            Choice(RL, ["Auto", "Built-in", "Original ROMs"], () => (int)_host.CbmFirmwareSetting, i => { Store.Edit()!.PutInt(PrefCbmFirmware, i)!.Apply(); CbmChanged(); });
            Caption(() => "Auto: your imported ROM sets when there, else BeamRacer's own KERNAL and BASIC, which load and run programs, cartridges, tapes and disks "
                + "(disk fast loaders need the originals and a 1541 ROM).");
        }, [PrefCbmFirmware]);
        Bind("cbm-roms-vic20", () => CbmRomRow(RequestCbmVic20Roms, "Import VIC-20 ROM set (zip)"));
        Bind("cbm-roms-c64", () => CbmRomRow(RequestCbmC64Roms, "Import C64 ROM set (zip)"));
        Bind("cbm-rom-1541", () => CbmRomRow(RequestCbm1541Rom, "Import 1541 drive ROM (zip)"));
        Bind("cbm-forget", () => Row(PanelButton(RL, () =>
        {
            foreach (int r in CbmRomRequests) DeleteImported(CbmRomPath(r));
            CbmChanged();
        }, () => CbmRomRequests.Any(r => File.Exists(CbmRomPath(r))))));
        Bind("cbm-sid", () => Choice(RL, ["6581 (original)", "8580 (later)"], () => _host.C64SidSetting == SidModel.Mos8580 ? 1 : 0,
            i => { Store.Edit()!.PutInt(PrefC64Sid, i)!.Apply(); CbmChanged(); }), [PrefC64Sid]);
        Bind("cbm-memory", () => Choice(RL, ["Auto", "None", "3 KB", "8 KB", "16 KB", "24 KB", "32 KB"],
            () => Math.Max(0, Array.IndexOf(Vic20MemoryKeys, Store.GetString(PrefVic20Memory, "auto"))),
            i => { Store.Edit()!.PutString(PrefVic20Memory, Vic20MemoryKeys[Math.Clamp(i, 0, 6)])!.Apply(); CbmChanged(); }, perRow: 4), [PrefVic20Memory]);
        Bind("cbm-border", () => Choice(RL, ["Normal", "Full", "None"], () => _host.CbmBorderSetting,
            i => { Store.Edit()!.PutInt(PrefCbmBorder, i)!.Apply(); CbmChanged(); }), [PrefCbmBorder]);
        Bind("cbm-joystick", () =>
        {
            Toggle(RL, () => _host.C64SwapJoysticksSetting, v =>
            {
                Store.Edit()!.PutBoolean(PrefC64Swap, v)!.Apply();
                LoadCommodorePrefs();
                lock (_host.EmuLock) if (_host.Cbm is C64 c) c.SwapJoysticks = v;
            });
            Caption(() => "Most C64 games read the joystick in port 2.");
        }, [PrefC64Swap], reset: () => { lock (_host.EmuLock) if (_host.Cbm is C64 c) c.SwapJoysticks = false; });
    }

    static readonly int[] CbmRomRequests = [RequestCbmVic20Roms, RequestCbmC64Roms, RequestCbm1541Rom];

    void CbmRomRow(int request, string text)
    {
        var b = PanelButton(text + "…", Leave(() => PickCbmRoms(request)));
        OnRefresh(() => b.Text = text + (File.Exists(CbmRomPath(request)) ? " (set)" : "") + "…");
        Row(b);
    }

    /// <summary>Deletes an imported firmware file (a "Forget" row); says so when it cannot.</summary>
    void DeleteImported(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show(); }
    }

    void CbmChanged()
    {
        LoadCommodorePrefs();
        if (_host.Cbm != null) RestartConsole();
    }

    void PickCbmRoms(int request)
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, request); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleCbmRomResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode is not (RequestCbmVic20Roms or RequestCbmC64Roms or RequestCbm1541Rom)) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            var bytes = ReadUri(data.Data);
            string path = CbmRomPath(requestCode), tmp = path + ".new";
            Directory.CreateDirectory(_host.SaveFolder);
            File.WriteAllBytes(tmp, bytes);
            bool ok = requestCode == RequestCbm1541Rom ? CbmRomFiles.ReadDrive(tmp) != null
                : CbmRomFiles.Read(tmp, requestCode == RequestCbmVic20Roms ? CbmKind.Vic20 : CbmKind.C64, null) != null;
            if (!ok) { File.Delete(tmp); throw new InvalidDataException("No KERNAL, BASIC and character ROM (or 1541 ROM) were found in that file"); }
            File.Move(tmp, path, true);
            Toast.MakeText(this, "Commodore ROMs set", ToastLength.Short)!.Show();
            CbmChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "Commodore ROMs: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
