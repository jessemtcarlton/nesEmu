using System.Runtime.InteropServices;
using NesCore.Sensors;
using static NesEmu.Video.MediaFoundation;

namespace NesEmu.Video;

/// <summary>A video capture device Windows offers (webcam): its name and the symbolic link that identifies it.</summary>
public sealed record CameraDevice(string Name, string Id);

/// <summary>
/// A webcam through Media Foundation, as a camera game's picture source: the device is opened on the first
/// <see cref="TryCapture"/> (a game asked for a picture), a thread of its own reads frames with a source reader (converted to RGB32
/// by Media Foundation's video processor) and keeps the latest one as a small greyscale picture, and <see cref="Stop"/> closes the
/// device (game closed, window minimised). Nothing is saved or sent anywhere: the picture lives in this object and, once a game
/// takes it, in the game's own save memory.
/// When Windows refuses access (Settings &gt; Privacy &amp; security &gt; Camera) or there is no camera, <see cref="Problem"/> says
/// so and <see cref="TryCapture"/> returns false; the camera feed then shows the chosen picture or the test pattern.
/// </summary>
public sealed unsafe class MfCamera : IHostCamera
{
    [DllImport("mf.dll")] static extern int MFEnumDeviceSources(IntPtr attributes, out IntPtr activates, out uint count);
    [DllImport("mfreadwrite.dll")] static extern int MFCreateSourceReaderFromMediaSource(IntPtr source, IntPtr attributes, out IntPtr reader);
    [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr p);

    static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE = new("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3");
    static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID = new("8ac3587a-4ae7-42d8-99e0-0a6013eef90f");
    static readonly Guid MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME = new("60d0e559-52f8-4fa2-bbce-acdb34a8ec01");
    static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK = new("58f0aad8-22bf-4f8a-bb3d-d2c4978c6e2f");
    static readonly Guid MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00AA00389B71");
    static readonly Guid IID_IMFMediaSource = new("279a808d-aec7-40c8-9c6b-a6b492c78a66");
    const int E_ACCESSDENIED = unchecked((int)0x80070005);

    /// <summary>The picture size games get (the Game Boy Camera's 128 x 112).</summary>
    readonly int _width, _height;
    readonly object _lock = new();
    /// <summary>Latest picture (under _lock) and whether there is one.</summary>
    readonly byte[] _latest;
    bool _have;
    Thread? _thread;
    volatile bool _stop;
    volatile string? _problem;

    /// <summary>Symbolic link of the device to open; null or unknown = the first one.</summary>
    public volatile string? DeviceId;
    /// <summary>Mirror the picture left to right (a selfie view: the picture moves like a mirror).</summary>
    public volatile bool Mirror = true;

    public MfCamera(int width, int height)
    {
        _width = width; _height = height;
        _latest = new byte[width * height];
    }

    volatile bool _open;

    /// <summary>The device is open and delivering pictures (the "camera in use" indicator).</summary>
    public bool Running => _open;
    string? IHostCamera.DeviceId { get => DeviceId; set => DeviceId = value; }
    bool IHostCamera.Mirror { get => Mirror; set => Mirror = value; }

    public string? Problem => _problem;

    public bool TryCapture(Span<byte> luminance, int width, int height)
    {
        if (width != _width || height != _height) return false;
        if (_thread == null && _problem == null) Start();
        lock (_lock)
        {
            if (!_have) return false;
            _latest.CopyTo(luminance);
            return true;
        }
    }

    /// <summary>Opens the device on a thread of its own (returns at once).</summary>
    void Start()
    {
        var previous = _previous;
        previous?.Join(0);
        if (previous is { IsAlive: true }) return; // still closing the device: try again at the next picture
        _previous = null;
        _stop = false;
        _thread = new Thread(Run) { IsBackground = true, Name = "Webcam" };
        _thread.Start();
    }

    /// <summary>Closes the device without waiting (safe under the emulation lock): the capture thread finishes its read and closes
    /// it. The next <see cref="TryCapture"/> opens it again (and retries after a problem), once the old thread is done.</summary>
    public void Stop()
    {
        var t = _thread;
        _problem = null;
        if (t == null) return;
        _stop = true;
        _previous = t;
        _thread = null;
        lock (_lock) _have = false;
    }

    Thread? _previous;

    /// <summary>Closes the device and waits for it (app exit).</summary>
    public void Dispose()
    {
        Stop();
        _previous?.Join(2000);
    }

    /// <summary>Video capture devices Windows offers, without opening any of them.</summary>
    public static List<CameraDevice> Devices()
    {
        var list = new List<CameraDevice>();
        bool com = Enter();
        try { Enumerate((activate, name, id) => { list.Add(new CameraDevice(name, id)); return false; }); }
        finally { Leave(com); }
        return list;
    }

    /// <summary>Calls <paramref name="each"/> for every capture device's activation object until it returns true (it may keep
    /// the object by AddRef: the caller releases the rest).</summary>
    static void Enumerate(Func<IntPtr, string, string, bool> each)
    {
        Check(MFCreateAttributes(out var attrs, 1), "MFCreateAttributes");
        IntPtr array = IntPtr.Zero;
        uint count = 0;
        try
        {
            SetGuid(attrs, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID);
            Check(MFEnumDeviceSources(attrs, out array, out count), "MFEnumDeviceSources");
            bool done = false;
            for (uint i = 0; i < count; i++)
            {
                var act = ((IntPtr*)array)[i];
                if (!done) done = each(act, GetString(act, MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME) ?? "Camera", GetString(act, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK) ?? "");
                Release(ref act);
            }
        }
        finally
        {
            if (array != IntPtr.Zero) CoTaskMemFree(array);
            Release(ref attrs);
        }
    }

    /// <summary>IMFAttributes.GetAllocatedString (slot 13).</summary>
    static string? GetString(IntPtr a, Guid key)
    {
        char* s; uint len;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, char**, uint*, int>)(*(IntPtr**)a)[13])(a, &key, &s, &len);
        if (hr < 0 || s == null) return null;
        try { return new string(s, 0, (int)len); }
        finally { CoTaskMemFree((IntPtr)s); }
    }

    static void AddRef(IntPtr p) => _ = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)(*(IntPtr**)p)[1])(p);

    void Run()
    {
        bool com;
        try { com = Enter(); }
        catch (IOException e) { _problem = "Media Foundation is not available (" + e.Message + ")"; return; }
        IntPtr activate = IntPtr.Zero, source = IntPtr.Zero, reader = IntPtr.Zero, attrs = IntPtr.Zero, type = IntPtr.Zero;
        try
        {
            string? want = DeviceId;
            IntPtr first = IntPtr.Zero, chosen = IntPtr.Zero;
            Enumerate((act, _, id) =>
            {
                if (first == IntPtr.Zero) { AddRef(act); first = act; }
                if (want != null && id == want) { AddRef(act); chosen = act; return true; }
                return false;
            });
            if (chosen != IntPtr.Zero) { activate = chosen; Release(ref first); }
            else activate = first;
            if (activate == IntPtr.Zero) { _problem = "no camera was found"; return; }

            // IMFActivate.ActivateObject (slot 33): the media source; Windows asks for camera permission here
            var iid = IID_IMFMediaSource;
            IntPtr src;
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)(*(IntPtr**)activate)[33])(activate, &iid, &src);
            if (hr == E_ACCESSDENIED) { _problem = "Windows does not let apps use the camera (Settings > Privacy & security > Camera)"; return; }
            if (hr < 0) { _problem = $"the camera could not be opened (error 0x{hr:X8}; is another program using it?)"; return; }
            source = src;
            Check(MFCreateAttributes(out attrs, 1), "MFCreateAttributes");
            SetUInt32(attrs, MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, 1);
            hr = MFCreateSourceReaderFromMediaSource(source, attrs, out reader);
            if (hr < 0) { _problem = $"the camera could not be read (error 0x{hr:X8})"; return; }
            Check(MFCreateMediaType(out type), "MFCreateMediaType");
            SetGuid(type, MF_MT_MAJOR_TYPE, MFMediaType_Video);
            SetGuid(type, MF_MT_SUBTYPE, MFVideoFormat_RGB32);
            hr = SetCurrentMediaType(reader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, type);
            if (hr < 0) { _problem = $"the camera's picture format is not supported (error 0x{hr:X8})"; return; }
            Check(GetCurrentMediaType(reader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, out var cur), "GetCurrentMediaType");
            int w, h, stride;
            try
            {
                Check(GetUInt64(cur, MF_MT_FRAME_SIZE, out ulong size), "frame size");
                w = (int)(size >> 32); h = (int)(uint)size;
                stride = GetUInt32(cur, MF_MT_DEFAULT_STRIDE, out uint st) >= 0 ? (int)st : w * 4;
            }
            finally { Release(ref cur); }
            if (w <= 0 || h <= 0 || w > 8192 || h > 8192) { _problem = "the camera reports an unusable picture size"; return; }
            var upright = new byte[w * 4 * h];
            var pic = new byte[_width * _height];
            while (!_stop)
            {
                hr = ReadSample(reader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, out uint flags, out _, out var sample);
                if (hr == E_ACCESSDENIED) { _problem = "Windows took the camera away (Settings > Privacy & security > Camera)"; break; }
                if (hr < 0) { _problem = $"the camera stopped (error 0x{hr:X8})"; break; }
                if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0) { _problem = "the camera stopped"; break; }
                if (sample == IntPtr.Zero) continue;
                try
                {
                    Check(ConvertToContiguousBuffer(sample, out var buf), "ConvertToContiguousBuffer");
                    try
                    {
                        Check(Lock(buf, out byte* p, out _, out uint len), "Lock");
                        try
                        {
                            int abs = Math.Abs(stride);
                            if ((long)abs * h > len || abs < w * 4) continue;
                            // a negative stride is a bottom-up picture: copy the rows upright
                            for (int y = 0; y < h; y++)
                                new ReadOnlySpan<byte>(p + (long)(stride < 0 ? h - 1 - y : y) * abs, w * 4).CopyTo(upright.AsSpan(y * w * 4));
                        }
                        finally { _ = Unlock(buf); }
                    }
                    finally { Release(ref buf); }
                }
                finally { Release(ref sample); }
                CameraPicture.FromBgra32(upright, w, h, w * 4, Mirror, pic, _width, _height);
                _open = true;
                lock (_lock) { if (_stop) break; pic.CopyTo(_latest, 0); _have = true; }
            }
        }
        catch (IOException e) { _problem = "the camera failed: " + e.Message; }
        finally
        {
            Release(ref type);
            Release(ref reader);
            if (source != IntPtr.Zero)
            {
                // IMFMediaSource.Shutdown (slot 12) releases the device for other programs at once
                _ = ((delegate* unmanaged[Stdcall]<IntPtr, int>)(*(IntPtr**)source)[12])(source);
                Release(ref source);
            }
            if (activate != IntPtr.Zero)
            {
                _ = ((delegate* unmanaged[Stdcall]<IntPtr, int>)(*(IntPtr**)activate)[34])(activate); // IMFActivate.ShutdownObject
                Release(ref activate);
            }
            Release(ref attrs);
            Leave(com);
            _open = false;
            if (_problem != null) lock (_lock) _have = false;
        }
    }
}
