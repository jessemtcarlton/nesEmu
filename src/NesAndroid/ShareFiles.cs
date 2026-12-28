using Android.Content;
using Android.Database;
using Android.OS;

namespace NesAndroid;

/// <summary>
/// Hands a file the app made (a WAV, VGM or NSF export, a chip log, a trace) to the share sheet: the file is written under the
/// app's cache folder "share", and <see cref="ShareProvider"/> serves it read-only to the app the user picks, for that one share.
/// </summary>
public static class ShareFiles
{
    /// <summary>The folder shared files are written to (made when missing).</summary>
    public static string Folder(Context c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var dir = Path.Combine(c.CacheDir!.AbsolutePath, "share");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Writes <paramref name="bytes"/> as <paramref name="name"/> in the share folder and opens the share sheet for it.</summary>
    public static void Share(Activity a, string name, byte[] bytes, string mime, string title)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(bytes);
        string path = Path.Combine(Folder(a), Path.GetFileName(name));
        File.WriteAllBytes(path, bytes);
        SharePath(a, path, mime, title);
    }

    /// <summary>Opens the share sheet for a file already in the share folder.</summary>
    public static void SharePath(Activity a, string path, string mime, string title)
    {
        ArgumentNullException.ThrowIfNull(a);
        var uri = Android.Net.Uri.Parse("content://" + ShareProvider.Authority(a) + "/" + Android.Net.Uri.Encode(Path.GetFileName(path)))!;
        var send = new Intent(Intent.ActionSend);
        send.SetType(mime);
        send.PutExtra(Intent.ExtraStream, uri);
        send.PutExtra(Intent.ExtraSubject, Path.GetFileName(path));
        send.ClipData = ClipData.NewRawUri(Path.GetFileName(path), uri);
        send.AddFlags(ActivityFlags.GrantReadUriPermission);
        try { a.StartActivity(Intent.CreateChooser(send, title)); }
        catch (ActivityNotFoundException) { Android.Widget.Toast.MakeText(a, "No app on this device takes the file", Android.Widget.ToastLength.Long)!.Show(); }
    }
}

/// <summary>Serves the files of <see cref="ShareFiles.Folder"/> read-only to an app the share sheet granted one to (no other file,
/// no writing, not exported: only a granted URI opens).</summary>
[ContentProvider(["io.github.jessemtcarlton.beamracer.share"], Exported = false, GrantUriPermissions = true)]
public sealed class ShareProvider : ContentProvider
{
    /// <summary>The provider's authority (the application id and ".share").</summary>
    public static string Authority(Context c) => c.PackageName + ".share";

    string? FileOf(Android.Net.Uri? uri)
    {
        var name = uri?.LastPathSegment;
        if (string.IsNullOrEmpty(name) || Context == null) return null;
        name = Path.GetFileName(name); // no folders: only the share folder's own files
        var path = Path.Combine(ShareFiles.Folder(Context), name);
        return File.Exists(path) ? path : null;
    }

    public override bool OnCreate() => true;

    public override ParcelFileDescriptor? OpenFile(Android.Net.Uri uri, string mode)
    {
        if (mode != "r") throw new Java.Lang.SecurityException("Read only");
        var path = FileOf(uri) ?? throw new Java.IO.FileNotFoundException(uri?.ToString());
        return ParcelFileDescriptor.Open(new Java.IO.File(path), ParcelFileMode.ReadOnly);
    }

    public override string? GetType(Android.Net.Uri uri) => Path.GetExtension(FileOf(uri) ?? "").ToLowerInvariant() switch
    {
        ".wav" => "audio/wav",
        ".txt" => "text/plain",
        _ => "application/octet-stream",
    };

    public override ICursor? Query(Android.Net.Uri uri, string[]? projection, string? selection, string[]? selectionArgs, string? sortOrder)
    {
        var path = FileOf(uri);
        if (path == null) return null;
        var c = new MatrixCursor([Android.Provider.IOpenableColumns.DisplayName, Android.Provider.IOpenableColumns.Size]);
        c.AddRow(new Java.Lang.Object[] { new Java.Lang.String(Path.GetFileName(path)), Java.Lang.Long.ValueOf(new FileInfo(path).Length) });
        return c;
    }

    public override Android.Net.Uri? Insert(Android.Net.Uri uri, ContentValues? values) => null;
    public override int Delete(Android.Net.Uri uri, string? selection, string[]? selectionArgs) => 0;
    public override int Update(Android.Net.Uri uri, ContentValues? values, string? selection, string[]? selectionArgs) => 0;
}
