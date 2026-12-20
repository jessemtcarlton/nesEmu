using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.OS;
using Android.Views;
using NesCore.Sensors;

namespace NesAndroid;

/// <summary>
/// The phone's camera (Camera2, part of the platform) as a camera game's picture source. Opened on the first
/// <see cref="TryCapture"/> (a game asked for a picture) and only with the CAMERA permission, which the activity asks for when a
/// camera game starts; frames arrive on a thread of their own through a small YUV ImageReader and the latest one is kept as a
/// greyscale picture, turned upright for the screen and mirrored for the front camera if wanted. <see cref="Close"/> releases
/// the camera (game closed, app in the background). Pictures are kept in this object and, once a game takes one, in the game's
/// save memory: nothing is uploaded or written anywhere else.
/// </summary>
public sealed class AndroidCamera(Context context, int width, int height) : ICameraSource
{
    readonly object _lock = new();
    readonly byte[] _latest = new byte[width * height];
    bool _have;
    HandlerThread? _thread;
    CameraDevice? _device;
    CameraCaptureSession? _session;
    ImageReader? _reader;
    volatile bool _opening;
    volatile string? _problem;
    /// <summary>Opening failed (not for want of permission): no retry until <see cref="Close"/>.</summary>
    volatile bool _failed;
    int _sensorOrientation;
    bool _front;
    byte[] _plane = [];
    readonly byte[] _pic = new byte[width * height];

    /// <summary>Use the front (selfie) camera; false = the back camera.</summary>
    public volatile bool UseFront = true;
    /// <summary>Mirror the front camera's picture (moves like a mirror).</summary>
    public volatile bool Mirror = true;
    /// <summary>The screen's rotation in quarter turns (Surface.ROTATION_*), from the activity.</summary>
    public Func<int> DisplayRotation = () => 0;

    public string? Problem => _problem;

    /// <summary>The camera is open (the "camera in use" mark).</summary>
    public bool Running => _device != null;

    /// <summary>The app may use the camera.</summary>
    public bool Permitted => context.CheckSelfPermission(Android.Manifest.Permission.Camera) == Permission.Granted;

    public bool TryCapture(Span<byte> luminance, int w, int h)
    {
        if (w != width || h != height) return false;
        if (!_opening && _device == null && !_failed) Open();
        lock (_lock)
        {
            if (!_have) return false;
            _latest.CopyTo(luminance);
            return true;
        }
    }

    void Open()
    {
        if (!Permitted) { _problem = "BeamRacer is not allowed to use the camera (Android settings > Apps > BeamRacer > Permissions)"; return; }
        _problem = null;
        _opening = true;
        try
        {
            var mgr = (CameraManager)context.GetSystemService(Context.CameraService)!;
            string? id = null;
            Android.Util.Size? size = null;
            bool front = UseFront;
            foreach (var cid in mgr.GetCameraIdList())
            {
                var ch = mgr.GetCameraCharacteristics(cid);
                bool isFront = ch.Get(CameraCharacteristics.LensFacing) is Java.Lang.Integer f && f.IntValue() == (int)LensFacing.Front;
                if (id != null && isFront != front) continue;
                if (ch.Get(CameraCharacteristics.ScalerStreamConfigurationMap) is not StreamConfigurationMap map) continue;
                // the smallest YUV size that still covers the picture (the picture is tiny: less to copy per frame)
                Android.Util.Size? best = null;
                foreach (var s in map.GetOutputSizes((int)ImageFormatType.Yuv420888) ?? [])
                    if (s.Width >= width * 2 && s.Height >= height * 2 && (best == null || s.Width * s.Height < best.Width * best.Height)) best = s;
                if (best == null) continue;
                id = cid; size = best; _front = isFront;
                _sensorOrientation = ch.Get(CameraCharacteristics.SensorOrientation) is Java.Lang.Integer o ? o.IntValue() : 0;
                if (isFront == front) break;
            }
            if (id == null || size == null) { Failed("this device has no usable camera"); return; }
            _thread = new HandlerThread("Camera");
            _thread.Start();
            var handler = new Handler(_thread.Looper!);
            _reader = ImageReader.NewInstance(size.Width, size.Height, ImageFormatType.Yuv420888, 2);
            _reader.SetOnImageAvailableListener(new ImageListener(this), handler);
            mgr.OpenCamera(id, new DeviceCallback(this, handler), handler);
        }
        catch (Exception e) when (e is CameraAccessException or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException or Java.Lang.IllegalStateException)
        {
            Failed("the camera could not be opened (" + e.Message + ")");
        }
    }

    /// <summary>Releases the camera; the next picture a game takes opens it again (and retries after a failure).</summary>
    public void Close()
    {
        Shutdown();
        _failed = false;
        _problem = null;
    }

    void Shutdown()
    {
        lock (_lock)
        {
            try { _session?.Close(); } catch (Java.Lang.Exception) { } // already closed by the system: nothing to release
            try { _device?.Close(); } catch (Java.Lang.Exception) { }
            try { _reader?.Close(); } catch (Java.Lang.Exception) { }
            _thread?.QuitSafely();
            _session = null; _device = null; _reader = null; _thread = null;
            _have = false;
            _opening = false;
        }
    }

    void Opened(CameraDevice device, Handler handler)
    {
        lock (_lock)
        {
            if (!_opening || _reader == null) { device.Close(); return; }
            _device = device;
            try
            {
#pragma warning disable CA1422, CS0618 // CreateCaptureSession(list) is replaced by SessionConfiguration on API 28+, but minSdk is 24
                device.CreateCaptureSession(new List<Surface> { _reader.Surface! }, new SessionCallback(this, handler), handler);
#pragma warning restore CA1422, CS0618
            }
            catch (Exception e) when (e is CameraAccessException or Java.Lang.IllegalStateException)
            {
                _problem = "the camera could not start (" + e.Message + ")";
                _failed = true;
            }
        }
    }

    void Configured(CameraCaptureSession session, Handler handler)
    {
        lock (_lock)
        {
            if (_device == null || _reader == null) { session.Close(); return; }
            _session = session;
            try
            {
                var req = _device.CreateCaptureRequest(CameraTemplate.Preview);
                req.AddTarget(_reader.Surface!);
                session.SetRepeatingRequest(req.Build(), null, handler);
            }
            catch (Exception e) when (e is CameraAccessException or Java.Lang.IllegalStateException)
            {
                _problem = "the camera could not start (" + e.Message + ")";
                _failed = true;
            }
        }
    }

    void Failed(string why)
    {
        _problem = why;
        _failed = true;
        Shutdown();
    }

    void ImageReady(ImageReader reader)
    {
        Image? img;
        try { img = reader.AcquireLatestImage(); }
        catch (Java.Lang.IllegalStateException) { return; } // the reader was closed (camera released) or is full: skip the frame
        if (img == null) return;
        try
        {
            var planes = img.GetPlanes();
            if (planes == null || planes.Length == 0) return;
            var y = planes[0];
            var buf = y.Buffer!;
            int n = buf.Remaining();
            if (_plane.Length != n) _plane = new byte[n];
            buf.Get(_plane);
            int deg = (DisplayRotation() & 3) * 90;
            int rotation = _front ? (_sensorOrientation + deg) % 360 : (_sensorOrientation - deg + 360) % 360;
            try { CameraPicture.FromLuma(_plane, img.Width, img.Height, y.RowStride, y.PixelStride, _front && Mirror, rotation, _pic, width, height); }
            catch (ArgumentException) { return; } // a frame smaller than it says: skip it
            foreach (var p in planes) p.Dispose();
        }
        catch (Java.Lang.IllegalStateException) { return; } // the image was closed under us (camera released)
        finally
        {
            img.Close(); // Dispose only drops the managed peer; Close gives the buffer back to the reader
            img.Dispose();
        }
        lock (_lock)
        {
            if (_device == null) return;
            _pic.CopyTo(_latest, 0);
            _have = true;
            _opening = false;
        }
    }

    sealed class ImageListener(AndroidCamera cam) : Java.Lang.Object, ImageReader.IOnImageAvailableListener
    {
        public void OnImageAvailable(ImageReader? reader) { if (reader != null) cam.ImageReady(reader); }
    }

    sealed class DeviceCallback(AndroidCamera cam, Handler handler) : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera) => cam.Opened(camera, handler);
        public override void OnDisconnected(CameraDevice camera) { camera.Close(); cam.Failed("another app took the camera"); }
        public override void OnError(CameraDevice camera, CameraError error) { camera.Close(); cam.Failed("the camera reported an error (" + error + ")"); }
    }

    sealed class SessionCallback(AndroidCamera cam, Handler handler) : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session) => cam.Configured(session, handler);
        public override void OnConfigureFailed(CameraCaptureSession session) => cam.Failed("the camera could not be set up");
    }
}
