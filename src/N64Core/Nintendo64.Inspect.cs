using System.Buffers.Binary;
using System.Globalization;
using NesCore.Inspect;

namespace N64Core;

/// <summary>
/// The Nintendo 64 as the debug viewers see it (<see cref="NesCore.Inspect"/>): the framebuffer the VI shows, read from RDRAM at
/// its origin as a layer (16-bit or 32-bit colour, as the VI reads it), and TMEM's 4 KB as tiles in 16-bit RGBA, 8-bit intensity
/// and 4-bit intensity form. No palettes beyond a grey ramp (the RDP's TLUT lives in TMEM's upper half and is shown there), and
/// no sprites (the RDP draws from commands). RSP DMEM and TMEM are memory spaces too. Reads only.
/// </summary>
public sealed partial class Nintendo64 : ILayerInspector, ITileInspector, IPaletteInspector
{
    Vi V => Machine.Vi;

    // ---------------------------------------------------------------- the framebuffer

    int ILayerInspector.LayerCount => 1;

    /// <summary>The framebuffer's size in RDRAM: the VI's line width, and the rows the VI shows.</summary>
    (int W, int H) FramebufferSize => (Math.Clamp((int)(V.Width & 0xFFF), 1, 1024), Math.Clamp(V.FrameHeight, 1, Vi.MaxHeight));

    bool Rgba32 => (V.Ctrl & 3) == 3;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, 1);
        var (w, h) = FramebufferSize;
        int type = (int)(V.Ctrl & 3);
        info = new LayerInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"Framebuffer at {V.Origin & 0xFFFFFF:X6} ({(Rgba32 ? "32-bit" : "16-bit")} colour)"),
            MapWidth = w, MapHeight = h, ViewWidth = Math.Min(w, V.FrameWidth), ViewHeight = h, Enabled = type >= 2,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"VI origin {V.Origin & 0xFFFFFF:X6}, width {V.Width & 0xFFF}, picture {V.FrameWidth} x {V.FrameHeight}{(type < 2 ? ", blank" : "")}"),
        };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, 1);
        Machine.Rdp.WaitIdle(); // what was sent is drawn
        var (w, h) = FramebufferSize;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (i >= dest.Length) return;
                dest[i] = FramebufferPixel(x, y, out _);
            }
    }

    uint FramebufferPixel(int x, int y, out uint raw)
    {
        var (w, _) = FramebufferSize;
        var ram = Machine.Rdram;
        uint size = Machine.RdramSize;
        if (Rgba32)
        {
            uint a = (V.Origin & 0xFFFFFF) + (uint)((y * w + x) * 4);
            raw = a + 4 <= size ? BinaryPrimitives.ReadUInt32BigEndian(ram.AsSpan((int)a)) : 0;
            return 0xFF000000 | raw >> 8;
        }
        uint b = (V.Origin & 0xFFFFFF) + (uint)((y * w + x) * 2);
        raw = b + 2 <= size ? BinaryPrimitives.ReadUInt16BigEndian(ram.AsSpan((int)b)) : 0u;
        return Rgba5551(raw);
    }

    static uint Rgba5551(uint p)
    {
        uint r = (p >> 11) & 31, g = (p >> 6) & 31, b = (p >> 1) & 31;
        return 0xFF000000 | ((r << 3 | r >> 2) << 16) | ((g << 3 | g >> 2) << 8) | (b << 3 | b >> 2);
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, 1);
        var (w, h) = FramebufferSize;
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return "";
        FramebufferPixel(x, y, out uint raw);
        uint a = (V.Origin & 0xFFFFFF) + (uint)((y * w + x) * (Rgba32 ? 4 : 2));
        return Rgba32
            ? string.Create(CultureInfo.InvariantCulture, $"({x},{y})  RDRAM {a:X6}  {raw:X8}")
            : string.Create(CultureInfo.InvariantCulture, $"({x},{y})  RDRAM {a:X6}  {raw:X4}  r{(raw >> 11) & 31} g{(raw >> 6) & 31} b{(raw >> 1) & 31}{((raw & 1) != 0 ? " a" : "")}");
    }

    // ---------------------------------------------------------------- TMEM

    static readonly string[] TmemForms = ["16-bit RGBA (5551)", "8-bit intensity", "4-bit intensity"];

    int ITileInspector.TileSheetCount => 3;

    /// <summary>TMEM's 4096 bytes as 8 x 8 tiles of each form: 2048, 4096 or 8192 texels, 64 texels to a row.</summary>
    static (int Columns, int Rows, int Bits) TmemSheet(int sheet) => sheet switch { 0 => (8, 4, 16), 1 => (8, 8, 8), _ => (8, 16, 4) };

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 3);
        var (c, r, bits) = TmemSheet(sheet);
        info = new TileSheetInfo
        {
            Name = "TMEM (4 KB) as " + TmemForms[sheet] + ", 64 texels a row",
            Columns = c, Rows = r, BitsPerPixel = bits, BaseAddress = 0, BytesPerTile = 8 * 8 * bits / 8,
        };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, 3);
        InspectGuard.Index(palette, 1);
        Machine.Rdp.WaitIdle();
        var tmem = Machine.Rdp.Tmem;
        var (c, r, bits) = TmemSheet(sheet);
        int w = c * 8, h = r * 8;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (i >= dest.Length) return;
                // TMEM as bytes in order (odd rows' 32-bit halves are left as loaded: the viewer shows memory, not a texture)
                uint v = bits switch
                {
                    16 => Rgba5551(BinaryPrimitives.ReadUInt16BigEndian(tmem.AsSpan(i * 2))),
                    8 => Grey(tmem[i]),
                    _ => Grey((uint)((tmem[i >> 1] >> ((i & 1) == 0 ? 4 : 0)) & 15) * 17),
                };
                dest[i] = v;
            }
    }

    static uint Grey(uint v) => 0xFF000000 | v << 16 | v << 8 | v;

    // ---------------------------------------------------------------- the grey ramp the intensity forms use

    int IPaletteInspector.PaletteCount => 1;
    int IPaletteInspector.ColorsPerPalette => 16;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, 1);
        return "Intensity (grey ramp)";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, 1);
        InspectGuard.Index(index, 16);
        return Grey((uint)index * 17);
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, 1);
        InspectGuard.Index(index, 16);
        return index;
    }
}
