using System.Globalization;
using NesCore;
using NesCore.Inspect;

namespace CommodoreCore;

// What the debug viewers draw from the VIC's registers and memory (NesCore.Inspect, through Vic20.Inspect.cs), read through the
// chip's bus (IVicBus, side-effect free): the text window as the chip draws it (columns, rows, 8 x 8 or 8 x 16 characters,
// hi-res and multicolour cells, the reverse bit), the character memory, the 16 colours, and the four voices with a debug mute.
public sealed partial class Vic6560
{
    /// <summary>Bit v set: voice v (0 bass, 1 alto, 2 soprano, 3 noise) is left out of the output. Debug only: hosts clear it in
    /// netplay and hardcore mode; not in any state or movie.</summary>
    [NonState] public int MuteMask;

    /// <summary>The audio viewer's waveform history (voices 0-3, the output as 4); null until a viewer asks.</summary>
    [NonState] internal SoundHistory? History;

    internal int InspectColumns => Regs[2] & 0x7F;
    internal int InspectRows => (Regs[3] >> 1) & 63;
    internal int InspectCharHeight => (Regs[3] & 1) != 0 ? 16 : 8;
    int ScreenAddress => (Regs[5] >> 4) << 10 | (Regs[2] & 0x80) << 2;
    int CharAddress => (Regs[5] & 15) << 10;

    void RecordHistory(SoundHistory h, float output)
    {
        for (int v = 0; v < 4; v++) h.Put(v, VoiceValue(v));
        h.Put(4, output);
        h.Next();
    }

    /// <summary>Voice <paramref name="v"/>'s output now, -1 to 1 (its square wave or noise bit at the volume; 0 while it is off).</summary>
    internal float VoiceValue(int v)
    {
        if ((Regs[10 + v] & 0x80) == 0) return 0;
        bool high = v == 3 ? (_lfsr & 1) != 0 : (_flips >> v & 1) != 0;
        float level = (Regs[14] & 15) / 15f;
        return high ? level : -level;
    }

    internal int VoiceLevel(int v) => (Regs[10 + v] & 0x80) != 0 ? Regs[14] & 15 : 0;

    internal string VoiceState(int v)
    {
        if ((Regs[10 + v] & 0x80) == 0) return "off";
        int x = Regs[10 + v] & 0x7F, d = 256 >> v;
        return x == 0x7F
            ? "on, no pitch (X = 127)"
            : string.Create(CultureInfo.InvariantCulture, $"on, {(double)ClockHz / (d * (127 - x)):0} Hz (X = {x}){(v == 3 ? ", noise" : "")}, volume {Regs[14] & 15} of 15");
    }

    internal void InspectSheet(int sheet, out TileSheetInfo info) =>
        info = new TileSheetInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"Character memory at VIC ${CharAddress:X4}{(sheet == 1 ? ", as multicolour" : "")}{(InspectCharHeight == 16 ? " (8 x 16: a character is two tiles)" : "")}"),
            Columns = 16, Rows = 16, BitsPerPixel = sheet == 1 ? 2 : 1, BaseAddress = CharAddress, BytesPerTile = 8,
        };

    /// <summary>The character memory as hi-res tiles (sheet 0: set dots white on black) or multicolour ones (sheet 1: 00 background,
    /// 01 border, 10 white, 11 auxiliary).</summary>
    internal void InspectTiles(int sheet, Span<uint> dest)
    {
        int at = CharAddress;
        uint bg = Palette[Regs[15] >> 4], border = Palette[Regs[15] & 7], aux = Palette[Regs[14] >> 4];
        for (int t = 0; t < 256; t++)
            for (int r = 0; r < 8; r++)
            {
                byte p = Bus.VicRead((at + t * 8 + r) & 0x3FFF);
                int o = ((t >> 4) * 8 + r) * 128 + (t & 15) * 8;
                for (int c = 0; c < 8; c++)
                    dest[o + c] = sheet == 0
                        ? (p & (0x80 >> c)) != 0 ? 0xFFFFFFFFu : 0xFF000000u
                        : ((p >> (6 - (c & 6))) & 3) switch { 0 => bg, 1 => border, 2 => Palette[1], _ => aux };
            }
    }

    internal void InspectLayer(out LayerInfo info)
    {
        int cols = InspectColumns, rows = InspectRows, h = InspectCharHeight;
        info = new LayerInfo
        {
            Name = "Screen", MapWidth = Math.Max(8, cols * 8), MapHeight = Math.Max(8, rows * h),
            ViewWidth = Math.Max(8, cols * 8), ViewHeight = Math.Max(8, rows * h), Enabled = cols != 0 && rows != 0,
            FrameX = (Regs[0] & 0x7F) * 4 - _winX, FrameY = Regs[1] * 2 - _winY,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"{cols} x {rows} characters of 8 x {h}  screen ${ScreenAddress:X4}  characters ${CharAddress:X4}  origin {Regs[0] & 0x7F},{Regs[1]}{((Regs[15] & 8) == 0 ? "  reversed" : "")}"),
        };
    }

    internal void InspectRenderLayer(Span<uint> dest)
    {
        int cols = InspectColumns, rows = InspectRows, h = InspectCharHeight, w = Math.Max(8, cols * 8);
        if (cols == 0 || rows == 0) { dest[..(8 * 8)].Fill(Palette[Regs[15] >> 4]); return; }
        uint bg0 = Palette[Regs[15] >> 4], border = Palette[Regs[15] & 7], aux = Palette[Regs[14] >> 4];
        for (int cy = 0; cy < rows; cy++)
            for (int cx = 0; cx < cols; cx++)
            {
                int a = ScreenAddress + cy * cols + cx & 0x3FFF;
                int code = Bus.VicRead(a), colour = Bus.ColorRead(a) & 15;
                for (int line = 0; line < h; line++)
                {
                    byte p = Bus.VicRead(CharAddress + (h == 16 ? code << 4 : code << 3) + line & 0x3FFF);
                    int o = (cy * h + line) * w + cx * 8;
                    uint bg = bg0, fg = Palette[colour & 7];
                    if ((colour & 8) == 0)
                    {
                        if ((Regs[15] & 8) == 0) (bg, fg) = (fg, bg);
                        for (int i = 0; i < 8; i++) dest[o + i] = (p << i & 0x80) != 0 ? fg : bg;
                        continue;
                    }
                    for (int i = 0; i < 8; i++)
                        dest[o + i] = ((p << (i & 6)) >> 6 & 3) switch { 0 => bg, 1 => border, 2 => fg, _ => aux };
                }
            }
    }

    internal string InspectDescribe(int x, int y)
    {
        int cols = InspectColumns, rows = InspectRows, h = InspectCharHeight;
        if (x < 0 || y < 0 || x >= cols * 8 || y >= rows * h) return "";
        int a = ScreenAddress + (y / h) * cols + (x >> 3) & 0x3FFF;
        int code = Bus.VicRead(a), colour = Bus.ColorRead(a) & 15;
        return string.Create(CultureInfo.InvariantCulture,
            $"cell ({x >> 3},{y / h})  screen VIC ${a:X4}  character ${code:X2}  colour {colour & 7}{((colour & 8) != 0 ? " multicolour" : "")}");
    }
}
