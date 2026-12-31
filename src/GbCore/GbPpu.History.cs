using NesCore;

namespace GbCore;

/// <summary>
/// When each part of the pixel pipeline sees a register write. A CPU write to LCDC, SCX, SCY, BGP, OBP0, OBP1 or WX reaches the
/// PPU at the start of the write's M-cycle (<see cref="GameBoy"/> CpuWrite); each stage of the pipeline then sees it a fixed
/// number of dots later, reading the register as it was that many dots ago from a short history kept for every dot of a visible
/// line. The delays come from the Mealybug Tearoom tests, whose mid-line writes in mode 3 show at which pixel each write takes
/// effect (no document gives them); a delay of 4 is where the write lands at the end of its M-cycle, as before.
/// </summary>
public sealed partial class GbPpu
{
    const int HistoryLength = 16;
    /// <summary>The registers at each of the last <see cref="HistoryLength"/> dots of a visible line, newest at
    /// <see cref="_histPos"/>. Not saved, so states keep their layout: only mode 3 reads it, after the 80 dots of OAM scan
    /// have filled it, and a loaded state starts it from the registers (<see cref="FillHistory"/>).</summary>
    [NonState] readonly byte[] _hLcdc = new byte[HistoryLength], _hScx = new byte[HistoryLength], _hScy = new byte[HistoryLength],
        _hBgp = new byte[HistoryLength], _hObp0 = new byte[HistoryLength], _hObp1 = new byte[HistoryLength], _hWx = new byte[HistoryLength];
    [NonState] int _histPos;

    /// <summary>Dots of an object stall in which the object's own tile is fetched and the background fetcher waits.</summary>
    const int ObjectFetchDots = 6;

    /// <summary>The registers whose writes reach the PPU early (see the class summary). A write that switches the LCD on or
    /// off (LCDC bit 7) keeps the end-of-cycle timing Mooneye's lcdon tests measure.</summary>
    internal static bool IsRenderRegister(ushort a) => a is 0xFF40 or 0xFF42 or 0xFF43 or 0xFF47 or 0xFF48 or 0xFF49 or 0xFF4B;

    void RecordHistory()
    {
        int i = _histPos = (_histPos + 1) & (HistoryLength - 1);
        _hLcdc[i] = Lcdc; _hScx[i] = Scx; _hScy[i] = Scy; _hBgp[i] = Bgp; _hObp0[i] = Obp0; _hObp1[i] = Obp1; _hWx[i] = Wx;
    }

    /// <summary>A register as it was <paramref name="dotsAgo"/> dots ago.</summary>
    byte Past(byte[] h, int dotsAgo) => h[(_histPos - dotsAgo) & (HistoryLength - 1)];

    /// <summary>A palette as the colour lookup sees it: on DMG, in the dot a write reaches the lookup the old and new values are
    /// ORed (Mealybug m3_bgp_change).</summary>
    int PastPalette(byte[] h, int dotsAgo)
    {
        int v = Past(h, dotsAgo);
        return _gb.IsCgbHardware ? v : v | Past(h, dotsAgo + 1);
    }

    /// <summary>The colour lookup (BGP, OBP0, OBP1), when a pixel reaches the LCD (m3_bgp_change, m3_obp0_change): on the Color
    /// one dot later than on DMG.</summary>
    int PaletteDelay => _gb.IsCgbHardware ? 5 : 4;

    /// <summary>LCDC bits 0 and 1 as the pixel mixer uses them, one dot before the colour lookup (m3_lcdc_bg_en_change,
    /// m3_lcdc_obj_en_change); on DMG the line's first pixel is mixed together with the second.</summary>
    int MixDelay => _gb.IsCgbHardware ? 6 : _mixFirst ? 4 : 5;

    /// <summary>The tile map read: LCDC bits 3 and 6, SCX and SCY (m3_lcdc_bg_map_change, m3_scx_high_5_bits); on the Color 2 dots
    /// later (Mealybug's notes: "writes appear to take effect 2 T-cycles later").</summary>
    int TileDelay => _gb.IsCgbHardware ? 2 : 0;

    /// <summary>The tile data reads, low and high bitplane: LCDC bit 4 and SCY (m3_lcdc_tile_sel_change, m3_scy_change); on the
    /// Color the low read 2 dots later and the high read 1.</summary>
    int DataDelayLo => _gb.IsCgbHardware ? 2 : 0;
    int DataDelayHi => _gb.IsCgbHardware ? 1 : 0;

    /// <summary>The window trigger: WX and LCDC bits 0 and 5 (m3_window_timing, m3_wx_4_change, m3_lcdc_win_map_change).</summary>
    const int WindowDelay = 2;

    /// <summary>The window switched off while drawn (LCDC bit 5), seen when the next window tile number would be read
    /// (m3_lcdc_win_en_change_multiple).</summary>
    const int WindowOffDelay = 0;

    /// <summary>The object check (LCDC bit 1) and the object penalty's SCX and WX.</summary>
    const int ObjectDelay = 4;

    /// <summary>LCDC bit 1 cancelling an object's fetch during its stall (DMG; m3_lcdc_obj_en_change_variant).</summary>
    const int CancelDelay = 0;

    /// <summary>The object size (LCDC bit 2) for the low and high bitplane reads of an object, and for the low read of an object
    /// left of the line's first tile (m3_lcdc_obj_size_change, m3_lcdc_obj_size_change_scx): on the Color later.</summary>
    int ObjectLowDelay => _gb.IsCgbHardware ? 4 : 1;
    int ObjectHighDelay => _gb.IsCgbHardware ? 2 : 0;
    int IdleLowDelay => _gb.IsCgbHardware ? 2 : 1;

    /// <summary>Every dot of the history as the registers are now.</summary>
    internal void FillHistory()
    {
        Array.Fill(_hLcdc, Lcdc); Array.Fill(_hScx, Scx); Array.Fill(_hScy, Scy); Array.Fill(_hBgp, Bgp);
        Array.Fill(_hObp0, Obp0); Array.Fill(_hObp1, Obp1); Array.Fill(_hWx, Wx);
    }
}
