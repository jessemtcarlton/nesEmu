using System.IO.Compression;
using Android.Content;

namespace NesAndroid;

/// <summary>Battery save import / export through the Storage Access Framework (single .sav or a .zip of all saves).</summary>
public static class BatteryTransfer
{
    public const int ReqExportOne = 76, ReqImportOne = 77, ReqExportAll = 78, ReqImportAll = 79; // apart from MainActivity's own request codes (72-75: NSF export, Lua)
    const int MaxEntry = 4 * 1024 * 1024;

    public static void Start(Activity a, EmulatorHost host, int req)
    {
        Intent intent;
        switch (req)
        {
            case ReqExportOne:
                if (!host.HasBattery) { Toast.MakeText(a, "This game has no battery save", ToastLength.Short)!.Show(); return; }
                intent = new Intent(Intent.ActionCreateDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType("application/octet-stream");
                intent.PutExtra(Intent.ExtraTitle, System.IO.Path.GetFileNameWithoutExtension(host.BatteryFile ?? "game") + host.BatteryExtension);
                break;
            case ReqImportOne:
                if (!host.HasBattery) { Toast.MakeText(a, "This game has no battery save", ToastLength.Short)!.Show(); return; }
                intent = new Intent(Intent.ActionOpenDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType("*/*");
                break;
            case ReqExportAll:
                host.SaveBatteryLocked();
                intent = new Intent(Intent.ActionCreateDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType("application/zip");
                intent.PutExtra(Intent.ExtraTitle, "nes-battery-saves.zip");
                break;
            default:
                intent = new Intent(Intent.ActionOpenDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType("*/*");
                break;
        }
        try { a.StartActivityForResult(intent, req); }
        catch (Exception ex) { Toast.MakeText(a, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    /// <summary>Returns true if the request code belonged to this class.</summary>
    public static bool HandleResult(Activity a, EmulatorHost host, int req, Result result, Intent? data)
    {
        if (req < ReqExportOne || req > ReqImportAll) return false;
        var uri = data?.Data;
        if (result != Result.Ok || uri == null) return true;
        try
        {
            switch (req)
            {
                case ReqExportOne: ExportOne(a, host, uri); break;
                case ReqExportAll: ExportAll(a, host, uri); break;
                case ReqImportOne: ImportOne(a, host, uri); break;
                case ReqImportAll: ImportAll(a, host, uri); break;
            }
        }
        catch (Exception ex) { Toast.MakeText(a, "Battery save error: " + ex.Message, ToastLength.Long)!.Show(); }
        return true;
    }

    static void ExportOne(Activity a, EmulatorHost host, Android.Net.Uri uri)
    {
        var bytes = host.GetBatteryBytes() ?? throw new InvalidOperationException("This game has no battery save");
        using (var s = a.ContentResolver!.OpenOutputStream(uri, "wt") ?? throw new IOException("Cannot write file"))
            s.Write(bytes, 0, bytes.Length);
        Toast.MakeText(a, "Exported save (" + bytes.Length + " bytes)", ToastLength.Short)!.Show();
    }

    static byte[] ReadAll(Activity a, Android.Net.Uri uri)
    {
        using var s = a.ContentResolver!.OpenInputStream(uri) ?? throw new IOException("Cannot open file");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    static void ImportOne(Activity a, EmulatorHost host, Android.Net.Uri uri)
    {
        var data = ReadAll(a, uri);
        if (data.Length != host.BatterySize)
        {
            Toast.MakeText(a, $"Wrong size: file is {data.Length} bytes, this game's battery RAM is {host.BatterySize} bytes", ToastLength.Long)!.Show();
            return;
        }
        Confirm(a, "Import save", "Overwrite the current save of \"" + (host.GameTitle ?? host.RomName) + "\" and reset the game?", () =>
        {
            try { host.ImportBattery(data); Toast.MakeText(a, "Save imported", ToastLength.Short)!.Show(); }
            catch (Exception ex) { Toast.MakeText(a, "Import failed: " + ex.Message, ToastLength.Long)!.Show(); }
        });
    }

    static void ExportAll(Activity a, EmulatorHost host, Android.Net.Uri uri)
    {
        int n = 0;
        using (var os = a.ContentResolver!.OpenOutputStream(uri, "wt") ?? throw new IOException("Cannot write file"))
        using (var zip = new ZipArchive(os, ZipArchiveMode.Create))
        {
            if (Directory.Exists(host.SaveDir))
                foreach (var f in Directory.GetFiles(host.SaveDir, "*.sav").Concat(Directory.GetFiles(host.SaveDir, "*.srm"))) // .srm: Super NES
                {
                    var e = zip.CreateEntry(System.IO.Path.GetFileName(f), CompressionLevel.Optimal);
                    using var es = e.Open();
                    var b = File.ReadAllBytes(f);
                    es.Write(b, 0, b.Length);
                    n++;
                }
        }
        Toast.MakeText(a, "Exported " + n + " save file(s)", ToastLength.Short)!.Show();
    }

    static void ImportAll(Activity a, EmulatorHost host, Android.Net.Uri uri)
    {
        var entries = new List<(string name, byte[] data)>();
        using (var ms = new MemoryStream(ReadAll(a, uri)))
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
            foreach (var e in zip.Entries)
            {
                var name = System.IO.Path.GetFileName(e.FullName);
                if (!(name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".srm", StringComparison.OrdinalIgnoreCase)) || e.Length > MaxEntry) continue;
                if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) continue;
                entries.Add((name, NesCore.ZipLimits.ReadAll(e, MaxEntry))); // the header's size is only a claim
            }
        if (entries.Count == 0) { Toast.MakeText(a, "No .sav / .srm files in that zip", ToastLength.Long)!.Show(); return; }
        Confirm(a, "Import saves", "Import " + entries.Count + " save file(s)? Existing saves with the same names will be overwritten.", () =>
        {
            try
            {
                Directory.CreateDirectory(host.SaveDir);
                string? cur = host.BatteryFile == null ? null : System.IO.Path.GetFileName(host.BatteryFile);
                bool reloaded = false;
                int skipped = 0;
                string? skipReason = null;
                foreach (var (name, data) in entries)
                {
                    // the running game's save: staged and loaded into RAM under one lock (nothing of the old RAM is written after it)
                    if (string.Equals(name, cur, StringComparison.OrdinalIgnoreCase))
                    {
                        try { if (host.ImportRunningSave(data)) { reloaded = true; continue; } }
                        catch (InvalidOperationException) when (!host.IsLoaded)
                        {
                            // the running game's save RAM failed and the game was stopped: the file is written all the same
                        }
                        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
                        {
                            // the file does not fit the running game (or its save RAM failed): that file is skipped, the others still import
                            skipped++; skipReason = ex.Message; continue;
                        }
                    }
                    string path = System.IO.Path.Combine(host.SaveDir, name);
                    host.DiscardStaged(path); // a save staged for this file is older than the import: it must not be written over it
                    File.WriteAllBytes(path, data);
                }
                string note = skipped == 0 ? "" : "; " + skipped + " skipped for the running game: " + skipReason;
                Toast.MakeText(a, "Imported " + (entries.Count - skipped) + " save file(s)" + (reloaded ? "; game reset" : "") + note, ToastLength.Long)!.Show();
            }
            catch (Exception ex) { Toast.MakeText(a, "Import failed: " + ex.Message, ToastLength.Long)!.Show(); }
        });
    }

    static void Confirm(Activity a, string title, string msg, Action ok)
    {
        new AlertDialog.Builder(a)!.SetTitle(title)!.SetMessage(msg)!
            .SetPositiveButton("Overwrite", (_, _) => ok())!
            .SetNegativeButton("Cancel", (_, _) => { })!.Show();
    }
}
