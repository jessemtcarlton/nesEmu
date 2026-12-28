using System.Runtime.InteropServices;
using System.Globalization;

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
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TargetName
    {
        public uint Type, Size; public Luid Adapter; public uint Id;
        public uint Flags, OutputTech; public ushort MfgId, ProductId; public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TargetName req);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr mon, ref MonitorInfoEx mi);

    /// <summary>Exact refresh rate (Hz) of the monitor showing hwnd, or 0 if unknown.</summary>
    public static double RefreshRate(IntPtr hwnd) => FindPath(hwnd, out _, out double hz) ? hz : 0;

    /// <summary>Number of active display paths (monitors), 0 if unknown.</summary>
    public static int ActiveDisplays()
    {
        try { return GetDisplayConfigBufferSizes(2, out uint np, out _) == 0 ? (int)np : 0; } catch { return 0; }
    }

    /// <summary>The GDI device name ("\\.\DISPLAY1") of the monitor showing hwnd, or null (the cross-platform app's vblank clock
    /// opens that monitor's adapter, BeamRacer.Avalonia/Platform/VBlankPresenter.cs).</summary>
    public static string? MonitorDevice(IntPtr hwnd)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var mi = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
        return GetMonitorInfo(MonitorFromWindow(hwnd, 2 /* nearest */), ref mi) ? mi.Device : null;
    }

    /// <summary>The display path (and its refresh) of the monitor showing hwnd; falls back to the first path.</summary>
    static bool FindPath(IntPtr hwnd, out PathInfo path, out double hz)
    {
        path = default; hz = 0;
        try
        {
            var mon = MonitorFromWindow(hwnd, 2 /* nearest */);
            var mi = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (!GetMonitorInfo(mon, ref mi)) return false;
            if (GetDisplayConfigBufferSizes(2 /* QDC_ONLY_ACTIVE_PATHS */, out uint np, out uint nm) != 0) return false;
            var paths = new PathInfo[np];
            var modes = new ModeInfo[nm];
            if (QueryDisplayConfig(2, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return false;
            bool haveFirst = false;
            for (int i = 0; i < np; i++)
            {
                var p = paths[i];
                double h = 0;
                if (p.TgtModeIdx < nm && modes[p.TgtModeIdx].InfoType == 2 && modes[p.TgtModeIdx].VSync.Den != 0)
                    h = modes[p.TgtModeIdx].VSync.Num / (double)modes[p.TgtModeIdx].VSync.Den;
                else if (p.Refresh.Den != 0) h = p.Refresh.Num / (double)p.Refresh.Den;
                if (h <= 0) continue;
                if (!haveFirst) { haveFirst = true; path = p; hz = h; }
                var req = new SourceName { Type = 1 /* GET_SOURCE_NAME */, Size = (uint)Marshal.SizeOf<SourceName>(), Adapter = p.SrcAdapter, Id = p.SrcId };
                if (DisplayConfigGetDeviceInfo(ref req) == 0 && string.Equals(req.GdiName, mi.Device, StringComparison.OrdinalIgnoreCase)) { path = p; hz = h; return true; }
            }
            return haveFirst;
        }
        catch { return false; }
    }

    // DISPLAYCONFIG_SDR_WHITE_LEVEL: header (type 11 = DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL) + SDRWhiteLevel
    [StructLayout(LayoutKind.Sequential)]
    struct SdrWhiteLevelInfo { public uint Type, Size; public Luid Adapter; public uint Id; public uint SdrWhiteLevel; }
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SdrWhiteLevelInfo req);

    /// <summary>
    /// Windows' SDR content brightness for the monitor showing hwnd, in nits (Settings > Display > HDR > "SDR content
    /// brightness": the white level SDR apps are shown at in HDR mode), or 0 if unknown. SDRWhiteLevel 1000 = 80 nits.
    /// </summary>
    public static double SdrWhiteNits(IntPtr hwnd)
    {
        try
        {
            if (!FindPath(hwnd, out var p, out _)) return 0;
            var req = new SdrWhiteLevelInfo { Type = 11, Size = (uint)Marshal.SizeOf<SdrWhiteLevelInfo>(), Adapter = p.TgtAdapter, Id = p.TgtId };
            return DisplayConfigGetDeviceInfo(ref req) == 0 && req.SdrWhiteLevel > 0 ? req.SdrWhiteLevel / 1000.0 * 80.0 : 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// Variable-refresh range (Hz) the monitor showing hwnd advertises in its EDID, or (0, 0) if none. Only VRR-specific
    /// entries count: the HDMI Forum VSDB (HDMI 2.1 VRR) and AMD's FreeSync VSDB. The generic "display range limits"
    /// descriptor is ignored: ordinary fixed-refresh monitors and TVs list wide ranges there (e.g. 24-120 Hz).
    /// </summary>
    public static (double Min, double Max) VrrRange(IntPtr hwnd)
    {
        if (!OperatingSystem.IsWindows()) return (0, 0); // the EDID is read from the Windows registry
        try
        {
            if (!FindPath(hwnd, out var p, out _)) return (0, 0);
            var req = new TargetName { Type = 2 /* GET_TARGET_NAME */, Size = (uint)Marshal.SizeOf<TargetName>(), Adapter = p.TgtAdapter, Id = p.TgtId };
            if (DisplayConfigGetDeviceInfo(ref req) != 0 || string.IsNullOrEmpty(req.DevicePath)) return (0, 0);
            // \\?\DISPLAY#GSM82C5#7&e988d2&0&UID268#{e6f07b5f-...} -> HKLM\SYSTEM\CurrentControlSet\Enum\DISPLAY\GSM82C5\7&e988d2&0&UID268
            var parts = req.DevicePath.Split('#');
            if (parts.Length < 3) return (0, 0);
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{parts[1]}\{parts[2]}\Device Parameters");
            return key?.GetValue("EDID") is byte[] edid ? ParseVrrRange(edid) : (0, 0);
        }
        catch { return (0, 0); }
    }

    /// <summary>VRR range from an EDID's CTA-861 extension blocks (see <see cref="VrrRange"/>), or (0, 0).</summary>
    public static (double Min, double Max) ParseVrrRange(byte[] edid)
    {
        double min = 0, max = 0;
        for (int e = 1; (e + 1) * 128 <= edid.Length; e++)
        {
            int o = e * 128;
            if (edid[o] != 0x02) continue; // CTA-861 extension
            int end = edid[o + 2] is >= 4 and <= 127 ? edid[o + 2] : 127;
            for (int i = 4; i < end;)
            {
                int tag = edid[o + i] >> 5, len = edid[o + i] & 31;
                if (i + 1 + len > 128) break;
                if (tag == 3 && len >= 3)
                {
                    int b(int k) => edid[o + i + k];
                    int oui = b(1) | b(2) << 8 | b(3) << 16;
                    if (oui == 0xC45DD8 && len >= 10)
                    {
                        // HDMI Forum VSDB: VRRmin = bits 5:0 of byte 9, VRRmax = bits 7:6 of byte 9 (high) + byte 10
                        int vmin = b(9) & 0x3F, vmax = ((b(9) & 0xC0) << 2) | b(10);
                        if (vmin > 0 && vmax > vmin) { min = vmin; max = vmax; }
                    }
                    else if (oui == 0x00001A && len >= 7 && max == 0)
                    {
                        // AMD FreeSync VSDB: version, flags, min refresh, max refresh
                        int vmin = b(6), vmax = b(7);
                        if (vmin > 0 && vmax > vmin) { min = vmin; max = vmax; }
                    }
                }
                i += 1 + len;
            }
        }
        return (min, max);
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
            _ = DisplayConfigGetDeviceInfo(ref req); // on failure the name stays empty, which the line below shows
            string mode = p.TgtModeIdx < nm ? $"mode[{p.TgtModeIdx}] type {modes[p.TgtModeIdx].InfoType} vsync {modes[p.TgtModeIdx].VSync.Num}/{modes[p.TgtModeIdx].VSync.Den}" : "no mode";
            sb.Append(CultureInfo.InvariantCulture, $"{req.GdiName}: path refresh {p.Refresh.Num}/{p.Refresh.Den}, {mode}; ");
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
