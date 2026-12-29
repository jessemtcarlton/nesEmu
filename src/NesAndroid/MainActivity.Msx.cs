using Android.Content;
using MsxCore;

namespace NesAndroid;

/// <summary>Settings > MSX / MSX2: the machine, region (keyboard layout), video standard, BIOS (the user's ROMs imported with the
/// file picker into the app's files), the FM unit and the MSX2 mouse.</summary>
public partial class MainActivity
{
    const int RequestMsxMain = 171, RequestMsxSub = 172, RequestMsxDisk = 173;
    const string PrefMsxMachine = "msx_machine", PrefMsxRegion = "msx_region", PrefMsxVideo = "msx_video", PrefMsxFirmware = "msx_firmware",
        PrefMsxFm = "msx_fm", PrefMsxMouse = "msx_mouse";

    string MsxRomPath(int request) => System.IO.Path.Combine(_host.SaveFolder, request switch
    {
        RequestMsxMain => "msx-main.rom", RequestMsxSub => "msx2-sub.rom", _ => "msx-disk.rom",
    });

    void LoadMsxPrefs()
    {
        _host.MsxModelSetting = Store.GetInt(PrefMsxMachine, 0) switch { 1 => MsxModel.Msx1, 2 => MsxModel.Msx2, _ => null };
        _host.MsxRegionSetting = Store.GetInt(PrefMsxRegion, 0) switch { 1 => MsxRegion.Japan, 2 => MsxRegion.Europe, 3 => MsxRegion.Usa, _ => null };
        _host.MsxPalSetting = Store.GetInt(PrefMsxVideo, 0) switch { 1 => false, 2 => true, _ => null };
        int fw = Math.Clamp(Store.GetInt(PrefMsxFirmware, 0), 0, 3); // 3: from the library (NesCore.Firmware)
        _host.MsxFirmwareSetting = fw == 3 ? MsxFirmwareChoice.Original : (MsxFirmwareChoice)fw;
        _host.MsxFmSetting = Store.GetBoolean(PrefMsxFm, true);
        _host.MsxMouseSetting = Store.GetBoolean(PrefMsxMouse, false);
        MsxRoms? Yours() => MsxContent.ReadRoms(Existing(MsxRomPath(RequestMsxMain)), Existing(MsxRomPath(RequestMsxSub)), Existing(MsxRomPath(RequestMsxDisk)));
        _host.MsxRomsFor = () => fw switch { 3 => MsxContent.LibraryRoms(), 2 => Yours(), _ => Yours() ?? MsxContent.LibraryRoms() };
    }

    void BindMsxRows()
    {
        Bind("msx-machine", () =>
        {
            Choice(RL, ["Auto", "MSX", "MSX2"], () => Store.GetInt(PrefMsxMachine, 0), i => { Store.Edit()!.PutInt(PrefMsxMachine, i)!.Apply(); MsxChanged(); });
            Caption(() => "Auto: MSX2 for games in an MSX2 folder or named .mx2.");
        }, [PrefMsxMachine]);
        Bind("msx-region", () => Choice(RL + " (keyboard)", ["Auto", "Japan", "Europe", "USA"], () => Store.GetInt(PrefMsxRegion, 0),
            i => { Store.Edit()!.PutInt(PrefMsxRegion, i)!.Apply(); MsxChanged(); }), [PrefMsxRegion]);
        Bind("msx-video", () => Choice(RL, ["Auto", "60 Hz", "50 Hz"], () => Store.GetInt(PrefMsxVideo, 0),
            i => { Store.Edit()!.PutInt(PrefMsxVideo, i)!.Apply(); MsxChanged(); }), [PrefMsxVideo]);
        Bind("msx-bios", () =>
        {
            Choice(RL, ["Auto", "Built-in", "Original ROMs", "Library"], () => Math.Clamp(Store.GetInt(PrefMsxFirmware, 0), 0, 3),
                i => { if (!LibraryFirmwareOk(i == 3, "msx")) return; Store.Edit()!.PutInt(PrefMsxFirmware, i)!.Apply(); MsxChanged(); });
            Caption(() => "The built-in BIOS has no BASIC: cartridges, machine-code tapes and disk programs start; BASIC programs need your original ROMs.");
        }, [PrefMsxFirmware]);
        Bind("msx-rom-main", () => MsxRomRow(RequestMsxMain, "Import MSX main ROM (32 KB)"));
        Bind("msx-rom-sub", () => MsxRomRow(RequestMsxSub, "Import MSX2 SUB-ROM (16 KB)"));
        Bind("msx-rom-disk", () => MsxRomRow(RequestMsxDisk, "Import disk ROM (16 KB)"));
        Bind("msx-forget", () => Row(PanelButton(RL, () =>
        {
            foreach (int r in MsxRomRequests) DeleteImported(MsxRomPath(r));
            MsxChanged();
        }, () => MsxRomRequests.Any(r => File.Exists(MsxRomPath(r))))));
        Bind("msx-fm", () => Toggle(RL, () => _host.MsxFmSetting, v => { Store.Edit()!.PutBoolean(PrefMsxFm, v)!.Apply(); MsxChanged(); }), [PrefMsxFm]);
        Bind("msx-mouse", () => Toggle(RL, () => _host.MsxMouseSetting, v => { Store.Edit()!.PutBoolean(PrefMsxMouse, v)!.Apply(); MsxChanged(); }), [PrefMsxMouse]);
    }

    static readonly int[] MsxRomRequests = [RequestMsxMain, RequestMsxSub, RequestMsxDisk];

    void MsxRomRow(int request, string text)
    {
        var b = PanelButton(text + "…", Leave(() => PickCbmRoms(request)));
        OnRefresh(() => b.Text = text + (File.Exists(MsxRomPath(request)) ? " (set)" : "") + "…");
        Row(b);
    }

    void MsxChanged()
    {
        LoadMsxPrefs();
        if (_host.Msx != null) RestartConsole();
    }

    bool HandleMsxRomResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode is not (RequestMsxMain or RequestMsxSub or RequestMsxDisk)) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            var bytes = ReadUri(data.Data);
            int size = requestCode == RequestMsxMain ? 0x8000 : 0x4000;
            if (bytes.Length != size) throw new InvalidDataException($"That file is not {size / 1024} KB");
            Directory.CreateDirectory(_host.SaveFolder);
            File.WriteAllBytes(MsxRomPath(requestCode), bytes);
            Toast.MakeText(this, "MSX ROM set", ToastLength.Short)!.Show();
            MsxChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "MSX ROM: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
