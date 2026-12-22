using System.Runtime.InteropServices;

namespace NesEmu.Vr;

// The few OpenXR 1.0 types, constants and entry points the VR view uses, declared from the OpenXR specification (Khronos,
// openxr.h's layouts on 64-bit Windows). Every function is fetched through xrGetInstanceProcAddr, from the official loader
// (openxr_loader.dll next to BeamRacer.exe) or, without it, straight from the active runtime by the loader-runtime negotiation
// of the OpenXR loader specification. Names follow the specification (Win32/COM interop exemption of docs/STYLE.md).
#pragma warning disable CA1707, CA1708, CA1711, CA1716, CA1720, CA1815, CA1051, IDE1006, CS0649, CA1812, CA1823 // spec names and layouts
static unsafe class OpenXr
{
    public const ulong Version10 = 1UL << 48; // XR_MAKE_VERSION(1, 0, 0)

    // XrResult
    public const int XR_SUCCESS = 0, XR_TIMEOUT_EXPIRED = 1, XR_SESSION_LOSS_PENDING = 3, XR_EVENT_UNAVAILABLE = 4,
        XR_SESSION_NOT_FOCUSED = 8, XR_FRAME_DISCARDED = 9;
    public const int XR_ERROR_VALIDATION_FAILURE = -1, XR_ERROR_RUNTIME_FAILURE = -2, XR_ERROR_INSTANCE_LOST = -13,
        XR_ERROR_SESSION_LOST = -17, XR_ERROR_FORM_FACTOR_UNAVAILABLE = -35, XR_ERROR_RUNTIME_UNAVAILABLE = -51;

    // XrStructureType
    public const int XR_TYPE_EXTENSION_PROPERTIES = 2, XR_TYPE_INSTANCE_CREATE_INFO = 3, XR_TYPE_SYSTEM_GET_INFO = 4,
        XR_TYPE_VIEW_LOCATE_INFO = 6, XR_TYPE_VIEW = 7, XR_TYPE_SESSION_CREATE_INFO = 8, XR_TYPE_SWAPCHAIN_CREATE_INFO = 9,
        XR_TYPE_SESSION_BEGIN_INFO = 10, XR_TYPE_VIEW_STATE = 11, XR_TYPE_FRAME_END_INFO = 12, XR_TYPE_EVENT_DATA_BUFFER = 16,
        XR_TYPE_EVENT_DATA_INSTANCE_LOSS_PENDING = 17, XR_TYPE_EVENT_DATA_SESSION_STATE_CHANGED = 18,
        XR_TYPE_ACTION_STATE_BOOLEAN = 23, XR_TYPE_ACTION_SET_CREATE_INFO = 28, XR_TYPE_ACTION_CREATE_INFO = 29,
        XR_TYPE_INSTANCE_PROPERTIES = 32, XR_TYPE_FRAME_WAIT_INFO = 33, XR_TYPE_COMPOSITION_LAYER_PROJECTION = 35,
        XR_TYPE_COMPOSITION_LAYER_QUAD = 36, XR_TYPE_REFERENCE_SPACE_CREATE_INFO = 37, XR_TYPE_VIEW_CONFIGURATION_VIEW = 41,
        XR_TYPE_SPACE_LOCATION = 42, XR_TYPE_FRAME_STATE = 44, XR_TYPE_FRAME_BEGIN_INFO = 46,
        XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW = 48, XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING = 51,
        XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO = 55, XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO = 56, XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO = 57,
        XR_TYPE_ACTION_STATE_GET_INFO = 58, XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO = 60, XR_TYPE_ACTIONS_SYNC_INFO = 61,
        XR_TYPE_GRAPHICS_BINDING_D3D11_KHR = 1000027000, XR_TYPE_SWAPCHAIN_IMAGE_D3D11_KHR = 1000027001,
        XR_TYPE_GRAPHICS_REQUIREMENTS_D3D11_KHR = 1000027002;

    public const int XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY = 1;
    public const int XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO = 2;
    public const int XR_REFERENCE_SPACE_TYPE_VIEW = 1, XR_REFERENCE_SPACE_TYPE_LOCAL = 2;
    public const int XR_ENVIRONMENT_BLEND_MODE_OPAQUE = 1;
    public const int XR_EYE_VISIBILITY_BOTH = 0, XR_EYE_VISIBILITY_LEFT = 1, XR_EYE_VISIBILITY_RIGHT = 2;
    public const ulong XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT = 0x2;
    public const ulong XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT = 0x1, XR_SWAPCHAIN_USAGE_TRANSFER_DST_BIT = 0x10, XR_SWAPCHAIN_USAGE_SAMPLED_BIT = 0x20;
    public const ulong XR_SWAPCHAIN_CREATE_STATIC_IMAGE_BIT = 0x2;
    public const ulong XR_SPACE_LOCATION_ORIENTATION_VALID_BIT = 0x1, XR_SPACE_LOCATION_POSITION_VALID_BIT = 0x2;
    public const int XR_ACTION_TYPE_BOOLEAN_INPUT = 1;
    public const long XR_INFINITE_DURATION = 0x7fffffffffffffffL;

    [StructLayout(LayoutKind.Sequential)] public struct XrQuaternionf { public float x, y, z, w; }
    [StructLayout(LayoutKind.Sequential)] public struct XrVector3f { public float x, y, z; }
    [StructLayout(LayoutKind.Sequential)] public struct XrPosef { public XrQuaternionf orientation; public XrVector3f position; }
    [StructLayout(LayoutKind.Sequential)] public struct XrExtent2Df { public float width, height; }
    [StructLayout(LayoutKind.Sequential)] public struct XrFovf { public float angleLeft, angleRight, angleUp, angleDown; }
    [StructLayout(LayoutKind.Sequential)] public struct XrRect2Di { public int x, y, width, height; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrApplicationInfo
    {
        public fixed byte applicationName[128];
        public uint applicationVersion;
        public fixed byte engineName[128];
        public uint engineVersion;
        public ulong apiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrInstanceCreateInfo
    {
        public int type; public void* next; public ulong createFlags;
        public XrApplicationInfo applicationInfo;
        public uint enabledApiLayerCount; public byte** enabledApiLayerNames;
        public uint enabledExtensionCount; public byte** enabledExtensionNames;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrExtensionProperties { public int type; public void* next; public fixed byte extensionName[128]; public uint extensionVersion; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrInstanceProperties { public int type; public void* next; public ulong runtimeVersion; public fixed byte runtimeName[128]; }

    [StructLayout(LayoutKind.Sequential)] public struct XrSystemGetInfo { public int type; public void* next; public int formFactor; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrGraphicsRequirementsD3D11KHR { public int type; public void* next; public uint adapterLuidLow; public int adapterLuidHigh; public int minFeatureLevel; }

    [StructLayout(LayoutKind.Sequential)] public struct XrGraphicsBindingD3D11KHR { public int type; public void* next; public IntPtr device; }

    [StructLayout(LayoutKind.Sequential)] public struct XrSessionCreateInfo { public int type; public void* next; public ulong createFlags; public ulong systemId; }

    [StructLayout(LayoutKind.Sequential)] public struct XrSessionBeginInfo { public int type; public void* next; public int primaryViewConfigurationType; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrEventDataBuffer { public int type; public void* next; public fixed byte varying[4000]; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrEventDataSessionStateChanged { public int type; public void* next; public ulong session; public int state; public long time; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrReferenceSpaceCreateInfo { public int type; public void* next; public int referenceSpaceType; public XrPosef poseInReferenceSpace; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrSwapchainCreateInfo
    {
        public int type; public void* next; public ulong createFlags; public ulong usageFlags; public long format;
        public uint sampleCount, width, height, faceCount, arraySize, mipCount;
    }

    [StructLayout(LayoutKind.Sequential)] public struct XrSwapchainImageD3D11KHR { public int type; public void* next; public IntPtr texture; }
    [StructLayout(LayoutKind.Sequential)] public struct XrSwapchainImageAcquireInfo { public int type; public void* next; }
    [StructLayout(LayoutKind.Sequential)] public struct XrSwapchainImageWaitInfo { public int type; public void* next; public long timeout; }
    [StructLayout(LayoutKind.Sequential)] public struct XrSwapchainImageReleaseInfo { public int type; public void* next; }

    [StructLayout(LayoutKind.Sequential)] public struct XrFrameWaitInfo { public int type; public void* next; }
    [StructLayout(LayoutKind.Sequential)]
    public struct XrFrameState { public int type; public void* next; public long predictedDisplayTime; public long predictedDisplayPeriod; public uint shouldRender; }
    [StructLayout(LayoutKind.Sequential)] public struct XrFrameBeginInfo { public int type; public void* next; }
    [StructLayout(LayoutKind.Sequential)]
    public struct XrFrameEndInfo { public int type; public void* next; public long displayTime; public int environmentBlendMode; public uint layerCount; public void** layers; }

    [StructLayout(LayoutKind.Sequential)] public struct XrSwapchainSubImage { public ulong swapchain; public XrRect2Di imageRect; public uint imageArrayIndex; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrCompositionLayerQuad
    {
        public int type; public void* next; public ulong layerFlags; public ulong space; public int eyeVisibility;
        public XrSwapchainSubImage subImage; public XrPosef pose; public XrExtent2Df size;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrCompositionLayerProjectionView { public int type; public void* next; public XrPosef pose; public XrFovf fov; public XrSwapchainSubImage subImage; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrCompositionLayerProjection { public int type; public void* next; public ulong layerFlags; public ulong space; public uint viewCount; public XrCompositionLayerProjectionView* views; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrViewLocateInfo { public int type; public void* next; public int viewConfigurationType; public long displayTime; public ulong space; }
    [StructLayout(LayoutKind.Sequential)] public struct XrViewState { public int type; public void* next; public ulong viewStateFlags; }
    [StructLayout(LayoutKind.Sequential)] public struct XrView { public int type; public void* next; public XrPosef pose; public XrFovf fov; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrViewConfigurationView
    {
        public int type; public void* next;
        public uint recommendedImageRectWidth, maxImageRectWidth, recommendedImageRectHeight, maxImageRectHeight, recommendedSwapchainSampleCount, maxSwapchainSampleCount;
    }

    [StructLayout(LayoutKind.Sequential)] public struct XrSpaceLocation { public int type; public void* next; public ulong locationFlags; public XrPosef pose; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrActionSetCreateInfo { public int type; public void* next; public fixed byte actionSetName[64]; public fixed byte localizedActionSetName[128]; public uint priority; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrActionCreateInfo
    {
        public int type; public void* next; public fixed byte actionName[64]; public int actionType;
        public uint countSubactionPaths; public ulong* subactionPaths; public fixed byte localizedActionName[128];
    }

    [StructLayout(LayoutKind.Sequential)] public struct XrActionSuggestedBinding { public ulong action; public ulong binding; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrInteractionProfileSuggestedBinding { public int type; public void* next; public ulong interactionProfile; public uint countSuggestedBindings; public XrActionSuggestedBinding* suggestedBindings; }

    [StructLayout(LayoutKind.Sequential)] public struct XrSessionActionSetsAttachInfo { public int type; public void* next; public uint countActionSets; public ulong* actionSets; }
    [StructLayout(LayoutKind.Sequential)] public struct XrActiveActionSet { public ulong actionSet; public ulong subactionPath; }
    [StructLayout(LayoutKind.Sequential)] public struct XrActionsSyncInfo { public int type; public void* next; public uint countActiveActionSets; public XrActiveActionSet* activeActionSets; }
    [StructLayout(LayoutKind.Sequential)] public struct XrActionStateGetInfo { public int type; public void* next; public ulong action; public ulong subactionPath; }
    [StructLayout(LayoutKind.Sequential)]
    public struct XrActionStateBoolean { public int type; public void* next; public uint currentState; public uint changedSinceLastSync; public long lastChangeTime; public uint isActive; }

    // the loader-runtime negotiation (OpenXR loader specification), used only when no loader DLL ships with the app
    [StructLayout(LayoutKind.Sequential)]
    public struct XrNegotiateLoaderInfo
    {
        public int structType; public uint structVersion; public nuint structSize;
        public uint minInterfaceVersion, maxInterfaceVersion; public ulong minApiVersion, maxApiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XrNegotiateRuntimeRequest
    {
        public int structType; public uint structVersion; public nuint structSize;
        public uint runtimeInterfaceVersion; public ulong runtimeApiVersion; public IntPtr getInstanceProcAddr;
    }

    /// <summary>Copies an ASCII string into a fixed char array (NUL-terminated, cut to fit).</summary>
    public static void Put(byte* dst, int capacity, string s)
    {
        int n = Math.Min(s.Length, capacity - 1);
        for (int i = 0; i < n; i++) dst[i] = (byte)(s[i] < 128 ? s[i] : '?');
        dst[n] = 0;
    }

    /// <summary>A NUL-terminated ASCII string from a fixed char array.</summary>
    public static string Get(byte* src, int capacity)
    {
        int n = 0;
        while (n < capacity && src[n] != 0) n++;
        return System.Text.Encoding.ASCII.GetString(src, n);
    }

    /// <summary>A result's name for messages.</summary>
    public static string ResultName(int r) => r switch
    {
        XR_ERROR_VALIDATION_FAILURE => "XR_ERROR_VALIDATION_FAILURE",
        XR_ERROR_RUNTIME_FAILURE => "XR_ERROR_RUNTIME_FAILURE",
        -6 => "XR_ERROR_INITIALIZATION_FAILED",
        -7 => "XR_ERROR_FUNCTION_UNSUPPORTED",
        -9 => "XR_ERROR_EXTENSION_NOT_PRESENT",
        XR_ERROR_INSTANCE_LOST => "XR_ERROR_INSTANCE_LOST",
        XR_ERROR_SESSION_LOST => "XR_ERROR_SESSION_LOST",
        -26 => "XR_ERROR_SWAPCHAIN_FORMAT_UNSUPPORTED",
        -28 => "XR_ERROR_SESSION_NOT_READY",
        -29 => "XR_ERROR_SESSION_NOT_STOPPING",
        XR_ERROR_FORM_FACTOR_UNAVAILABLE => "XR_ERROR_FORM_FACTOR_UNAVAILABLE",
        -50 => "XR_ERROR_GRAPHICS_REQUIREMENTS_CALL_MISSING",
        XR_ERROR_RUNTIME_UNAVAILABLE => "XR_ERROR_RUNTIME_UNAVAILABLE",
        _ => "XrResult " + r.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };
}
#pragma warning restore CA1707, CA1708, CA1711, CA1716, CA1720, CA1815, CA1051, IDE1006, CS0649, CA1812, CA1823
