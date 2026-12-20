using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NesCore;

namespace NesEmu;

/// <summary>A physical controller (XInput slot or DirectInput/HID game controller) in the normalized layout.</summary>
public sealed class PadDevice
{
    public string Id = "", TypeKey = "", Name = "";
    /// <summary>Which kind of pad (button names on screen; PlayStation pads also get rumble, light bar and motion here).</summary>
    public PadFamily Family;
    public int XSlot = -1;
    public bool IsXInput => XSlot >= 0;
    public volatile bool Connected;
    /// <summary>Current state (XInput: polled; HID: updated by WM_INPUT on the UI thread). Torn reads are harmless.</summary>
    public PadState State;
    public PadInfo Info => new(Id, TypeKey, Name);
    /// <summary>Motion sensors (PlayStation pads once they send full reports; otherwise not <see cref="PadMotion.Valid"/>).
    /// Written with <see cref="State"/>; torn reads are harmless.</summary>
    public PadMotion Motion;

    // HID
    internal IntPtr Handle, Preparsed;
    internal int ReportBytes, MaxUsages;
    internal int[] ButtonMap = Array.Empty<int>();
    internal HidValue[] Values = Array.Empty<HidValue>();
    /// <summary>PlayStation pad: connected over Bluetooth (report ids and CRCs differ from USB).</summary>
    internal bool Bluetooth;
    internal PadCalibration Calibration = PadCalibration.Nominal;
    /// <summary>PlayStation pad: the output side (rumble, lights), owned by the PlayStation writer thread.</summary>
    internal SonyLink? Sony;
}

struct HidValue { public ushort Usage; public int Axis; public bool Invert, Trigger, Hat; public int Min, Max, Bits; }

/// <summary>
/// Controller enumeration and reading. XInput (Xbox-compatible pads, ids "xinput:0".."xinput:3" = the XInput slot / player light)
/// is polled; every other game controller (DualShock / DualSense, Switch Pro, 8BitDo D-mode, generic USB) comes through Raw Input
/// (WM_INPUT for HID usage joystick / gamepad / multi-axis, parsed with hid.dll's HidP_* functions) with id "hid:" + device path.
/// XInput pads also expose an "IG_" HID collection; those are skipped so each pad appears once.
/// Raw input is registered with INPUTSINK (also in the background; <see cref="Input"/> decides whether to use it) and DEVNOTIFY
/// (hot-plug). No extra libraries: nothing to bundle in the single-file exe.
/// </summary>
public sealed partial class InputDevices
{
    // ---------------------------------------------------------------- XInput
    [StructLayout(LayoutKind.Sequential)] struct XInputGamepad { public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)] struct XInputState { public uint Packet; public XInputGamepad Pad; }
    [StructLayout(LayoutKind.Sequential)] struct XInputVibration { public ushort Left, Right; }
    [StructLayout(LayoutKind.Sequential)] struct XInputCaps { public byte Type, SubType; public ushort Flags; public XInputGamepad Pad; public XInputVibration Vib; }
    [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint index, out XInputState state);
    [DllImport("xinput1_4.dll")] static extern uint XInputSetState(uint index, ref XInputVibration vib);
    [DllImport("xinput1_4.dll")] static extern uint XInputGetCapabilities(uint index, uint flags, out XInputCaps caps);

    readonly PadDevice[] _x = new PadDevice[4];
    readonly long[] _nextProbe = new long[4];
    bool _xinputBroken;

    // ---------------------------------------------------------------- state
    readonly object _lock = new();
    readonly List<PadDevice> _hid = new();
    PadDevice[] _connected = Array.Empty<PadDevice>();
    int _version;
    MsgWindow? _window;

    /// <summary>Connected controllers (XInput slots first, then HID in arrival order). Replaced, never mutated: safe to keep.</summary>
    public PadDevice[] Connected => Volatile.Read(ref _connected);
    /// <summary>Changes whenever a controller connects or disconnects.</summary>
    public int Version => Volatile.Read(ref _version);
    /// <summary>(device, connected) on hot-plug. HID: UI thread; XInput: the thread that polled.</summary>
    public event Action<PadDevice, bool>? Hotplug;
    public string Status { get; private set; } = "";

    public InputDevices()
    {
        for (int i = 0; i < 4; i++) _x[i] = new PadDevice { Id = "xinput:" + i, TypeKey = "xinput", XSlot = i, Name = "Xbox controller " + (i + 1) + " (XInput)", Family = PadFamily.Xbox };
    }

    /// <summary>Starts HID input (call on the UI thread; WM_INPUT arrives there) and probes XInput once.</summary>
    public void Start()
    {
        try
        {
            _window = new MsgWindow(this);
            var devs = new RawInputDevice[]
            {
                new() { UsagePage = 1, Usage = 4, Flags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, Target = _window.Handle },
                new() { UsagePage = 1, Usage = 5, Flags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, Target = _window.Handle },
                new() { UsagePage = 1, Usage = 8, Flags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, Target = _window.Handle },
            };
            if (!RegisterRawInputDevices(devs, (uint)devs.Length, (uint)Marshal.SizeOf<RawInputDevice>())) Status = "Raw input registration failed (" + Marshal.GetLastWin32Error() + ")";
            Enumerate();
        }
        catch (Exception ex) { Status = "HID controllers unavailable: " + ex.Message; }
        PollXInput();
    }

    public void Stop()
    {
        StopPlayStation();
        try { _window?.DestroyHandle(); } catch { }
        _window = null;
        lock (_lock)
            foreach (var d in _hid)
                if (d.Preparsed != IntPtr.Zero) { Marshal.FreeHGlobal(d.Preparsed); d.Preparsed = IntPtr.Zero; d.Connected = false; }
    }

    void Publish(PadDevice d, bool connected)
    {
        lock (_lock)
        {
            if (d.Connected == connected) return;
            d.Connected = connected;
            if (!connected) d.State = default;
            var list = new List<PadDevice>();
            foreach (var x in _x) if (x.Connected) list.Add(x);
            foreach (var h in _hid) if (h.Connected) list.Add(h);
            Volatile.Write(ref _connected, list.ToArray());
            PadLabels.Default = PadLabels.Common(list.Select(x => x.Family));
            Interlocked.Increment(ref _version);
        }
        Hotplug?.Invoke(d, connected);
    }

    /// <summary>Reads the XInput pads (disconnected slots are re-probed every 2 s: probing an empty slot is slow). Any thread.</summary>
    public void PollXInput()
    {
        if (_xinputBroken) return;
        long now = Environment.TickCount64;
        try
        {
            for (int i = 0; i < 4; i++)
            {
                var d = _x[i];
                if (!d.Connected && now < Volatile.Read(ref _nextProbe[i])) continue;
                if (XInputGetState((uint)i, out var s) != 0)
                {
                    Volatile.Write(ref _nextProbe[i], now + 2000);
                    if (d.Connected) Publish(d, false);
                    continue;
                }
                if (!d.Connected)
                {
                    if (XInputGetCapabilities((uint)i, 1, out var caps) == 0) d.Name = "Xbox controller " + (i + 1) + SubType(caps.SubType);
                    Publish(d, true);
                }
                d.State = XInputLayout.ToState(s.Pad.Buttons, s.Pad.LT, s.Pad.RT, s.Pad.LX, s.Pad.LY, s.Pad.RX, s.Pad.RY);
            }
        }
        catch { _xinputBroken = true; } // no xinput1_4.dll
    }

    static string SubType(byte t) => t switch
    {
        2 => " (XInput wheel)", 3 => " (XInput arcade stick)", 4 => " (XInput flight stick)", 5 => " (XInput dance pad)",
        6 or 7 => " (XInput guitar)", 8 => " (XInput drum kit)", 0x13 => " (XInput arcade pad)", _ => " (XInput)",
    };

    /// <summary>Short rumble on an XInput or PlayStation pad (to find out which one it is); false if the pad cannot rumble.</summary>
    public bool Identify(PadDevice d)
    {
        if (d.Sony != null) return IdentifyPlayStation(d);
        if (!d.IsXInput || !d.Connected || _xinputBroken) return false;
        try
        {
            var v = new XInputVibration { Left = 40000, Right = 40000 };
            if (XInputSetState((uint)d.XSlot, ref v) != 0) return false;
            int slot = d.XSlot;
            System.Threading.Timer? t = null;
            t = new System.Threading.Timer(_ =>
            {
                try { var z = new XInputVibration(); _ = XInputSetState((uint)slot, ref z); }
                catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { } // a timer callback must never throw
                // each timer removes itself once the rumble is off (disposing one early would leave the pad rumbling)
                lock (_timers) { _timers.Remove(t!); }
                t!.Dispose();
            });
            lock (_timers) _timers.Add(t); // rooted until it fires
            t.Change(400, Timeout.Infinite);
            return true;
        }
        catch { return false; }
    }
    readonly List<System.Threading.Timer> _timers = new();

    // ---------------------------------------------------------------- Raw Input / HID
    const uint RIDEV_INPUTSINK = 0x100, RIDEV_DEVNOTIFY = 0x2000, RIM_TYPEHID = 2;
    const uint RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICENAME = 0x20000007, RIDI_DEVICEINFO = 0x2000000b, RID_INPUT = 0x10000003;
    const int WM_INPUT = 0x00FF, WM_INPUT_DEVICE_CHANGE = 0x00FE;
    const int HIDP_STATUS_SUCCESS = 0x00110000;

    [StructLayout(LayoutKind.Sequential)] struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] struct RawInputDeviceList { public IntPtr Device; public uint Type; }
    [StructLayout(LayoutKind.Sequential)]
    unsafe struct HidpCaps
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        public fixed ushort Reserved[17];
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices, NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputDeviceList([Out] RawInputDeviceList[]? list, ref uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputDeviceInfoW(IntPtr device, uint command, IntPtr data, ref uint size);
    [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr preparsed, out HidpCaps caps);
    [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int reportType, byte[] caps, ref ushort length, IntPtr preparsed);
    [DllImport("hid.dll")] static extern uint HidP_MaxUsageListLength(int reportType, ushort usagePage, IntPtr preparsed);
    [DllImport("hid.dll")] static extern unsafe int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, ushort* usages, ref uint length, IntPtr preparsed, byte* report, uint reportLength);
    [DllImport("hid.dll")] static extern unsafe int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint value, IntPtr preparsed, byte* report, uint reportLength);
    [DllImport("hid.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.U1)] static extern bool HidD_GetProductString(IntPtr device, char[] buffer, uint length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    sealed class MsgWindow : NativeWindow
    {
        readonly InputDevices _owner;
        public MsgWindow(InputDevices owner) { _owner = owner; CreateHandle(new CreateParams { Caption = "BeamRacer input", Parent = new IntPtr(-3) /* HWND_MESSAGE */ }); }
        protected override void WndProc(ref Message m)
        {
            try
            {
                if (m.Msg == WM_INPUT) _owner.OnInput(m.LParam);
                else if (m.Msg == WM_INPUT_DEVICE_CHANGE)
                {
                    if ((long)m.WParam == 1) _owner.Add(m.LParam); else if ((long)m.WParam == 2) _owner.Remove(m.LParam);
                }
            }
            catch { /* a misbehaving device must never take the app down */ }
            base.WndProc(ref m);
        }
    }

    void Enumerate()
    {
        uint n = 0, sz = (uint)Marshal.SizeOf<RawInputDeviceList>();
        if (GetRawInputDeviceList(null, ref n, sz) == uint.MaxValue || n == 0) return;
        var list = new RawInputDeviceList[n];
        if (GetRawInputDeviceList(list, ref n, sz) == uint.MaxValue) return;
        foreach (var d in list) if (d.Type == RIM_TYPEHID) Add(d.Device);
    }

    static string? DeviceName(IntPtr h)
    {
        uint size = 0;
        if (GetRawInputDeviceInfoW(h, RIDI_DEVICENAME, IntPtr.Zero, ref size) == uint.MaxValue || size == 0 || size > 4096) return null;
        IntPtr buf = Marshal.AllocHGlobal((int)size * 2);
        try { return GetRawInputDeviceInfoW(h, RIDI_DEVICENAME, buf, ref size) == uint.MaxValue ? null : Marshal.PtrToStringUni(buf); }
        finally { Marshal.FreeHGlobal(buf); }
    }

    static string Product(string path)
    {
        IntPtr f = CreateFileW(path, 0, 3 /* share read | write */, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
        if (f == IntPtr.Zero || f == new IntPtr(-1)) return "";
        try { var b = new char[127]; return HidD_GetProductString(f, b, (uint)(b.Length * 2)) ? new string(b).TrimEnd('\0').Trim() : ""; }
        finally { CloseHandle(f); }
    }

    void Add(IntPtr h)
    {
        lock (_lock) foreach (var d in _hid) if (d.Connected && d.Handle == h) return;
        // device info: HID usage page / usage, vendor / product
        uint size = 64;
        IntPtr info = Marshal.AllocHGlobal(64);
        int vid, pid; ushort page, usage;
        try
        {
            Marshal.WriteInt32(info, 32);
            if (GetRawInputDeviceInfoW(h, RIDI_DEVICEINFO, info, ref size) == uint.MaxValue) return;
            if ((uint)Marshal.ReadInt32(info, 4) != RIM_TYPEHID) return;
            vid = Marshal.ReadInt32(info, 8); pid = Marshal.ReadInt32(info, 12);
            page = (ushort)Marshal.ReadInt16(info, 20); usage = (ushort)Marshal.ReadInt16(info, 22);
        }
        finally { Marshal.FreeHGlobal(info); }
        if (page != 1 || usage is not (4 or 5 or 8)) return;
        string? path = DeviceName(h);
        if (path == null) return;
        if (path.Contains("IG_", StringComparison.OrdinalIgnoreCase)) // XInput pad: read through XInput
        {
            if (vid == PadFamilies.ValveVendor) NoteSteamVirtual(h, true);
            return;
        }
        // report descriptor (preparsed data)
        size = 0;
        if (GetRawInputDeviceInfoW(h, RIDI_PREPARSEDDATA, IntPtr.Zero, ref size) == uint.MaxValue || size == 0) return;
        IntPtr pre = Marshal.AllocHGlobal((int)size);
        if (GetRawInputDeviceInfoW(h, RIDI_PREPARSEDDATA, pre, ref size) == uint.MaxValue || HidP_GetCaps(pre, out var caps) != HIDP_STATUS_SUCCESS)
        {
            Marshal.FreeHGlobal(pre);
            return;
        }
        var values = new List<HidValue>();
        if (caps.NumberInputValueCaps > 0)
        {
            ushort len = caps.NumberInputValueCaps;
            var vc = new byte[72 * len];
            if (HidP_GetValueCaps(0, vc, ref len, pre) == HIDP_STATUS_SUCCESS)
            {
                var raw = new List<(ushort Usage, int Min, int Max, int Bits)>();
                for (int i = 0; i < len; i++)
                {
                    var c = vc.AsSpan(i * 72, 72);
                    if (BinaryPrimitives.ReadUInt16LittleEndian(c) != 1) continue; // generic desktop page only
                    bool isRange = c[12] != 0;
                    ushort u0 = BinaryPrimitives.ReadUInt16LittleEndian(c[56..]), u1 = isRange ? BinaryPrimitives.ReadUInt16LittleEndian(c[58..]) : u0;
                    int bits = BinaryPrimitives.ReadUInt16LittleEndian(c[18..]);
                    int min = BinaryPrimitives.ReadInt32LittleEndian(c[40..]), max = BinaryPrimitives.ReadInt32LittleEndian(c[44..]);
                    if (max <= min && bits is > 0 and < 32) { min = 0; max = (1 << bits) - 1; } // descriptors that declare unsigned ranges as signed
                    for (int u = u0; u <= u1 && u < u0 + 16; u++) raw.Add(((ushort)u, min, max, bits));
                }
                bool Has(int u) => raw.Exists(r => r.Usage == u);
                bool hz = Has(HidLayout.UsageZ), hrz = Has(HidLayout.UsageRz), hrx = Has(HidLayout.UsageRx), hry = Has(HidLayout.UsageRy);
                bool hatDone = false;
                foreach (var r in raw)
                {
                    if (r.Usage == HidLayout.UsageHat && !hatDone) { hatDone = true; values.Add(new HidValue { Usage = r.Usage, Hat = true, Min = r.Min, Max = r.Max, Bits = r.Bits }); continue; }
                    int ax = HidLayout.AxisFor(r.Usage, hz, hrz, hrx, hry, out bool inv, out bool trig);
                    if (ax >= 0 && !values.Exists(v => !v.Hat && v.Axis == ax))
                        values.Add(new HidValue { Usage = r.Usage, Axis = ax, Invert = inv, Trigger = trig, Min = r.Min, Max = r.Max, Bits = r.Bits });
                }
            }
        }
        string id = "hid:" + path.ToLowerInvariant();
        string product = Product(path), family = HidLayout.Family(vid, pid);
        string name = family.Length > 0 && !product.Contains(family, StringComparison.OrdinalIgnoreCase)
            ? (product.Length > 0 ? family + " - " + product : family)
            : product.Length > 0 ? product : $"Game controller {vid:X4}:{pid:X4}";
        PadDevice? dev;
        lock (_lock)
        {
            dev = _hid.Find(d => d.Id == id);
            if (dev == null) { dev = new PadDevice { Id = id }; _hid.Add(dev); }
            else if (dev.Preparsed != IntPtr.Zero) Marshal.FreeHGlobal(dev.Preparsed);
            dev.TypeKey = $"hid:{vid:x4}:{pid:x4}";
            dev.Family = PadFamilies.Of(vid, pid);
            dev.Name = name;
            dev.Handle = h;
            dev.Preparsed = pre;
            dev.ReportBytes = caps.InputReportByteLength;
            dev.MaxUsages = (int)Math.Clamp(HidP_MaxUsageListLength(0, 9, pre), 0, 128);
            dev.ButtonMap = HidLayout.ButtonMap(vid, pid);
            dev.Values = values.ToArray();
            dev.State = default;
            dev.Motion = default;
            // Bluetooth: the HID-over-Bluetooth service in the path, or reports longer than the USB ones
            dev.Bluetooth = path.Contains("00001124-0000-1000-8000-00805f9b34fb", StringComparison.OrdinalIgnoreCase) || caps.InputReportByteLength > PlayStationReports.UsbInputSize;
        }
        if (PadFamilies.IsPlayStation(dev.Family)) AttachPlayStation(dev, path, caps.OutputReportByteLength, caps.FeatureReportByteLength);
        Publish(dev, true);
    }

    void Remove(IntPtr h)
    {
        NoteSteamVirtual(h, false);
        PadDevice? dev;
        lock (_lock) dev = _hid.Find(d => d.Connected && d.Handle == h);
        if (dev != null) { DetachPlayStation(dev); Publish(dev, false); }
    }

    byte[] _buf = new byte[1024];
    readonly ushort[] _usages = new ushort[128];

    unsafe void OnInput(IntPtr hRaw)
    {
        int header = 8 + 2 * IntPtr.Size;
        uint size = 0;
        if (GetRawInputData(hRaw, RID_INPUT, IntPtr.Zero, ref size, (uint)header) == uint.MaxValue || size == 0 || size > 1 << 16) return;
        if (_buf.Length < size) _buf = new byte[size];
        fixed (byte* p = _buf)
        {
            if (GetRawInputData(hRaw, RID_INPUT, (IntPtr)p, ref size, (uint)header) == uint.MaxValue) return;
            if (*(uint*)p != RIM_TYPEHID) return;
            IntPtr h = *(IntPtr*)(p + 8);
            PadDevice? dev = null;
            var hid = _hid; // UI thread only mutates; Add / Remove also run on the UI thread
            for (int i = 0; i < hid.Count; i++) if (hid[i].Connected && hid[i].Handle == h) { dev = hid[i]; break; }
            if (dev == null) return;
            uint sizeHid = *(uint*)(p + header), count = *(uint*)(p + header + 4);
            byte* data = p + header + 8;
            if (sizeHid == 0 || header + 8 + (long)sizeHid * count > size) return;
            for (uint r = 0; r < count; r++) Parse(dev, data + r * sizeHid, sizeHid);
        }
    }

    unsafe void Parse(PadDevice d, byte* report, uint len)
    {
        if (d.Sony != null)
        {
            // full reports (and the extended Bluetooth ones, which the HID descriptor does not describe) are read directly
            var st = d.State;
            var mo = d.Motion;
            if (PlayStationReports.ParseInput(d.Family, d.Bluetooth, new ReadOnlySpan<byte>(report, (int)len), ref st, ref mo, d.Calibration))
            {
                d.State = st;
                d.Motion = mo;
                return;
            }
        }
        var s = d.State;
        bool any = false;
        uint n = (uint)Math.Min(d.MaxUsages, _usages.Length);
        if (n > 0)
            fixed (ushort* u = _usages)
                if (HidP_GetUsages(0, 9, 0, u, ref n, d.Preparsed, report, len) == HIDP_STATUS_SUCCESS)
                {
                    uint b = s.Buttons & (1u << PadElem.DUp | 1u << PadElem.DDown | 1u << PadElem.DLeft | 1u << PadElem.DRight); // hat bits kept
                    for (int i = 0; i < n; i++)
                    {
                        int raw = u[i];
                        if (raw is >= 1 and <= 32 && d.ButtonMap[raw - 1] is int e and >= 0 and < 32) b |= 1u << e;
                    }
                    s.Buttons = b;
                    any = true;
                }
        foreach (var v in d.Values)
        {
            if (HidP_GetUsageValue(0, 1, 0, v.Usage, out uint val, d.Preparsed, report, len) != HIDP_STATUS_SUCCESS) continue;
            long x = val;
            if (v.Min < 0 && v.Bits is > 0 and < 32 && (val & (1u << (v.Bits - 1))) != 0) x = (long)val - (1L << v.Bits);
            any = true;
            if (v.Hat)
            {
                const uint dirs = 1u << PadElem.DUp | 1u << PadElem.DDown | 1u << PadElem.DLeft | 1u << PadElem.DRight;
                s.Buttons = (s.Buttons & ~dirs) | HidLayout.HatButtons((int)x, v.Min, v.Max);
            }
            else s.SetAxis(v.Axis, HidLayout.Normalize(x, v.Min, v.Max, v.Invert, v.Trigger));
        }
        if (any) d.State = s;
    }
}
