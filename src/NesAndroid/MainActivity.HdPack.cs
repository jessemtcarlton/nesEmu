using Android.Content;

namespace NesAndroid;

/// <summary>Menu > Display: "Use HD pack" and "Load HD pack (zip)…" (copied into the app's HdPacks folder for the running game);
/// on the tile-based systems (Super NES, Game Boy, GBA, Sega 8-bit, Mega Drive, PC Engine) also "Record HD pack" and its scale.</summary>
public partial class MainActivity
{
    const int RequestHdPack = 81;
    const string PrefHdRecordScale = "hd_record_scale";
    static readonly string[] HdScaleNames = ["1x", "2x", "3x", "4x"];

    /// <summary>The HD pack rows of a tile-based system's game (the NES has its own in "NES picture and palette").</summary>
    void BuildTileHdRows()
    {
        Label("HD pack");
        Toggle("Use HD pack", () => _host.UseHdPacks, SetHdPacks);
        Row(PanelButton("Load HD pack (zip)…", Leave(PickHdPack), () => _host.IsLoaded && _host.TileHdSupported));
        var record = PanelButton("Record HD pack", ToggleHdRecording, () => _host.TileHdSupported);
        _panelRefresh.Add(() => record.Text = _host.HdTiles?.Recorder is { } r ? $"Stop recording HD pack ({r.Count} tiles)" : "Record HD pack");
        Row(record);
        Choice("Recording scale", HdScaleNames, () => Math.Clamp(Store.GetInt(PrefHdRecordScale, 2), 1, 4) - 1,
            i => Store.Edit()!.PutInt(PrefHdRecordScale, i + 1)!.Apply(), help: "Size of each recorded tile in the pack's pictures: 8 pixels times the scale.");
        Caption(() => _host.HdTiles is { Pack: not null } t ? $"HD pack active: {t.Scale}x, {t.Pack.Tiles.Count} tiles, {t.LastRenderMs:0.0} ms/frame" : _host.HdPackStatus ?? "");
    }

    void ToggleHdRecording()
    {
        string msg = _host.RecordingHdPack ? _host.StopHdRecording() : _host.StartHdRecording(Math.Clamp(Store.GetInt(PrefHdRecordScale, 2), 1, 4));
        Toast.MakeText(this, msg, ToastLength.Long)!.Show();
    }

    void SetHdPacks(bool on)
    {
        Store.Edit()!.PutBoolean(PrefHdPacks, on)!.Apply();
        _host.SetHdPacks(on);
        if (_host.HdPackStatus is { } s) Toast.MakeText(this, s, ToastLength.Short)!.Show();
    }

    void PickHdPack()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestHdPack); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleHdPackResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestHdPack) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            using var s = ContentResolver!.OpenInputStream(data.Data) ?? throw new IOException("Cannot open file");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            _host.InstallHdPackZip(ms.ToArray());
            Store.Edit()!.PutBoolean(PrefHdPacks, true)!.Apply();
            Toast.MakeText(this, (_host.HdPackStatus ?? "HD pack installed") + (_host.HdPack?.Pack.Patches.Count > 0 ? " (reload the game to apply its patch)" : ""), ToastLength.Long)!.Show();
        }
        catch (Exception ex) { Toast.MakeText(this, "HD pack: " + ex.Message, ToastLength.Long)!.Show(); }
        return true;
    }
}
