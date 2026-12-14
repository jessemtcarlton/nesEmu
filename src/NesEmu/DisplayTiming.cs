using System.Runtime.InteropServices;

namespace NesEmu;

/// <summary>Refresh rate of the monitor a window is on (exact rational via QueryDisplayConfig) and DWM's vblank clock.</summary>
static unsafe class DisplayTiming
{
    [StructLayout(LayoutKind.Sequential)] struct Luid { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] struct Rational { public uint Num, Den; }
    [StructLayout(LayoutKind.Sequential)]
    struct PathInfo
    {
        public Luid SrcAdapter; public uint SrcId, SrcModeIdx, SrcFlags;
        public Luid TgtAdapter; public uint TgtId, TgtModeIdx, Tech, Rotation, Scaling;
        public Rational Refresh; public uint ScanOrder; public int Available; public uint TgtFlags;
        public uint Flags;
    }
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    struct ModeInfo
    {
        public uint InfoType, Id; public Luid Adapter;
        // DISPLAYCONFIG_TARGET_MODE.targetVideoSignalInfo (when InfoType == 2)
        public ulong PixelRate; public Rational HSync, VSync;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SourceName
    {
        public uint Type, Size; public Luid Adapter; public uint Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string GdiName;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx
    {
        public int Size; public Rectangle Monitor, Work; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [StructLayout(LayoutKind.Sequential)] struct Rectangle { public int L, T, R, B; }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint nPaths, [Out] PathInfo[] paths, ref uint nModes, [Out] ModeInfo[] modes, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SourceName req);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr mon, ref MonitorInfoEx mi);

    /// <summary>Exact refresh rate (Hz) of the monitor showing hwnd, or 0 if unknown.</summary>
    public static double RefreshRate(IntPtr hwnd)
    {
        try
        {
            var mon = MonitorFromWindow(hwnd, 2 /* nearest */);
            var mi = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (!GetMonitorInfo(mon, ref mi)) return 0;
            if (GetDisplayConfigBufferSizes(2 /* QDC_ONLY_ACTIVE_PATHS */, out uint np, out uint nm) != 0) return 0;
            var paths = new PathInfo[np];
            var modes = new ModeInfo[nm];
            if (QueryDisplayConfig(2, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return 0;
            double first = 0;
            for (int i = 0; i < np; i++)
            {
                var p = paths[i];
                double hz = 0;
                if (p.TgtModeIdx < nm && modes[p.TgtModeIdx].InfoType == 2 && modes[p.TgtModeIdx].VSync.Den != 0)
                    hz = modes[p.TgtModeIdx].VSync.Num / (double)modes[p.TgtModeIdx].VSync.Den;
                else if (p.Refresh.Den != 0) hz = p.Refresh.Num / (double)p.Refresh.Den;
                if (hz <= 0) continue;
                if (first == 0) first = hz;
                var req = new SourceName { Type = 1 /* GET_SOURCE_NAME */, Size = (uint)Marshal.SizeOf<SourceName>(), Adapter = p.SrcAdapter, Id = p.SrcId };
                if (DisplayConfigGetDeviceInfo(ref req) == 0 && string.Equals(req.GdiName, mi.Device, StringComparison.OrdinalIgnoreCase)) return hz;
            }
            return first;
        }
        catch { return 0; }
    }

    /// <summary>Every active display path: GDI name and refresh (diagnostics).</summary>
    public static string Describe()
    {
        var sb = new System.Text.StringBuilder();
        if (GetDisplayConfigBufferSizes(2, out uint np, out uint nm) != 0) return "QueryDisplayConfig unavailable";
        var paths = new PathInfo[np];
        var modes = new ModeInfo[nm];
        if (QueryDisplayConfig(2, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return "QueryDisplayConfig failed";
        for (int i = 0; i < np; i++)
        {
            var p = paths[i];
            var req = new SourceName { Type = 1, Size = (uint)Marshal.SizeOf<SourceName>(), Adapter = p.SrcAdapter, Id = p.SrcId };
            DisplayConfigGetDeviceInfo(ref req);
            string mode = p.TgtModeIdx < nm ? $"mode[{p.TgtModeIdx}] type {modes[p.TgtModeIdx].InfoType} vsync {modes[p.TgtModeIdx].VSync.Num}/{modes[p.TgtModeIdx].VSync.Den}" : "no mode";
            sb.Append($"{req.GdiName}: path refresh {p.Refresh.Num}/{p.Refresh.Den}, {mode}; ");
        }
        return sb.ToString();
    }

    // DWM_TIMING_INFO (dwmapi.h, pack 1, 292 bytes): only the leading fields are read.
    [StructLayout(LayoutKind.Sequential, Pack = 1, Size = 292)]
    struct DwmTimingInfo
    {
        public uint Size;
        public Rational RateRefresh;
        public ulong QpcRefreshPeriod;
        public Rational RateCompose;
        public ulong QpcVBlank;
        public ulong CRefresh;
    }
    [DllImport("dwmapi.dll")] static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, ref DwmTimingInfo info);

    /// <summary>DWM's composition clock: QPC time of the last vblank and the refresh period in QPC ticks (false if unavailable).</summary>
    public static bool DwmVBlank(out long qpcVBlank, out long qpcPeriod, out double hz)
    {
        qpcVBlank = qpcPeriod = 0; hz = 0;
        try
        {
            var ti = new DwmTimingInfo { Size = 292 };
            if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref ti) != 0) return false;
            qpcVBlank = (long)ti.QpcVBlank; qpcPeriod = (long)ti.QpcRefreshPeriod;
            hz = ti.RateRefresh.Den != 0 ? ti.RateRefresh.Num / (double)ti.RateRefresh.Den : 0;
            return qpcPeriod > 0;
        }
        catch { return false; }
    }
}
