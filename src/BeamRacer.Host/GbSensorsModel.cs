using NesCore.Sensors;
using NesEmu.Video;

namespace NesEmu;

/// <summary>
/// Emulation &gt; Game Boy &gt; Camera, Tilt controls and the controller's motion sensor in both desktop apps: the texts, the
/// webcam list, and how the <see cref="GbSensorSettings"/> reach the host (the camera feed and the tilt input). The apps
/// decode a picture file themselves (their own image libraries) and hand its pixels to <see cref="Still"/>.
/// </summary>
public sealed class GbSensorsModel(EmulatorHost host, Settings settings)
{
    public const string CameraMenu = "Ca&mera";
    public const string CameraTip = "What the Game Boy Camera sees; the webcam is on only while a camera game takes pictures.";
    public const string WebcamItem = "&Webcam", PatternItem = "&Test pattern";
    public const string MirrorItem = "&Mirror the webcam picture", ReleaseItem = "&Switch the webcam off while minimised";
    public const string TiltItem = "&Tilt controls…";
    public const string TiltTip = "Keys, a stick or the mouse tilt Kirby Tilt 'n' Tumble and other tilt cartridges.";
    public const string MotionItem = "Tilt with the controller's &motion sensor";
    public const string MotionTip = "A PlayStation pad driving player 1 tilts the cartridge as you tilt it.";
    public const string LevelItem = "Set controller &level";
    public const string LevelTip = "Hold the controller the way you want to play, then choose this: that pose becomes level.";
    public const string InUseText = "Camera in use";
    public const string InUseTip = "A camera game is using the webcam. Pictures stay in the game's save memory.";
    public const string PickTitle = "Picture for the Game Boy Camera";
    public static readonly string[] PicturePatterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif"];
    public const string NoWebcamHere = "Windows only: use a picture file or the test pattern here";

    // the Tilt controls dialog
    public const string TiltTitle = "Tilt controls";
    public static readonly string[] TiltRows = ["Tilt up (top edge down)", "Tilt down", "Tilt left", "Tilt right", "Mouse tilts while held"];
    public const string TiltWaitText = "Press a key or mouse button…";
    public const string TiltKeyWaitText = "Press a key…"; // rows 0-3 take keys only; their tip says Esc and Delete
    public const string TiltKeyTip = "Click, then press a key. Esc cancels, Delete clears.";
    public const string TiltMouseTip = "The mouse tilts only while this button is held, not the left button. Esc cancels, Delete clears.";
    public const string StickLabel = "Controller stick", MaxGLabel = "Full tilt (g)", PixelsLabel = "Mouse travel for full tilt (px)";
    public static readonly string[] StickChoices = ["Right stick", "Left stick", "None"];
    public const string StickTip = "The stick that tilts the cartridge; None: keys and the mouse only.";
    public const string MaxGTip = "How strong a full key press or stick push tilts (0.1-2.0 g).";
    public const string PixelsTip = "How far the mouse moves for a full tilt (20-2000 px).";
    public const string TiltOkTip = "Keep these settings.", TiltCancelTip = "Close without changing anything.";

    /// <summary>The wait text of row <paramref name="row"/> (row 4, the mouse key, also takes mouse buttons).</summary>
    public static string TiltWaitTextFor(int row) => row == 4 ? TiltWaitText : TiltKeyWaitText;
    /// <summary>The tip of row <paramref name="row"/>: the mouse key's says what the mouse does.</summary>
    public static string TiltTipFor(int row) => row == 4 ? TiltMouseTip : TiltKeyTip;
    public static string BindText(Bind b) => b.IsNone ? "(none)" : b.Display;

    GbSensorSettings S => settings.GameBoySensors;

    /// <summary>The five tilt bindings as the dialog edits them (up, down, left, right, the mouse key).</summary>
    public Bind[] TiltBinds() => [Bind.Parse(S.TiltUp), Bind.Parse(S.TiltDown), Bind.Parse(S.TiltLeft), Bind.Parse(S.TiltRight), Bind.Parse(S.TiltMouseHold)];
    public int StickIndex => S.TiltStick switch { "left" => 1, "none" => 2, _ => 0 };

    /// <summary>The Tilt controls dialog's OK: the bindings, the stick (an index of <see cref="StickChoices"/>), the strength and the mouse travel.</summary>
    public void SetTilt(Bind[] binds, int stick, double maxG, int pixels)
    {
        ArgumentNullException.ThrowIfNull(binds);
        S.TiltUp = binds[0].ToString(); S.TiltDown = binds[1].ToString(); S.TiltLeft = binds[2].ToString(); S.TiltRight = binds[3].ToString();
        S.TiltMouseHold = binds[4].ToString();
        S.TiltStick = stick switch { 1 => "left", 2 => "none", _ => "right" };
        S.TiltMaxG = Math.Clamp(maxG, 0.1, 2.0);
        S.TiltMousePixels = Math.Clamp(pixels, 20, 2000);
        Changed(null);
    }

    /// <summary>The picture item: "Picture file: name…".</summary>
    public string PictureItem => "&Picture file" + (S.CameraImage.Length > 0 ? ": " + Path.GetFileName(S.CameraImage) : "") + "…";

    /// <summary>The webcams (listing switches none on); none off Windows.</summary>
    public static List<CameraDevice> Webcams()
    {
        if (!OperatingSystem.IsWindows()) return [];
        try { return MfCamera.Devices(); }
        catch (IOException) { return []; }
    }

    /// <summary>The device submenu's text for a list of webcams.</summary>
    public static string DevicesText(List<CameraDevice> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return list.Count switch { 0 => "Webcam device (none found)", 1 => "Webcam device: " + list[0].Name, _ => "Webcam &device" };
    }

    public bool IsDevice(CameraDevice d, List<CameraDevice> list)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(list);
        return S.CameraDevice == d.Id || (S.CameraDevice.Length == 0 && list.Count > 0 && ReferenceEquals(d, list[0]));
    }

    /// <summary>A picture's pixels (32-bit ARGB) as the camera's 128 x 112 greyscale picture.</summary>
    public static byte[] Still(ReadOnlySpan<int> argb, int width, int height)
    {
        var pic = new byte[PocketCameraSize.Width * PocketCameraSize.Height];
        CameraPicture.FromArgb(argb, width, height, false, pic, PocketCameraSize.Width, PocketCameraSize.Height);
        return pic;
    }

    /// <summary>Saves the settings and hands them to the host. <paramref name="loadStill"/> decodes the picture file (null:
    /// none or unreadable); without it the still stays as it is.</summary>
    public void Changed(Func<string, byte[]?>? loadStill)
    {
        settings.Save();
        Apply(loadStill);
    }

    /// <summary>Hands the camera and tilt settings to the host (the webcam closes when it is no longer the source).</summary>
    public void Apply(Func<string, byte[]?>? loadStill)
    {
        var kind = S.CameraSource switch { "image" => CameraSourceKind.ImageFile, "pattern" => CameraSourceKind.TestPattern, _ => CameraSourceKind.Camera };
        byte[]? still = loadStill == null ? host.CameraFeed.Still : S.CameraImage.Length == 0 || !File.Exists(S.CameraImage) ? null : loadStill(S.CameraImage);
        string? device = S.CameraDevice.Length == 0 ? null : S.CameraDevice;
        bool reopen = host.Webcam.DeviceId != device;
        lock (host.EmuLock)
        {
            host.CameraFeed.Kind = kind;
            host.CameraFeed.Still = still;
            host.CameraFeed.StillWidth = PocketCameraSize.Width;
            host.CameraFeed.StillHeight = PocketCameraSize.Height;
            host.CameraFeed.ResetNotices();
        }
        host.Webcam.DeviceId = device;
        host.Webcam.Mirror = S.CameraMirror;
        if (kind != CameraSourceKind.Camera || reopen) host.ReleaseCamera();
        var t = host.Tilt;
        t.Keys = new TiltInput.KeySet(Bind.Parse(S.TiltUp), Bind.Parse(S.TiltDown), Bind.Parse(S.TiltLeft), Bind.Parse(S.TiltRight));
        t.Stick = S.TiltStick switch { "left" => 1, "none" => 0, _ => 2 };
        t.MouseHold = new TiltInput.KeyHold(Bind.Parse(S.TiltMouseHold));
        t.MaxG = (float)Math.Clamp(S.TiltMaxG, 0.1, 2.0);
        t.MousePixels = Math.Clamp(S.TiltMousePixels, 20, 2000);
        host.PadMotion.Enabled = S.TiltControllerMotion;
        host.PadMotion.Gain = t.MaxG;
    }
}
