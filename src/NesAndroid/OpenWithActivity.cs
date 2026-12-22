using Android.Content;

namespace NesAndroid;

/// <summary>
/// "Open with BeamRacer" from a file manager: the way games reach the app on TVs that have no system file picker (most
/// Google TV / Android TV devices). It only hands the file on to the running <see cref="MainActivity"/> (or starts it), so
/// there is never a second emulator, and closes. The read permission the file manager granted travels with the hand-over.
/// </summary>
[Activity(Exported = true, NoHistory = true, ExcludeFromRecents = true, Theme = "@android:style/Theme.Translucent.NoTitleBar")]
[IntentFilter(new[] { Intent.ActionView }, Categories = new[] { Intent.CategoryDefault }, DataSchemes = new[] { "content", "file" },
    DataMimeTypes = new[] { "application/octet-stream", "application/zip", "application/x-zip-compressed", "application/x-nes-rom",
        "application/x-gameboy-rom", "application/x-gameboy-color-rom", "application/x-gba-rom", "application/x-snes-rom",
        "application/x-genesis-rom", "application/x-sms-rom", "application/x-gamegear-rom", "application/x-pc-engine-rom",
        "audio/x-nsf" })]
public sealed class OpenWithActivity : Activity
{
    /// <summary>The extra that marks MainActivity's intent as a game to open.</summary>
    public const string ExtraOpen = "open_with";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (Intent?.Data is { } uri)
        {
            var i = new Intent(this, typeof(MainActivity));
            i.SetData(uri);
            i.PutExtra(ExtraOpen, true);
            // the existing game screen gets it (OnNewIntent) with whatever was above it closed; else a new one starts
            i.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop | ActivityFlags.GrantReadUriPermission);
            StartActivity(i);
        }
        Finish();
    }
}
