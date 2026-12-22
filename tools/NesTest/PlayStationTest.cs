using System.Buffers.Binary;
using System.Text;
using NesCore;
using NesEmu;

/// <summary>
/// "playstationtest": PlayStation pad support without a pad (src/BeamRacer.Host/PlayStationReports.cs, PadLabels.cs, PadTilt.cs and
/// the Android names in src/NesAndroid/InputMap.cs):
/// - button names per controller family on both apps, and the hotkey text following the connected controllers;
/// - DualShock 4 / DualSense output reports (USB and Bluetooth) byte by byte, the Bluetooth CRC-32 checked against a
///   separate bit-by-bit CRC written here and the standard check value;
/// - full input reports (USB 0x01, Bluetooth 0x11 / 0x31) built by hand: sticks, hat, face / shoulder / system buttons,
///   analog triggers, touchpad click, the DualSense mute button, gyro and accelerometer with a calibration report, the sensor
///   clock unwrapping; the short Bluetooth report and other ids are left alone;
/// - calibration parsing in both gyro orders and the fall-back to nominal scale for blank or garbled reports;
/// - the motion to tilt adapter (level, roll, pitch, "set level" at an angle, invalid samples).
/// </summary>
static class PlayStationTest
{
    static int _fail, _checks;
    static void Check(bool ok, string what) { _checks++; if (!ok) { _fail++; Console.WriteLine("FAIL: " + what); } }
    static bool Near(float a, float b, float eps = 0.01f) => MathF.Abs(a - b) <= eps;

    public static int Run()
    {
        _fail = _checks = 0;
        Labels();
        AndroidLabels();
        Crc();
        OutputReports();
        Calibration();
        InputReports();
        Tilt();
        Console.WriteLine(_fail == 0 ? $"playstationtest: all {_checks} checks ok" : $"playstationtest: {_fail} of {_checks} checks FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void Labels()
    {
        Check(PadLabels.Name(PadElem.A, PadFamily.DualSense) == "Cross ✕", "DualSense A = Cross");
        Check(PadLabels.Name(PadElem.B, PadFamily.DualShock4) == "Circle ○", "DS4 B = Circle");
        Check(PadLabels.Name(PadElem.X, PadFamily.DualSense) == "Square □", "X = Square");
        Check(PadLabels.Name(PadElem.Y, PadFamily.DualSense) == "Triangle △", "Y = Triangle");
        Check(PadLabels.Name(PadElem.LB, PadFamily.DualSense) == "L1" && PadLabels.Name(PadElem.RB, PadFamily.DualShock4) == "R1", "L1 / R1");
        Check(PadLabels.Name(PadElem.LT, PadFamily.DualSense) == "L2" && PadLabels.Name(PadElem.RT, PadFamily.DualSense) == "R2", "L2 / R2 analog");
        Check(PadLabels.Name(PadElem.ExtraBase + 6, PadFamily.DualSense) == "L2 (click)", "L2 digital (HID button 7)");
        Check(PadLabels.Name(PadElem.LS, PadFamily.DualSense) == "L3" && PadLabels.Name(PadElem.RS, PadFamily.DualSense) == "R3", "L3 / R3");
        Check(PadLabels.Name(PadElem.Back, PadFamily.DualSense) == "Create" && PadLabels.Name(PadElem.Back, PadFamily.DualShock4) == "Share", "Create / Share");
        Check(PadLabels.Name(PadElem.Start, PadFamily.DualSense) == "Options" && PadLabels.Name(PadElem.Guide, PadFamily.DualSense) == "PS", "Options / PS");
        Check(PadLabels.Name(PadElem.Misc, PadFamily.DualShock4) == "Touchpad click", "touchpad");
        Check(PadLabels.Name(PadElem.ExtraBase + 14, PadFamily.DualSense) == "Mute" && PadLabels.Name(PadElem.ExtraBase + 14, PadFamily.DualShock4) == "Button 15", "mute only on DualSense");
        Check(PadLabels.Name(PadElem.A, PadFamily.Xbox) == "A" && PadLabels.Name(PadElem.Back, PadFamily.Xbox) == "View" && PadLabels.Name(PadElem.Start, PadFamily.Xbox) == "Menu"
              && PadLabels.Name(PadElem.LT, PadFamily.Xbox) == "LT" && PadLabels.Name(PadElem.LB, PadFamily.Xbox) == "LB", "Xbox names");
        Check(PadLabels.Name(PadElem.A, PadFamily.Nintendo) == "B" && PadLabels.Name(PadElem.B, PadFamily.Nintendo) == "A" && PadLabels.Name(PadElem.X, PadFamily.Nintendo) == "Y"
              && PadLabels.Name(PadElem.Y, PadFamily.Nintendo) == "X", "Nintendo positions");
        Check(PadLabels.Name(PadElem.LT, PadFamily.Nintendo) == "ZL" && PadLabels.Name(PadElem.LB, PadFamily.Nintendo) == "L" && PadLabels.Name(PadElem.Guide, PadFamily.Nintendo) == "Home"
              && PadLabels.Name(PadElem.Misc, PadFamily.Nintendo) == "Capture", "Nintendo shoulders / system");
        Check(PadLabels.Name(PadElem.Back, PadFamily.Generic) == "Back" && PadLabels.Name(PadElem.LStickUp, PadFamily.DualSense) == "Left stick Up", "generic names, sticks unchanged");
        for (int e = 0; e < PadElem.Count; e++)
            foreach (var f in Enum.GetValues<PadFamily>())
                Check(PadLabels.Name(e, f).Length > 0, $"name for {e} / {f}");
        var combo = Bind.Pad(PadElem.Back, PadElem.RB);
        Check(PadLabels.Display(combo, PadFamily.DualSense) == "Pad Create + R1", "combo display: " + PadLabels.Display(combo, PadFamily.DualSense));
        Check(PadLabels.Display(Bind.Key(0x70), PadFamily.DualSense) == Bind.Key(0x70).Display, "keys unchanged");
        Check(combo.ToString() == "Pad Back+RB", "settings text stays by element");
        var before = PadLabels.Default;
        PadLabels.Default = PadFamily.DualShock4;
        Check(combo.Display == "Pad Share + R1", "Display follows the connected family");
        PadLabels.Default = before;
        Check(PadLabels.Common([PadFamily.DualSense, PadFamily.DualSense]) == PadFamily.DualSense && PadLabels.Common([PadFamily.DualSense, PadFamily.Xbox]) == PadFamily.Generic
              && PadLabels.Common([]) == PadFamily.Generic, "common family");
        Check(PadFamilies.Of(0x054C, 0x0CE6) == PadFamily.DualSense && PadFamilies.Of(0x054C, 0x0DF2) == PadFamily.DualSense && PadFamilies.Of(0x054C, 0x09CC) == PadFamily.DualShock4
              && PadFamilies.Of(0x054C, 0x05C4) == PadFamily.DualShock4 && PadFamilies.Of(0x057E, 0x2009) == PadFamily.Nintendo && PadFamilies.Of(0x1234, 1) == PadFamily.Generic, "families by id");
        Check(PadFamilies.Of(0, 0, "DualSense Wireless Controller") == PadFamily.DualSense && PadFamilies.Of(0, 0, "Xbox Wireless Controller") == PadFamily.Xbox, "families by name");
    }

    static void AndroidLabels()
    {
        var a = new NesAndroid.InputRef(NesAndroid.RefKind.Key, NesAndroid.AKey.ButtonA);
        Check(NesAndroid.InputNames.Ref(a, false, PadFamily.DualSense) == "Cross ✕", "Android: BUTTON_A = Cross");
        Check(NesAndroid.InputNames.Ref(new(NesAndroid.RefKind.Key, NesAndroid.AKey.Select), false, PadFamily.DualShock4) == "Share", "Android: Share");
        Check(NesAndroid.InputNames.Ref(new(NesAndroid.RefKind.Key, NesAndroid.AKey.Mode), false, PadFamily.DualSense) == "PS", "Android: PS");
        Check(NesAndroid.InputNames.Ref(new(NesAndroid.RefKind.Axis, NesAndroid.AKey.LTrigger, 1), false, PadFamily.DualSense) == "L2", "Android: L2 axis");
        Check(NesAndroid.InputNames.Ref(new(NesAndroid.RefKind.Key, NesAndroid.AKey.ButtonA), false, PadFamily.Nintendo) == "B", "Android: Nintendo bottom = B");
        Check(NesAndroid.InputNames.Ref(new(NesAndroid.RefKind.Key, NesAndroid.AKey.L1), false, PadFamily.Xbox) == "LB", "Android: Xbox LB");
        Check(NesAndroid.InputNames.Ref(a, false, PadFamily.Generic) == "Pad A", "Android: generic unchanged");
        Check(NesAndroid.InputNames.Ref(new(NesAndroid.RefKind.Key, NesAndroid.AKey.A), true, PadFamily.DualSense) != "Cross ✕", "Android: keyboard keys never renamed");
    }

    /// <summary>Bit-by-bit CRC-32 (polynomial 0x04C11DB7 reflected), independent of the table-driven one under test.</summary>
    static uint SlowCrc(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
        }
        return crc ^ 0xFFFFFFFF;
    }

    static uint SealOf(byte[] report, byte seed) => SlowCrc([seed, .. report.AsSpan(0, report.Length - 4)]);

    static void Crc()
    {
        var check = Encoding.ASCII.GetBytes("123456789");
        Check(PlayStationReports.Crc32(check) == 0xCBF43926, "CRC-32 check value");
        Check(SlowCrc(check) == 0xCBF43926, "reference CRC check value");
        var rng = new Random(54);
        for (int i = 0; i < 50; i++)
        {
            var d = new byte[rng.Next(0, 100)];
            rng.NextBytes(d);
            Check(PlayStationReports.Crc32(0xA2, d) == SlowCrc([0xA2, .. d]), "seeded CRC matches the reference");
        }
    }

    static void OutputReports()
    {
        var o = new PlayStationOutput { SetRumble = true, StrongMotor = 0xC8, WeakMotor = 0x40, SetLights = true, Red = 0x2E, Green = 0xE6, Blue = 0xFF, PlayerLeds = PlayStationReports.PlayerLeds(1) };
        var u = PlayStationReports.Ds4Output(false, o);
        Check(u.Length == 32 && u[0] == 0x05 && u[1] == 0x03 && u[4] == 0x40 && u[5] == 0xC8 && u[6] == 0x2E && u[7] == 0xE6 && u[8] == 0xFF && u[9] == 0 && u[10] == 0,
            "DS4 USB report: " + Convert.ToHexString(u));
        var b = PlayStationReports.Ds4Output(true, o);
        Check(b.Length == 78 && b[0] == 0x11 && b[1] == 0xC4 && b[2] == 0 && b[3] == 0x03 && b[6] == 0x40 && b[7] == 0xC8 && b[8] == 0x2E && b[9] == 0xE6 && b[10] == 0xFF,
            "DS4 Bluetooth report layout: " + Convert.ToHexString(b));
        Check(BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(74)) == SealOf(b, 0xA2), "DS4 Bluetooth CRC (0xA2 seed)");
        Check(PlayStationReports.CheckBluetooth(b, PlayStationReports.CrcOutputSeed) && !PlayStationReports.CheckBluetooth(b, PlayStationReports.CrcInputSeed), "CRC check helper");
        var lightsOnly = PlayStationReports.Ds4Output(false, o with { SetRumble = false });
        Check(lightsOnly[1] == 0x02, "DS4 lights only: valid flag 0x02");

        var du = PlayStationReports.DualSenseOutput(false, o);
        Check(du.Length == 63 && du[0] == 0x02 && du[1] == 0x03 && du[2] == 0x14 && du[3] == 0x40 && du[4] == 0xC8, "DualSense USB motors / flags: " + Convert.ToHexString(du));
        Check(du[39] == 0x02 && du[42] == 0x02 && du[44] == 0x0A && du[45] == 0x2E && du[46] == 0xE6 && du[47] == 0xFF, "DualSense USB lights");
        var db = PlayStationReports.DualSenseOutput(true, o, sequence: 0x13);
        Check(db.Length == 78 && db[0] == 0x31 && db[1] == 0x30 && db[2] == 0x10 && db[3] == 0x03 && db[4] == 0x14 && db[5] == 0x40 && db[6] == 0xC8, "DualSense Bluetooth header: " + Convert.ToHexString(db));
        Check(db[41] == 0x02 && db[44] == 0x02 && db[46] == 0x0A && db[47] == 0x2E && db[48] == 0xE6 && db[49] == 0xFF, "DualSense Bluetooth lights");
        Check(BinaryPrimitives.ReadUInt32LittleEndian(db.AsSpan(74)) == SealOf(db, 0xA2), "DualSense Bluetooth CRC (0xA2 seed)");
        var rumbleOnly = PlayStationReports.DualSenseOutput(false, o with { SetLights = false });
        Check(rumbleOnly[2] == 0 && rumbleOnly[44] == 0 && rumbleOnly[45] == 0, "DualSense rumble only leaves the lights alone");
        Check(PlayStationReports.PlayerLeds(0) == 0x04 && PlayStationReports.PlayerLeds(2) == 0x15 && PlayStationReports.PlayerLeds(3) == 0x1B && PlayStationReports.PlayerLeds(4) == 0, "player light patterns");
    }

    // a calibration report: gyro biases 10 / -5 / 3; +/-8000 counts around them at ±540 °/s (scale 1080 / 16000);
    // accelerometer +1 g / -1 g readings 8300 / -8100 (X), 8200 / -8200 (Y), 8192 / -8000 (Z)
    static byte[] CalibrationReport(bool grouped)
    {
        var f = new byte[41];
        f[0] = 0x05;
        void W(int word, int v) => BinaryPrimitives.WriteInt16LittleEndian(f.AsSpan(1 + 2 * word), (short)v);
        W(0, 10); W(1, -5); W(2, 3);
        if (grouped) { W(3, 8010); W(4, 7995); W(5, 8003); W(6, -7990); W(7, -8005); W(8, -7997); }
        else { W(3, 8010); W(4, -7990); W(5, 7995); W(6, -8005); W(7, 8003); W(8, -7997); }
        W(9, 540); W(10, 540);
        W(11, 8300); W(12, -8100); W(13, 8200); W(14, -8200); W(15, 8192); W(16, -8000);
        return f;
    }

    static void Calibration()
    {
        foreach (bool grouped in new[] { true, false })
            foreach (bool hint in new[] { true, false })
            {
                var c = PlayStationReports.ParseCalibration(CalibrationReport(grouped), hint);
                string w = $"(grouped {grouped}, hint {hint})";
                Check(c.FromPad && c.GyroBiasX == 0 && c.GyroBiasY == 0 && c.GyroBiasZ == 0, "gyro bias not subtracted " + w);
                Check(Near(c.GyroScaleX, 1080f / 16000, 1e-6f) && Near(c.GyroScaleY, 1080f / 16000, 1e-6f) && Near(c.GyroScaleZ, 1080f / 16000, 1e-6f), "gyro scale " + w);
                Check(c.AccelBiasX == 100 && Near(c.AccelScaleX, 2f / 16400, 1e-9f) && c.AccelBiasZ == 96 && Near(c.AccelScaleZ, 2f / 16192, 1e-9f), "accel " + w);
            }
        var blank = PlayStationReports.ParseCalibration(new byte[41], true);
        Check(!blank.FromPad && blank.GyroScaleX == PlayStationReports.NominalGyroScale && blank.AccelScaleY == PlayStationReports.NominalAccelScale, "blank report: nominal");
        Check(!PlayStationReports.ParseCalibration(new byte[10], true).FromPad, "short report: nominal");
        var garbled = CalibrationReport(true);
        BinaryPrimitives.WriteInt16LittleEndian(garbled.AsSpan(19), 30000); // absurd reference rate
        var g = PlayStationReports.ParseCalibration(garbled, true);
        Check(g.GyroScaleX == PlayStationReports.NominalGyroScale && Near(g.AccelScaleX, 2f / 16400, 1e-9f), "garbled gyro part falls back alone");
    }

    // sticks LX 255 (right), LY 0 (up), RX 0 (left), RY 128; triggers 255 / 64; hat 2 (right); Square + Circle, L1, R2 click,
    // Options, R3; PS + touchpad (+ mute); gyro raw (10 + 1600, -5 - 800, 3); accel raw (100 + 8200, 8200, 96)
    static byte[] InputReport(bool dualSense, bool bluetooth, uint time)
    {
        var r = new byte[bluetooth ? 78 : 64];
        int o;
        if (!bluetooth) { r[0] = 0x01; o = 1; }
        else if (dualSense) { r[0] = 0x31; r[1] = 0x10; o = 2; }
        else { r[0] = 0x11; r[1] = 0xC0; o = 3; }
        var p = r.AsSpan(o);
        p[0] = 255; p[1] = 0; p[2] = 0; p[3] = 128;
        int b = dualSense ? 7 : 4, t = dualSense ? 4 : 7, gyro = dualSense ? 15 : 12, accel = dualSense ? 21 : 18;
        p[t] = 255; p[t + 1] = 64;
        p[b] = 0x02 | 0x10 | 0x40;
        p[b + 1] = 0x01 | 0x08 | 0x20 | 0x80;
        p[b + 2] = (byte)(0x01 | 0x02 | (dualSense ? 0x04 : 0));
        short[] g = [1610, -805, 3], a = [8300, 8200, 96];
        for (int i = 0; i < 3; i++) { BinaryPrimitives.WriteInt16LittleEndian(p[(gyro + 2 * i)..], g[i]); BinaryPrimitives.WriteInt16LittleEndian(p[(accel + 2 * i)..], a[i]); }
        if (dualSense) BinaryPrimitives.WriteUInt32LittleEndian(p[27..], time); else BinaryPrimitives.WriteUInt16LittleEndian(p[9..], (ushort)time);
        if (bluetooth) PlayStationReports.SealBluetooth(r, PlayStationReports.CrcInputSeed);
        return r;
    }

    static void InputReports()
    {
        var cal = PlayStationReports.ParseCalibration(CalibrationReport(false), false);
        foreach (bool ds in new[] { false, true })
            foreach (bool bt in new[] { false, true })
            {
                var fam = ds ? PadFamily.DualSense : PadFamily.DualShock4;
                string w = $"({fam}, {(bt ? "Bluetooth" : "USB")})";
                PadState s = default;
                PadMotion m = default;
                Check(PlayStationReports.ParseInput(fam, bt, InputReport(ds, bt, 3000), ref s, ref m, cal), "parsed " + w);
                Check(s.LX == 32767 && s.LY == 32767 && s.RX == -32768 && Math.Abs(s.RY) < 200, $"sticks {w}: {s.LX} {s.LY} {s.RX} {s.RY}");
                Check(s.LT == 32767 && Math.Abs(s.RT - 64 * 32767 / 255) <= 1, $"triggers {w}: {s.LT} {s.RT}");
                uint want = 1u << PadElem.DRight | 1u << PadElem.X | 1u << PadElem.B | 1u << PadElem.LB | 1u << (PadElem.ExtraBase + 7) | 1u << PadElem.Start | 1u << PadElem.RS
                            | 1u << PadElem.Guide | 1u << PadElem.Misc | (ds ? 1u << (PadElem.ExtraBase + 14) : 0);
                Check(s.Buttons == want, $"buttons {w}: {s.Buttons:X8} want {want:X8}");
                Check(m.Valid && Near(m.GyroX, 1610 * 1080f / 16000) && Near(m.GyroY, -805 * 1080f / 16000) && Near(m.GyroZ, 3 * 1080f / 16000), $"gyro {w}: {m.GyroX} {m.GyroY} {m.GyroZ}");
                Check(Near(m.AccelX, 1) && Near(m.AccelY, 1) && Near(m.AccelZ, 0), $"accel {w}: {m.AccelX} {m.AccelY} {m.AccelZ}");
                // the clock: DS4 wraps at 16 bits of 16/3 µs, DualSense counts 1/3 µs
                uint later = ds ? 3000u + 3000 : (3000u + 1500) & 0xFFFF;
                PlayStationReports.ParseInput(fam, bt, InputReport(ds, bt, later), ref s, ref m, cal);
                Check(m.TimestampUs == (ds ? 1000 : 8000), $"timestamp {w}: {m.TimestampUs}");
                if (!ds)
                {
                    PlayStationReports.ParseInput(fam, bt, InputReport(ds, bt, 100), ref s, ref m, cal); // wrapped: 4500 -> 65536 + 100
                    Check(m.TimestampUs == 8000 + (65536 - 4500 + 100) * 16L / 3, $"DS4 clock wrap {w}: {m.TimestampUs}");
                }
                // hat centred, nothing pressed
                var idle = InputReport(ds, bt, 0);
                idle[(bt ? (ds ? 2 : 3) : 1) + (ds ? 7 : 4)] = 0x08;
                idle[(bt ? (ds ? 2 : 3) : 1) + (ds ? 8 : 5)] = 0;
                idle[(bt ? (ds ? 2 : 3) : 1) + (ds ? 9 : 6)] = 0;
                PlayStationReports.ParseInput(fam, bt, idle, ref s, ref m, cal);
                Check(s.Buttons == 0, $"idle {w}: {s.Buttons:X8}");
            }
        // reports left to the HID descriptor parser
        PadState st = new() { Buttons = 5 };
        PadMotion mo = default;
        var shortBt = new byte[78]; shortBt[0] = 0x01;
        Check(!PlayStationReports.ParseInput(PadFamily.DualSense, true, shortBt, ref st, ref mo, cal) && st.Buttons == 5 && !mo.Valid, "short Bluetooth 0x01 report not parsed");
        Check(!PlayStationReports.ParseInput(PadFamily.DualShock4, false, new byte[20], ref st, ref mo, cal), "short USB buffer refused");
        Check(!PlayStationReports.ParseInput(PadFamily.DualShock4, true, InputReport(true, true, 0), ref st, ref mo, cal), "0x31 is not a DS4 report");
        Check(!PlayStationReports.ParseInput(PadFamily.Generic, false, InputReport(false, false, 0), ref st, ref mo, cal), "only PlayStation families");
        Check(!PlayStationReports.ParseInput(PadFamily.DualSense, false, [], ref st, ref mo, cal), "empty report");
        // nominal scale without calibration: 8192 counts = 1 g
        PadState s2 = default; PadMotion m2 = default;
        PlayStationReports.ParseInput(PadFamily.DualSense, false, InputReport(true, false, 0), ref s2, ref m2, PadCalibration.Nominal);
        Check(Near(m2.AccelY, 8200f / 8192) && Near(m2.GyroX, 1610 * 2000f / 32768), $"nominal scale: {m2.AccelY} {m2.GyroX}");
    }

    static PadMotion Pose(float x, float y, float z) => new() { Valid = true, AccelX = x, AccelY = y, AccelZ = z };

    static void Tilt()
    {
        var t = new PadTilt();
        Check(t.Read(Pose(0, 1, 0), out float x, out float y) && Near(x, 0) && Near(y, 0), "flat = level");
        float s30 = MathF.Sin(MathF.PI / 6), c30 = MathF.Cos(MathF.PI / 6);
        // right side down 30°: "up" seen from the pad leans towards its left (-X)
        t.Read(Pose(-s30, c30, 0), out x, out y);
        Check(Near(x, 0.5f) && Near(y, 0), $"roll right: {x} {y}");
        // far edge down 30°: "up" leans towards the player (+Z)
        t.Read(Pose(0, c30, s30), out x, out y);
        Check(Near(x, 0) && Near(y, 0.5f), $"pitch forward: {x} {y}");
        t.Read(Pose(s30, c30, 0), out x, out _);
        Check(Near(x, -0.5f), "roll left is negative");
        // the player holds the pad tipped 40° towards them and calls that level
        float s40 = MathF.Sin(40 * MathF.PI / 180), c40 = MathF.Cos(40 * MathF.PI / 180);
        Check(t.SetLevel(Pose(0, c40, -s40)), "set level");
        t.Read(Pose(0, c40, -s40), out x, out y);
        Check(Near(x, 0) && Near(y, 0), $"new level reads 0: {x} {y}");
        float s70 = MathF.Sin(70 * MathF.PI / 180), c70 = MathF.Cos(70 * MathF.PI / 180);
        t.Read(Pose(0, c70, -s70), out x, out y); // tipped 30° further back = near edge down
        Check(Near(x, 0) && Near(y, -0.5f), $"tilt relative to the new level: {x} {y}");
        Check(!t.SetLevel(Pose(0, 3, 0)) && !t.SetLevel(default), "shaking / invalid samples do not set level");
        Check(!t.Read(default, out x, out y) && x == 0 && y == 0, "invalid sample reads 0");
        t.Read(Pose(-5, 0, 0), out x, out _);
        Check(x <= 1, "clamped");
        t.ResetLevel();
        t.Read(Pose(-s30, c30, 0), out x, out _);
        Check(Near(x, 0.5f), "reset level");
        // pad stood on its right edge as level: X is "up", the right direction is built from Z
        Check(t.SetLevel(Pose(1, 0, 0)) && t.Read(Pose(1, 0, 0), out x, out y) && Near(x, 0) && Near(y, 0), "level on an edge");
    }
}
