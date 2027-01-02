using System.Runtime.InteropServices;
using Vortice.DXGI;

namespace NesEmu.Controls;

/// <summary>
/// HDR output for the Direct3D view. When the window's monitor runs in HDR (Windows "Use HDR": the output's colour space is
/// RGB_FULL_G2084_NONE_P2020), the swap chain becomes FP16 scRGB (R16G16B16A16_FLOAT, colour space RGB_FULL_G10_NONE_P709)
/// and the final pass converts the finished 8-bit sRGB picture exactly as Windows composes SDR desktop content in HDR mode:
/// the piecewise sRGB EOTF to linear light, then scaled so that sRGB white is the SDR white level (scRGB 1.0 = 80 nits).
/// The picture therefore looks the same as an SDR app on the HDR desktop, and Windows Auto HDR leaves it alone (Auto HDR
/// only applies to SDR swap chains). Everything else (filters, overlay, HUD, screenshots) stays 8-bit sRGB.
/// </summary>
public static class HdrOutput
{
    /// <summary>Settings.HdrOutput values.</summary>
    public const int Auto = 0, ForceSdr = 1;
    public const int MinNits = 80, MaxNits = 480;

    /// <summary>Final pass: 8-bit sRGB intermediate (one texel per pixel) -> scRGB linear, times uScale.x = white nits / 80.</summary>
    public const string Hlsl = @"
cbuffer Params : register(b0) { float4 uScale; };
Texture2D<float4> tSrc : register(t0);
struct VsOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };
float3 SrgbToLinear(float3 c)
{
    // IEC 61966-2-1 piecewise sRGB EOTF (the curve Windows uses for SDR content on an HDR desktop)
    float3 lo = c / 12.92;
    float3 hi = pow(max((c + 0.055) / 1.055, 0.0), 2.4);
    return float3(c.r <= 0.04045 ? lo.r : hi.r, c.g <= 0.04045 ? lo.g : hi.g, c.b <= 0.04045 ? lo.b : hi.b);
}
float4 PSMain(VsOut i) : SV_Target
{
    float3 c = tSrc.Load(int3((int2)i.pos.xy, 0)).rgb;
    return float4(SrgbToLinear(c) * uScale.x, 1.0);
}
";

    /// <summary>CPU reference of the shader: sRGB 8-bit code value -> scRGB value (1.0 = 80 nits) at the given SDR white level.</summary>
    public static double SrgbToScRgb(int code, double whiteNits)
    {
        double c = code / 255.0;
        double lin = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return lin * whiteNits / 80.0;
    }

    /// <summary>What DXGI reports for the output (monitor) showing a window.</summary>
    public readonly record struct OutputInfo(bool Hdr, string Device, ColorSpaceType ColorSpace, int BitsPerColor, float MaxNits, float MinNits, float MaxFullFrameNits)
    {
        public override string ToString() =>
            $"{Device}: {(Hdr ? "HDR" : "SDR")} (colour space {ColorSpace}, {BitsPerColor} bpc, peak {MaxNits:0} nits, full frame {MaxFullFrameNits:0}, min {MinNits:0.####})";
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Pt p, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    /// <summary>
    /// The DXGI output showing the window and whether it is in HDR mode, via IDXGIOutput6.GetDesc1. The monitor containing
    /// the window's centre is used, as DWM does when a window straddles displays (its content is converted for that one).
    /// Null when no output matches (e.g. a remote session) or the query failed.
    /// </summary>
    public static OutputInfo? Find(IDXGIFactory1 factory, IntPtr hwnd)
    {
        try
        {
            var mon = GetWindowRect(hwnd, out var wr)
                ? MonitorFromPoint(new Pt { X = (wr.L + wr.R) / 2, Y = (wr.T + wr.B) / 2 }, 2 /* MONITOR_DEFAULTTONEAREST */)
                : MonitorFromWindow(hwnd, 2);
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
            {
                using (adapter)
                {
                    for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                    {
                        using (output)
                        {
                            if (output.Description.Monitor != mon) continue;
                            using var o6 = output.QueryInterfaceOrNull<IDXGIOutput6>();
                            if (o6 == null) return new OutputInfo(false, output.Description.DeviceName, ColorSpaceType.RgbFullG22NoneP709, 8, 0, 0, 0);
                            var d = o6.Description1;
                            return new OutputInfo(d.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020, d.DeviceName, d.ColorSpace, (int)d.BitsPerColor,
                                d.MaxLuminance, d.MinLuminance, d.MaxFullFrameLuminance);
                        }
                    }
                }
            }
        }
        catch { }
        return null;
    }

    /// <summary>Every output DXGI reports (diagnostics: --hdrtest).</summary>
    public static IEnumerable<OutputInfo> All(IDXGIFactory1 factory)
    {
        var list = new List<OutputInfo>();
        for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
            using (adapter)
                for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                    using (output)
                    using (var o6 = output.QueryInterfaceOrNull<IDXGIOutput6>())
                    {
                        if (o6 == null) continue;
                        var d = o6.Description1;
                        list.Add(new OutputInfo(d.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020, d.DeviceName + " on " + adapter.Description1.Description, d.ColorSpace,
                            (int)d.BitsPerColor, d.MaxLuminance, d.MinLuminance, d.MaxFullFrameLuminance));
                    }
        return list;
    }
}
