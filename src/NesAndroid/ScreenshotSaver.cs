using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Provider;

namespace NesAndroid;

/// <summary>Saves a 256x240 PNG screenshot to Pictures/NesEmu (MediaStore, API 29+) or the app's external pictures dir.</summary>
public static class ScreenshotSaver
{
    /// <summary>Returns a human-readable location, or throws.</summary>
    public static string Save(Context ctx, int[] argb, int w, int h, string baseName)
    {
        string safe = new string(baseName.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray());
        string name = $"{safe}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        using var bmp = Bitmap.CreateBitmap(argb, w, h, Bitmap.Config.Argb8888!)!;
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var values = new ContentValues();
            values.Put(MediaStore.IMediaColumns.DisplayName, name);
            values.Put(MediaStore.IMediaColumns.MimeType, "image/png");
            values.Put(MediaStore.IMediaColumns.RelativePath, Android.OS.Environment.DirectoryPictures + "/NesEmu");
            var uri = ctx.ContentResolver!.Insert(MediaStore.Images.Media.ExternalContentUri!, values) ?? throw new Java.IO.IOException("MediaStore insert failed");
            using (var os = ctx.ContentResolver.OpenOutputStream(uri) ?? throw new Java.IO.IOException("Cannot open output"))
                bmp.Compress(Bitmap.CompressFormat.Png!, 100, os);
            return "Pictures/NesEmu/" + name;
        }
        var dir = ctx.GetExternalFilesDir(Android.OS.Environment.DirectoryPictures)?.AbsolutePath ?? ctx.FilesDir!.AbsolutePath;
        Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, name);
        using (var fs = File.Create(path))
            bmp.Compress(Bitmap.CompressFormat.Png!, 100, fs);
        return path;
    }
}
