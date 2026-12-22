using System.Buffers.Binary;
using NesCore;

namespace NesEmu;

/// <summary>What to send to a PlayStation pad: motors, light bar and (DualSense) the player lights under the touchpad.</summary>
public struct PlayStationOutput
{
    /// <summary>Send the motor values (otherwise the pad keeps its current rumble).</summary>
    public bool SetRumble;
    /// <summary>Left (heavy, low-frequency) and right (light, high-frequency) motor, 0-255.</summary>
    public byte StrongMotor, WeakMotor;
    /// <summary>Send the light bar colour and player lights.</summary>
    public bool SetLights;
    /// <summary>Light bar colour.</summary>
    public byte Red, Green, Blue;
    /// <summary>DualSense player lights: five bits, left to right (<see cref="PlayStationReports.PlayerLeds"/>).</summary>
    public byte PlayerLeds;
}

/// <summary>Sensor calibration of one pad: counts to degrees per second and to g.</summary>
public struct PadCalibration
{
    /// <summary>Gyro bias (counts) and scale (degrees per second per count), per axis.</summary>
    public float GyroBiasX, GyroBiasY, GyroBiasZ, GyroScaleX, GyroScaleY, GyroScaleZ;
    /// <summary>Accelerometer centre (counts) and scale (g per count), per axis.</summary>
    public float AccelBiasX, AccelBiasY, AccelBiasZ, AccelScaleX, AccelScaleY, AccelScaleZ;
    /// <summary>The values came from the pad (false: nominal scale).</summary>
    public bool FromPad;

    /// <summary>Nominal scale for both pads: ±2000 degrees per second and 8192 counts per g at 16 bits, no bias.</summary>
    public static PadCalibration Nominal => new()
    {
        GyroScaleX = PlayStationReports.NominalGyroScale, GyroScaleY = PlayStationReports.NominalGyroScale, GyroScaleZ = PlayStationReports.NominalGyroScale,
        AccelScaleX = PlayStationReports.NominalAccelScale, AccelScaleY = PlayStationReports.NominalAccelScale, AccelScaleZ = PlayStationReports.NominalAccelScale,
    };
}

/// <summary>
/// Sony DualShock 4 and DualSense reports, written from the public descriptions of their layouts (Linux kernel
/// Documentation and hid-playstation / hid-sony report structures as documented, psdevwiki's DS4-USB / DS4-BT pages, and
/// the DualSense write-ups listed in docs/PLAYSTATION.md). No WinForms or Win32 here: NesTest links this file.
/// <list type="bullet">
/// <item>Input: the full report (USB 0x01, 64 bytes; Bluetooth DS4 0x11 / DualSense 0x31, 78 bytes) gives sticks, buttons,
/// analog triggers, touchpad click, the DualSense mute button and the motion sensors. Over Bluetooth a pad sends a short
/// 0x01 report (no sensors) until the host reads its calibration or writes an output report; that one is left to the
/// HID descriptor parser.</item>
/// <item>Output: DS4 USB 0x05 (32 bytes) / Bluetooth 0x11 (78), DualSense USB 0x02 (63) / Bluetooth 0x31 (78). Bluetooth
/// reports end in a CRC-32 over the byte 0xA2 followed by the report without its last four bytes.</item>
/// <item>Calibration: feature report 0x05 (DualSense), 0x02 over USB / 0x05 over Bluetooth (DualShock 4).</item>
/// </list>
/// </summary>
public static class PlayStationReports
{
    /// <summary>Report sizes.</summary>
    public const int UsbInputSize = 64, BtReportSize = 78, Ds4UsbOutputSize = 32, DualSenseUsbOutputSize = 63;
    /// <summary>Report ids.</summary>
    public const byte UsbInputId = 0x01, Ds4BtInputId = 0x11, DualSenseBtInputId = 0x31,
        Ds4UsbOutputId = 0x05, Ds4BtOutputId = 0x11, DualSenseUsbOutputId = 0x02, DualSenseBtOutputId = 0x31,
        DualSenseCalibrationId = 0x05, Ds4UsbCalibrationId = 0x02, Ds4BtCalibrationId = 0x05;
    /// <summary>Seed bytes of the Bluetooth CRC (HID transaction header): input 0xA1, output 0xA2, feature 0xA3.</summary>
    public const byte CrcInputSeed = 0xA1, CrcOutputSeed = 0xA2, CrcFeatureSeed = 0xA3;
    /// <summary>Nominal sensor scale: degrees per second per count (±2000 °/s full scale) and g per count (8192 per g).</summary>
    public const float NominalGyroScale = 2000f / 32768f, NominalAccelScale = 1f / 8192f;

    // ---------------------------------------------------------------- CRC-32
    static readonly uint[] CrcTable = BuildCrcTable();

    static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    /// <summary>CRC-32 (IEEE 802.3, reflected, as zlib) of <paramref name="seed"/> followed by <paramref name="data"/>.</summary>
    public static uint Crc32(byte seed, ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        c = CrcTable[(c ^ seed) & 0xFF] ^ (c >> 8);
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }

    /// <summary>CRC-32 of <paramref name="data"/> alone (the check value of "123456789" is 0xCBF43926).</summary>
    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }

    /// <summary>Writes the Bluetooth CRC into the last four bytes of <paramref name="report"/> (little-endian).</summary>
    public static void SealBluetooth(Span<byte> report, byte seed) =>
        BinaryPrimitives.WriteUInt32LittleEndian(report[^4..], Crc32(seed, report[..^4]));

    /// <summary>Whether a Bluetooth report's CRC (last four bytes) matches.</summary>
    public static bool CheckBluetooth(ReadOnlySpan<byte> report, byte seed) =>
        report.Length > 4 && BinaryPrimitives.ReadUInt32LittleEndian(report[^4..]) == Crc32(seed, report[..^4]);

    // ---------------------------------------------------------------- output
    /// <summary>
    /// DualShock 4 output report. Layout after the report id (USB) or after id + two control bytes (Bluetooth: 0xC4 = "HID
    /// report, CRC present", then 0x00): valid flags (bit 0 motors, bit 1 light bar), a second flag byte, a reserved byte,
    /// right (light) motor, left (heavy) motor, red, green, blue, flash on time, flash off time.
    /// </summary>
    public static byte[] Ds4Output(bool bluetooth, in PlayStationOutput o)
    {
        var r = new byte[bluetooth ? BtReportSize : Ds4UsbOutputSize];
        int c;
        if (bluetooth) { r[0] = Ds4BtOutputId; r[1] = 0xC0 | 4; c = 3; } // low six bits: the pad's report interval, 4 ms
        else { r[0] = Ds4UsbOutputId; c = 1; }
        r[c] = (byte)((o.SetRumble ? 0x01 : 0) | (o.SetLights ? 0x02 : 0));
        r[c + 3] = o.WeakMotor;
        r[c + 4] = o.StrongMotor;
        r[c + 5] = o.Red; r[c + 6] = o.Green; r[c + 7] = o.Blue;
        if (bluetooth) SealBluetooth(r, CrcOutputSeed);
        return r;
    }

    /// <summary>
    /// DualSense output report. Common part (after the id on USB; after id, sequence byte (sequence in the high nibble) and
    /// tag 0x10 on Bluetooth): valid flags 0 (bit 0 compatible vibration, bit 1 haptics select), valid flags 1 (bit 2 light
    /// bar, bit 4 player lights), right (light) motor, left (heavy) motor, ..., at +38 valid flags 2 (bit 1 light bar setup),
    /// +41 light bar setup (2 = fade the start-up light out so ours shows), +42 LED brightness, +43 player lights, +44..46
    /// red, green, blue.
    /// </summary>
    public static byte[] DualSenseOutput(bool bluetooth, in PlayStationOutput o, int sequence = 0)
    {
        var r = new byte[bluetooth ? BtReportSize : DualSenseUsbOutputSize];
        int c;
        if (bluetooth) { r[0] = DualSenseBtOutputId; r[1] = (byte)((sequence & 0x0F) << 4); r[2] = 0x10; c = 3; }
        else { r[0] = DualSenseUsbOutputId; c = 1; }
        if (o.SetRumble)
        {
            r[c] |= 0x03;
            r[c + 2] = o.WeakMotor;
            r[c + 3] = o.StrongMotor;
        }
        if (o.SetLights)
        {
            r[c + 1] |= 0x04 | 0x10;
            r[c + 38] |= 0x02;
            r[c + 41] = 0x02;
            r[c + 43] = (byte)(o.PlayerLeds & 0x1F);
            r[c + 44] = o.Red; r[c + 45] = o.Green; r[c + 46] = o.Blue;
        }
        if (bluetooth) SealBluetooth(r, CrcOutputSeed);
        return r;
    }

    /// <summary>DualSense player light patterns for players 1-4 (five LEDs, bit 0 = leftmost): centre; two; three; four.
    /// 0 for anything else (lights off).</summary>
    public static byte PlayerLeds(int player) => player switch { 0 => 0x04, 1 => 0x0A, 2 => 0x15, 3 => 0x1B, _ => 0 };

    // ---------------------------------------------------------------- input
    // first button byte bits 4-7: Square, Cross, Circle, Triangle; second byte bits 0-7: L1, R1, L2, R2, Share / Create,
    // Options, L3, R3; third byte: bit 0 PS, bit 1 touchpad click, bit 2 mute (DualSense)
    static readonly int[] Face = [PadElem.X, PadElem.A, PadElem.B, PadElem.Y];
    static readonly int[] Middle = [PadElem.LB, PadElem.RB, PadElem.ExtraBase + 6, PadElem.ExtraBase + 7, PadElem.Back, PadElem.Start, PadElem.LS, PadElem.RS];
    static short I16(ReadOnlySpan<byte> d, int at) => BinaryPrimitives.ReadInt16LittleEndian(d[at..]);

    // element numbers of the HID buttons the normalized tables leave unnamed (see HidLayout / PadLabels)
    const int Mute = PadElem.ExtraBase + 14;

    /// <summary>
    /// Parses a full input report into <paramref name="s"/> and <paramref name="m"/>. Returns false (nothing changed) for
    /// reports this does not cover: the short Bluetooth 0x01 report, other ids, short buffers.
    /// </summary>
    public static bool ParseInput(PadFamily family, bool bluetooth, ReadOnlySpan<byte> report, ref PadState s, ref PadMotion m, in PadCalibration cal)
    {
        if (report.IsEmpty) return false;
        bool dualSense = family == PadFamily.DualSense;
        if (!dualSense && family != PadFamily.DualShock4) return false;
        int o;
        if (!bluetooth && report[0] == UsbInputId && report.Length >= UsbInputSize) o = 1;
        else if (bluetooth && !dualSense && report[0] == Ds4BtInputId && report.Length >= BtReportSize) o = 3;
        else if (bluetooth && dualSense && report[0] == DualSenseBtInputId && report.Length >= BtReportSize) o = 2;
        else return false;
        var p = report[o..];
        // DS4: sticks 0-3, buttons 4-6, triggers 7-8, timestamp 9-10 (5.33 µs), temperature 11, gyro 12-17, accel 18-23.
        // DualSense: sticks 0-3, triggers 4-5, sequence 6, buttons 7-10, gyro 15-20, accel 21-26, timestamp 27-30 (1/3 µs).
        int b = dualSense ? 7 : 4, trig = dualSense ? 4 : 7, gyro = dualSense ? 15 : 12, accel = dualSense ? 21 : 18;
        var st = s;
        st.LX = HidLayout.Normalize(p[0], 0, 255, false, false);
        st.LY = HidLayout.Normalize(p[1], 0, 255, true, false);
        st.RX = HidLayout.Normalize(p[2], 0, 255, false, false);
        st.RY = HidLayout.Normalize(p[3], 0, 255, true, false);
        st.LT = HidLayout.Normalize(p[trig], 0, 255, false, true);
        st.RT = HidLayout.Normalize(p[trig + 1], 0, 255, false, true);
        byte b0 = p[b], b1 = p[b + 1], b2 = p[b + 2];
        uint btn = HidLayout.HatButtons(b0 & 0x0F, 0, 7); // 8 = centred, out of range = none
        for (int i = 0; i < 4; i++) if ((b0 & 0x10 << i) != 0) btn |= 1u << Face[i];
        for (int i = 0; i < 8; i++) if ((b1 & 1 << i) != 0) btn |= 1u << Middle[i];
        if ((b2 & 0x01) != 0) btn |= 1u << PadElem.Guide;
        if ((b2 & 0x02) != 0) btn |= 1u << PadElem.Misc;
        if (dualSense && (b2 & 0x04) != 0) btn |= 1u << Mute;
        st.Buttons = btn;
        s = st;

        var mo = m;
        mo.GyroX = (I16(p, gyro) - cal.GyroBiasX) * cal.GyroScaleX;
        mo.GyroY = (I16(p, gyro + 2) - cal.GyroBiasY) * cal.GyroScaleY;
        mo.GyroZ = (I16(p, gyro + 4) - cal.GyroBiasZ) * cal.GyroScaleZ;
        mo.AccelX = (I16(p, accel) - cal.AccelBiasX) * cal.AccelScaleX;
        mo.AccelY = (I16(p, accel + 2) - cal.AccelBiasY) * cal.AccelScaleY;
        mo.AccelZ = (I16(p, accel + 4) - cal.AccelBiasZ) * cal.AccelScaleZ;
        uint raw = dualSense ? BinaryPrimitives.ReadUInt32LittleEndian(p[27..]) : BinaryPrimitives.ReadUInt16LittleEndian(p[9..]);
        if (mo.Valid)
        {
            // unwrap the pad's clock: DS4 16 bits of 16/3 µs, DualSense 32 bits of 1/3 µs
            uint delta = dualSense ? raw - mo.RawTime : (ushort)(raw - mo.RawTime);
            mo.TimestampUs += dualSense ? delta / 3 : delta * 16L / 3;
        }
        mo.RawTime = raw;
        mo.Valid = true;
        m = mo;
        return true;
    }

    // ---------------------------------------------------------------- calibration
    /// <summary>
    /// Calibration from the pad's feature report (DualSense 0x05; DS4 0x02 over USB or 0x05 over Bluetooth), report id
    /// included. Fields (16-bit little-endian from byte 1): gyro bias pitch / yaw / roll, then the readings at a known
    /// positive and negative rate for each axis, the two rates (their sum is twice the reference rate in °/s), then
    /// accelerometer readings at +1 g and -1 g for X, Y and Z. The six gyro readings come in one of two orders (plus and
    /// minus alternating per axis, or the three plus then the three minus; DS4 over Bluetooth uses the second); the order whose
    /// pairs straddle the bias is taken. As in the kernel driver the gyro bias only sets the scale and is not subtracted
    /// from the readings; the accelerometer centre is. Anything implausible falls back to <see cref="PadCalibration.Nominal"/>, per part.
    /// </summary>
    public static PadCalibration ParseCalibration(ReadOnlySpan<byte> feature, bool groupedFirst)
    {
        var cal = PadCalibration.Nominal;
        if (feature.Length < 37) return cal;
        var v = new int[18];
        for (int i = 0; i < v.Length; i++) v[i] = I16(feature, 1 + 2 * i);
        int bx = v[0], by = v[1], bz = v[2];
        int speed2x = v[9] + v[10];
        bool gyroOk = false;
        bool[] order = groupedFirst ? [true, false] : [false, true];
        foreach (bool grouped in order)
        {
            // readings at +rate / -rate: words 3-8
            (int p, int m)[] r = grouped
                ? [(v[3], v[6]), (v[4], v[7]), (v[5], v[8])]
                : [(v[3], v[4]), (v[5], v[6]), (v[7], v[8])];
            int[] bias = [bx, by, bz];
            bool straddle = true;
            for (int i = 0; i < 3; i++) straddle &= r[i].p > bias[i] && r[i].m < bias[i];
            if (!straddle || speed2x <= 0) continue;
            float Scale(int i) => speed2x / (float)(r[i].p - r[i].m);
            float sx = Scale(0), sy = Scale(1), sz = Scale(2);
            if (!Plausible(sx, NominalGyroScale) || !Plausible(sy, NominalGyroScale) || !Plausible(sz, NominalGyroScale)) continue;
            cal.GyroScaleX = sx; cal.GyroScaleY = sy; cal.GyroScaleZ = sz;
            gyroOk = true;
            break;
        }
        bool accelOk = true;
        float[] center = new float[3], scale = new float[3];
        for (int i = 0; i < 3; i++)
        {
            int plus = v[11 + 2 * i], minus = v[12 + 2 * i], range = plus - minus;
            if (range <= 0) { accelOk = false; break; }
            center[i] = (plus + minus) / 2f;
            scale[i] = 2f / range;
            accelOk &= Plausible(scale[i], NominalAccelScale);
        }
        if (accelOk)
        {
            cal.AccelBiasX = center[0]; cal.AccelBiasY = center[1]; cal.AccelBiasZ = center[2];
            cal.AccelScaleX = scale[0]; cal.AccelScaleY = scale[1]; cal.AccelScaleZ = scale[2];
        }
        cal.FromPad = gyroOk || accelOk;
        return cal;
    }

    /// <summary>A calibrated scale within a factor of 4 of the nominal one (blank or garbled reports are not).</summary>
    static bool Plausible(float scale, float nominal) => scale > nominal / 4 && scale < nominal * 4;
}
