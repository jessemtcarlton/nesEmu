using Android.Content;
using Android.Provider;
using NesCore.Media;

namespace NesAndroid;

/// <summary>Opening a Sega CD disc: a cue sheet's track files are opened beside it through the library folder's document tree
/// (an .iso or a .chd alone also works from the file picker), and the other discs of a "(Disc n)" set in the same folder come along as
/// the Media menu's discs. Nothing is copied: sectors are read from the files as the drive needs them.</summary>
public partial class MainActivity
{
    /// <summary>Sets <see cref="EmulatorHost.DiscSource"/> for the disc at <paramref name="uri"/> (<paramref name="name"/>: its
    /// file name).</summary>
    void PrepareDiscSource(Android.Net.Uri uri, string name)
    {
        var siblings = SiblingDocuments(uri);
        Func<string, Stream> Opener(Android.Net.Uri doc, string docName) => file =>
        {
            Android.Net.Uri? u = string.Equals(file, docName, StringComparison.OrdinalIgnoreCase) ? doc
                : siblings?.FirstOrDefault(s => string.Equals(s.Name, file, StringComparison.OrdinalIgnoreCase)).Uri;
            if (u == null) throw new FileNotFoundException($"\"{file}\", which the cue sheet names, could not be opened: open the disc from the library folder that holds its track files.");
            return OpenSeekable(u);
        };
        var discs = new List<(string Name, Func<string, Stream> Open)> { (name, Opener(uri, name)) };
        int first = 0;
        if (siblings != null && MediaSet.SiblingPattern(name) is { } pat)
        {
            foreach (var (n, u) in siblings)
                if (NesCore.Systems.RomFiles.IsCdName(n) && !string.Equals(n, name, StringComparison.OrdinalIgnoreCase) && MediaSet.SiblingPattern(n) == pat)
                    discs.Add((n, Opener(u, n)));
            discs.Sort((a, b) => MediaSet.CompareNames(a.Name, b.Name));
            first = discs.FindIndex(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
        }
        _host.DiscSource = (discs, Math.Max(0, first));
    }

    /// <summary>A zip holding a disc image (a .cue with its tracks, a .chd): read in place like a loose disc, never into memory; or
    /// a 7z holding one, unpacked to the app's cache as the disc opens (CdImage.SevenZip.cs).</summary>
    bool IsZippedDisc(Android.Net.Uri uri, string name)
    {
        if (CdImage.IsSevenZipName(name))
        {
            try
            {
                using var arc = SevenZipArchive.Open(OpenSeekable(uri));
                return CdImage.SevenZipDiscEntry(arc) != null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception) { return false; }
        }
        if (!CdImage.IsZipName(name)) return false;
        try { return CdImage.ZipDiscEntry(() => OpenSeekable(uri)) != null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Java.Lang.Exception) { return false; }
    }

    /// <summary>A document opened as a seekable read-only stream (its file descriptor).</summary>
    Stream OpenSeekable(Android.Net.Uri u)
    {
        var pfd = ContentResolver!.OpenFileDescriptor(u, "r") ?? throw new IOException("Cannot open " + u);
        var handle = new Microsoft.Win32.SafeHandles.SafeFileHandle((IntPtr)pfd.DetachFd(), ownsHandle: true);
        pfd.Dispose();
        return new FileStream(handle, FileAccess.Read, 1);
    }

    /// <summary>The files in the same folder as a document of a document tree (the library folder), by name; null for a document
    /// from the file picker (its folder can't be listed).</summary>
    List<(string Name, Android.Net.Uri Uri)>? SiblingDocuments(Android.Net.Uri doc)
    {
        try
        {
            if (!DocumentsContract.IsDocumentUri(this, doc)) return null;
            string id = DocumentsContract.GetDocumentId(doc) ?? "";
            string? tree = null;
            try { tree = DocumentsContract.GetTreeDocumentId(doc); } catch (Java.Lang.Exception) { }
            if (tree == null) return null;
            // the parent of a path-like document id ("primary:Roms/Game.cue": "primary:Roms"; "primary:Game.cue": "primary:")
            int slash = id.LastIndexOf('/');
            string parent = slash >= 0 ? id[..slash] : id[..(id.IndexOf(':') + 1)];
            if (parent.Length == 0) return null;
            var children = DocumentsContract.BuildChildDocumentsUriUsingTree(doc, parent)!;
            var list = new List<(string, Android.Net.Uri)>();
            string[] cols = [DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName];
            using var cur = ContentResolver!.Query(children, cols, null, null, null);
            while (cur != null && cur.MoveToNext() && list.Count < 4096)
                list.Add((cur.GetString(1) ?? "", DocumentsContract.BuildDocumentUriUsingTree(doc, cur.GetString(0) ?? "")!));
            return list;
        }
        catch (Exception e) when (e is Java.Lang.Exception or IOException or ArgumentException) { return null; }
    }

    // ------------------------------------------------------------ settings

    const int RequestMcdBios = 102;
    const string PrefMcdBios = "mcd_bios", PrefMcdCart = "mcd_cart";
    static readonly int[] McdCartKb = [0, 8, 32, 128, 512];
    int _mcdImportRegion = 1;

    void LoadSegaCdPrefs()
    {
        MdCore.McdBiosFile.Mode = (MdCore.McdBiosMode)Math.Clamp(Store.GetInt(PrefMcdBios, 0), 0, 3);
        _host.McdCartRamSetting = Store.GetInt(PrefMcdCart, 0);
    }

    /// <summary>Settings > Sega CD: the BIOS (Auto / Built-in / the imported originals, one per region) and the RAM cartridge.</summary>
    void BindSegaCdRows()
    {
        Bind("scd-bios", () =>
        {
            Choice(RL, ["Auto", "Built-in", "Original files", "Library"], () => (int)MdCore.McdBiosFile.Mode, i =>
            {
                if (!LibraryFirmwareOk(i == 3, "segacd")) return;
                MdCore.McdBiosFile.Mode = (MdCore.McdBiosMode)i;
                Store.Edit()!.PutInt(PrefMcdBios, i)!.Apply();
                if (_host.RunningSystem == NesCore.Systems.ConsoleSystem.SegaCd) RestartConsole();
            });
            Caption(() => "Sega CD discs (.cue with their track files, .iso or .chd) open from the library folder and use the Mega Drive's settings. "
                + "Auto: your BIOS for the disc's region when imported" + (_host.McdBiosRegions.Length > 0 ? " (imported: " + _host.McdBiosRegions + ")" : "")
                + ", else BeamRacer's built-in one.");
        }, [PrefMcdBios]);
        Bind("scd-bios-set-1", () => Row(PanelButton("Import a Sega CD BIOS (USA)…", Leave(() => PickMcdBios(1)))));
        Bind("scd-bios-set-2", () => Row(PanelButton("Import a Mega-CD BIOS (Europe)…", Leave(() => PickMcdBios(2)))));
        Bind("scd-bios-set-0", () => Row(PanelButton("Import a Mega-CD BIOS (Japan)…", Leave(() => PickMcdBios(0)))));
        Bind("scd-ram", () =>
        {
            Choice(RL, ["None", "8 KB", "32 KB", "128 KB", "512 KB"], () => Math.Max(0, Array.IndexOf(McdCartKb, Store.GetInt(PrefMcdCart, 0))), i =>
            {
                Store.Edit()!.PutInt(PrefMcdCart, McdCartKb[Math.Clamp(i, 0, McdCartKb.Length - 1)])!.Apply();
                LoadSegaCdPrefs();
                if (_host.RunningSystem == NesCore.Systems.ConsoleSystem.SegaCd) RestartConsole();
            });
            Caption(() => "Saved with the backup RAM.");
        }, [PrefMcdCart]);
    }

    void PickMcdBios(int region)
    {
        _mcdImportRegion = region;
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestMcdBios); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleMcdBiosResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestMcdBios) return false;
        if (resultCode != Result.Ok || data?.Data is not { } uri) return true;
        try
        {
            _host.SetMcdBios(ReadUri(uri), _mcdImportRegion);
            Toast.MakeText(this, "Sega CD BIOS set", ToastLength.Short)!.Show();
            if (_host.RunningSystem == NesCore.Systems.ConsoleSystem.SegaCd && MdCore.McdBiosFile.Mode != MdCore.McdBiosMode.BuiltIn) RestartConsole();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "Sega CD BIOS: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
