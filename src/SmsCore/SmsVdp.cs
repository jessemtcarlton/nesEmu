using NesCore;

namespace SmsCore;

/// <summary>
/// The video chip of the three consoles: the TMS9918A of the SG-1000 (graphics I / II, multicolour, text, 32 sprites, 4 a line),
/// the Master System's Sega VDP (the TMS modes plus mode 4: 4-bit tiles from a 32-colour palette, 64 sprites, 8 a line, scrolling
/// with the lock bits, the line interrupt counter and the 224 / 240-line modes of the second revision) and the Game Gear's (mode 4
/// with a 12-bit palette, 160x144 of the picture shown). Sources: the TMS9918A data sheet, Charles MacDonald's VDP documentation
/// and the SMS Power VDP pages (docs/cleanroom/SMSCORE.md).
/// </summary>
/// <remarks>
/// The console drives time (<see cref="Sms"/>): it calls <see cref="StartLine"/> at the start of every line, where the line is
/// drawn, the counters advance and the interrupt flags are set. Port accesses go through <see cref="WriteControl"/>,
/// <see cref="WriteData"/>, <see cref="ReadStatus"/> and <see cref="ReadData"/>.
/// </remarks>
public sealed partial class SmsVdp
{
    /// <summary>Which chip: the TMS9918A has no mode 4 and no H counter; the first Sega VDP (315-5124, the Mark III and the first
    /// Master System) lacks the tall modes and has the name-table mask and sprite zoom quirks; the second (315-5246) and the Game
    /// Gear's have neither quirk.</summary>
    public enum Chip : byte { Tms9918, Sms1, Sms2, GameGear }

    public readonly byte[] Vram = new byte[0x4000];
    /// <summary>Colour RAM: 32 bytes (one per colour, --BBGGRR) on the Master System, 64 on the Game Gear (two per colour,
    /// ----BBBB GGGGRRRR little endian).</summary>
    public byte[] Cram = new byte[64];
    public readonly byte[] Regs = new byte[16];

    public Chip Kind;
    /// <summary>A PAL console (313 lines).</summary>
    public bool Pal;

    // ports
    int _addr;
    int _code;
    bool _latch;
    byte _readBuffer;
    byte _ggCramLatch;

    // status
    bool _frameFlag, _overflowFlag, _collisionFlag, _lineFlag;
    int _fifthSprite;
    /// <summary>The CPU cycle at which a collision found while drawing the current line becomes visible (the flag is set at the
    /// pixel), or long.MaxValue.</summary>
    long _collisionAt = long.MaxValue;
    int _lineCounter;
    int _vScrollLatch;

    /// <summary>True when the port and counter fields hold values the renderer and the ports can index with (a state file can
    /// hold any value in them).</summary>
    public bool IsConsistent() =>
        (uint)_addr < 0x4000 && (uint)_code <= 3 && _fifthSprite is >= 0 and <= 63 && _lineCounter is >= 0 and <= 255
        && _vScrollLatch is >= 0 and <= 255;

    /// <summary>Line now running (0 = first line of the picture).</summary>
    public int Line;

    /// <summary>The whole picture as the chip makes it, 256 wide, <see cref="ActiveLines"/> high (the console crops the Game
    /// Gear's window from it).</summary>
    [NonState] public readonly uint[] Screen = new uint[256 * 240];
    /// <summary>Lines of the last completed picture.</summary>
    public int PictureLines = 192;

    public SmsVdp(Chip kind)
    {
        Kind = kind;
        Reset();
    }

    /// <summary>Power on: registers cleared, VRAM and CRAM cleared.</summary>
    public void PowerOn()
    {
        Array.Clear(Vram);
        Array.Clear(Cram);
        Reset();
    }

    /// <summary>The documented post-BIOS register values for mode 4 consoles (the BIOS leaves the display set up in mode 4 with
    /// the name table at 3800h and the sprite table at 3F00h); zeros for the TMS9918A.</summary>
    public void Reset()
    {
        Array.Clear(Regs);
        if (Kind != Chip.Tms9918)
        {
            Regs[0] = 0x36; Regs[1] = 0x80; Regs[2] = 0xFF; Regs[3] = 0xFF; Regs[4] = 0xFF; Regs[5] = 0xFF; Regs[6] = 0xFB;
            Regs[7] = 0x00; Regs[8] = 0x00; Regs[9] = 0x00; Regs[10] = 0xFF;
        }
        _addr = 0; _code = 0; _latch = false; _readBuffer = 0; _ggCramLatch = 0;
        _frameFlag = _overflowFlag = _collisionFlag = _lineFlag = false;
        _fifthSprite = 0; _collisionAt = long.MaxValue;
        _lineCounter = Regs[10]; _vScrollLatch = 0; Line = 0;
    }

    // ---------------------------------------------------------------- modes

    bool Mode4 => Kind != Chip.Tms9918 && (Regs[0] & 0x04) != 0;
    bool M1 => (Regs[1] & 0x10) != 0;
    bool M2 => (Regs[0] & 0x02) != 0;
    bool M3 => (Regs[1] & 0x08) != 0;
    /// <summary>The display is on (register 1 bit 6).</summary>
    public bool DisplayOn => (Regs[1] & 0x40) != 0;

    /// <summary>Lines of picture the current mode makes: 192, or 224 / 240 in mode 4 with M2 set and M1 / M3 (second VDP
    /// revision and the Game Gear; 240 only on a PAL console).</summary>
    public int ActiveLines
    {
        get
        {
            if (!Mode4 || !M2 || Kind is Chip.Sms1 or Chip.Tms9918) return 192;
            if (M1 && !M3) return 224;
            if (M3 && !M1 && Pal) return 240;
            return 192;
        }
    }

    /// <summary>Lines of a frame: 262 (NTSC) or 313 (PAL).</summary>
    public int TotalLines => Pal ? 313 : 262;

    /// <summary>The V counter as port 7Eh shows it on <paramref name="line"/>: it counts up through the picture and the bottom
    /// border, then jumps back so that it ends at FFh on the last line (the jump points of each mode, MacDonald's VDP document).</summary>
    public int VCounterAt(int line)
    {
        int active = ActiveLines;
        if (!Pal)
        {
            int jump = active == 224 ? 0xEA : 0xDA; // NTSC 240 is not a valid mode: counts like 192
            return line <= jump ? line : (line - (262 - 256)) & 0xFF;
        }
        int pjump = active switch { 224 => 0x102, 240 => 0x10A, _ => 0xF2 };
        return line <= pjump ? line & 0xFF : (line - (313 - 256)) & 0xFF;
    }

    // ---------------------------------------------------------------- interrupts

    /// <summary>The /INT line: the frame flag with frame interrupts on (register 1 bit 5) or the line flag with line interrupts
    /// on (register 0 bit 4; mode 4 only).</summary>
    public bool IrqAt(long now) =>
        (_frameFlag && (Regs[1] & 0x20) != 0) || (_lineFlag && now >= LineFlagAt && (Regs[0] & 0x10) != 0 && Kind != Chip.Tms9918);

    /// <summary>The CPU cycle from which the line interrupt flag drives /INT (a cycle after the frame interrupt's time on the same
    /// line: FluBBa's VDP test, "Line IRQ HCount").</summary>
    public long LineFlagAt;

    // ---------------------------------------------------------------- ports

    /// <summary>Control port write: the first byte is the address's low byte (it takes effect at once), the second the high six
    /// bits and the code (0 = read VRAM, which prefetches a byte; 1 = write VRAM; 2 = write a register; 3 = write CRAM).</summary>
    public void WriteControl(byte v)
    {
        if (!_latch)
        {
            _addr = (_addr & 0x3F00) | v;
            _latch = true;
            return;
        }
        _latch = false;
        _addr = ((v & 0x3F) << 8) | (_addr & 0xFF);
        _code = v >> 6;
        switch (_code)
        {
            case 0:
                _readBuffer = Vram[_addr];
                _addr = (_addr + 1) & 0x3FFF;
                break;
            case 2:
                {
                    // the TMS9918A has 8 registers (bits 3-0 of the number, the top one ignored); the Sega VDP 16 (11 used)
                    int reg = Kind == Chip.Tms9918 ? v & 0x07 : v & 0x0F;
                    Regs[reg] = (byte)(_addr & 0xFF);
                    break;
                }
        }
    }

    /// <summary>Data port write: VRAM, or CRAM with code 3; the read buffer takes the byte too. Clears the control latch.</summary>
    public void WriteData(byte v)
    {
        _latch = false;
        if (_code == 3 && Kind != Chip.Tms9918)
        {
            if (Kind == Chip.GameGear)
            {
                // even address: latched; odd address: both bytes go to the colour at once
                if ((_addr & 1) == 0) _ggCramLatch = v;
                else
                {
                    Cram[_addr & 0x3E] = _ggCramLatch;
                    Cram[(_addr & 0x3E) | 1] = (byte)(v & 0x0F);
                }
            }
            else Cram[_addr & 0x1F] = (byte)(v & 0x3F);
        }
        else Vram[_addr] = v;
        _readBuffer = v;
        _addr = (_addr + 1) & 0x3FFF;
    }

    /// <summary>Data port read: the buffered byte, then the buffer refills from VRAM. Clears the control latch.</summary>
    public byte ReadData()
    {
        _latch = false;
        byte v = _readBuffer;
        _readBuffer = Vram[_addr];
        _addr = (_addr + 1) & 0x3FFF;
        return v;
    }

    /// <summary>Status read at CPU cycle <paramref name="now"/>: frame flag (bit 7), sprite overflow (bit 6), collision (bit 5);
    /// the TMS9918A puts the fifth sprite's number in bits 4-0, the Sega VDP returns them as 1s. Reading clears the three flags,
    /// the line interrupt flag and the control latch.</summary>
    public byte ReadStatus(long now)
    {
        if (now >= _collisionAt) { _collisionFlag = true; _collisionAt = long.MaxValue; }
        int v = (_frameFlag ? 0x80 : 0) | (_overflowFlag ? 0x40 : 0) | (_collisionFlag ? 0x20 : 0);
        v |= Kind == Chip.Tms9918 || !Mode4 ? _fifthSprite & 0x1F : 0x1F;
        _frameFlag = _overflowFlag = _collisionFlag = false;
        _lineFlag = false;
        _latch = false;
        return (byte)v;
    }

    // ---------------------------------------------------------------- line timing

    /// <summary>Line <paramref name="line"/> starts at CPU cycle <paramref name="lineStart"/>: the line interrupt counter
    /// counts the line that just ended, the frame flag is set on the first line of the bottom border's second line
    /// (<see cref="ActiveLines"/> + 1), and a picture line is drawn.</summary>
    public void StartLine(int line, long lineStart)
    {
        if (_collisionAt != long.MaxValue) { _collisionFlag = true; _collisionAt = long.MaxValue; }
        int active = ActiveLines;
        // the counter counts the lines of the picture and the line after it as each starts, and is reloaded on the others: with
        // register 10 = n the interrupt comes as line n starts (FluBBa's VDP test, "Line IRQ VCount")
        if (line <= active)
        {
            if (--_lineCounter < 0)
            {
                _lineCounter = Regs[10];
                _lineFlag = true;
                LineFlagAt = lineStart + 1;
            }
        }
        else _lineCounter = Regs[10];

        Line = line;
        if (line == 0) _vScrollLatch = Regs[9];
        if (line == active + 1) _frameFlag = true;
        if (line < active)
        {
            if (line == 0) PictureLines = active;
            RenderLine(line, lineStart);
        }
        else if (Mode4 && DisplayOn && Kind != Chip.Tms9918) BorderSprites(VCounterAt(line), lineStart);
    }

    // ---------------------------------------------------------------- colours

    /// <summary>The colour of palette entry <paramref name="i"/> (0-31) as 0xAARRGGBB.</summary>
    uint Colour(int i)
    {
        if (Kind == Chip.GameGear)
        {
            int lo = Cram[i * 2], hi = Cram[i * 2 + 1];
            int r = lo & 0x0F, g = lo >> 4, b = hi & 0x0F;
            return 0xFF000000u | (uint)(r * 17) << 16 | (uint)(g * 17) << 8 | (uint)(b * 17);
        }
        return Sms6Bit(Cram[i]);
    }

    /// <summary>A 6-bit --BBGGRR colour: each 2-bit level 0, 85, 170, 255.</summary>
    static uint Sms6Bit(int c) => 0xFF000000u | (uint)((c & 3) * 85) << 16 | (uint)((c >> 2 & 3) * 85) << 8 | (uint)((c >> 4 & 3) * 85);

    /// <summary>The TMS9918A's 15 colours (data sheet, converted to RGB; 0 is transparent and shows the backdrop).</summary>
    static readonly uint[] TmsRgb =
    [
        0xFF000000, 0xFF000000, 0xFF21C842, 0xFF5EDC78, 0xFF5455ED, 0xFF7D76FC, 0xFFD4524D, 0xFF42EBF5,
        0xFFFC5554, 0xFFFF7978, 0xFFD4C154, 0xFFE6CE80, 0xFF21B03B, 0xFFC95BBA, 0xFFCCCCCC, 0xFFFFFFFF,
    ];

    /// <summary>The Master System VDP shows the TMS modes with fixed 6-bit colours of its own (MacDonald's table).</summary>
    static readonly byte[] TmsOnSms = [0x00, 0x00, 0x08, 0x0C, 0x10, 0x30, 0x01, 0x3C, 0x02, 0x03, 0x05, 0x0F, 0x04, 0x33, 0x15, 0x3F];

    uint TmsColour(int c) => Kind == Chip.Tms9918 ? TmsRgb[c & 15] : Sms6Bit(TmsOnSms[c & 15]);
}
