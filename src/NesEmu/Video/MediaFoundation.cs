using System.Runtime.InteropServices;

namespace NesEmu.Video;

/// <summary>
/// The parts of Windows Media Foundation the video recorder uses (mfplat / mfreadwrite, part of Windows; the H.264 and AAC
/// encoders are Microsoft's own MFTs). Interfaces are called through their vtables (slot numbers from the Windows SDK headers:
/// IUnknown 0-2, IMFAttributes 3-32, then the interface's own methods), so no interop assembly or package is needed. Names of
/// constants follow the SDK headers.
/// </summary>
static unsafe class MediaFoundation
{
    [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IntPtr attributes, uint initialSize);
    [DllImport("mfplat.dll")] public static extern int MFCreateSample(out IntPtr sample);
    [DllImport("mfplat.dll")] public static extern int MFCreateMemoryBuffer(uint maxLength, out IntPtr buffer);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] public static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IntPtr writer);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] public static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IntPtr reader);
    [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr reserved, uint coInit);
    [DllImport("ole32.dll")] static extern void CoUninitialize();

    const uint MF_VERSION = 0x00020070, COINIT_MULTITHREADED = 0;

    // ---- attribute keys and values (mfapi.h, mfidl.h, mfreadwrite.h, mftransform.h)
    public static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    public static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    public static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    public static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    public static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    public static readonly Guid MF_MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    public static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static readonly Guid MF_MT_YUV_MATRIX = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    public static readonly Guid MF_MT_VIDEO_NOMINAL_RANGE = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    public static readonly Guid MF_MT_VIDEO_PRIMARIES = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935");
    public static readonly Guid MF_MT_TRANSFER_FUNCTION = new("5fb0fce9-be5c-4935-a811-ec838f8eed93");
    public static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    public static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    public static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    public static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    public static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    public static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new("a634a91c-822b-41b9-a494-4de4643612b0");
    public static readonly Guid MF_TRANSCODE_CONTAINERTYPE = new("150ff23f-4abc-478b-ac4f-e1916fba1cca");
    public static readonly Guid MFTranscodeContainerType_MPEG4 = new("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a");
    public static readonly Guid MF_PD_DURATION = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    public static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    public static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00AA00389B71");
    public static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00AA00389B71");
    public static readonly Guid MFVideoFormat_NV12 = new("3231564E-0000-0010-8000-00AA00389B71");
    public static readonly Guid MFAudioFormat_AAC = new("00001610-0000-0010-8000-00AA00389B71");
    public static readonly Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00AA00389B71");

    public const uint MFVideoInterlace_Progressive = 2, MFVideoTransferMatrix_BT709 = 1, MFVideoPrimaries_BT709 = 2,
        MFVideoTransFunc_709 = 5, MFNominalRange_16_235 = 2;
    /// <summary>eAVEncH264VProfile_High (codecapi.h).</summary>
    public const uint H264ProfileHigh = 100;
    /// <summary>eAVEncH264VProfile_Base: no B-frames by definition (the fallback when the encoder's B-frame count cannot be set).</summary>
    public const uint H264ProfileBase = 66;
    /// <summary>ICodecAPI (strmif.h) and CODECAPI_AVEncMPVDefaultBPictureCount (codecapi.h).</summary>
    public static readonly Guid IID_ICodecAPI = new("901db4c7-31ce-41a2-85dc-8fa0bf41b8da");
    public static readonly Guid CODECAPI_AVEncMPVDefaultBPictureCount = new("8d390aac-dc5c-4200-b57f-814d04babab2");
    public const uint MF_SOURCE_READER_FIRST_VIDEO_STREAM = 0xFFFFFFFC, MF_SOURCE_READER_FIRST_AUDIO_STREAM = 0xFFFFFFFD,
        MF_SOURCE_READER_ALL_STREAMS = 0xFFFFFFFE, MF_SOURCE_READER_MEDIASOURCE = 0xFFFFFFFF, MF_SOURCE_READERF_ENDOFSTREAM = 2;
    /// <summary>MF_E_INVALIDMEDIATYPE, MF_E_TOPO_CODEC_NOT_FOUND and the like: no encoder takes the type.</summary>
    public const int MF_E_INVALIDMEDIATYPE = unchecked((int)0xC00D36B4), MF_E_TOPO_CODEC_NOT_FOUND = unchecked((int)0xC00D5212),
        MF_E_NO_MORE_TYPES = unchecked((int)0xC00D36B9);

    // ---- thread and library lifetime

    /// <summary>COM (multithreaded) and Media Foundation for the calling thread; pair with <see cref="Leave"/> on the same thread.
    /// Returns whether COM must be uninitialized.</summary>
    public static bool Enter()
    {
        int co = CoInitializeEx(IntPtr.Zero, COINIT_MULTITHREADED); // S_FALSE: already; RPC_E_CHANGED_MODE: an STA thread (fine, not ours to undo)
        Check(MFStartup(MF_VERSION, 0), "Media Foundation is not available on this Windows (MFStartup)");
        return co >= 0;
    }

    public static void Leave(bool uninitCom)
    {
        _ = MFShutdown();
        if (uninitCom) CoUninitialize();
    }

    /// <summary>Throws for a failed HRESULT, with <paramref name="what"/> and the code.</summary>
    public static void Check(int hr, string what)
    {
        if (hr < 0) throw new IOException($"{what} (error 0x{hr:X8})", hr);
    }

    // ---- vtable calls
    static IntPtr* Vt(IntPtr p) => *(IntPtr**)p;

    public static void Release(ref IntPtr p)
    {
        if (p == IntPtr.Zero) return;
        var q = p; p = IntPtr.Zero;
        _ = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vt(q)[2])(q);
    }

    // IMFAttributes
    public static int GetUInt32(IntPtr a, Guid key, out uint v) { uint x; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint*, int>)Vt(a)[7])(a, &key, &x); v = x; return hr; }
    public static int GetUInt64(IntPtr a, Guid key, out ulong v) { ulong x; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong*, int>)Vt(a)[8])(a, &key, &x); v = x; return hr; }
    public static int GetGuid(IntPtr a, Guid key, out Guid v) { Guid x; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Vt(a)[10])(a, &key, &x); v = x; return hr; }
    public static void SetUInt32(IntPtr a, Guid key, uint v) => Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Vt(a)[21])(a, &key, v), "IMFAttributes.SetUINT32");
    public static void SetUInt64(IntPtr a, Guid key, ulong v) => Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)Vt(a)[22])(a, &key, v), "IMFAttributes.SetUINT64");
    public static void SetGuid(IntPtr a, Guid key, Guid v) => Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Vt(a)[24])(a, &key, &v), "IMFAttributes.SetGUID");
    public static void SetPair(IntPtr a, Guid key, uint hi, uint lo) => SetUInt64(a, key, ((ulong)hi << 32) | lo);

    // IMFSinkWriter
    public static int AddStream(IntPtr w, IntPtr type, out uint index) { uint i; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)Vt(w)[3])(w, type, &i); index = i; return hr; }
    public static int SetInputMediaType(IntPtr w, uint stream, IntPtr type) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Vt(w)[4])(w, stream, type, IntPtr.Zero);
    public static int BeginWriting(IntPtr w) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vt(w)[5])(w);
    public static int WriteSample(IntPtr w, uint stream, IntPtr sample) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)Vt(w)[6])(w, stream, sample);
    public static int FinalizeWriter(IntPtr w) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vt(w)[11])(w);
    /// <summary>IMFSinkWriter.GetServiceForStream (slot 12): an interface of the stream's encoder.</summary>
    public static int GetServiceForStream(IntPtr w, uint stream, Guid service, Guid iid, out IntPtr obj)
    { IntPtr o; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, Guid*, Guid*, IntPtr*, int>)Vt(w)[12])(w, stream, &service, &iid, &o); obj = o; return hr; }
    /// <summary>ICodecAPI.SetValue (slot 9) with a VT_UI4 VARIANT (vt at 0, the value at 8; 24 bytes on 64-bit).</summary>
    public static int CodecSetUInt32(IntPtr api, Guid key, uint value)
    {
        var variant = stackalloc byte[24];
        new Span<byte>(variant, 24).Clear();
        *(ushort*)variant = 19; // VT_UI4
        *(uint*)(variant + 8) = value;
        return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, byte*, int>)Vt(api)[9])(api, &key, variant);
    }

    // IMFSample
    public static int SetSampleTime(IntPtr s, long t) => ((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Vt(s)[36])(s, t);
    public static int SetSampleDuration(IntPtr s, long d) => ((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Vt(s)[38])(s, d);
    public static int GetSampleDuration(IntPtr s, out long d) { long x; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, long*, int>)Vt(s)[37])(s, &x); d = x; return hr; }
    public static int ConvertToContiguousBuffer(IntPtr s, out IntPtr buffer) { IntPtr b; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vt(s)[41])(s, &b); buffer = b; return hr; }
    public static int AddBuffer(IntPtr s, IntPtr buffer) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Vt(s)[42])(s, buffer);

    // IMFMediaBuffer
    public static int Lock(IntPtr b, out byte* data, out uint max, out uint current)
    {
        byte* d; uint m, c;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)Vt(b)[3])(b, &d, &m, &c);
        data = d; max = m; current = c;
        return hr;
    }
    public static int Unlock(IntPtr b) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vt(b)[4])(b);
    public static int SetCurrentLength(IntPtr b, uint length) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Vt(b)[6])(b, length);

    // IMFSourceReader
    public static int SetStreamSelection(IntPtr r, uint stream, bool select) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, int, int>)Vt(r)[4])(r, stream, select ? 1 : 0);
    public static int GetCurrentMediaType(IntPtr r, uint stream, out IntPtr type) { IntPtr t; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vt(r)[6])(r, stream, &t); type = t; return hr; }
    public static int SetCurrentMediaType(IntPtr r, uint stream, IntPtr type) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint*, IntPtr, int>)Vt(r)[7])(r, stream, null, type);
    public static int ReadSample(IntPtr r, uint stream, out uint flags, out long time, out IntPtr sample)
    {
        uint actual, f; long t; IntPtr s;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)Vt(r)[9])(r, stream, 0, &actual, &f, &t, &s);
        flags = f; time = t; sample = s;
        return hr;
    }
    public static int GetDuration(IntPtr r, out long duration)
    {
        // PROPVARIANT: vt (2 bytes) + padding, then the value at offset 8; 24 bytes covers every variant
        var pv = stackalloc byte[24];
        new Span<byte>(pv, 24).Clear();
        var key = MF_PD_DURATION;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, Guid*, byte*, int>)Vt(r)[12])(r, MF_SOURCE_READER_MEDIASOURCE, &key, pv);
        duration = hr >= 0 ? *(long*)(pv + 8) : 0;
        return hr;
    }
}
