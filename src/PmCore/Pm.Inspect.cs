using System.Globalization;
using NesCore;
using NesCore.Inspect;

namespace PmCore;

/// <summary>
/// The Pokémon mini as the debug viewers see it (<see cref="NesCore.Inspect"/>): the PRC's map tiles and sprite tiles, its tile
/// map with the scroll and the frame buffer it renders into ($1000), its 24 sprites and the LCD's two colours, by the rules of
/// Pm.Prc.cs; and the one square-wave channel with a debug mute. The picture shows the LCD, which averages the last frames (games
/// flicker for grey), so a viewer image is one frame of what it blends. Reads only.
/// </summary>
public sealed partial class Pm : ISpriteInspector, ITileInspector, ILayerInspector, IPaletteInspector, ISoundInspector
{
    const int Sprites = 24;

    [NonState] readonly SoundHistory _soundHistory = new(1);

    /// <summary>The sound is left out of the output (the audio viewer's debug mute). Hosts clear it in netplay and hardcore mode;
    /// not in any state or movie.</summary>
    [NonState] public bool SoundMuted;

    void RecordSoundHistory(float output)
    {
        float v = (_io[0x70] & 3) == 0 ? VolumeLevel[_io[0x71] & 3] / 2f : 0;
        _soundHistory.Put(0, _pivotReached ? v : -v);
        _soundHistory.Put(1, Math.Clamp(output * 2, -1f, 1f));
        _soundHistory.Next();
    }

    uint MapTiles => (uint)(_io[0x82] | _io[0x83] << 8 | _io[0x84] << 16);
    uint SpriteTiles => (uint)(_io[0x87] | _io[0x88] << 8 | _io[0x89] << 16);
    int MapSize => (_io[0x80] >> 4) & 3;

    // ---------------------------------------------------------------- sprites

    int ISpriteInspector.SpriteCount => Sprites;

    void ISpriteInspector.GetSprite(int index, out SpriteInfo info)
    {
        InspectGuard.Index(index, Sprites);
        int a = 0x300 + index * 4;
        byte attr = _ram[a + 3];
        info = new SpriteInfo
        {
            RawX = _ram[a], RawY = _ram[a + 1], X = (_ram[a] & 0x7F) - 16, Y = (_ram[a + 1] & 0x7F) - 16,
            Width = 16, Height = 16, Tile = _ram[a + 2], Palette = 0, FlipX = (attr & 1) != 0, FlipY = (attr & 2) != 0,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"{((attr & 8) != 0 ? "on" : "off")}{((attr & 4) != 0 ? ", inverted" : "")}, tiles ${SpriteTiles + _ram[a + 2] * 64u:X6}"),
        };
    }

    void ISpriteInspector.RenderSprite(int index, Span<uint> dest)
    {
        InspectGuard.Index(index, Sprites);
        int a = 0x300 + index * 4;
        byte attr = _ram[a + 3];
        uint baseAddr = SpriteTiles + _ram[a + 2] * 64u;
        bool hflip = (attr & 1) != 0, vflip = (attr & 2) != 0, invert = (attr & 4) != 0;
        for (int py = 0; py < 16; py++)
            for (int px = 0; px < 16; px++)
            {
                int tx = hflip ? 15 - px : px, ty = vflip ? 15 - py : py;
                int half = tx >> 3, lower = ty >> 3;
                byte mask = Peek(baseAddr + (uint)((half * 4 + lower) * 8 + (tx & 7)));
                byte pic = Peek(baseAddr + (uint)((half * 4 + 2 + lower) * 8 + (tx & 7)));
                bool clear = ((mask >> (ty & 7)) & 1) != 0;
                dest[py * 16 + px] = clear ? 0 : (((pic >> (ty & 7)) & 1) != 0) != invert ? ColorOn : ColorOff;
            }
    }

    // ---------------------------------------------------------------- tiles

    int ITileInspector.TileSheetCount => 2;

    void ITileInspector.GetTileSheet(int sheet, out TileSheetInfo info)
    {
        InspectGuard.Index(sheet, 2);
        uint at = sheet == 0 ? MapTiles : SpriteTiles;
        info = new TileSheetInfo
        {
            Name = sheet == 0
                ? string.Create(CultureInfo.InvariantCulture, $"Map tiles at ${at:X6}")
                : string.Create(CultureInfo.InvariantCulture, $"Sprite tiles at ${at:X6} (sprites 0-63: mask, picture, left then right)"),
            Columns = 16, Rows = sheet == 0 ? 16 : 32, BitsPerPixel = 1, BaseAddress = (int)at, BytesPerTile = 8,
        };
    }

    void ITileInspector.RenderTileSheet(int sheet, int palette, Span<uint> dest)
    {
        InspectGuard.Index(sheet, 2);
        InspectGuard.Index(palette, 1);
        uint at = sheet == 0 ? MapTiles : SpriteTiles;
        int tiles = sheet == 0 ? 256 : 512;
        for (int t = 0; t < tiles; t++)
            for (int c = 0; c < 8; c++)
            {
                byte column = Peek(at + (uint)(t * 8 + c));
                for (int r = 0; r < 8; r++) dest[((t >> 4) * 8 + r) * 128 + (t & 15) * 8 + c] = ((column >> r) & 1) != 0 ? ColorOn : ColorOff;
            }
    }

    // ---------------------------------------------------------------- layers

    int ILayerInspector.LayerCount => 2;

    void ILayerInspector.GetLayer(int layer, out LayerInfo info)
    {
        InspectGuard.Index(layer, 2);
        byte mode = _io[0x80];
        if (layer == 0)
        {
            int w = MapWidth[MapSize], h = MapHeight[MapSize];
            info = new LayerInfo
            {
                Name = "Map", MapWidth = w * 8, MapHeight = h * 8, ScrollX = _scrollX, ScrollY = _scrollY, ViewWidth = Width, ViewHeight = Height,
                Enabled = (mode & 2) != 0 && (mode & 8) != 0,
                Note = string.Create(CultureInfo.InvariantCulture,
                    $"{w} x {h} tiles at $1360  tiles ${MapTiles:X6}  scroll {_scrollX},{_scrollY}{((mode & 1) != 0 ? "  inverted" : "")}  rate {RateDivider[(_io[0x81] >> 1) & 7]}"),
            };
            return;
        }
        info = new LayerInfo
        {
            Name = "Frame buffer ($1000)", MapWidth = Width, MapHeight = Height, ViewWidth = Width, ViewHeight = Height,
            Enabled = (mode & 8) != 0,
            Note = (mode & 8) != 0 ? "what the PRC rendered and copies to the LCD" : "frame copy off: the program draws the LCD itself",
        };
    }

    void ILayerInspector.RenderLayer(int layer, Span<uint> dest)
    {
        InspectGuard.Index(layer, 2);
        if (layer == 1)
        {
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++) dest[y * Width + x] = ((_ram[(y >> 3) * Width + x] >> (y & 7)) & 1) != 0 ? ColorOn : ColorOff;
            return;
        }
        int w = MapWidth[MapSize], h = MapHeight[MapSize];
        bool invert = (_io[0x80] & 1) != 0;
        uint tiles = MapTiles;
        for (int ty = 0; ty < h; ty++)
            for (int tx = 0; tx < w; tx++)
            {
                byte tile = _ram[0x360 + ty * w + tx];
                for (int c = 0; c < 8; c++)
                {
                    byte column = Peek(tiles + tile * 8u + (uint)c);
                    for (int r = 0; r < 8; r++) dest[(ty * 8 + r) * w * 8 + tx * 8 + c] = ((((column >> r) & 1) != 0) != invert) ? ColorOn : ColorOff;
                }
            }
    }

    string ILayerInspector.DescribeMapPosition(int layer, int x, int y)
    {
        InspectGuard.Index(layer, 2);
        if (layer == 1)
            return (uint)x < Width && (uint)y < Height
                ? string.Create(CultureInfo.InvariantCulture, $"({x},{y})  frame buffer byte ${0x1000 + (y >> 3) * Width + x:X4} bit {y & 7}")
                : "";
        int w = MapWidth[MapSize], h = MapHeight[MapSize];
        if (x < 0 || y < 0 || x >= w * 8 || y >= h * 8) return "";
        int at = 0x360 + (y >> 3) * w + (x >> 3);
        return string.Create(CultureInfo.InvariantCulture, $"cell ({x >> 3},{y >> 3})  map ${0x1000 + at:X4}  tile ${_ram[at]:X2}");
    }

    // ---------------------------------------------------------------- palette

    int IPaletteInspector.PaletteCount => 1;

    int IPaletteInspector.ColorsPerPalette => 2;

    string IPaletteInspector.PaletteName(int palette)
    {
        InspectGuard.Index(palette, 1);
        return "LCD";
    }

    uint IPaletteInspector.PaletteColor(int palette, int index)
    {
        InspectGuard.Index(palette, 1);
        InspectGuard.Index(index, 2);
        return index == 0 ? ColorOff : ColorOn;
    }

    int IPaletteInspector.PaletteRawValue(int palette, int index)
    {
        InspectGuard.Index(palette, 1);
        InspectGuard.Index(index, 2);
        return index;
    }

    // ---------------------------------------------------------------- sound

    int ISoundInspector.SoundChannelCount => 1;

    int ISoundInspector.SoundChannelMaxLevel(int channel)
    {
        InspectGuard.Index(channel, 1);
        return 2;
    }

    string ISoundInspector.SoundChannelName(int channel)
    {
        InspectGuard.Index(channel, 1);
        return "Square (timer 3)";
    }

    string ISoundInspector.SoundChannelState(int channel)
    {
        InspectGuard.Index(channel, 1);
        int preset = _io[0x4A] | _io[0x4B] << 8, pivot = _io[0x4C] | _io[0x4D] << 8;
        string vol = (_io[0x71] & 3) switch { 0 => "volume 0", 3 => "volume 100%", _ => "volume 50%" };
        return (_io[0x70] & 3) != 0
            ? "muted by AUD_CTRL"
            : string.Create(CultureInfo.InvariantCulture, $"{vol}, timer 3 preset ${preset:X4}, pivot ${pivot:X4}{((_io[0x48] & 0x80) != 0 ? " (16-bit)" : " (8-bit)")}");
    }

    int ISoundInspector.SoundChannelLevel(int channel)
    {
        InspectGuard.Index(channel, 1);
        return (_io[0x70] & 3) == 0 ? VolumeLevel[_io[0x71] & 3] : 0;
    }

    bool ISoundInspector.SoundChannelMuted(int channel)
    {
        InspectGuard.Index(channel, 1);
        return SoundMuted;
    }

    void ISoundInspector.SetSoundChannelMuted(int channel, bool muted)
    {
        InspectGuard.Index(channel, 1);
        SoundMuted = muted;
    }

    void ISoundInspector.SetSoundHistory(bool on) => _soundHistory.Set(on);

    int ISoundInspector.SoundChannelHistory(int channel, Span<float> dest)
    {
        InspectGuard.Index(channel, 2);
        return _soundHistory.Copy(channel, dest);
    }

    string ISoundInspector.SoundDescription() =>
        string.Create(CultureInfo.InvariantCulture,
            $"Square (timer 3): {((ISoundInspector)this).SoundChannelState(0)}\r\nAUD_CTRL ${_io[0x70]:X2}  AUD_VOL ${_io[0x71]:X2}\r\n");
}
