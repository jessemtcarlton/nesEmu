using System.Globalization;

namespace MdCore;

// What the debug viewers see of the 32X (Md.Inspect.cs): each frame buffer drawn by its line table in the mode now, the 256
// palette entries and the PWM's two sides. Reads only.
public sealed partial class Mars
{
    /// <summary>The frame buffer shown (0 or 1).</summary>
    internal int ShownBuffer => _displayed;

    /// <summary>Palette entry <paramref name="i"/> as stored (bit 15 the priority bit).</summary>
    internal ushort PaletteEntry(int i) => _palette[i];

    /// <summary>A 15-bit colour as the screen shows it.</summary>
    internal uint Rgb(int c) => _rgb[c & 0x7FFF];

    /// <summary>The bitmap mode in words.</summary>
    internal string ModeName => (_mode & 3) switch { 0 => "blank", 1 => "packed pixel", 2 => "direct colour", _ => "run length" };

    /// <summary>Frame buffer <paramref name="buffer"/>'s 320 x 240 dots, drawn by its line table in the mode now (no Mega Drive
    /// picture behind: index 0 and transparent dots are drawn black).</summary>
    internal void InspectFrameBuffer(int buffer, Span<uint> dest)
    {
        dest[..(320 * 240)].Fill(0xFF000000u);
        int mode = _mode & 3;
        if (mode == 0) return;
        int fb = buffer << 17;
        var buf = _fb;
        for (int line = 0; line < 240; line++)
        {
            int table = fb + (line << 1);
            int lineAddr = (buf[table] << 8 | buf[table + 1]) << 1;
            var row = dest.Slice(line * 320, 320);
            switch (mode)
            {
                case 1:
                    for (int x = 0; x < 320; x++)
                    {
                        int idx = buf[fb + ((lineAddr + _shift + x) & 0x1FFFF)];
                        if (idx != 0) row[x] = _rgb[_palette[idx] & 0x7FFF];
                    }
                    break;
                case 2:
                    for (int x = 0; x < 320; x++)
                    {
                        int o = fb + ((lineAddr + x * 2) & 0x1FFFE);
                        row[x] = _rgb[(buf[o] << 8 | buf[o + 1]) & 0x7FFF];
                    }
                    break;
                default:
                    {
                        int x = 0, a = lineAddr;
                        for (int guard = 0; x < 320 && guard < 320; guard++)
                        {
                            int o = fb + (a & 0x1FFFE);
                            int run = buf[o] + 1, idx = buf[o + 1];
                            a += 2;
                            for (int k = 0; k < run && x < 320; k++, x++) if (idx != 0) row[x] = _rgb[_palette[idx] & 0x7FFF];
                        }
                        break;
                    }
            }
        }
    }

    /// <summary>The line table entry of buffer <paramref name="buffer"/>'s line <paramref name="line"/> (a word address).</summary>
    internal int LineAddress(int buffer, int line)
    {
        int t = (buffer << 17) + (line << 1);
        return _fb[t] << 8 | _fb[t + 1];
    }

    /// <summary>The PWM side <paramref name="side"/> (0 left, 1 right): its last pulse width against the cycle, -1 to 1.</summary>
    internal float PwmLevel(int side)
    {
        int cycle = _pwmCycle == 0 ? 4095 : _pwmCycle;
        int w = side == 0 ? _pwmLeft : _pwmRight;
        return w == 0 ? 0 : (w - cycle * 0.5f) / cycle;
    }

    /// <summary>The PWM side <paramref name="side"/> in words; <paramref name="shClock"/> is the SH-2 clock in Hz.</summary>
    internal string PwmState(int side, double shClock)
    {
        int cycle = _pwmCycle == 0 ? 4095 : _pwmCycle;
        int md = side == 0 ? _pwmCtl & 3 : _pwmCtl >> 2 & 3;
        string route = md switch { 0 => "off", 1 => side == 0 ? "from the left channel" : "from the right channel", 2 => side == 0 ? "from the right channel" : "from the left channel", _ => "invalid mode" };
        return string.Create(CultureInfo.InvariantCulture,
            $"{(PwmOn ? $"{shClock / PwmPeriod:0} Hz" : "timer off")}, cycle {cycle}, {route}, width {(side == 0 ? _pwmLeft : _pwmRight)}, FIFO {(side == 0 ? _pwmCountL : _pwmCountR)}");
    }
}

// The processor debugger's view of the SH-2s' address space (Md.Debug.cs): what an SH-2 would read, without wait states or side
// effects. The registers at 4000h-41FFh read as zero (some of them change when read).
public sealed partial class Mars
{
    /// <summary>A byte of SH-2 <paramref name="cpu"/>'s (0 master, 1 slave) address space at <paramref name="a"/>.</summary>
    internal byte PeekSh2(int cpu, uint a)
    {
        var sh = cpu == 0 ? Master : Slave;
        if (a >= 0x40000000) return (a >> 29) == 6 ? sh.PeekDataArray(a) : (byte)0;
        uint p = a & 0x1FFFFFFF;
        switch (p >> 24)
        {
            case 0x00:
                if (p < 0x4000) { var rom = cpu == 0 ? Bios.Master : Bios.Slave; return rom[p & (uint)(rom.Length - 1)]; }
                if (p is >= 0x4200 and < 0x4400) { ushort w = _palette[(p - 0x4200) >> 1]; return (p & 1) == 0 ? (byte)(w >> 8) : (byte)w; }
                return 0;
            case 0x02: case 0x03:
            {
                var rom = _md.Rom;
                uint o = p & 0x3FFFFF;
                return o < rom.Length ? rom[o] : (byte)0;
            }
            case 0x04: return _fb[DrawOffset + (int)(p & 0x1FFFF)];
            case 0x06: return _sdram[p & 0x3FFFF];
            default: return 0;
        }
    }
}
