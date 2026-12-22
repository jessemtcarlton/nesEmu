using NesCore;

namespace NesEmu;

// A controller as the emulation host sees it. The HID fields and the PlayStation output link are filled and used only by the
// Windows device code (src/NesEmu/InputDevices*.cs); other platforms leave them at their defaults.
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

/// <summary>The output side of one PlayStation pad: its HID file, what it should show and whether that has been sent.
/// Fields are guarded by the Windows device code's PlayStation lock (InputDevices.PlayStation.cs).</summary>
sealed class SonyLink
{
    public required PadDevice Dev;
    public required string Path;
    public int OutLen, FeatLen;
    public IntPtr File = new(-1); // InputDevices.NoFile: not open
    public bool Calibrated, Gone, Dirty;
    /// <summary>We have changed the light bar (so it is put back to neutral when we stop).</summary>
    public bool LightsOwned;
    public PlayStationOutput Want;
    public long RumbleOffAt;
    public int Sequence;
}
