using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using NesCore.Sensors;

namespace NesAndroid;

/// <summary>Settings > Game Boy > Camera and Tilt: what the Game Boy Camera sees (the phone's camera, front or back, a chosen picture,
/// or the test pattern), the camera permission (asked when a camera game starts, with the reason), and the tilt sensor's level
/// position and sensitivity for MBC7 games.</summary>
public partial class MainActivity
{
    const int RequestCameraPicture = 98, RequestCameraPermission = 99;
    const string PrefCamSource = "cam_source", PrefCamFront = "cam_front", PrefCamMirror = "cam_mirror",
        PrefTiltLevelX = "tilt_level_x", PrefTiltLevelY = "tilt_level_y", PrefTiltSens = "tilt_sens";
    static readonly string[] CamSources = ["camera", "image", "pattern"];
    static readonly float[] TiltSensitivities = [0.5f, 1f, 1.5f, 2f];
    bool _askedCamera;

    string CameraPicturePath => System.IO.Path.Combine(FilesDir!.AbsolutePath, "camera_picture.bin");

    int ScreenRotation()
    {
        try { return (int)WindowManager!.DefaultDisplay!.Rotation; }
        catch (Java.Lang.Exception) { return 0; } // no display (in the background): upright
    }

    /// <summary>OnCreate: the camera and sensor objects and their settings.</summary>
    void InitSensors()
    {
        _host.Camera = new AndroidCamera(this, GbCore.Mbcs.PocketCamera.Width, GbCore.Mbcs.PocketCamera.Height) { DisplayRotation = ScreenRotation };
        _host.TiltSensor = new AndroidTilt(this) { DisplayRotation = ScreenRotation };
        _host.Motion = new AndroidMotion(this); // the Pokémon Mini's shake and rumble (MainActivity.Consoles.cs)
        ApplySensorPrefs();
    }

    void ApplySensorPrefs()
    {
        string src = Store.GetString(PrefCamSource, "camera") ?? "camera";
        var cam = _host.Camera!;
        cam.UseFront = Store.GetBoolean(PrefCamFront, true);
        cam.Mirror = Store.GetBoolean(PrefCamMirror, true);
        byte[]? still = null;
        try { if (File.Exists(CameraPicturePath)) still = File.ReadAllBytes(CameraPicturePath); }
        catch (IOException) { } // no picture: the test pattern stands in
        if (still != null && still.Length != GbCore.Mbcs.PocketCamera.Width * GbCore.Mbcs.PocketCamera.Height) still = null;
        lock (_host.EmuLock)
        {
            _host.CameraFeed.Kind = src switch { "image" => CameraSourceKind.ImageFile, "pattern" => CameraSourceKind.TestPattern, _ => CameraSourceKind.Camera };
            _host.CameraFeed.Still = still;
            _host.CameraFeed.StillWidth = GbCore.Mbcs.PocketCamera.Width;
            _host.CameraFeed.StillHeight = GbCore.Mbcs.PocketCamera.Height;
            _host.CameraFeed.ResetNotices();
        }
        var tilt = _host.TiltSensor!;
        tilt.Level = new TiltReading(Store.GetFloat(PrefTiltLevelX, 0f), Store.GetFloat(PrefTiltLevelY, 0f));
        tilt.Sensitivity = Store.GetFloat(PrefTiltSens, 1f);
    }

    void SetCameraPref(Action<ISharedPreferencesEditor> edit)
    {
        var ed = Store.Edit()!;
        edit(ed);
        ed.Apply();
        _host.Camera?.Close(); // the next picture opens the camera with the new choice
        ApplySensorPrefs();
    }

    void BindSensorRows()
    {
        Bind("gb-camera", () =>
        {
            Choice(RL, ["Phone camera", "Picture", "Test pattern"], () => Array.IndexOf(CamSources, Store.GetString(PrefCamSource, "camera")),
                i => SetCameraPref(e => e.PutString(PrefCamSource, CamSources[i])), help: RT);
            Choice("Which camera", ["Front", "Back"], () => Store.GetBoolean(PrefCamFront, true) ? 0 : 1, i => SetCameraPref(e => e.PutBoolean(PrefCamFront, i == 0)));
            Toggle("Mirror the front camera", () => Store.GetBoolean(PrefCamMirror, true), v => SetCameraPref(e => e.PutBoolean(PrefCamMirror, v)));
            Row(PanelButton("Choose picture…", Leave(PickCameraPicture)));
            Caption(() => (_host.CameraInUse ? "The camera is in use. " : "")
                + "The camera is only switched on while a camera game takes pictures. Pictures stay in the game's save memory; nothing is uploaded or saved anywhere else. "
                + "In netplay every player's game sees the test pattern.");
        }, [PrefCamSource, PrefCamFront, PrefCamMirror], reset: () => _host.Camera?.Close());
        Bind("gb-tilt", () =>
        {
            Label(RL + " (Kirby Tilt 'n' Tumble, Command Master)", RT);
            Row(PanelButton("Set current position as level", CalibrateTilt));
            Choice("Tilt sensitivity", ["0.5×", "1×", "1.5×", "2×"], () => Array.IndexOf(TiltSensitivities, Store.GetFloat(PrefTiltSens, 1f)),
                i => { Store.Edit()!.PutFloat(PrefTiltSens, TiltSensitivities[i])!.Apply(); ApplySensorPrefs(); });
            Caption(() => _host.TiltSensor?.Available == false ? "This device has no motion sensor: tilt games stay level."
                : "Hold the device the way you like to play and set that as level. The sensor is only on while a tilt game runs.");
        }, [PrefTiltSens, PrefTiltLevelX, PrefTiltLevelY]);
    }

    void CalibrateTilt()
    {
        var t = _host.TiltSensor;
        if (t == null) return;
        if (t.Current is not { } now)
        {
            Toast.MakeText(this, "Start a tilt game first: the sensor is only on while one runs.", ToastLength.Long)!.Show();
            return;
        }
        Store.Edit()!.PutFloat(PrefTiltLevelX, now.X)!.PutFloat(PrefTiltLevelY, now.Y)!.Apply();
        ApplySensorPrefs();
        Toast.MakeText(this, "Tilt: this position is now level", ToastLength.Short)!.Show();
    }

    void PickCameraPicture()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("image/*");
        try { StartActivityForResult(intent, RequestCameraPicture); }
        catch (Exception ex) when (ex is ActivityNotFoundException or Java.Lang.Exception) { Toast.MakeText(this, "Cannot open the picture picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleCameraPictureResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestCameraPicture) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try
        {
            using var s = ContentResolver!.OpenInputStream(data.Data) ?? throw new IOException("Cannot open the picture");
            using var bmp = BitmapFactory.DecodeStream(s) ?? throw new IOException("Not a picture this device can read");
            int w = bmp.Width, h = bmp.Height;
            if ((long)w * h > 64L << 20) throw new IOException("The picture is too large");
            var px = new int[w * h];
            bmp.GetPixels(px, 0, w, 0, 0, w, h);
            var pic = new byte[GbCore.Mbcs.PocketCamera.Width * GbCore.Mbcs.PocketCamera.Height];
            CameraPicture.FromArgb(px, w, h, false, pic, GbCore.Mbcs.PocketCamera.Width, GbCore.Mbcs.PocketCamera.Height);
            File.WriteAllBytes(CameraPicturePath, pic);
            Store.Edit()!.PutString(PrefCamSource, "image")!.Apply();
            ApplySensorPrefs();
            Toast.MakeText(this, "The Game Boy Camera now sees this picture", ToastLength.Short)!.Show();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "Picture: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }

    /// <summary>After a game was opened: a camera game set to use the phone's camera asks for the permission (once per run),
    /// saying why first. Without it the game sees the chosen picture or the test pattern.</summary>
    void AskCameraPermissionIfNeeded()
    {
        if (_askedCamera || !_host.GbActive || !_host.Gb.HasCamera || _host.CameraFeed.Kind != CameraSourceKind.Camera) return;
        if (_host.Camera?.Permitted != false) return;
        _askedCamera = true;
        new AlertDialog.Builder(this)!
            .SetTitle("Camera for the Game Boy Camera")!
            .SetMessage("This game takes pictures. BeamRacer uses your phone's camera only while the game takes them; pictures stay in the game's save memory and are never uploaded or saved anywhere else.\n\nWithout the camera, the game sees the test pattern (or a picture you choose in Menu > Game Boy).")!
            .SetPositiveButton("Continue", (_, _) => RequestPermissions([Android.Manifest.Permission.Camera], RequestCameraPermission))!
            .SetNegativeButton("Not now", (_, _) => { })!
            .Show();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (HandleCardboardPermission(requestCode, grantResults)) return; // MainActivity.Cardboard.cs
        if (requestCode != RequestCameraPermission) return;
        _host.Camera?.Close(); // forget an earlier "not allowed": the next picture opens the camera
        lock (_host.EmuLock) _host.CameraFeed.ResetNotices();
    }
}
