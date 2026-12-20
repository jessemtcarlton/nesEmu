using System.Runtime.InteropServices;
using NesCore;
using Brand = NesCore.Branding.Theme;

namespace NesEmu;

/// <summary>The output side of one PlayStation pad: its HID file, what it should show and whether that has been sent.
/// Fields are guarded by <see cref="InputDevices"/>' PlayStation lock.</summary>
sealed class SonyLink
{
    public required PadDevice Dev;
    public required string Path;
    public int OutLen, FeatLen;
    public IntPtr File = InputDevices.NoFile;
    public bool Calibrated, Gone, Dirty;
    /// <summary>We have changed the light bar (so it is put back to neutral when we stop).</summary>
    public bool LightsOwned;
    public PlayStationOutput Want;
    public long RumbleOffAt;
    public int Sequence;
}

// PlayStation pads (DualShock 4, DualSense): rumble, light bar = player colour, motion calibration and the Steam Input
// duplicate hint. Reports are built by PlayStationReports; this file does the Win32 file I/O, on one writer thread so that
// a slow Bluetooth write never holds up the UI or the emulation thread.
public sealed partial class InputDevices
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(IntPtr file, byte[] buffer, int count, out int written, IntPtr overlapped);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] static extern bool HidD_SetOutputReport(IntPtr device, byte[] buffer, int length);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] static extern bool HidD_GetFeature(IntPtr device, byte[] buffer, int length);

    internal static readonly IntPtr NoFile = new(-1);

    /// <summary>
    /// Whether the app may change controllers' state: read the motion calibration (over Bluetooth that switches the pad to
    /// its full reports), rumble, set lights. The selftest turns it off so automated runs never touch a real pad.
    /// </summary>
    public static bool AllowDeviceOutput { get => Volatile.Read(ref _allowOutput); set => Volatile.Write(ref _allowOutput, value); }
    static bool _allowOutput = true;

    /// <summary>Light bar colour per player (the Night Drive accents), and the neutral colour of a pad that drives nobody
    /// and of every pad when the app ends or the setting is turned off.</summary>
    static readonly uint[] PlayerColours = [Brand.Cyan, Brand.Magenta, Brand.Amber, Brand.Green];
    const byte NeutralR = 0, NeutralG = 0, NeutralB = 24;

    readonly object _psLock = new();
    readonly List<SonyLink> _links = new();
    bool _psWake; // set (under _psLock) when the writer has something to do
    Thread? _psThread;
    bool _psStop;
    readonly HashSet<IntPtr> _steamVirtual = new();

    void AttachPlayStation(PadDevice d, string path, int outLen, int featLen)
    {
        var link = new SonyLink { Dev = d, Path = path, OutLen = outLen, FeatLen = featLen };
        lock (_psLock)
        {
            if (d.Sony != null) d.Sony.Gone = true; // reconnected: the old file is closed by the writer
            d.Sony = link;
            d.Calibration = PadCalibration.Nominal;
            _links.Add(link);
            if (_psThread == null && !_psStop)
            {
                _psThread = new Thread(PlayStationWriter) { IsBackground = true, Name = "PlayStation pad output" };
                _psThread.Start();
            }
        }
        Wake();
    }

    void Wake()
    {
        lock (_psLock) { _psWake = true; Monitor.PulseAll(_psLock); }
    }

    void DetachPlayStation(PadDevice d)
    {
        lock (_psLock) if (d.Sony != null) { d.Sony.Gone = true; d.Sony = null; }
        Wake();
    }

    bool IdentifyPlayStation(PadDevice d)
    {
        if (!AllowDeviceOutput || !d.Connected) return false;
        lock (_psLock)
        {
            var l = d.Sony;
            if (l == null) return false;
            l.Want.StrongMotor = l.Want.WeakMotor = 160;
            l.RumbleOffAt = Environment.TickCount64 + 400;
            l.Dirty = true;
        }
        Wake();
        return true;
    }

    /// <summary>Sets a pad's rumble: <paramref name="strong"/> = heavy low-frequency motor, <paramref name="weak"/> = light
    /// high-frequency motor, each 0-1. XInput and PlayStation pads; false if the pad cannot rumble. Any thread.</summary>
    public bool Rumble(PadDevice d, float strong, float weak)
    {
        strong = Math.Clamp(strong, 0, 1); weak = Math.Clamp(weak, 0, 1);
        if (d.IsXInput)
        {
            if (!d.Connected || _xinputBroken) return false;
            try { var v = new XInputVibration { Left = (ushort)(strong * 65535), Right = (ushort)(weak * 65535) }; return XInputSetState((uint)d.XSlot, ref v) == 0; }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
        }
        if (!AllowDeviceOutput) return false;
        lock (_psLock)
        {
            var l = d.Sony;
            if (l == null) return false;
            byte s = (byte)(strong * 255), w = (byte)(weak * 255);
            if (l.Want.StrongMotor == s && l.Want.WeakMotor == w && l.RumbleOffAt == 0) return true;
            l.Want.StrongMotor = s; l.Want.WeakMotor = w;
            l.RumbleOffAt = 0;
            l.Dirty = true;
        }
        Wake();
        return true;
    }

    /// <summary>
    /// Shows on each PlayStation pad which player it drives (<paramref name="assign"/>: per player, indexes into
    /// <paramref name="devs"/>, as <see cref="PadAssigner.Assign"/> gives): light bar in the player's colour, DualSense
    /// player lights 1-4; a pad that drives nobody goes dim. With <paramref name="on"/> false the lights are handed back
    /// (neutral once, then left alone). Cheap: the writes happen on the PlayStation writer thread. Any thread.
    /// </summary>
    public void ShowPlayers(PadDevice[] devs, int[][] assign, bool on)
    {
        if (!AllowDeviceOutput) return;
        bool wake = false;
        lock (_psLock)
        {
            for (int i = 0; i < devs.Length; i++)
            {
                var l = devs[i].Sony;
                if (l == null || l.Gone) continue;
                if (!on && !l.LightsOwned) continue;
                int player = -1;
                if (on) for (int p = 0; p < assign.Length && player < 0; p++) if (Array.IndexOf(assign[p], i) >= 0) player = p;
                byte r = NeutralR, g = NeutralG, b = NeutralB, leds = 0;
                if (player >= 0)
                {
                    uint c = PlayerColours[player % PlayerColours.Length];
                    r = (byte)(c >> 16); g = (byte)(c >> 8); b = (byte)c;
                    leds = PlayStationReports.PlayerLeds(player);
                }
                bool changed = !l.Want.SetLights || l.Want.Red != r || l.Want.Green != g || l.Want.Blue != b || l.Want.PlayerLeds != leds;
                if (!changed && l.LightsOwned == on) continue;
                l.Want.SetLights = true;
                l.Want.Red = r; l.Want.Green = g; l.Want.Blue = b; l.Want.PlayerLeds = leds;
                l.LightsOwned = on;
                l.Dirty = wake = true;
            }
        }
        if (wake) Wake();
    }

    void StopPlayStation()
    {
        Thread? t;
        lock (_psLock)
        {
            _psStop = true;
            // leave every pad as we found it: motors off, our colours replaced by a neutral one
            foreach (var l in _links)
            {
                if (l.Gone) continue;
                if (l.Want.StrongMotor != 0 || l.Want.WeakMotor != 0) { l.Want.StrongMotor = l.Want.WeakMotor = 0; l.Dirty = true; }
                if (l.LightsOwned)
                {
                    l.Want.Red = NeutralR; l.Want.Green = NeutralG; l.Want.Blue = NeutralB; l.Want.PlayerLeds = 0;
                    l.Dirty = true;
                }
            }
            t = _psThread;
        }
        Wake();
        t?.Join(1500);
    }

    void PlayStationWriter()
    {
        var work = new List<(SonyLink L, PlayStationOutput O, int Seq, bool Calibrate, bool Write, bool Close)>();
        var all = new List<SonyLink>();
        while (true)
        {
            bool stop;
            long next = long.MaxValue, now = Environment.TickCount64;
            work.Clear();
            lock (_psLock)
            {
                stop = _psStop;
                for (int i = _links.Count - 1; i >= 0; i--)
                {
                    var l = _links[i];
                    if (l.Gone) { work.Add((l, default, 0, false, false, true)); _links.RemoveAt(i); continue; }
                    if (l.RumbleOffAt != 0)
                    {
                        if (now >= l.RumbleOffAt) { l.Want.StrongMotor = l.Want.WeakMotor = 0; l.RumbleOffAt = 0; l.Dirty = true; }
                        else next = Math.Min(next, l.RumbleOffAt);
                    }
                    bool cal = !l.Calibrated && !stop && AllowDeviceOutput;
                    l.Calibrated |= cal;
                    if (!l.Dirty && !cal) continue;
                    var o = l.Want;
                    o.SetRumble = true;
                    work.Add((l, o, l.Dirty ? l.Sequence++ : 0, cal, l.Dirty, false));
                    l.Dirty = false;
                    if (!l.LightsOwned) l.Want.SetLights = false; // the neutral colour goes out once, then the pad is left alone
                }
                if (stop) { all.AddRange(_links); _links.Clear(); }
            }
            foreach (var (l, o, seq, calibrate, write, close) in work)
            {
                if (close) { CloseLink(l); continue; }
                if (!AllowDeviceOutput) continue;
                if (calibrate) ReadCalibration(l);
                if (write) WriteOutput(l, o, seq);
            }
            if (stop)
            {
                foreach (var l in all) CloseLink(l);
                return;
            }
            int wait = next == long.MaxValue ? Timeout.Infinite : (int)Math.Clamp(next - Environment.TickCount64, 1, 1000);
            lock (_psLock)
            {
                if (!_psWake && !_psStop) Monitor.Wait(_psLock, wait);
                _psWake = false;
            }
        }
    }

    static IntPtr OpenLink(SonyLink l)
    {
        if (l.File != NoFile) return l.File;
        const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, ShareReadWrite = 3, OpenExisting = 3;
        IntPtr f = CreateFileW(l.Path, GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (f == IntPtr.Zero) f = NoFile;
        l.File = f;
        return f;
    }

    static void CloseLink(SonyLink l)
    {
        if (l.File != NoFile) { CloseHandle(l.File); l.File = NoFile; }
    }

    /// <summary>Reads the motion calibration (feature report) into the device; nominal scale if the pad will not say.</summary>
    static void ReadCalibration(SonyLink l)
    {
        var d = l.Dev;
        IntPtr f = OpenLink(l);
        if (f == NoFile || l.FeatLen < 37) return;
        bool ds4 = d.Family == PadFamily.DualShock4;
        var buf = new byte[l.FeatLen];
        buf[0] = ds4 && !d.Bluetooth ? PlayStationReports.Ds4UsbCalibrationId : PlayStationReports.DualSenseCalibrationId; // 0x05 = DS4 Bluetooth too
        if (!HidD_GetFeature(f, buf, buf.Length)) return;
        d.Calibration = PlayStationReports.ParseCalibration(buf, groupedFirst: ds4 && d.Bluetooth);
    }

    static void WriteOutput(SonyLink l, in PlayStationOutput o, int seq)
    {
        IntPtr f = OpenLink(l);
        if (f == NoFile || l.OutLen <= 0) return;
        var d = l.Dev;
        byte[] r = d.Family == PadFamily.DualSense ? PlayStationReports.DualSenseOutput(d.Bluetooth, o, seq) : PlayStationReports.Ds4Output(d.Bluetooth, o);
        // Windows wants exactly the descriptor's longest output report: pad (or cut the USB DualSense report's unused tail)
        var buf = new byte[l.OutLen];
        Array.Copy(r, buf, Math.Min(r.Length, buf.Length));
        if (!WriteFile(f, buf, buf.Length, out _, IntPtr.Zero)) _ = HidD_SetOutputReport(f, buf, buf.Length);
    }

    void NoteSteamVirtual(IntPtr h, bool present)
    {
        lock (_psLock) { if (present) _steamVirtual.Add(h); else _steamVirtual.Remove(h); }
    }

    /// <summary>
    /// A hint for controller setup when a PlayStation pad probably appears twice: Steam Input is running with PlayStation
    /// support and presents it as an Xbox pad too (Steam's virtual XInput pads use Valve's vendor id). "" otherwise.
    /// Nothing is hidden: the user picks which one drives a player.
    /// </summary>
    public string SteamDuplicateHint
    {
        get
        {
            int steam;
            lock (_psLock) steam = _steamVirtual.Count;
            if (steam == 0) return "";
            var sony = Connected.FirstOrDefault(d => PadFamilies.IsPlayStation(d.Family));
            if (sony == null || !Connected.Any(d => d.IsXInput)) return "";
            return $"Steam Input is running: {sony.Name} may also be listed as an Xbox controller. Pick one of the two for a player " +
                   "(or turn off Steam's PlayStation controller support for BeamRacer).";
        }
    }

    /// <summary>Selftest: adds a pretend controller that never touches hardware (its <see cref="PadDevice.State"/> is set by
    /// the caller); <see cref="RemoveTestDevice"/> takes it away again.</summary>
    internal PadDevice AddTestDevice(string id, string name, PadFamily family)
    {
        var d = new PadDevice { Id = id, TypeKey = "test", Name = name, Family = family, ButtonMap = HidLayout.ButtonMap(0, 0) };
        lock (_lock) _hid.Add(d);
        Publish(d, true);
        return d;
    }

    internal void RemoveTestDevice(PadDevice d)
    {
        Publish(d, false);
        lock (_lock) _hid.Remove(d);
    }
}
