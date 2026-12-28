using Avalonia.Media.Imaging;
using Avalonia.Platform;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Emulation > Game Boy: the Camera (webcam on Windows, a picture file or the test pattern; which webcam; mirrored; off while
// minimised), Tilt controls, the controller's motion sensor and Set level, as the Windows app's MainForm.GameBoySensors.cs,
// over the shared GbSensorsModel. A picture file is decoded with Avalonia's image loader.
sealed partial class AppCommands
{
    GbSensorsModel? _sensors;
    public GbSensorsModel Sensors => _sensors ??= new GbSensorsModel(Host, session.Settings);
    GbSensorSettings SensorPrefs => session.Settings.GameBoySensors;

    /// <summary>Hands the camera and tilt settings to the host (at start and after each change).</summary>
    public void ApplySensors() => Sensors.Apply(LoadStill);

    void SensorsChanged() => Sensors.Changed(LoadStill);

    public void SetCameraSource(string source) { SensorPrefs.CameraSource = source; SensorsChanged(); }
    public void SetCameraDevice(string id) { SensorPrefs.CameraDevice = id; SensorsChanged(); }
    public void ToggleCameraMirror() { SensorPrefs.CameraMirror = !SensorPrefs.CameraMirror; SensorsChanged(); }
    public void ToggleCameraRelease() { SensorPrefs.ReleaseCameraWhenMinimised = !SensorPrefs.ReleaseCameraWhenMinimised; SensorsChanged(); }
    public void ToggleTiltMotion() { SensorPrefs.TiltControllerMotion = !SensorPrefs.TiltControllerMotion; SensorsChanged(); }

    /// <summary>Camera &gt; Picture file: the picture a camera game sees; a file that cannot be read says so.</summary>
    public async void PickCameraImage()
    {
        string? path = await ui.PickFile(GbSensorsModel.PickTitle, [("Pictures", GbSensorsModel.PicturePatterns)], null).ConfigureAwait(true);
        if (path != null) UseCameraImage(path);
    }

    /// <summary>A picture file as the camera's source (the menu, the selftest).</summary>
    public void UseCameraImage(string path)
    {
        SensorPrefs.CameraImage = path;
        SensorPrefs.CameraSource = "image";
        SensorsChanged();
        if (Host.CameraFeed.Still == null) ui.Warn("BeamRacer", "This picture could not be read:\n\n" + path);
    }

    /// <summary>A picture file as the camera's 128 x 112 greyscale picture, or null when it cannot be read.</summary>
    internal static byte[]? LoadStill(string path)
    {
        try
        {
            using var bmp = new Bitmap(path);
            int w = bmp.PixelSize.Width, h = bmp.PixelSize.Height;
            if (w <= 0 || h <= 0 || (long)w * h > 64L << 20) return null;
            // drawn into a BGRA bitmap of its own: whatever the file's format, the pixels come out as 32-bit ARGB words
            using var rgba = new WriteableBitmap(bmp.PixelSize, new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            var argb = new int[w * h];
            using (var fb = rgba.Lock())
            {
                bmp.CopyPixels(fb, AlphaFormat.Unpremul);
                for (int y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(fb.Address + y * fb.RowBytes, argb, y * w, w);
            }
            return GbSensorsModel.Still(argb, w, h);
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException or InvalidOperationException or UnauthorizedAccessException) { return null; }
    }
}
