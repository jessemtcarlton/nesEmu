using NesCore;

namespace PceCore;

/// <summary>
/// The HuC6260 video colour encoder: the 512-entry colour table (9-bit GGGRRRBBB; 0-255 background, 256-511 sprites), the dot
/// clock (5.37, 7.16 or 10.74 MHz: how many pixels a line holds) and the frame length (262 or 263 lines). Written from pcetech.txt
/// and the archaicpixels HuC6260 page (docs/cleanroom/PCENGINE.md).
/// </summary>
public sealed class Vce
{
    public readonly ushort[] Palette = new ushort[512];
    /// <summary>0400h: bits 0-1 dot clock, bit 2 263-line frames, bit 7 colour burst off (a black-and-white picture).</summary>
    public byte Control;
    ushort _address;

    /// <summary>Colour table as 0xAARRGGBB, rebuilt from <see cref="Palette"/> when it changes.</summary>
    [NonState] readonly uint[] _argb = new uint[512];
    [NonState] bool _argbValid;

    /// <summary>Master clocks per dot: 4 (5.37 MHz), 3 (7.16 MHz) or 2 (10.74 MHz).</summary>
    public int ClocksPerDot => (Control & 3) switch { 0 => 4, 1 => 3, _ => 2 };

    /// <summary>Lines per frame: 263 with bit 2 set, else 262.</summary>
    public int LinesPerFrame => (Control & 4) != 0 ? 263 : 262;

    /// <summary>Power on: the colour table cleared, 5 MHz.</summary>
    public void Reset()
    {
        Control = 0;
        _address = 0;
        Array.Clear(Palette);
        _argbValid = false;
    }

    /// <summary>Reads a port (0400h-0407h, <paramref name="port"/> = address &amp; 7).</summary>
    public byte Read(int port)
    {
        switch (port & 7)
        {
            case 4: return (byte)Palette[_address];
            case 5:
                {
                    byte v = (byte)(0xFE | (Palette[_address] >> 8 & 1));
                    _address = (ushort)((_address + 1) & 0x1FF);
                    return v;
                }
            default: return 0xFF;
        }
    }

    /// <summary>Writes a port.</summary>
    public void Write(int port, byte v)
    {
        switch (port & 7)
        {
            case 0:
                if (((Control ^ v) & 0x80) != 0) _argbValid = false;
                Control = v;
                break;
            case 2: _address = (ushort)((_address & 0x100) | v); break;
            case 3: _address = (ushort)((_address & 0xFF) | (v & 1) << 8); break;
            case 4:
                Palette[_address] = (ushort)((Palette[_address] & 0x100) | v);
                _argbValid = false;
                break;
            case 5:
                Palette[_address] = (ushort)((Palette[_address] & 0xFF) | (v & 1) << 8);
                _address = (ushort)((_address + 1) & 0x1FF);
                _argbValid = false;
                break;
        }
    }

    /// <summary>The colour table as 0xAARRGGBB (rebuilt when it changed).</summary>
    public uint[] Colours
    {
        get
        {
            if (!_argbValid)
            {
                bool mono = (Control & 0x80) != 0;
                for (int i = 0; i < 512; i++)
                {
                    int c = Palette[i];
                    int b = c & 7, r = (c >> 3) & 7, g = (c >> 6) & 7;
                    int r8 = r * 255 / 7, g8 = g * 255 / 7, b8 = b * 255 / 7;
                    if (mono) { int l = (r8 * 299 + g8 * 587 + b8 * 114) / 1000; r8 = g8 = b8 = l; }
                    _argb[i] = 0xFF000000u | (uint)(r8 << 16 | g8 << 8 | b8);
                }
                _argbValid = true;
            }
            return _argb;
        }
    }

    /// <summary>After a state load: the colour cache is stale.</summary>
    public void Invalidate() => _argbValid = false;

    /// <summary>Values a loaded state could carry that the VCE would index with.</summary>
    public bool IsConsistent() => Palette.Length == 512 && _address < 512;
}
