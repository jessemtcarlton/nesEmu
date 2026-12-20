using NesCore;
using NesCore.Sensors;

namespace GbCore.Mbcs;

/// <summary>
/// The Game Boy Camera / Pocket Camera cartridge (type 0xFC): the MAC-GBD controller with 1 MiB of ROM, 128 KiB of battery RAM
/// and the M64282FP image sensor (Pan Docs "Game Boy Camera"; A. Niño Díaz, "Game Boy Camera" hardware write-up v1.1.1).
/// <list type="bullet">
/// <item>0x0000-0x1FFF: 0x0A enables RAM writes. RAM and the registers can always be read; registers can always be written.</item>
/// <item>0x2000-0x3FFF: ROM bank 0x00-0x3F at 0x4000 (bank 0 included).</item>
/// <item>0x4000-0x5FFF: 0x00-0x0F maps a RAM bank at 0xA000; any value with bit 4 set maps the camera registers there instead
/// (mirrored every 0x80 bytes).</item>
/// <item>Registers: A000 (bit 0 starts a capture and reads 1 while it runs, bits 1-2 pick the sensor's 1-D filter), A001-A005
/// (sensor registers 1, 2, 3, 7, 0), A006-A035 (the 4x4 matrix of three thresholds that turns the sensor's output into four
/// shades, dithered). Only A000 reads back; the others read 0x00.</item>
/// <item>A capture takes 32446 + (N ? 0 : 512) + 16 x exposure cycles of the cartridge's PHI clock (one per CPU M-cycle at either
/// speed). While it runs RAM reads 0x00 and ignores writes. Writing bit 0 = 0 pauses it (RAM readable again); writing 1 resumes it
/// with the parameters it started with. When it ends the picture is in RAM bank 0 at 0x0100-0x0EFF as 16 x 14 tiles.</item>
/// </list>
/// The picture comes from <see cref="Source"/> when the capture starts (the test pattern without one) and is kept in the state, so
/// a state loaded mid-capture finishes with the same picture.
/// </summary>
public sealed class PocketCamera : Mbc
{
    /// <summary>The sensor's useful picture: 128 x 112 (it reads 128 x 128 and the controller drops 8 rows at each end).</summary>
    public const int Width = 128, Height = 112;
    /// <summary>Camera register count (A000-A035).</summary>
    public const int RegisterCount = 0x36;
    /// <summary>Where the controller writes the picture in RAM bank 0 (16 x 14 tiles of 16 bytes).</summary>
    public const int PictureOffset = 0x0100;

    byte _romBank = 1, _ramBank;
    bool _registersMapped;
    /// <summary>Registers as last written (A000: bits 0-2 only).</summary>
    readonly byte[] _regs = new byte[RegisterCount];
    /// <summary>The registers the running (or paused) capture started with.</summary>
    readonly byte[] _captureRegs = new byte[RegisterCount];
    /// <summary>PHI cycles until the running capture ends (0 = none started or paused).</summary>
    int _captureLeft;
    /// <summary>A000 bit 0: the capture is running (it can be paused with cycles left).</summary>
    bool _capturing;
    /// <summary>The scene the last capture saw: 8-bit luminance, 128 x 112, row-major.</summary>
    readonly byte[] _scene = new byte[Width * Height];

    /// <summary>Where pictures come from (the host's camera feed); null = the test pattern.</summary>
    [NonState] public ICameraSource? Source;

    public PocketCamera(byte[] rom, int ramSize, bool battery) : base(rom, ramSize, battery)
    {
        BankXOffset = (1 & RomBankMask) * 0x4000;
        Clocked = true;
    }

    /// <summary>A capture is running.</summary>
    public bool Capturing => _capturing;
    /// <summary>The scene of the last capture (128 x 112 luminance; read only).</summary>
    public ReadOnlySpan<byte> Scene => _scene;
    /// <summary>A camera register as last written (A000-A035 = 0-0x35).</summary>
    public byte Register(int index) => _regs[index];

    public override void PowerOn()
    {
        base.PowerOn();
        _romBank = 1; _ramBank = 0; _registersMapped = false;
        Array.Clear(_regs); Array.Clear(_captureRegs);
        _captureLeft = 0; _capturing = false;
    }

    public override void WriteRom(ushort addr, byte value)
    {
        switch (addr >> 13)
        {
            case 0: RamEnabled = (value & 0x0F) == 0x0A; break;
            case 1:
                _romBank = (byte)(value & 0x3F);
                BankXOffset = (_romBank & RomBankMask) * 0x4000;
                break;
            case 2:
                _registersMapped = (value & 0x10) != 0;
                if (!_registersMapped)
                {
                    _ramBank = (byte)(value & 0x0F);
                    RamOffset = Ram.Length > 0 ? _ramBank * 0x2000 % Ram.Length : 0;
                }
                break;
            default: break;
        }
    }

    public override byte ReadRam(ushort addr)
    {
        if (_registersMapped) return (addr & 0x7F) == 0 ? (byte)((_regs[0] & 6) | (_capturing ? 1 : 0)) : (byte)0;
        if (_capturing || Ram.Length == 0) return 0x00; // the controller owns the RAM while it writes the picture
        return Ram[(RamOffset + (addr - 0xA000)) & (Ram.Length - 1)];
    }

    public override void WriteRam(ushort addr, byte value)
    {
        if (_registersMapped)
        {
            int r = addr & 0x7F;
            if (r == 0) WriteTrigger(value);
            else if (r < RegisterCount) _regs[r] = value;
            return;
        }
        if (_capturing || !RamEnabled || Ram.Length == 0) return;
        Ram[(RamOffset + (addr - 0xA000)) & (Ram.Length - 1)] = value;
    }

    void WriteTrigger(byte value)
    {
        _regs[0] = (byte)(value & 7);
        if ((value & 1) == 0) { _capturing = false; return; } // pause: a later 1 resumes with the old parameters
        if (_capturing) return;
        if (_captureLeft == 0) StartCapture();
        _capturing = true;
    }

    void StartCapture()
    {
        Array.Copy(_regs, _captureRegs, RegisterCount);
        if (Source == null || !Source.TryCapture(_scene, Width, Height)) CameraTestPattern.Fill(_scene, Width, Height);
        _captureLeft = CaptureCycles(_captureRegs);
    }

    /// <summary>PHI cycles a capture with these registers takes.</summary>
    public static int CaptureCycles(ReadOnlySpan<byte> regs) => 32446 + ((regs[1] & 0x80) != 0 ? 0 : 512) + 16 * (regs[2] << 8 | regs[3]);

    public override void MCycle(int dots)
    {
        if (!_capturing || --_captureLeft > 0) return;
        _captureLeft = 0;
        _capturing = false;
        GbCameraSensor.Process(_scene, _captureRegs, Ram.AsSpan(PictureOffset, 16 * 14 * 16));
    }

    public override bool StateIsConsistent() =>
        _romBank <= 0x3F && _ramBank <= 0x0F && _captureLeft >= 0 && _captureLeft <= CaptureCycles([0, 0, 0xFF, 0xFF])
        && _regs.Length == RegisterCount && _captureRegs.Length == RegisterCount && _scene.Length == Width * Height
        && Ram.Length >= PictureOffset + 16 * 14 * 16 && base.StateIsConsistent();
}
