using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using NesCore.Vr;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using static NesEmu.Vr.OpenXr;

namespace NesEmu.Vr;

/// <summary>
/// The OpenXR runtime behind <see cref="IXrRuntime"/>: XR_KHR_D3D11_enable with a Direct3D 11 device of its own on the adapter
/// the runtime asks for, and nothing drawn by shaders: the picture, the TV frame and the dim room's wall are quad composition
/// layers the runtime's compositor places (the picture per eye for 3-D content: two quads with eye visibility left and right),
/// over a background projection layer of one flat colour (a 16x16 image). Each new game picture is one texture upload; the
/// frame and the wall are uploaded once (static swapchains). Runs on the VR thread only.
/// </summary>
sealed unsafe class OpenXrRuntime : IXrRuntime
{
    /// <summary>What the next frames show (set by the VR thread before <see cref="Frame"/>).</summary>
    public VrScene Scene { get; } = new();

    IntPtr _lib;
    delegate* unmanaged<ulong, byte*, IntPtr*, int> _gipa;
    ulong _instance, _system, _session, _local, _view, _actionSet, _menuAction;
    ulong _leftHand, _rightHand;
    ID3D11Device? _dev;
    ID3D11DeviceContext? _ctx;
    long _format;
    bool _rgba, _linear;
    Chain? _screen, _frame, _wall, _background;
    long _frameVersion = -1;
    bool _wallMade, _backgroundDim;
    bool _recenter = true;
    VrPose _head = VrPose.Identity;
    readonly VrPicture _picture = new();
    uint[] _scaled = [], _upload = [];
    int _screenW, _screenH;
    bool _screenStereo;
    bool _menuWasDown;

    public string? Error { get; private set; }
    public string RuntimeName { get; private set; } = "";

    /// <summary>One swapchain and its images (wrapped with a reference of our own: disposing releases only that).</summary>
    sealed class Chain : IDisposable
    {
        public ulong Handle;
        public int Width, Height;
        public ID3D11Texture2D[] Images = [];
        public void Dispose() { foreach (var t in Images) t.Dispose(); Images = []; }
    }

    // ------------------------------------------------------------------ loading and the instance

    /// <summary>Entry points of the current instance, looked up once each.</summary>
    readonly Dictionary<string, IntPtr> _fns = new(StringComparer.Ordinal);

    IntPtr Fn(string name)
    {
        if (!_fns.TryGetValue(name, out IntPtr f))
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes(name + "\0");
            fixed (byte* n = bytes)
            {
                int r = _gipa(_instance, n, &f);
                if (r < 0 || f == IntPtr.Zero) throw new XrException(name + ": " + ResultName(r), r);
            }
            _fns[name] = f;
        }
        return f;
    }

    /// <summary>xrGetInstanceProcAddr from the loader next to the app, else straight from the active runtime.</summary>
    bool LoadEntry()
    {
        if (_gipa != null) return true;
        string loader = Path.Combine(AppContext.BaseDirectory, "openxr_loader.dll");
        if (NativeLibrary.TryLoad(loader, out _lib) && NativeLibrary.TryGetExport(_lib, "xrGetInstanceProcAddr", out var gipa))
        {
            _gipa = (delegate* unmanaged<ulong, byte*, IntPtr*, int>)gipa;
            return true;
        }
        // no loader: the runtime manifest named by XR_RUNTIME_JSON or the registry's ActiveRuntime (OpenXR loader specification)
        string? manifest = Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
        if (string.IsNullOrEmpty(manifest))
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Khronos\OpenXR\1"))
                manifest = key?.GetValue("ActiveRuntime") as string;
        if (string.IsNullOrEmpty(manifest) || !File.Exists(manifest)) return false;
        string? library;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(manifest));
            library = doc.RootElement.GetProperty("runtime").GetProperty("library_path").GetString();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IOException)
        {
            Error = "The VR runtime's manifest could not be read: " + ex.Message;
            return false;
        }
        if (string.IsNullOrEmpty(library)) return false;
        if (!Path.IsPathRooted(library)) library = Path.Combine(Path.GetDirectoryName(manifest)!, library);
        if (!NativeLibrary.TryLoad(library, out _lib) || !NativeLibrary.TryGetExport(_lib, "xrNegotiateLoaderRuntimeInterface", out var negotiate))
            return false;
        var info = new XrNegotiateLoaderInfo
        {
            structType = 1, structVersion = 1, structSize = (nuint)sizeof(XrNegotiateLoaderInfo),
            minInterfaceVersion = 1, maxInterfaceVersion = 1, minApiVersion = Version10, maxApiVersion = (1UL << 48) | (0x3FFUL << 32) | 0xFFFFFFFF,
        };
        var req = new XrNegotiateRuntimeRequest { structType = 3, structVersion = 1, structSize = (nuint)sizeof(XrNegotiateRuntimeRequest) };
        int r = ((delegate* unmanaged<XrNegotiateLoaderInfo*, XrNegotiateRuntimeRequest*, int>)negotiate)(&info, &req);
        if (r < 0 || req.getInstanceProcAddr == IntPtr.Zero) { Error = "The VR runtime refused the connection: " + ResultName(r); return false; }
        _gipa = (delegate* unmanaged<ulong, byte*, IntPtr*, int>)req.getInstanceProcAddr;
        return true;
    }

    public XrCallResult CreateInstance()
    {
        Error = null;
        try
        {
            if (!LoadEntry()) return XrCallResult.RuntimeUnavailable;
            _instance = 0;
            _fns.Clear();
            // the runtime must offer Direct3D 11
            var enumerate = ((delegate* unmanaged<byte*, uint, uint*, XrExtensionProperties*, int>)Fn("xrEnumerateInstanceExtensionProperties"));
            uint count;
            int r = enumerate(null, 0, &count, null);
            if (r == XR_ERROR_RUNTIME_UNAVAILABLE) return XrCallResult.RuntimeUnavailable;
            Check(r, "xrEnumerateInstanceExtensionProperties");
            var props = new XrExtensionProperties[count];
            for (int i = 0; i < props.Length; i++) props[i].type = XR_TYPE_EXTENSION_PROPERTIES;
            fixed (XrExtensionProperties* p = props) Check(enumerate(null, count, &count, p), "xrEnumerateInstanceExtensionProperties");
            bool d3d = false;
            for (int i = 0; i < count; i++)
                fixed (byte* n = props[i].extensionName)
                    if (Get(n, 128) == "XR_KHR_D3D11_enable") d3d = true;
            if (!d3d) { Error = "The VR runtime does not support Direct3D 11 (XR_KHR_D3D11_enable)"; return XrCallResult.Failed; }
            var create = ((delegate* unmanaged<XrInstanceCreateInfo*, ulong*, int>)Fn("xrCreateInstance"));
            var ext = System.Text.Encoding.ASCII.GetBytes("XR_KHR_D3D11_enable\0");
            fixed (byte* e = ext)
            {
                byte* names = e;
                var ci = new XrInstanceCreateInfo { type = XR_TYPE_INSTANCE_CREATE_INFO, enabledExtensionCount = 1, enabledExtensionNames = &names };
                Put(ci.applicationInfo.applicationName, 128, "BeamRacer");
                Put(ci.applicationInfo.engineName, 128, "BeamRacer");
                ci.applicationInfo.applicationVersion = 1;
                ci.applicationInfo.apiVersion = Version10;
                ulong inst;
                r = create(&ci, &inst);
                if (r == XR_ERROR_RUNTIME_UNAVAILABLE) return XrCallResult.RuntimeUnavailable;
                Check(r, "xrCreateInstance");
                _instance = inst;
                _fns.Clear(); // from now on the entry points are the instance's
            }
            var properties = new XrInstanceProperties { type = XR_TYPE_INSTANCE_PROPERTIES };
            if (((delegate* unmanaged<ulong, XrInstanceProperties*, int>)Fn("xrGetInstanceProperties"))(_instance, &properties) >= 0)
                RuntimeName = Get(properties.runtimeName, 128);
            return XrCallResult.Ok;
        }
        catch (XrException ex) { return Fail(ex); }
    }

    public XrCallResult GetSystem()
    {
        try
        {
            var info = new XrSystemGetInfo { type = XR_TYPE_SYSTEM_GET_INFO, formFactor = XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY };
            ulong id;
            int r = ((delegate* unmanaged<ulong, XrSystemGetInfo*, ulong*, int>)Fn("xrGetSystem"))(_instance, &info, &id);
            if (r == XR_ERROR_FORM_FACTOR_UNAVAILABLE) return XrCallResult.HeadsetUnavailable;
            Check(r, "xrGetSystem");
            _system = id;
            return XrCallResult.Ok;
        }
        catch (XrException ex) { return Fail(ex); }
    }

    // ------------------------------------------------------------------ the session

    public XrCallResult CreateSession()
    {
        try
        {
            var req = new XrGraphicsRequirementsD3D11KHR { type = XR_TYPE_GRAPHICS_REQUIREMENTS_D3D11_KHR };
            Check(((delegate* unmanaged<ulong, ulong, XrGraphicsRequirementsD3D11KHR*, int>)Fn("xrGetD3D11GraphicsRequirementsKHR"))(_instance, _system, &req),
                "xrGetD3D11GraphicsRequirementsKHR");
            CreateDevice(req);
            var binding = new XrGraphicsBindingD3D11KHR { type = XR_TYPE_GRAPHICS_BINDING_D3D11_KHR, device = _dev!.NativePointer };
            var ci = new XrSessionCreateInfo { type = XR_TYPE_SESSION_CREATE_INFO, next = &binding, systemId = _system };
            ulong session;
            int r = ((delegate* unmanaged<ulong, XrSessionCreateInfo*, ulong*, int>)Fn("xrCreateSession"))(_instance, &ci, &session);
            if (r == XR_ERROR_FORM_FACTOR_UNAVAILABLE) { ReleaseDevice(); return XrCallResult.HeadsetUnavailable; }
            Check(r, "xrCreateSession");
            _session = session;
            _local = Space(XR_REFERENCE_SPACE_TYPE_LOCAL);
            _view = Space(XR_REFERENCE_SPACE_TYPE_VIEW);
            PickFormat();
            CreateActions();
            _recenter = true;
            _frameVersion = -1; _wallMade = false;
            return XrCallResult.Ok;
        }
        catch (XrException ex) { DestroySession(); return Fail(ex); }
        catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException or COMException or InvalidOperationException)
        {
            DestroySession();
            Error = "Direct3D 11 for the headset: " + ex.Message;
            return XrCallResult.Failed;
        }
    }

    /// <summary>A Direct3D 11 device on the adapter the runtime drives the headset from (its LUID).</summary>
    void CreateDevice(XrGraphicsRequirementsD3D11KHR req)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? match = null;
        for (uint i = 0; factory.EnumAdapters1(i, out var a).Success; i++)
        {
            var luid = a.Description1.Luid;
            if (luid.LowPart == req.adapterLuidLow && luid.HighPart == req.adapterLuidHigh) { match = a; break; }
            a.Dispose();
        }
        if (match == null) throw new InvalidOperationException("the headset's graphics adapter was not found");
        using (match)
        {
            var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 }
                .Where(l => (int)l >= req.minFeatureLevel).ToArray();
            D3D11.D3D11CreateDevice(match, DriverType.Unknown, DeviceCreationFlags.BgraSupport, levels, out ID3D11Device dev, out ID3D11DeviceContext ctx).CheckError();
            _dev = dev; _ctx = ctx;
        }
    }

    void ReleaseDevice()
    {
        _ctx?.ClearState();
        _ctx?.Dispose(); _dev?.Dispose();
        _ctx = null; _dev = null;
    }

    ulong Space(int kind)
    {
        var ci = new XrReferenceSpaceCreateInfo { type = XR_TYPE_REFERENCE_SPACE_CREATE_INFO, referenceSpaceType = kind };
        ci.poseInReferenceSpace.orientation.w = 1;
        ulong space;
        Check(((delegate* unmanaged<ulong, XrReferenceSpaceCreateInfo*, ulong*, int>)Fn("xrCreateReferenceSpace"))(_session, &ci, &space), "xrCreateReferenceSpace");
        return space;
    }

    /// <summary>An 8-bit sRGB format if the runtime has one (our pixels are sRGB), BGRA first (no swizzle).</summary>
    void PickFormat()
    {
        var enumerate = ((delegate* unmanaged<ulong, uint, uint*, long*, int>)Fn("xrEnumerateSwapchainFormats"));
        uint count;
        Check(enumerate(_session, 0, &count, null), "xrEnumerateSwapchainFormats");
        var formats = new long[count];
        fixed (long* f = formats) Check(enumerate(_session, count, &count, f), "xrEnumerateSwapchainFormats");
        foreach (var want in new[] { Format.B8G8R8A8_UNorm_SRgb, Format.R8G8B8A8_UNorm_SRgb, Format.B8G8R8A8_UNorm, Format.R8G8B8A8_UNorm })
            if (formats.Contains((long)want))
            {
                _format = (long)want;
                _rgba = want is Format.R8G8B8A8_UNorm_SRgb or Format.R8G8B8A8_UNorm;
                _linear = want is Format.B8G8R8A8_UNorm or Format.R8G8B8A8_UNorm;
                return;
            }
        throw new XrException("the runtime offers no 8-bit colour swapchain format", -26);
    }

    /// <summary>One "menu" action on both hands, bound for the common controllers (a runtime that has none of these profiles
    /// lets the user bind it in its own settings).</summary>
    void CreateActions()
    {
        var toPath = ((delegate* unmanaged<ulong, byte*, ulong*, int>)Fn("xrStringToPath"));
        ulong P(string s)
        {
            var b = System.Text.Encoding.ASCII.GetBytes(s + "\0");
            ulong p;
            fixed (byte* n = b) Check(toPath(_instance, n, &p), "xrStringToPath");
            return p;
        }
        _leftHand = P("/user/hand/left"); _rightHand = P("/user/hand/right");
        var sci = new XrActionSetCreateInfo { type = XR_TYPE_ACTION_SET_CREATE_INFO };
        Put(sci.actionSetName, 64, "beamracer");
        Put(sci.localizedActionSetName, 128, "BeamRacer");
        ulong set;
        Check(((delegate* unmanaged<ulong, XrActionSetCreateInfo*, ulong*, int>)Fn("xrCreateActionSet"))(_instance, &sci, &set), "xrCreateActionSet");
        _actionSet = set;
        var hands = stackalloc ulong[] { _leftHand, _rightHand };
        var aci = new XrActionCreateInfo { type = XR_TYPE_ACTION_CREATE_INFO, actionType = XR_ACTION_TYPE_BOOLEAN_INPUT, countSubactionPaths = 2, subactionPaths = hands };
        Put(aci.actionName, 64, "menu");
        Put(aci.localizedActionName, 128, "Pause menu");
        ulong action;
        Check(((delegate* unmanaged<ulong, XrActionCreateInfo*, ulong*, int>)Fn("xrCreateAction"))(_actionSet, &aci, &action), "xrCreateAction");
        _menuAction = action;
        var suggest = ((delegate* unmanaged<ulong, XrInteractionProfileSuggestedBinding*, int>)Fn("xrSuggestInteractionProfileBindings"));
        (string Profile, string[] Paths)[] profiles =
        [
            ("/interaction_profiles/khr/simple_controller", ["/user/hand/left/input/menu/click", "/user/hand/right/input/menu/click"]),
            ("/interaction_profiles/oculus/touch_controller", ["/user/hand/left/input/menu/click"]),
            ("/interaction_profiles/htc/vive_controller", ["/user/hand/left/input/menu/click", "/user/hand/right/input/menu/click"]),
            ("/interaction_profiles/valve/index_controller", ["/user/hand/left/input/b/click", "/user/hand/right/input/b/click"]),
        ];
        var b = stackalloc XrActionSuggestedBinding[2];
        foreach (var (profile, paths) in profiles)
        {
            for (int i = 0; i < paths.Length; i++) b[i] = new XrActionSuggestedBinding { action = _menuAction, binding = P(paths[i]) };
            var sb = new XrInteractionProfileSuggestedBinding
            {
                type = XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING, interactionProfile = P(profile), countSuggestedBindings = (uint)paths.Length, suggestedBindings = b,
            };
            suggest(_instance, &sb); // a runtime without this profile refuses it: the others still apply
        }
        ulong setHandle = _actionSet;
        var attach = new XrSessionActionSetsAttachInfo { type = XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO, countActionSets = 1, actionSets = &setHandle };
        Check(((delegate* unmanaged<ulong, XrSessionActionSetsAttachInfo*, int>)Fn("xrAttachSessionActionSets"))(_session, &attach), "xrAttachSessionActionSets");
    }

    public bool PollEvent(out XrEvent e)
    {
        e = default;
        if (_instance == 0) return false;
        var buf = new XrEventDataBuffer { type = XR_TYPE_EVENT_DATA_BUFFER };
        var poll = ((delegate* unmanaged<ulong, XrEventDataBuffer*, int>)Fn("xrPollEvent"));
        while (true)
        {
            buf.type = XR_TYPE_EVENT_DATA_BUFFER;
            int r = poll(_instance, &buf);
            if (r != XR_SUCCESS) return false;
            switch (buf.type)
            {
                case XR_TYPE_EVENT_DATA_INSTANCE_LOSS_PENDING:
                    e = XrEvent.InstanceLoss;
                    return true;
                case XR_TYPE_EVENT_DATA_SESSION_STATE_CHANGED:
                {
                    var s = (XrEventDataSessionStateChanged*)&buf;
                    if (s->session != _session) continue;
                    e = XrEvent.Session((XrSessionState)s->state);
                    return true;
                }
            }
            // other events (reference space changes, interaction profile changes): nothing to do
        }
    }

    public XrCallResult BeginSession()
    {
        var bi = new XrSessionBeginInfo { type = XR_TYPE_SESSION_BEGIN_INFO, primaryViewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO };
        return Call(((delegate* unmanaged<ulong, XrSessionBeginInfo*, int>)Fn("xrBeginSession"))(_session, &bi), "xrBeginSession");
    }

    public XrCallResult EndSession() => Call(((delegate* unmanaged<ulong, int>)Fn("xrEndSession"))(_session), "xrEndSession");

    public XrCallResult RequestExitSession() => Call(((delegate* unmanaged<ulong, int>)Fn("xrRequestExitSession"))(_session), "xrRequestExitSession");

    public void Recenter() => _recenter = true;

    public void DestroySession()
    {
        if (_instance != 0)
        {
            try
            {
                foreach (var c in new[] { _screen, _frame, _wall, _background }) DropChain(c);
                _screen = _frame = _wall = _background = null;
                if (_local != 0) ((delegate* unmanaged<ulong, int>)Fn("xrDestroySpace"))(_local);
                if (_view != 0) ((delegate* unmanaged<ulong, int>)Fn("xrDestroySpace"))(_view);
                if (_actionSet != 0) ((delegate* unmanaged<ulong, int>)Fn("xrDestroyActionSet"))(_actionSet);
                if (_session != 0) ((delegate* unmanaged<ulong, int>)Fn("xrDestroySession"))(_session);
            }
            catch (XrException) { } // the runtime is going away: what it held goes with it
        }
        _local = _view = _actionSet = _menuAction = _session = 0;
        _screenW = _screenH = 0;
        ReleaseDevice();
    }

    public void DestroyInstance()
    {
        DestroySession();
        if (_instance != 0)
        {
            try { ((delegate* unmanaged<ulong, int>)Fn("xrDestroyInstance"))(_instance); }
            catch (XrException) { } // as above
        }
        _instance = 0;
        _fns.Clear();
    }

    public void Dispose()
    {
        DestroyInstance();
        // the library stays loaded: a runtime DLL may keep threads that outlive its instance
    }

    // ------------------------------------------------------------------ frames

    public XrCallResult Frame(bool focused, out bool menuPressed)
    {
        menuPressed = false;
        try
        {
            var ws = new XrFrameWaitInfo { type = XR_TYPE_FRAME_WAIT_INFO };
            var fs = new XrFrameState { type = XR_TYPE_FRAME_STATE };
            int r = ((delegate* unmanaged<ulong, XrFrameWaitInfo*, XrFrameState*, int>)Fn("xrWaitFrame"))(_session, &ws, &fs);
            if (r < 0) return Call(r, "xrWaitFrame");
            var bi = new XrFrameBeginInfo { type = XR_TYPE_FRAME_BEGIN_INFO };
            r = ((delegate* unmanaged<ulong, XrFrameBeginInfo*, int>)Fn("xrBeginFrame"))(_session, &bi);
            if (r < 0) return Call(r, "xrBeginFrame");
            if (focused) menuPressed = MenuPressed();
            var layers = stackalloc void*[6];
            var quads = stackalloc XrCompositionLayerQuad[5];
            var views = stackalloc XrCompositionLayerProjectionView[2];
            var projection = new XrCompositionLayerProjection();
            uint n = 0;
            if (fs.shouldRender != 0) n = Compose(fs.predictedDisplayTime, layers, quads, views, &projection);
            var ei = new XrFrameEndInfo
            {
                type = XR_TYPE_FRAME_END_INFO, displayTime = fs.predictedDisplayTime, environmentBlendMode = XR_ENVIRONMENT_BLEND_MODE_OPAQUE,
                layerCount = n, layers = n > 0 ? layers : null,
            };
            return Call(((delegate* unmanaged<ulong, XrFrameEndInfo*, int>)Fn("xrEndFrame"))(_session, &ei), "xrEndFrame");
        }
        catch (XrException ex) { return Fail(ex); }
        catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException or COMException)
        {
            Error = "Direct3D 11 for the headset: " + ex.Message;
            return XrCallResult.Failed;
        }
    }

    bool MenuPressed()
    {
        var active = new XrActiveActionSet { actionSet = _actionSet };
        var sync = new XrActionsSyncInfo { type = XR_TYPE_ACTIONS_SYNC_INFO, countActiveActionSets = 1, activeActionSets = &active };
        if (((delegate* unmanaged<ulong, XrActionsSyncInfo*, int>)Fn("xrSyncActions"))(_session, &sync) < 0) return false;
        var gi = new XrActionStateGetInfo { type = XR_TYPE_ACTION_STATE_GET_INFO, action = _menuAction };
        var st = new XrActionStateBoolean { type = XR_TYPE_ACTION_STATE_BOOLEAN };
        if (((delegate* unmanaged<ulong, XrActionStateGetInfo*, XrActionStateBoolean*, int>)Fn("xrGetActionStateBoolean"))(_session, &gi, &st) < 0) return false;
        bool down = st.isActive != 0 && st.currentState != 0;
        bool pressed = down && !_menuWasDown;
        _menuWasDown = down;
        return pressed;
    }

    /// <summary>The frame's layers: the background, the dim room's wall, the TV frame, the picture (one quad, or one per eye).</summary>
    uint Compose(long time, void** layers, XrCompositionLayerQuad* quads, XrCompositionLayerProjectionView* views, XrCompositionLayerProjection* projection)
    {
        var scene = Scene;
        var s = scene.Settings;
        if (_recenter) { LocateHead(time); _recenter = false; }
        UpdatePicture(scene);
        uint n = 0;
        if (Background(time, s.DimRoom, views, projection)) layers[n++] = projection;
        if (_screen == null) return n;
        var screenPose = VrLayout.Screen(s, _head);
        ulong space = s.HeadLocked ? _view : _local;
        var (w, h) = VrLayout.ScreenSize(s, _picture.Aspect);
        int q = 0;
        if (s.DimRoom && EnsureWall())
        {
            var (wp, ww, wh) = VrLayout.Wall(screenPose, w, h);
            quads[q] = Quad(space, XR_EYE_VISIBILITY_BOTH, _wall!, 0, _wall!.Width, wp, ww, wh, 0);
            layers[n++] = &quads[q++];
        }
        if (s.ShowFrame && scene.FrameImage is { } img && EnsureFrame(scene))
        {
            var (fp, fw, fh) = VrLayout.Frame(screenPose, w, h, img.Width, img.Height, scene.FramePicture.X, scene.FramePicture.Y, scene.FramePicture.W, scene.FramePicture.H);
            quads[q] = Quad(space, XR_EYE_VISIBILITY_BOTH, _frame!, 0, _frame!.Width, fp, fw, fh, XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT);
            layers[n++] = &quads[q++];
        }
        if (_screenStereo)
        {
            int half = _screen.Width / 2;
            quads[q] = Quad(space, XR_EYE_VISIBILITY_LEFT, _screen, 0, half, screenPose, w, h, 0);
            layers[n++] = &quads[q++];
            quads[q] = Quad(space, XR_EYE_VISIBILITY_RIGHT, _screen, half, half, screenPose, w, h, 0);
            layers[n++] = &quads[q++];
        }
        else
        {
            quads[q] = Quad(space, XR_EYE_VISIBILITY_BOTH, _screen, 0, _screen.Width, screenPose, w, h, 0);
            layers[n++] = &quads[q++];
        }
        return n;
    }

    static XrCompositionLayerQuad Quad(ulong space, int eye, Chain c, int x, int width, VrPose pose, double w, double h, ulong flags) => new()
    {
        type = XR_TYPE_COMPOSITION_LAYER_QUAD, layerFlags = flags, space = space, eyeVisibility = eye,
        subImage = new XrSwapchainSubImage { swapchain = c.Handle, imageRect = new XrRect2Di { x = x, y = 0, width = width, height = c.Height } },
        pose = ToXr(pose), size = new XrExtent2Df { width = (float)w, height = (float)h },
    };

    static XrPosef ToXr(VrPose p) => new()
    {
        orientation = new XrQuaternionf { x = (float)p.Qx, y = (float)p.Qy, z = (float)p.Qz, w = (float)p.Qw },
        position = new XrVector3f { x = (float)p.X, y = (float)p.Y, z = (float)p.Z },
    };

    void LocateHead(long time)
    {
        var loc = new XrSpaceLocation { type = XR_TYPE_SPACE_LOCATION };
        int r = ((delegate* unmanaged<ulong, ulong, long, XrSpaceLocation*, int>)Fn("xrLocateSpace"))(_view, _local, time, &loc);
        const ulong Valid = XR_SPACE_LOCATION_ORIENTATION_VALID_BIT | XR_SPACE_LOCATION_POSITION_VALID_BIT;
        if (r < 0 || (loc.locationFlags & Valid) != Valid) { _head = VrPose.Identity; return; }
        var o = loc.pose.orientation;
        var p = loc.pose.position;
        _head = new VrPose(o.x, o.y, o.z, o.w, p.x, p.y, p.z);
    }

    /// <summary>A flat background colour behind everything (black, or the dim room's): a projection layer with a tiny image.</summary>
    bool Background(long time, bool dim, XrCompositionLayerProjectionView* views, XrCompositionLayerProjection* projection)
    {
        if (_background == null || _backgroundDim != dim)
        {
            DropChain(_background);
            _background = MakeChain(16, 16, true);
            var px = new uint[16 * 16];
            Array.Fill(px, dim ? 0xFF15130Fu : 0xFF000000u);
            AcquireUpload(_background, px, 16, 16);
            _backgroundDim = dim;
        }
        var li = new XrViewLocateInfo { type = XR_TYPE_VIEW_LOCATE_INFO, viewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, displayTime = time, space = _local };
        var vs = new XrViewState { type = XR_TYPE_VIEW_STATE };
        var v = stackalloc XrView[2];
        v[0].type = v[1].type = XR_TYPE_VIEW;
        uint count;
        int r = ((delegate* unmanaged<ulong, XrViewLocateInfo*, XrViewState*, uint, uint*, XrView*, int>)Fn("xrLocateViews"))(_session, &li, &vs, 2, &count, v);
        if (r < 0 || count != 2) return false;
        for (int i = 0; i < 2; i++)
            views[i] = new XrCompositionLayerProjectionView
            {
                type = XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW, pose = v[i].pose, fov = v[i].fov,
                subImage = new XrSwapchainSubImage { swapchain = _background.Handle, imageRect = new XrRect2Di { width = 16, height = 16 } },
            };
        *projection = new XrCompositionLayerProjection { type = XR_TYPE_COMPOSITION_LAYER_PROJECTION, space = _local, viewCount = 2, views = views };
        return true;
    }

    /// <summary>A new game picture is uploaded (scaled up by whole numbers, light scanlines if chosen); the swapchain is made
    /// again when the picture's size or stereo changes.</summary>
    void UpdatePicture(VrScene scene)
    {
        if (!scene.Feed.TakeLatest(_picture)) return;
        int pw = _picture.Width, ph = _picture.Height;
        var (sw, sh) = VrFeed.Upscale(_picture.Left, pw, ph, 720, scene.Settings.CrtLite, ref _scaled);
        int total = _picture.Stereo ? sw * 2 : sw;
        if (_screen == null || _screenW != total || _screenH != sh || _screenStereo != _picture.Stereo)
        {
            DropChain(_screen);
            _screen = MakeChain(total, sh, false);
            _screenW = total; _screenH = sh; _screenStereo = _picture.Stereo;
        }
        if (_upload.Length < total * sh) _upload = new uint[total * sh];
        for (int y = 0; y < sh; y++) Array.Copy(_scaled, y * sw, _upload, y * total, sw);
        if (_picture.Stereo)
        {
            VrFeed.Upscale(_picture.Right, pw, ph, 720, scene.Settings.CrtLite, ref _scaled);
            for (int y = 0; y < sh; y++) Array.Copy(_scaled, y * sw, _upload, y * total + sw, sw);
        }
        AcquireUpload(_screen, _upload, total, sh);
    }

    bool EnsureFrame(VrScene scene)
    {
        var img = scene.FrameImage!;
        if (_frame != null && _frameVersion == scene.FrameVersion) return true;
        DropChain(_frame);
        _frame = null;
        if (img.Width <= 0 || img.Height <= 0 || img.Width > 4096 || img.Height > 4096) return false;
        _frame = MakeChain(img.Width, img.Height, true);
        AcquireUpload(_frame, img.Pixels, img.Width, img.Height);
        _frameVersion = scene.FrameVersion;
        return true;
    }

    bool EnsureWall()
    {
        if (_wall != null && _wallMade) return true;
        // a dim wall: dark warm grey, a soft pool of light behind the screen, darker towards the edges
        const int S = 128;
        var px = new uint[S * S];
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                double dx = (x - S / 2.0) / (S / 2.0), dy = (y - S / 2.0) / (S / 2.0);
                double light = Math.Clamp(1.0 - 0.75 * Math.Sqrt(dx * dx + dy * dy), 0.2, 1);
                uint g = (uint)(34 * light);
                px[y * S + x] = 0xFF000000u | g << 16 | (uint)(g * 0.92) << 8 | (uint)(g * 0.8);
            }
        _wall = MakeChain(S, S, true);
        AcquireUpload(_wall, px, S, S);
        _wallMade = true;
        return true;
    }

    Chain MakeChain(int w, int h, bool isStatic)
    {
        var ci = new XrSwapchainCreateInfo
        {
            type = XR_TYPE_SWAPCHAIN_CREATE_INFO, createFlags = isStatic ? XR_SWAPCHAIN_CREATE_STATIC_IMAGE_BIT : 0,
            usageFlags = XR_SWAPCHAIN_USAGE_SAMPLED_BIT | XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT | XR_SWAPCHAIN_USAGE_TRANSFER_DST_BIT,
            format = _format, sampleCount = 1, width = (uint)w, height = (uint)h, faceCount = 1, arraySize = 1, mipCount = 1,
        };
        ulong handle;
        Check(((delegate* unmanaged<ulong, XrSwapchainCreateInfo*, ulong*, int>)Fn("xrCreateSwapchain"))(_session, &ci, &handle), "xrCreateSwapchain");
        var c = new Chain { Handle = handle, Width = w, Height = h };
        var enumerate = ((delegate* unmanaged<ulong, uint, uint*, void*, int>)Fn("xrEnumerateSwapchainImages"));
        uint count;
        Check(enumerate(handle, 0, &count, null), "xrEnumerateSwapchainImages");
        var images = new XrSwapchainImageD3D11KHR[count];
        for (int i = 0; i < images.Length; i++) images[i].type = XR_TYPE_SWAPCHAIN_IMAGE_D3D11_KHR;
        fixed (XrSwapchainImageD3D11KHR* p = images) Check(enumerate(handle, count, &count, p), "xrEnumerateSwapchainImages");
        c.Images = new ID3D11Texture2D[count];
        for (int i = 0; i < count; i++)
        {
            Marshal.AddRef(images[i].texture); // our wrapper's own reference: its Dispose releases just that
            c.Images[i] = new ID3D11Texture2D(images[i].texture);
        }
        return c;
    }

    void DropChain(Chain? c)
    {
        if (c == null) return;
        c.Dispose();
        if (_instance != 0 && c.Handle != 0) ((delegate* unmanaged<ulong, int>)Fn("xrDestroySwapchain"))(c.Handle);
        c.Handle = 0;
    }

    void AcquireUpload(Chain c, uint[] px, int w, int h)
    {
        var ai = new XrSwapchainImageAcquireInfo { type = XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO };
        uint index;
        Check(((delegate* unmanaged<ulong, XrSwapchainImageAcquireInfo*, uint*, int>)Fn("xrAcquireSwapchainImage"))(c.Handle, &ai, &index), "xrAcquireSwapchainImage");
        var wi = new XrSwapchainImageWaitInfo { type = XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO, timeout = 100_000_000 }; // 100 ms
        var wait = (delegate* unmanaged<ulong, XrSwapchainImageWaitInfo*, int>)Fn("xrWaitSwapchainImage");
        int r = wait(c.Handle, &wi);
        for (int tries = 0; r == XR_TIMEOUT_EXPIRED && tries < 20; tries++) r = wait(c.Handle, &wi); // the image is still in use: wait on
        if (r == XR_TIMEOUT_EXPIRED) throw new XrException("xrWaitSwapchainImage: the image stayed in use for 2 s", XR_ERROR_RUNTIME_FAILURE);
        Check(r, "xrWaitSwapchainImage");
        Upload(c, px, w, h, (int)index);
        var ri = new XrSwapchainImageReleaseInfo { type = XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO };
        Check(((delegate* unmanaged<ulong, XrSwapchainImageReleaseInfo*, int>)Fn("xrReleaseSwapchainImage"))(c.Handle, &ri), "xrReleaseSwapchainImage");
    }

    /// <summary>Writes pixels into a swapchain image (when acquired; a static one is written once, right after creation).</summary>
    void Upload(Chain c, uint[] px, int w, int h, int index)
    {
        if ((uint)index >= (uint)c.Images.Length) return;
        uint[] data = px;
        if (_rgba || _linear)
        {
            data = new uint[w * h];
            for (int i = 0; i < data.Length; i++)
            {
                uint v = px[i];
                if (_linear) v = ToLinear(v);
                if (_rgba) v = (v & 0xFF00FF00u) | (v & 0xFF) << 16 | (v >> 16 & 0xFF);
                data[i] = v;
            }
        }
        fixed (uint* p = data) _ctx!.UpdateSubresource(c.Images[index], 0, null, (IntPtr)p, (uint)(w * 4), 0);
        _ctx!.Flush();
    }

    static readonly byte[] LinearLut = MakeLut();
    static byte[] MakeLut()
    {
        var t = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            double c = i / 255.0;
            t[i] = (byte)Math.Round(255 * (c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)));
        }
        return t;
    }

    static uint ToLinear(uint v) =>
        (v & 0xFF000000u) | (uint)LinearLut[v >> 16 & 0xFF] << 16 | (uint)LinearLut[v >> 8 & 0xFF] << 8 | LinearLut[v & 0xFF];

    // ------------------------------------------------------------------ results

    static void Check(int r, string what)
    {
        if (r < 0) throw new XrException(what + ": " + ResultName(r), r);
    }

    XrCallResult Call(int r, string what)
    {
        if (r >= 0) return XrCallResult.Ok;
        return Fail(new XrException(what + ": " + ResultName(r), r));
    }

    XrCallResult Fail(XrException ex)
    {
        Error = ex.Message;
        return ex.Result switch
        {
            XR_ERROR_SESSION_LOST => XrCallResult.SessionLost,
            XR_ERROR_INSTANCE_LOST => XrCallResult.InstanceLost,
            XR_ERROR_FORM_FACTOR_UNAVAILABLE => XrCallResult.HeadsetUnavailable,
            XR_ERROR_RUNTIME_UNAVAILABLE => XrCallResult.RuntimeUnavailable,
            _ => XrCallResult.Failed,
        };
    }
}
