using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using NesCore.Sensors;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Emulation > Game Boy: camera and tilt (the shared GbSensorsModel): the menu is there; the test pattern and a picture file
// (a generated PNG, read through Avalonia's loader into the camera's 128 x 112 greyscale picture, dark and light halves
// kept) reach the camera feed, and a file that is no picture warns; the Tilt controls window binds a key, Esc keeps a key,
// Delete clears one, OK reaches the settings and the host's tilt; the motion sensor switch; a shot and tips. No webcam is
// opened (a test run gets no webcam).
static partial class SelfTest
{
    static void SensorChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string outDir)
    {
        var h = session.Host;
        var p = session.Settings.GameBoySensors;
        var menu = menus.SelectMany(m => m.All()).FirstOrDefault(n => n.Text == "Game Boy: camera and _tilt");
        Check(menu != null && menu.Items.Count == 4 && menu.Items[0].Items.Count == 7, "sensors: Emulation has the Game Boy camera and tilt menu");
        commands.SetCameraSource("pattern");
        Check(h.CameraFeed.Kind == CameraSourceKind.TestPattern && p.CameraSource == "pattern", "sensors: the test pattern is the camera's source");
        string png = Path.Combine(Path.GetFullPath(outDir), "avalonia-camera-picture.png");
        using (var wb = new WriteableBitmap(new PixelSize(64, 48), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul))
        {
            using (var fb = wb.Lock())
                for (int y = 0; y < 48; y++)
                    for (int x = 0; x < 64; x++)
                        System.Runtime.InteropServices.Marshal.WriteInt32(fb.Address + y * fb.RowBytes + x * 4, x < 32 ? unchecked((int)0xFF101010) : unchecked((int)0xFFF0F0F0));
            wb.Save(png);
        }
        string? warned = ui.Warning;
        commands.UseCameraImage(png);
        var still = h.CameraFeed.Still;
        bool halves = still != null && still.Length == 128 * 112 && still[56 * 128 + 10] < 80 && still[56 * 128 + 118] > 170;
        Check(h.CameraFeed.Kind == CameraSourceKind.ImageFile && halves && ReferenceEquals(ui.Warning, warned),
            $"sensors: a picture file becomes the camera's picture ({(still == null ? "none" : $"{still[56 * 128 + 10]} / {still[56 * 128 + 118]}")})");
        string bad = Path.Combine(Path.GetFullPath(outDir), "avalonia-not-a-picture.png");
        File.WriteAllText(bad, "not a picture");
        commands.UseCameraImage(bad);
        Check(h.CameraFeed.Still == null && ui.Warning?.StartsWith("This picture could not be read", StringComparison.Ordinal) == true, "sensors: a file that is no picture warns");
        commands.SetCameraSource("camera");

        bool motion = p.TiltControllerMotion;
        commands.ToggleTiltMotion();
        bool off = h.PadMotion.Enabled == !motion;
        commands.ToggleTiltMotion();
        Check(off && h.PadMotion.Enabled == motion, "sensors: the motion sensor switch reaches the host");

        var keep = (p.TiltUp, p.TiltDown, p.TiltLeft, p.TiltRight, p.TiltStick, p.TiltMaxG);
        var w = new TiltControlsWindow(commands.Sensors, session.Settings);
        w.Show();
        Pump();
        try
        {
            w.TestWait(0);
            bool waits = w.TestText(0) == GbSensorsModel.TiltKeyWaitText;
            w.KeyPress(Key.U, RawInputModifiers.None, PhysicalKey.U, "u");
            w.TestWait(1);
            w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            w.TestWait(2);
            w.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            Pump();
            Check(waits && w.TestText(0) == "U" && w.TestText(1) == GbSensorsModel.BindText(Bind.Parse(keep.TiltDown)) && w.TestText(2) == "(none)",
                $"sensors: a tilt key binds, Esc keeps one, Delete clears one ({w.TestText(0)}, {w.TestText(1)}, {w.TestText(2)})");
            w.Stick.SelectedIndex = 1;
            w.MaxG.Value = 1.5m;
            using (var shot = Shot(w, "avalonia-tilt-controls")) Check(shot != null && DarkCorner(shot), "sensors: the Tilt controls window is drawn in the dark theme");
            TipsAudit(w, "Tilt controls");
            w.TestOk();
        }
        finally { w.Close(); }
        Check(Bind.Parse(p.TiltUp).Equals(Bind.Key('U')) && p.TiltLeft.Length == 0 && p.TiltStick == "left" && Math.Abs(p.TiltMaxG - 1.5) < 1e-9 && h.Tilt.Keys.Up.Equals(Bind.Key('U')) && h.Tilt.Stick == 1,
            $"sensors: OK keeps the tilt controls and the host follows ({p.TiltUp}, {p.TiltStick}, {p.TiltMaxG})");
        (p.TiltUp, p.TiltDown, p.TiltLeft, p.TiltRight, p.TiltStick, p.TiltMaxG) = keep;
        commands.ApplySensors();
    }
}
