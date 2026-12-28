namespace NesCore;

/// <summary>
/// Ricoh 2C02 PPU (NTSC), dot-accurate.
///  * Step() advances exactly one PPU dot (341 dots x 262 scanlines, odd-frame skip when rendering).
///  * Memory: pattern tables + nametables via _nes.Mapper.PpuRead/PpuWrite ($0000-$3EFF), palette RAM internal.
///  * FrameCount increments at the start of vblank (scanline 241 dot 1).
/// </summary>
public sealed partial class Ppu
{
    readonly Nes _nes;

    public const int Width = 256, Height = 240;
    /// <summary>Output image, ARGB32 (0xFFRRGGBB), row-major 256x240.</summary>
    public readonly uint[] FrameBuffer = new uint[Width * Height];
    /// <summary>When set, every pixel also records its 9-bit color index (emphasis&lt;&lt;6 | palette entry) in IndexBuffer (for the NTSC filter). Zero cost when off.</summary>
    [NonState] public bool CaptureIndices;
    [NonState] public readonly ushort[] IndexBuffer = new ushort[Width * Height];
    /// <summary>Called at scanline 240 dot 0 (the end-of-frame point the reference emulator of the diff harness uses), mid-CPU-cycle; used by the differential-test harness. Null = no cost.</summary>
    [NonState] public Action? FrameEndHook;
    /// <summary>Called at scanline 241 dot 0 (where the diff harness's reference emulator polls input by default), mid-CPU-cycle; used by the differential-test harness to change pad state at the same point. Null = no cost.</summary>
    [NonState] public Action? InputPollHook;
    /// <summary>Called when the sprite 0 hit flag gets set (scripts' spriteZeroHit event), mid-CPU-cycle. Null = no cost.</summary>
    [NonState] public Action? Sprite0Hook;
    /// <summary>Called for VRAM accesses made through $2007 (address, value, write) when the read/write lands on the PPU bus
    /// (scripts' PPU memory callbacks), mid-CPU-cycle. Null = no cost (checked only on $2007 accesses).</summary>
    [NonState] public Action<ushort, byte, bool>? VramHook;
    /// <summary>NTSC subcarrier phase (in master clocks, 0..11) of scanline 0 of the current frame; each scanline adds 8.</summary>
    public int ColorPhase => _odd ? 8 : 0;
    public long FrameCount;
    /// <summary>The pre-render line's last dot was skipped (odd frame): line 0 then has no dot-0 pattern-address blip.</summary>
    bool _lastDotSkipped;
    /// <summary>
    /// The pre-render line's dot 340 was skipped with the sprite units not yet counting: on line 0 they output and shift their
    /// first pixel at x = 0, then start counting from X one dot late, so the other 7 pixels land where they normally do
    /// (Fiskbit, forums.nesdev.org/viewtopic.php?t=26291: "the first pixel should alternate between X=0 and the correct
    /// location. The other 7 pixels of each sprite are drawn as normal"; AccuracyCoin "Sprites On Scanline 0").
    /// </summary>
    bool _sprSkipStart;
    public int Scanline, Dot;

    public readonly byte[] Oam = new byte[256];
    public readonly byte[] PaletteRam = new byte[32];

    // Registers / internal state exposed for debuggers
    public byte Ctrl, Mask, Status;
    public ushort V, T;
    public byte FineX;
    public bool W;

    /// <summary>Scroll position in the 2x2 nametable space (0-511 / 0-479) captured at scanline 0.</summary>
    public int FrameScrollX, FrameScrollY;
    /// <summary>OAMADDR ($2003).</summary>
    public byte OamAddr;

    // ---- internal state ----
    byte _readBuffer;
    byte _latch;
    readonly long[] _latchRefresh = new long[8];
    bool _odd;
    int _preLine = 261; // pre-render scanline: 261 (NTSC) / 311 (PAL, Dendy)
    /// <summary>Scanline whose dot 1 sets the vblank flag: 241, or 291 on Dendy (UA6538: "vblank interrupt 50 scanlines later than 2C07").</summary>
    int _vblLine = 241;
    /// <summary>The pre-render line's last dot is skipped on odd frames with rendering on (NTSC composite PPUs only).</summary>
    bool _skipOdd = true;
    /// <summary>PAL/Dendy PPUs swap the red and green emphasis bits.</summary>
    bool _emphSwap;

    // ---- chip-revision switches (ConsoleRevisions.Ppu; set by Nes before power-on, part of save states) ----
    /// <summary>$2004 reads return OAM (2C02G and later, 2C07). False: the register is write-only and reads PPU open bus.</summary>
    bool _oamReadable = true;
    /// <summary>$3F00-$3FFF reads return palette RAM at once (2C02G and later, 2C07). False: they go through the read buffer like other VRAM.</summary>
    bool _paletteReadable = true;
    /// <summary>OAMADDR >= 8 when rendering starts copies 8 bytes over OAM 0-7 (2C02E and later; not 2C03/2C04/2C05/2C07).</summary>
    bool _oamAddrBug = true;
    bool _skipOddDotChip = true;
    /// <summary>2C07: sprite evaluation runs (OAM refresh) from 24 lines after NMI up to the pre-render line, even in vblank.</summary>
    bool _oamRefresh;
    int _refreshLine = 265;
    /// <summary>2C05: PPUSTATUS bits under the mask return a chip identifier instead of open bus.</summary>
    byte _statusIdMask, _statusId;

    /// <summary>Sets the chip-revision switches; takes full effect at the next reset/power-on.</summary>
    public void SetTraits(PpuTraits t)
    {
        _oamReadable = t.OamReadable; _paletteReadable = t.PaletteReadable; _oamAddrBug = t.OamAddrBug;
        _skipOddDotChip = t.SkipOddDot; _oamRefresh = t.OamRefresh; _statusIdMask = t.StatusIdMask; _statusId = t.StatusId;
    }

    /// <summary>Scanline on which vblank starts (241; 291 on Dendy).</summary>
    public int VblankLine => _vblLine;
    bool _preventVbl;
    int _warmup;
    /// <summary>
    /// Emulate the 2C02 power-up/reset warm-up: $2000/$2001/$2005/$2006 writes ignored for ~29658 CPU cycles.
    /// Real hardware does this, but some older homebrew relies on it not happening, so (as in Mesen) it is off by default.
    /// </summary>
    public bool EmulateWarmup;
    /// <summary>
    /// Rendering enable as seen by the fetch/evaluation logic (_rend1) and by the scroll counters (_rend2): a $2001 write takes
    /// effect for fetches one dot after the next dot and for the V increments/copies one dot later still (a two-stage
    /// enable pipeline). The pixel output's background/sprite enable bits act at once.
    /// </summary>
    bool _rend1, _rend2;
    int _ignoreVramRead;
    /// <summary>V is incremented at the end of the dot in which the delayed $2007 read/write fires (see <see cref="RdDelay"/>, <see cref="WrDelay"/>; blargg full_palette shows the written colour for a pixel before the increment).</summary>
    bool _incPending;
    /// <summary>Raw palette-RAM value of each pixel drawn on the current line (for the retroactive $2001 grayscale/emphasis update).</summary>
    readonly byte[] _lineRaw = new byte[Width];
    int _vDelay;
    ushort _vPending;

    // background pipeline
    byte _ntByte, _atBits, _tileLo, _tileHi;
    /// <summary>
    /// Pattern address of the background tile being fetched: base + tile * 16 + fine Y, all latched at the nametable fetch (as in
    /// Mesen 2: a $2000/$2006 write landing between the NT and pattern fetches does not change the tile row/table). The
    /// dummy NT fetches at 337/339 leave the raw tile number here, which is what a fetch right after rendering is re-enabled
    /// mid-line (before the next NT fetch) reads from — the hardware value of this stale garbage tile is unverified.
    /// </summary>
    int _tileAddr, _ntAddr;
    int _bgLo, _bgHi, _atLo, _atHi, _atLatch;
    bool _bgLoadPending;

    // sprite evaluation
    readonly byte[] _sec = new byte[32];
    /// <summary>Secondary OAM (32 bytes; scripts / viewers).</summary>
    public byte[] SecondaryOam => _sec;
    /// <summary>Secondary OAM address (0-$20; $20 = full/overflowed). Shared by the OAM2 clear (dots 1-64), evaluation, the
    /// sprite fetches and OAM corruption.</summary>
    int _secAddr;
    /// <summary>The OAM read latch ("OAM buffer"): what a $2004 read returns while rendering (see ReadRegister).</summary>
    byte _oamCopyBuffer;
    /// <summary>Result of the line's evaluation, published at dot 256: number of sprites found (0-8) and whether the sprite
    /// that is treated as sprite 0 for hits is among them.</summary>
    int _evalCount;
    bool _evalSprite0;
    const byte EvalSearch = 0, EvalDone = 1;
    /// <summary>Evaluation phase of the current line (<see cref="EvalSearch"/> / <see cref="EvalDone"/>).</summary>
    byte _evalState;
    /// <summary>Bytes of the current sprite still to copy (or, once secondary OAM is full, to step over after an overflow hit).</summary>
    int _evalBytesLeft;
    /// <summary>Sprites copied to secondary OAM so far on this line.</summary>
    int _evalFound;
    /// <summary>The first sprite examined on the line (dot 66) was in range: it is sprite 0 for hit purposes.</summary>
    bool _evalZeroHit;

    // sprite rendering (for the current line)
    bool _lineSprite0;
    /// <summary>
    /// The 8 sprite output units: pattern shift registers (bit 7 = next pixel, pre-flipped), attribute, and X down-counter.
    /// A unit is either counting (bit set in _sprCounting: it starts drawing when its counter reaches 0) or drawing (shifting
    /// one pixel per dot while rendering is on). Dot 337 switches all units to counting; the counters run on every pixel dot,
    /// rendering on or off, so a counting unit starts drawing at x = its counter value (as loaded). _sprLive = units whose
    /// shifters still hold a non-transparent pixel.
    /// </summary>
    readonly byte[] _sprLo = new byte[8], _sprHi = new byte[8], _sprAttr = new byte[8], _sprX = new byte[8];
    byte _sprCounting, _sprLive;
    int _sprAddr;
    byte _fetchY, _fetchTile, _fetchAttr, _fetchX;
    bool _fetchInRange;
    ushort _vBefore257;
    /// <summary>User option: draw every in-range sprite (up to 64 per line) instead of the hardware's 8. Flags/timing still use the real 8.</summary>
    [NonState] public bool RemoveSpriteLimit;
    [NonState] readonly byte[] _exLo = new byte[56], _exHi = new byte[56], _exAttr = new byte[56], _exX = new byte[56];
    [NonState] int _exCount;

    // mask derived
    int _greyMask = 0x3F, _emph;

    public Ppu(Nes nes) { _nes = nes; Array.Fill(_sec, (byte)0xFF); }

    /// <summary>
    /// Secondary OAM contents at power-on. The real value is undefined (whatever the cells settle to); stale OAM2 is fetched
    /// on the pre-render line and drawn on line 0 ("Sprites On Scanline 0"), so it is visible when a game enables rendering
    /// before any line 239 has been evaluated. Default $FF = OAM2 as if cleared: no stale sprite on the first frames.
    /// The Mesen diff harness sets 0 to match Mesen's all-zero power-on RAM (`RamPowerOnState = AllZeros`, MesenCE draws
    /// line-0 sprites since 2.2: commit 1000562e).
    /// </summary>
    [NonState] public byte PowerOnSecondaryOam = 0xFF;

    /// <summary>Save-state check: line numbers belong to the region and the position is on the raster (see Nes.StateIsConsistent).</summary>
    internal bool StateIsConsistent(Region region) =>
        _preLine == (region == Region.Ntsc ? 261 : 311) && _vblLine == (region == Region.Dendy ? 291 : 241) && _refreshLine == _vblLine + 24
        && (uint)Scanline <= (uint)_preLine && (uint)Dot <= 340;

    public void Reset(bool hard)
    {
        var region = _nes.Region;
        _preLine = region == Region.Ntsc ? 261 : 311;
        _vblLine = region == Region.Dendy ? 291 : 241;
        _refreshLine = _vblLine + 24;
        _skipOdd = region == Region.Ntsc && _skipOddDotChip;
        _emphSwap = region != Region.Ntsc;
        Scanline = 0; Dot = 0;
        Ctrl = 0; Mask = 0; W = false;
        _greyMask = 0x3F; _emph = 0;
        _readBuffer = 0;
        _odd = false;
        _preventVbl = false;
        _vDelay = 0; _incPending = false; _rend1 = _rend2 = false; _wrDelay = 0;
        _warmup = EmulateWarmup ? 29658 * 3 : 0;
        _sprLive = 0; _sprCounting = 0; _lineSprite0 = false;
        _evalCount = 0; _evalSprite0 = false;
        Status = 0;
        if (hard)
        {
            V = 0; T = 0; FineX = 0;
            OamAddr = 0;
            _latch = 0;
            FrameCount = 0;
            Array.Clear(_latchRefresh);
            PowerUpPalette.CopyTo(PaletteRam, 0);
            Array.Clear(Oam);
            Array.Clear(FrameBuffer);
            Array.Fill(_sec, PowerOnSecondaryOam); _oamCorruptRow = 0; _oamCorruptArmed = false;
        }
    }

    /// <summary>Palette RAM contents at power-up on a real 2C02 (from blargg's power_up_palette test).</summary>
    static readonly byte[] PowerUpPalette =
    {
        0x09, 0x01, 0x00, 0x01, 0x00, 0x02, 0x02, 0x0D, 0x08, 0x10, 0x08, 0x24, 0x00, 0x00, 0x04, 0x2C,
        0x09, 0x01, 0x34, 0x03, 0x00, 0x04, 0x00, 0x14, 0x08, 0x3A, 0x00, 0x02, 0x00, 0x20, 0x2C, 0x08,
    };

    /// <summary>NMI output (level): vblank flag AND NMI enable. CPU edge-detects.</summary>
    public bool NmiLine => (Status & Ctrl & 0x80) != 0;

    // =====================================================================================
    //  Per-dot step
    // =====================================================================================
    public void Step()
    {
        if (_warmup > 0) _warmup--;
        if (_ignoreVramRead != 0) _ignoreVramRead--;

        if (++Dot > 340)
        {
            Dot = 0;
            if (++Scanline > _preLine) { Scanline = 0; _odd = !_odd; }
        }
        int sl = Scanline, dot = Dot;
        if (_rdDelay != 0 && --_rdDelay == 0) DataReadFires(dot);
        if (_wrDelay != 0 && --_wrDelay == 0) DataWriteFires();

        if (sl < 240)
        {
            if (dot != 0)
            {
                if (sl == 0 && dot == 1)
                {
                    FrameScrollX = (((T & 0x1F) << 3) | FineX) + (((T >> 10) & 1) << 8);
                    FrameScrollY = ((T >> 5) & 0x1F) * 8 + ((T >> 12) & 7) + ((T >> 11) & 1) * 240;
                }
                RenderDot(sl, dot, false);
            }
            else
            {
                // idle dot 0: the address bus carries the pattern address of the tile named by the dummy nametable fetches at
                // the end of the previous line (same as other cycle-accurate emulators). $2007 writes during rendering see it;
                // an MMC3 sees the A12 blip (not on line 0 when the pre-render line's last dot was skipped).
                ushort pa = (ushort)(((Ctrl & 0x10) << 8) | (_ntByte << 4) | (V >> 12));
                if (_rend1) _busAddr = pa;
                if (_rend2 && (sl != 0 || !_lastDotSkipped)) _nes.Mapper.PpuAddressChanged(pa);
            }
            if (sl == 0 && dot == 0) _lastDotSkipped = false;
        }
        else if (sl == _preLine)
        {
            if (dot == 1) { Status &= 0x1F; if (HdCapture != null) HdFrameStart(); }
            if (dot != 0) RenderDot(sl, dot, true);
            if (dot == 339 && _odd && _skipOdd && _rend1) { Dot = 340; _lastDotSkipped = true; _sprSkipStart = true; }
        }
        else if (sl == _vblLine && dot == 1)
        {
            if (!_preventVbl) Status |= 0x80;
            _preventVbl = false;
            FrameCount++;
        }
        else if (sl == _vblLine && dot == 0) InputPollHook?.Invoke();
        else if (sl == 240 && dot == 0)
        {
            // vblank: the address bus goes back to V (Mesen 2 sets it at scanline 240; an MMC3 then sees no new A12 rise
            // when a later $2006 write points V at $3F00 with A12 already high, Kid Klown)
            _nes.Mapper.PpuAddressChanged((ushort)(V & 0x3FFF));
            if (HdCapture != null) HdFrameEnd();
            FrameEndHook?.Invoke();
        }
        else if (_oamRefresh && sl >= _refreshLine && dot != 0 && _rend1) OamRefreshDot(sl, dot);

        if (_rdState != 0) DataReadEnd();

        // end of the dot: rendering-enable pipeline, delayed $2006 V update, delayed $2007 increment.
        // Common case (nothing changing, nothing pending) is two compares.
        bool r1 = _rend1;
        if (_rend2 != r1 || r1 != ((Mask & 0x18) != 0)) UpdateRenderEnable(sl);
        if (_vDelay != 0 || _incPending) ApplyDelayedV();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void UpdateRenderEnable(int sl)
    {
        if (_rend2 && !_rend1 && (sl < 240 || sl == _preLine))
        {
            // rendering just turned off mid-frame: the PPU drives V onto the address bus again (as other
            // cycle-accurate emulators model it), which an MMC3 sees as an A12 rise when fine Y is odd (Mega Man 5)
            _rend2 = false;
            _nes.Mapper.PpuAddressChanged((ushort)(V & 0x3FFF));
            // disabling rendering during sprite evaluation (dots 65-256) bumps OAMADDR by one (NESdev wiki "PPU sprite
            // evaluation" notes OAMADDR corruption here; applied on the pre-render line too: Lemmings turns rendering off at pre-render dot ~190 and DMAs at OAMADDR 1 next)
            if (Dot >= 65 && Dot <= 256) OamAddr++;
        }
        else _rend2 = _rend1;
        _rend1 = (Mask & 0x18) != 0;
        if (!_rend1 && _oamCorruptRow != 0) _oamCorruptArmed = true; // the copy happens once rendering is back on, not before
        _ntAddr = -1; // no hybrid NT read across a rendering on/off edge
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void ApplyDelayedV()
    {
        if (_vDelay != 0 && --_vDelay == 0)
        {
            V = _vPending;
            if (!RenderingActive) _nes.Mapper.PpuAddressChanged((ushort)(V & 0x3FFF));
        }
        if (_incPending) { _incPending = false; IncrementV(); }
    }

    void RenderDot(int sl, int dot, bool pre)
    {
        bool rend = _rend1;
        if (_oamCorruptArmed && rend) CorruptOam(dot > 256 || !pre && dot <= 64); // dots that access OAM2, not OAM

        if (dot <= 256)
        {
            if (!pre) DrawPixel(sl, dot - 1);
            if (rend)
            {
                if (!pre)
                {
                    if (dot <= 64)
                    {
                        // secondary OAM clear: $2004 reads $FF; every other dot writes $FF at the OAM2 address and advances it
                        // (not once it has overflowed, see FetchSprite). Dot 64 resets the address for the evaluation.
                        _oamCopyBuffer = 0xFF;
                        if ((dot & 1) == 0 && _secAddr < 0x20) _sec[_secAddr++] = 0xFF;
                        if (dot == 64) _secAddr = 0;
                    }
                    else EvaluateSprites(sl, dot);
                }
                else if (dot <= 8 && OamAddr >= 8 && _oamAddrBug)
                {
                    // OAMADDR bug (NESdev wiki "PPU registers", OAMADDR): if OAMADDR >= 8 when rendering starts, the 8 bytes at
                    // OAMADDR & $F8 are copied over OAM 0-7, one per dot (Codemasters intros DMA into the pre-render line)
                    Oam[dot - 1] = Oam[(OamAddr & 0xF8) + dot - 1];
                }
                BgFetch(dot);
                // the background shifters are not clocked while rendering is off (AccuracyCoin "Stale BG Shift Registers");
                // while on, the pattern shifters shift in 1 (high plane) / 0 (low plane) ("BG Serial In")
                ShiftBg();
                if (dot == 256 && _rend2) _secAddr = 0; // OAM2 address + overflow reset for the fetches (only if rendering was already on at 255: "Frozen OAM2 Increment")
            }
            if (_bgLoadPending && (dot & 7) == 0) ReloadShifters();
            if ((dot & 7) == 0 && _rend2)
            {
                IncX();
                if (dot == 256) IncY();
            }
        }
        else if (dot <= 320)
        {
            if (dot == 257)
            {
                if (HdCapture != null && !pre) HdStampSprites(sl);
                // the garbage NT fetch of dot 257 has its address latched before the horizontal copy (AccuracyCoin "$2007 Stress Test")
                _vBefore257 = V;
                if (_rend2) V = (ushort)((V & ~0x041F) | (T & 0x041F));
                // The sprite X counters have run through the line's 256 pixel dots (they count even during forced blanking):
                // every counting slot has reached zero and is now in "drawing" mode. A slot whose fetch is skipped (rendering
                // off) keeps its stale shifters/counter/mode (AccuracyCoin "Stale Sprite Shift Regs").
                for (int i = 0; i < 8; i++) if ((_sprCounting & (1 << i)) != 0) _sprX[i] = 0;
                _sprCounting = 0;
                _lineSprite0 = _evalSprite0;
                _exCount = 0;
            }
            if (!rend) return;
            if (dot == 257)
            {
                if (!pre && RemoveSpriteLimit && _evalCount == 8) _exCount = BuildExtraSprites(sl);
            }
            else if (pre && dot >= 280 && dot <= 304)
            {
                V = (ushort)((V & ~0x7BE0) | (T & 0x7BE0));
            }
            OamAddr = 0;
            FetchSprite(dot - 257, pre);
        }
        else if (dot <= 336)
        {
            if (rend)
            {
                BgFetch(dot);
                ShiftBg();
            }
            if (_bgLoadPending && (dot & 7) == 0) ReloadShifters();
            if ((dot & 7) == 0 && _rend2) IncX();
        }
        else
        {
            if (!rend) return;
            if (dot == 337 || dot == 339)
                _tileAddr = _ntByte = Fetch((ushort)(0x2000 | (V & 0xFFF)));
            SpriteIdleDot(dot);
        }
    }

    /// <summary>Address of the last rendering fetch: what the PPU drives on its bus while rendering (used by $2007 writes then).</summary>
    ushort _busAddr;

    /// <summary>A rendering fetch: puts <paramref name="addr"/> on the PPU bus and reads it.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    byte Fetch(ushort addr)
    {
        if (_rdState == RdCollide) addr = CollideFetch(addr);
        _busAddr = addr;
        return _busData = _nes.Mapper.PpuRead(addr);
    }

    /// <summary>Data of the last rendering read (what the shared AD0-7 lines carry after it, as the hardware sees it).</summary>
    byte _busData;
    /// <summary>
    /// PPU DATA read state machine (AccuracyCoin "$2007 Stress Test" / "ALE + Read"): the read that refills
    /// the read buffer happens a few dots after the CPU's $2007 read (ALE, idle, Read: one dot each, the Read
    /// <see cref="RdDelay"/> dots after the register access here). The rendering fetches own the bus then: every fetch is an
    /// address (ALE) dot followed by a read dot (odd / even dots on hardware; a fetch here happens on its ALE dot).
    ///  * Read on a rendering read dot: the buffer gets whatever the rendering read returns.
    ///  * Read on a rendering ALE dot: the octal latch is fed back from the AD bus, which still holds the data of the last
    ///    read, so the buffer and the rendering read that follows both use (fetch address high byte | last data).
    /// Outside rendering the read at that dot simply fills the buffer from V (palette reads: from the nametable underneath).
    /// </summary>
    int _rdDelay, _rdState;
    /// <summary>Dots from the $2007 register access (mid CPU cycle here) to the state machine's Read: the CPU cycle ends ~2 dots
    /// later and the Read follows 4 PPU cycles after that. 6 puts AccuracyCoin "ALE + Read" on its primary alignment.</summary>
    const int RdDelay = 6;
    const int RdCollide = 1, RdRead = 2, RdDone = 3;

    void DataReadFires(int dot)
    {
        if (!RenderingActive)
        {
            int a = V & 0x3FFF;
            _readBuffer = _nes.Mapper.PpuRead((ushort)(a >= 0x3F00 ? a & 0x2FFF : a));
            if (a < 0x2000) _nes.CdlHook?.MarkChr((ushort)a, Cdl.ChrRead);
            VramHook?.Invoke((ushort)a, _readBuffer, false);
            _rdState = RdDone;
            return;
        }
        _rdState = (dot & 1) != 0 ? RdCollide : RdRead;
    }

    ushort CollideFetch(ushort addr)
    {
        _rdState = RdDone;
        addr = (ushort)((addr & 0x3F00) | _busData);
        _readBuffer = _nes.Mapper.PpuPeek(addr);
        return addr;
    }

    void DataReadEnd()
    {
        // read dot: the rendering read of this dot (the fetch made on the previous dot here)
        if (_rdState == RdRead) _readBuffer = _busData;
        else if (_rdState == RdCollide) _readBuffer = _nes.Mapper.PpuPeek((ushort)((_busAddr & 0x3F00) | _busData)); // ALE dot without a fetch (dot 0)
        if (_rdState is RdRead or RdCollide) VramHook?.Invoke((ushort)(_busAddr & 0x3FFF), _readBuffer, false);
        _rdState = 0;
        // V is incremented after the read (a rendering fetch on the read's own dots still sees the old V)
        IncrementV();
    }

    /// <summary>One background fetch step (reads happen on the first dot of each 2-dot access).</summary>
    void BgFetch(int dot)
    {
        switch (dot & 7)
        {
            case 1:
                _ntAddr = V;
                _ntByte = Fetch((ushort)(0x2000 | (V & 0xFFF)));
                _tileAddr = ((Ctrl & 0x10) << 8) + (_ntByte << 4) + ((V >> 12) & 7);
                break;
            case 2:
                if (_ntAddr >= 0 && ((V ^ _ntAddr) & 0x0F00) != 0)
                {
                    // V's high byte changed ($2006 / $2007 landing) between the address (ALE) dot and the read dot: the read
                    // uses the new high byte with the low byte still held in the address latch (AccuracyCoin "Hybrid Addresses")
                    // (side-effect-free: the mapper already saw this access as the ALE-dot read above)
                    _busAddr = (ushort)(0x2000 | (V & 0xF00) | (_ntAddr & 0xFF));
                    _ntByte = _busData = _nes.Mapper.PpuPeek(_busAddr);
                    _tileAddr = ((Ctrl & 0x10) << 8) + (_ntByte << 4) + ((V >> 12) & 7);
                }
                _ntAddr = -1; // only the read dot right after an NT address dot can be hybrid
                break;
            case 3:
            {
                int v = V;
                byte at = Fetch((ushort)(0x23C0 | (v & 0xC00) | ((v >> 4) & 0x38) | ((v >> 2) & 7)));
                _atBits = (byte)((at >> (((v >> 4) & 4) | (v & 2))) & 3);
                break;
            }
            case 5:
                _tileLo = Fetch((ushort)_tileAddr);
                _nes.CdlHook?.MarkChr((ushort)_tileAddr, Cdl.ChrRendered);
                break;
            case 7:
                _tileHi = Fetch((ushort)(_tileAddr + 8));
                _bgLoadPending = true;
                _nes.CdlHook?.MarkChr((ushort)(_tileAddr + 8), Cdl.ChrRendered);
                break;
        }
    }

    /// <summary>
    /// Clocks the background shifters (only on rendered dots: they are frozen while rendering is off, AccuracyCoin "Stale BG
    /// Shift Registers"). The high pattern plane shifts in a constant 1, the low plane a 0, and the attribute shifters the
    /// attribute latch (NESdev wiki "PPU rendering"; AccuracyCoin "BG Serial In"). The tile fetched in this 8-dot group is
    /// loaded after the shift on its last dot (8, 16, ... 256, 328, 336), triggered by the high pattern read (dot 7 here, the
    /// read dot 8 on hardware): a group whose pattern read happened with rendering off loads nothing, so after a short
    /// forced blank the shifters can shift more than 8 times between loads; a read just before rendering turns off still
    /// loads on the next dot without a shift (as in TriCNES).
    /// </summary>
    void ShiftBg()
    {
        _bgLo <<= 1; _bgHi = (_bgHi << 1) | 1;
        _atLo = (_atLo << 1) | (_atLatch & 1); _atHi = (_atHi << 1) | (_atLatch >> 1);
    }

    void ReloadShifters()
    {
        _bgLoadPending = false;
        _bgLo = (_bgLo & 0xFF00) | _tileLo;
        _bgHi = (_bgHi & 0xFF00) | _tileHi;
        _atLatch = _atBits;
        _atLo = (_atLo & 0xFF00) | ((_atBits & 1) != 0 ? 0xFF : 0);
        _atHi = (_atHi & 0xFF00) | ((_atBits & 2) != 0 ? 0xFF : 0);
        if (HdCapture != null) HdBgReload();
    }

    void IncX()
    {
        int v = V;
        if ((v & 0x1F) == 31) v = (v & ~0x1F) ^ 0x400; else v++;
        V = (ushort)v;
    }

    void IncY()
    {
        int v = V;
        if ((v & 0x7000) != 0x7000) v += 0x1000;
        else
        {
            v &= ~0x7000;
            int y = (v & 0x3E0) >> 5;
            if (y == 29) { y = 0; v ^= 0x800; }
            else if (y == 31) y = 0;
            else y++;
            v = (v & ~0x3E0) | (y << 5);
        }
        V = (ushort)v;
    }

    // =====================================================================================
    //  Pixel output
    // =====================================================================================
    void DrawPixel(int sl, int x)
    {
        int idx;
        if (!_rend1 && (V & 0x3F00) == 0x3F00)
        {
            // forced blanking with V in the palette: that entry is shown instead of the backdrop
            idx = PaletteIndex(V);
        }
        else
        {
            int mask = Mask;
            int bgPix = 0, bgPal = 0;
            if ((mask & 8) != 0 && (x >= 8 || (mask & 2) != 0))
            {
                int sh = 15 - FineX;
                bgPix = (((_bgHi >> sh) & 1) << 1) | ((_bgLo >> sh) & 1);
                if (bgPix != 0) bgPal = (((_atHi >> sh) & 1) << 1) | ((_atLo >> sh) & 1);
            }
            int sprPix = 0, sprAttr = 0;
            bool track = Layers != null, frontUnder = false;
            if (_sprLive != 0)
            {
                bool show = (mask & 0x10) != 0 && (x >= 8 || (mask & 4) != 0), shift = _rend1;
                for (int i = 0, live = _sprLive; live != 0; i++, live >>= 1)
                {
                    if ((live & 1) == 0 || ((_sprCounting >> i) & 1) != 0 && x < _sprX[i]) continue;
                    int lo = _sprLo[i], hi = _sprHi[i];
                    if (sprPix == 0 && show)
                    {
                        int p = ((hi >> 6) & 2) | (lo >> 7);
                        if (p != 0)
                        {
                            sprPix = p; sprAttr = _sprAttr[i];
                            if (i == 0 && _lineSprite0 && bgPix != 0 && x != 255 && (Status & 0x40) == 0) { Status |= 0x40; Sprite0Hook?.Invoke(); }
                        }
                    }
                    else if (track && show && (_sprAttr[i] & 0x20) == 0 && (((hi >> 6) & 2) | (lo >> 7)) != 0) frontUnder = true; // the priority quirk's hidden sprite
                    if (shift)
                    {
                        lo = (byte)(lo << 1); hi = (byte)(hi << 1);
                        _sprLo[i] = (byte)lo; _sprHi[i] = (byte)hi;
                        if ((lo | hi) == 0) _sprLive &= (byte)~(1 << i);
                    }
                }
            }
            if (sprPix == 0 && _exCount != 0 && (mask & 0x10) != 0 && (x >= 8 || (mask & 4) != 0))
            {
                for (int i = 0; i < _exCount; i++)
                {
                    int off = x - _exX[i];
                    if ((uint)off < 8)
                    {
                        int b = 7 - off;
                        int p = (((_exHi[i] >> b) & 1) << 1) | ((_exLo[i] >> b) & 1);
                        if (p != 0) { sprPix = p; sprAttr = _exAttr[i]; break; }
                    }
                }
            }
            if (_viewEdit) ViewPixel(ref bgPix, ref sprPix, ref sprAttr); // the layer switches (Ppu.View.cs): picture only
            if (sprPix != 0 && (bgPix == 0 || (sprAttr & 0x20) == 0)) idx = 0x10 | ((sprAttr & 3) << 2) | sprPix;
            else if (bgPix != 0) idx = (bgPal << 2) | bgPix;
            else idx = 0;
            if (track) LayerPixel(bgPix, sprPix, sprAttr, frontUnder);
        }
        if (x == 255 && Layers != null) LayerLine();
        if (_sprSkipStart) SkippedDotSpriteStart(sl, x);
        byte raw = PaletteRam[idx];
        _lineRaw[x] = raw; // bounds-checked on purpose: Dot and the array come from save states, which may be hostile
        int ci = _emph | (raw & _greyMask);
        FrameBuffer[sl * Width + x] = _colors[ci];
        if (CaptureIndices) IndexBuffer[sl * Width + x] = (ushort)ci;
        if (HdCapture != null) HdRecordPixel(sl, x);
    }

    // =====================================================================================
    //  Sprites
    // =====================================================================================
    void SkippedDotSpriteStart(int sl, int x)
    {
        if (sl != 0 || x != 0) { _sprSkipStart = false; return; }
        _sprSkipStart = false;
        if (!_rend1) return; // rendering off at line 0's first dot: the units stay in drawing mode (output once rendering is back)
        // the first pixel was output (and shifted) at x = 0 by the loop above; now the units count from X, one dot late
        for (int i = 0; i < 8; i++)
        {
            if ((_sprCounting & (1 << i)) != 0) continue;
            if (_sprX[i] == 255) _sprLive &= (byte)~(1 << i); // pixel 1 would be at x = 256
            else _sprX[i]++;
        }
        _sprCounting = 0xFF;
    }
    /// <summary>
    /// Sprite evaluation, one call per dot 65-256 of a visible line while rendering is enabled (see
    /// docs/cleanroom/SPEC.md). Reads primary OAM through <see cref="OamAddr"/>, fills secondary OAM through _secAddr,
    /// keeps _oamCopyBuffer as the $2004 read value, sets the sprite overflow flag (Status bit 5), and at dot 256 publishes
    /// _evalCount / _evalSprite0.
    /// </summary>
    /// <remarks>
    /// NESdev "PPU sprite evaluation", blargg sprite_overflow_tests, AccuracyCoin (misaligned OAM, arbitrary sprite zero, $2004).
    /// Odd dots read primary OAM at OAMADDR into the latch; even dots act on the latched byte. OAMADDR is treated as one 8-bit
    /// counter (sprite n = bits 7-2, byte m = bits 1-0), stepped as the hardware's n/m increments would step it, so a
    /// misaligned start address behaves as on the console. A carry out of bit 7 (n wrapping to 0) ends the evaluation.
    /// </remarks>
    void EvaluateSprites(int sl, int dot)
    {
        if ((dot & 1) != 0)
        {
            if (dot == 65)
            {
                _evalState = EvalSearch;
                _evalBytesLeft = 0;
                _evalFound = 0;
                _evalZeroHit = false;
            }
            _oamCopyBuffer = Oam[OamAddr];
            return;
        }

        byte b = _oamCopyBuffer;
        bool inRange = (uint)(sl - b) < ((Ctrl & 0x20) != 0 ? 16u : 8u);
        int addr = OamAddr, next;
        if (dot == 66) _evalZeroHit = inRange; // whichever sprite is examined first acts as sprite 0 (AccuracyCoin "Arbitrary Sprite Zero")

        if (_evalState == EvalDone)
        {
            // writes are off: the copy of OAM[n][0] keeps failing, n keeps counting, the latch reads secondary OAM
            OamAddr = (byte)(addr + 4);
            _oamCopyBuffer = _sec[_secAddr & 0x1F];
        }
        else if (_secAddr < 0x20)
        {
            _sec[_secAddr] = b;
            if (_evalBytesLeft > 0)
            {
                // copying bytes 1-3; the X byte also goes through the range comparator, and an out-of-range result realigns
                _secAddr++;
                next = addr + 1;
                if (--_evalBytesLeft == 0 && !inRange) next = (next & 0x100) | (next & 0xFC);
                StepEvalAddr(next);
            }
            else if (inRange)
            {
                _secAddr++;
                _evalFound++;
                _evalBytesLeft = 3;
                StepEvalAddr(addr + 1);
            }
            else StepEvalAddr((addr + 4) & 0x1FC);
        }
        else
        {
            // secondary OAM full: overflow search; the write turns into a read of secondary OAM
            _oamCopyBuffer = _sec[_secAddr & 0x1F];
            if (_evalBytesLeft > 0)
            {
                next = addr + 1;
                if (--_evalBytesLeft == 0) { StepEvalAddr(next & 0x1FC); if (_evalState != EvalDone) EndEvaluation(); }
                else StepEvalAddr(next);
            }
            else if (inRange)
            {
                Status |= 0x20;
                _evalBytesLeft = 3;
                StepEvalAddr(addr + 1);
            }
            else
            {
                // the hardware bug: n and m both increment, m without carrying into n
                StepEvalAddr(((addr & 0xFC) + 4) | ((addr + 1) & 3));
            }
        }

        if (dot == 256)
        {
            _evalCount = _evalFound > 8 ? 8 : _evalFound;
            _evalSprite0 = _evalZeroHit;
        }
    }

    /// <summary>Stores the stepped OAMADDR; a carry out of the 8-bit counter (n wrapped) ends the evaluation.</summary>
    void StepEvalAddr(int next)
    {
        OamAddr = (byte)next;
        if (next > 0xFF) EndEvaluation();
    }

    void EndEvaluation()
    {
        _evalState = EvalDone;
        _evalBytesLeft = 0;
    }

    /// <summary>
    /// OAM row corruption (AccuracyCoin "OAM Corruption", NESdev wiki "PPU OAM"): disabling rendering mid-line latches the
    /// secondary-OAM address (~2 dots after the $2001 write) as a row number; the next dot rendered on a visible or
    /// pre-render line after rendering is re-enabled copies OAM row 0 (8 bytes) over that row (see EmulateOamCorruption).
    /// Row 0 is harmless, so 0 doubles as "nothing pending".
    /// </summary>
    int _oamCorruptRow;
    bool _oamCorruptArmed;
    /// <summary>
    /// Emulate the OAM row corruption above (Mesen 2 has it as an off-by-default option). The copy lands on primary OAM only
    /// if the first rendered dot after the re-enable accesses primary OAM; re-enabling during a visible line's secondary-OAM
    /// clear (dots 1-64) corrupts the OAM2 row instead (NESdev Errata: "turning rendering on during a dot when sprite
    /// rendering would access OAM2 ... corrupting the OAM2ADDR row"). That reconciles the two hardware results: AccuracyCoin
    /// "OAM Corruption" re-enables in vblank (first rendered dot = pre-render dot 1: primary OAM row corrupted), while blargg
    /// sprite_overflow_tests/5.Emulator #3 disables at line 126 dot ~14 and re-enables at line 138 dot ~35 and sees no
    /// primary-OAM damage.
    /// </summary>
    [NonState] public bool EmulateOamCorruption = true;

    void SeedOamCorruption()
    {
        int d = Dot + 2, row;
        if (d >= 1 && d <= 64) row = (d - 1) >> 1;                         // secondary OAM clear: one byte per 2 dots
        else if (d <= 256) row = _secAddr >= 0x20 ? 0 : ((_secAddr + 3) & ~3) & 0x1F; // evaluation: rounded up to a sprite
        else if (d <= 320) { int i = d - 257; row = (i >> 3) * 4 + Math.Min(i & 7, 3); } // sprite fetch: Y, tile, attr, X x5
        else row = 0;
        _oamCorruptRow = row;
    }

    void CorruptOam(bool oam2Only)
    {
        if (!oam2Only) Array.Copy(Oam, 0, Oam, _oamCorruptRow * 8, 8);
        _sec[_oamCorruptRow] = _sec[0];
        _oamCorruptRow = 0; _oamCorruptArmed = false;
    }

    /// <summary>
    /// Sprite-limit removal: scans all of OAM for sprites in range of line <paramref name="sl"/> and loads the 9th and later into
    /// the extra slots (side-effect-free CHR reads, so mapper A12/latch behaviour is untouched). Returns the extra count.
    /// </summary>
    int BuildExtraSprites(int sl)
    {
        bool tall = (Ctrl & 0x20) != 0;
        int height = tall ? 16 : 8, found = 0, n = 0;
        var m = _nes.Mapper;
        for (int k = 0; k < 64 && n < 56; k++)
        {
            int y = Oam[k * 4];
            if (sl < y || sl >= y + height) continue;
            if (found++ < 8) continue;
            int tile = Oam[k * 4 + 1], attr = Oam[k * 4 + 2];
            int row = sl - y;
            if ((attr & 0x80) != 0) row = (tall ? 15 : 7) - row;
            int addr = tall ? ((tile & 1) << 12) + ((tile & 0xFE) << 4) + ((row & 8) << 1) + (row & 7)
                            : ((Ctrl & 8) << 9) + (tile << 4) + row;
            byte lo = m.ChrPeek((ushort)addr), hi = m.ChrPeek((ushort)(addr + 8));
            if ((attr & 0x40) != 0) { lo = ReverseBits[lo]; hi = ReverseBits[hi]; }
            _exLo[n] = lo; _exHi[n] = hi; _exAttr[n] = (byte)attr; _exX[n] = Oam[k * 4 + 3];
            if (HdCapture != null) HdExtraSprite(n, addr, attr, Oam[k * 4 + 3], sl + 1);
            n++;
        }
        return n;
    }

    /// <summary>
    /// Sprite fetch dot, i = dot - 257 (0..63), rendering on. Each 8-dot window loads slot i / 8 from secondary OAM through the
    /// OAM2 address: Y, tile and attribute bytes advance it, the X byte is read on dots 3-7 and the address advances again on
    /// dot 7 (AccuracyCoin "$2004 Stress Test"). When it passes the end of OAM2 it sets the overflow flag, which freezes it at
    /// 0 until the next reset (dots 64, 256, 339 with rendering on): a fetch with the flag still set (rendering re-enabled
    /// after dot 256 with a full OAM2) loads OAM2[0] into every byte of every slot ("Frozen OAM2 Increment"), and dots
    /// skipped with rendering off leave it misaligned ("Misaligned OAM2 Address").
    /// The slot is loaded with the sprite's pattern only if its Y byte is in range of the line (re-compared at fetch time, with
    /// the current sprite height; the pre-render line compares as line 261 &amp; 255 = 5, which is how stale OAM2 sprites
    /// appear on line 0, "Sprites On Scanline 0"); otherwise it is transparent ("Suddenly Resize Sprite").
    /// </summary>
    void FetchSprite(int i, bool pre)
    {
        int phase = i & 7, slot = i >> 3;
        byte b = _sec[_secAddr & 0x1F];
        _oamCopyBuffer = b;
        switch (phase)
        {
            case 0: _fetchY = b; break;
            case 1: _fetchTile = b; break;
            case 2: _fetchAttr = b; break;
            default: _fetchX = b; break;
        }
        if ((phase < 3 || phase == 7) && _secAddr < 0x20) _secAddr++;
        switch (phase)
        {
            case 0: Fetch((ushort)(0x2000 | ((i == 0 ? _vBefore257 : V) & 0xFFF))); break;
            case 2:
            {
                int v = V;
                Fetch((ushort)(0x23C0 | (v & 0xC00) | ((v >> 4) & 0x38) | ((v >> 2) & 7)));
                // the hardware's second garbage fetch here is another nametable read (AccuracyCoin "$2007 Stress Test"); the
                // mapper keeps seeing the attribute address as in Mesen 2 (MMC5 counts on it), the bus data is the NT byte
                if (_rdState == 0) _busData = _nes.Mapper.PpuPeek((ushort)(0x2000 | (v & 0xFFF)));
                break;
            }
            case 4:
            {
                bool tall = (Ctrl & 0x20) != 0;
                int attr = _fetchAttr, row = ((pre ? _preLine : Scanline) & 0xFF) - _fetchY;
                _fetchInRange = (uint)row < (tall ? 16u : 8u);
                if (_fetchInRange)
                {
                    int tile = _fetchTile;
                    if ((attr & 0x80) != 0) row = (tall ? 15 : 7) - row;
                    if (tall) _sprAddr = ((tile & 1) << 12) + ((tile & 0xFE) << 4) + ((row & 8) << 1) + (row & 7);
                    else _sprAddr = ((Ctrl & 8) << 9) + (tile << 4) + row;
                    byte lo = Fetch((ushort)_sprAddr);
                    _nes.CdlHook?.MarkChr((ushort)_sprAddr, Cdl.ChrRendered);
                    _sprLo[slot] = (attr & 0x40) != 0 ? ReverseBits[lo] : lo;
                }
                else
                {
                    // out of range (the $FF filler of an empty slot): dummy fetch of tile $FF (MMC3 counts these A12 rises), transparent
                    _sprAddr = tall ? 0x1FE0 : ((Ctrl & 8) << 9) + 0xFF0;
                    Fetch((ushort)_sprAddr);
                    _sprLo[slot] = 0;
                }
                _sprAttr[slot] = (byte)attr;
                _sprX[slot] = _fetchX;
                // both sprite planes are fetched here (as other cycle-accurate emulators do), leaving the high-plane address on the bus
                // for a $2007 write during the next two dots (Commando's late palette upload)
                _busAddr = (ushort)(_sprAddr + 8);
                break;
            }
            case 6:
            {
                byte hi = Fetch((ushort)(_sprAddr + 8));
                if (_fetchInRange)
                {
                    _nes.CdlHook?.MarkChr((ushort)(_sprAddr + 8), Cdl.ChrRendered);
                    _sprHi[slot] = (_sprAttr[slot] & 0x40) != 0 ? ReverseBits[hi] : hi;
                }
                else _sprHi[slot] = 0;
                if (HdCapture != null && _fetchInRange) HdSpriteFetched(slot, _sprAddr, _sprAttr[slot], _fetchX, pre ? 0 : Scanline + 1);
                if ((_sprLo[slot] | _sprHi[slot]) != 0) _sprLive |= (byte)(1 << slot); else _sprLive &= (byte)~(1 << slot);
                break;
            }
        }
    }

    /// <summary>
    /// Dots 337-340 with rendering on. Dot 337 switches the sprite X counters to counting (AccuracyCoin calls it dot 339; this
    /// is where its "Stale Sprite Shift Regs" / "Stale BG Shift Registers" $2001 toggles land in our $2001 pipeline). On odd
    /// frames this step is missed on the pre-render line (the skipped dot), so line 0's sprites start in drawing mode: each
    /// outputs its first pixel at x = 0 and then counts from X one dot late (<see cref="_sprSkipStart"/>; "Sprites On
    /// Scanline 0", composite 2C02).
    /// Dot 339 resets the OAM2 address and its overflow flag.
    /// </summary>
    void SpriteIdleDot(int dot)
    {
        if (dot == 339) _secAddr = 0;
        if (dot == 337 && !(Scanline == _preLine && _odd && _skipOdd)) _sprCounting = 0xFF;
    }

    // =====================================================================================
    //  Registers
    // =====================================================================================
    void SetLatch(byte value, int bitMask)
    {
        _latch = (byte)((_latch & ~bitMask) | (value & bitMask));
        for (int b = 0; b < 8; b++) if ((bitMask & (1 << b)) != 0) _latchRefresh[b] = FrameCount;
    }

    byte DecayedLatch()
    {
        for (int b = 0; b < 8; b++)
            if ((_latch & (1 << b)) != 0 && FrameCount - _latchRefresh[b] > 36) _latch &= (byte)~(1 << b);
        return _latch;
    }

    bool RenderingActive => _rend1 && (Scanline < 240 || Scanline == _preLine);

    /// <summary>True while rendering fetches background tiles (not the sprite fetches of dots 257-320): for boards that bank the
    /// background apart from sprites (the VRC5's QTRAM).</summary>
    public bool BackgroundFetchPhase => RenderingActive && (Dot < 257 || Dot > 320);
    /// <summary>The sprite logic owns OAM ($2004 reads the OAM buffer, writes only bump OAMADDR): rendering, or the 2C07's vblank OAM refresh.</summary>
    bool OamBusy => _rend1 && (Scanline < 240 || Scanline == _preLine || _oamRefresh && Scanline >= _refreshLine);

    /// <summary>
    /// 2C07 OAM refresh (NESdev wiki "PPU OAM": the 2C07 "forcibly refreshes OAM during scanlines 265 through 310", 24 lines after
    /// NMI, "incrementing the OAM address once every 2 pixels (except at pixel 0)", only while rendering is enabled). Each refresh
    /// step reads the byte at OAMADDR into the OAM buffer and the next one increments OAMADDR. The sprite logic owns OAM meanwhile,
    /// so $2004 behaves as during rendering (writes ignored with the +4 OAMADDR glitch, reads return the buffer): OAM DMA has to
    /// happen early in the PAL vblank.
    /// </summary>
    void OamRefreshDot(int sl, int dot)
    {
        if (sl >= _preLine) return;
        if ((dot & 1) != 0) _oamCopyBuffer = Oam[OamAddr];
        else OamAddr++;
    }

    public byte ReadRegister(ushort addr)
    {
        if (_swap2005 && (addr & 6) == 0) addr ^= 1;
        switch (addr & 7)
        {
            case 2:
            {
                byte r = (byte)((Status & 0xE0) | (DecayedLatch() & 0x1F));
                // The vblank bit is latched when M2 rises, but the sprite 0 / overflow bits only when M2 falls
                // ~1.9 dots later, so a read on dot 0 of the pre-render line already sees them cleared by dot 1
                // (AccuracyCoin "$2002 flag timing").
                if (Dot == 0 && Scanline == _preLine) r &= 0x9F;
                SetLatch(r, 0xE0);
                if (_statusIdMask != 0) r = (byte)((r & ~_statusIdMask) | _statusId); // 2C05 identifier
                Status &= 0x7F;
                W = false;
                if (Scanline == _vblLine && Dot == 0) _preventVbl = true;
                return r;
            }
            case 4:
            {
                if (!_oamReadable) return DecayedLatch(); // 2C02E and earlier, RGB PPUs: write-only register (PPU open bus)
                byte r;
                if (OamBusy)
                {
                    // OAM buffer: updated by the clear / evaluation / fetch dots; from 321 to dot 0 of the next line it reads
                    // secondary OAM at the OAM2 address (normally 0 after the fetches overflow it)
                    if ((Dot > 320 || Dot == 0) && RenderingActive) _oamCopyBuffer = _sec[_secAddr & 0x1F];
                    r = _oamCopyBuffer;
                }
                else
                {
                    r = Oam[OamAddr];
                    if ((OamAddr & 3) == 2) r &= 0xE3;
                }
                SetLatch(r, 0xFF);
                return r;
            }
            case 7:
            {
                if (_ignoreVramRead != 0) return DecayedLatch(); // back-to-back $2007 read is ignored
                _ignoreVramRead = 6;
                int a = V & 0x3FFF;
                byte r;
                int refresh;
                if (a >= 0x3F00 && _paletteReadable)
                {
                    // palette data comes straight back; the PPU bus read underneath ($2Fxx) still refills the buffer
                    r = (byte)((PaletteRam[PaletteIndex((ushort)a)] & _greyMask) | (DecayedLatch() & 0xC0));
                    refresh = 0x3F;
                }
                else
                {
                    r = _readBuffer;
                    refresh = 0xFF;
                }
                // the buffer is refilled by the PPU DATA state machine a few dots later, V incremented after that
                _rdDelay = RdDelay;
                SetLatch(r, refresh);
                return r;
            }
            default:
                return DecayedLatch();
        }
    }

    /// <summary>
    /// PPU DATA write state machine: a $2007 write is only performed on the PPU bus after the CPU write cycle has ended
    /// (2C02 die analysis in AccuracyCoin.asm, "$2007 write" timeline from Visual 2C02: ALE at t2, /WR at t3.1-t4.0 after the
    /// PPU cycle in which M2 falls; lidnariq's Visual 2C02 breakdown, forums.nesdev.org/viewtopic.php?t=13640: 1.875 px /WR2007,
    /// 1.125 px idle, 1 px ALE, 0.5 px idle, then /WR). That is half a dot before the read pulse of a $2007 read, whose timing
    /// (<see cref="RdDelay"/>) AccuracyCoin pins down, so the write lands at the same dot as the read: <see cref="WrDelay"/>
    /// dots after the register access here, and V is incremented at the end of that dot. With rendering off and V in palette
    /// space this is visible: the new colour (and the next address' colour) appear 5 pixels later than an immediate write
    /// would show them (MesenCE 2.2 models the same delayed write).
    /// </summary>
    int _wrDelay;
    byte _wrValue;
    const int WrDelay = RdDelay;

    void DataWriteFires()
    {
        _wrDelay = 0;
        if (RenderingActive)
        {
            // During rendering the write lands on whatever address the fetch logic has on the bus (never palette RAM),
            // and the multiplexed AD0-7 lines still carry that address' low byte, which is what gets written
            // (Mesen 2 / Visual NES model; Commando uploads its palette late, at scanline 40 of a rendered frame).
            _nes.Mapper.PpuWrite((ushort)(_busAddr & 0x3FFF), (byte)_busAddr);
            VramHook?.Invoke((ushort)(_busAddr & 0x3FFF), (byte)_busAddr, true);
        }
        else
        {
            int a = V & 0x3FFF;
            if (a >= 0x3F00) PaletteRam[PaletteIndex((ushort)a)] = (byte)(_wrValue & 0x3F);
            else _nes.Mapper.PpuWrite((ushort)a, _wrValue);
            VramHook?.Invoke((ushort)a, _wrValue, true);
        }
        _incPending = true;
    }

    void IncrementV()
    {
        if (RenderingActive) { IncX(); IncY(); }
        else
        {
            V = (ushort)((V + ((Ctrl & 4) != 0 ? 32 : 1)) & 0x7FFF);
            _nes.Mapper.PpuAddressChanged((ushort)(V & 0x3FFF));
        }
    }

    /// <summary>Sets PPUMASK directly (scripts' setPpuState): no OAM-corruption side effect, colour emphasis / greyscale follow.</summary>
    public void SetMaskRaw(byte value)
    {
        Mask = value;
        _greyMask = (value & 1) != 0 ? 0x30 : 0x3F;
        _emph = _emphSwap ? (((value & 0x80) | ((value & 0x20) << 1) | ((value & 0x40) >> 1)) << 1) : (value & 0xE0) << 1;
    }

    public void WriteRegister(ushort addr, byte value)
    {
        if (_swap2005 && (addr & 6) == 0) addr ^= 1;
        SetLatch(value, 0xFF);
        switch (addr & 7)
        {
            case 0:
                if (_warmup > 0) return;
                Ctrl = value;
                T = (ushort)((T & 0xF3FF) | ((value & 3) << 10));
                break;
            case 1:
                if (_warmup > 0) return;
                if ((Mask & 0x18) != 0 && (value & 0x18) == 0 && (Scanline < 240 || Scanline == _preLine) && EmulateOamCorruption) SeedOamCorruption();
                Mask = value;
                int grey = (value & 1) != 0 ? 0x30 : 0x3F;
                int emph = _emphSwap ? (((value & 0x80) | ((value & 0x20) << 1) | ((value & 0x40) >> 1)) << 1) : (value & 0xE0) << 1;
                if (grey != _greyMask || emph != _emph)
                {
                    _greyMask = grey; _emph = emph;
                    RecolorLastPixels();
                }
                break;
            case 3:
                OamAddr = value;
                break;
            case 4:
                // during rendering the write is ignored and OAMADDR is bumped to the next sprite: +4, low 2 bits cleared
                // (2C02G; AccuracyCoin "Address $2004 behavior" A)
                if (OamBusy) OamAddr = (byte)((OamAddr + 4) & 0xFC);
                else
                {
                    if ((OamAddr & 3) == 2) value &= 0xE3;
                    Oam[OamAddr++] = value;
                }
                break;
            case 5:
                if (_warmup > 0) return;
                if (!W)
                {
                    T = (ushort)((T & ~0x1F) | (value >> 3));
                    FineX = (byte)(value & 7);
                }
                else
                {
                    T = (ushort)((T & ~0x73E0) | ((value & 7) << 12) | ((value >> 3) << 5));
                }
                W = !W;
                break;
            case 6:
                if (_warmup > 0) return;
                if (!W) T = (ushort)((T & 0x00FF) | ((value & 0x3F) << 8));
                else
                {
                    T = (ushort)((T & 0xFF00) | value);
                    _vPending = T;
                    _vDelay = 3;
                }
                W = !W;
                break;
            case 7:
                // the write reaches the PPU bus a few dots later (see WrDelay); an RMW's second write while the first is still
                // pending: land the first one now (the hardware outcome of back-to-back $2007 writes is unverified)
                if (_wrDelay != 0) DataWriteFires();
                _wrValue = value;
                _wrDelay = WrDelay;
                break;
        }
    }

    /// <summary>
    /// Grayscale and emphasis act on the PPU's video output, which trails the pixel pipeline modelled here (pixel x at dot x+1)
    /// by two dots: a $2001 write after dot c already changes the pixels drawn at dots c-1 and c (x = c-2, c-1).
    /// Other cycle-accurate emulators use the same two-dot lag.
    /// </summary>
    void RecolorLastPixels()
    {
        int sl = Scanline, c = Dot;
        if (sl >= 240 || c < 1 || c > 257) return;
        int from = Math.Max(c - 2, 0), to = Math.Min(c - 1, Width - 1);
        for (int x = from; x <= to; x++)
        {
            int ci = _emph | (_lineRaw[x] & _greyMask);
            FrameBuffer[sl * Width + x] = _colors[ci];
            if (CaptureIndices) IndexBuffer[sl * Width + x] = (ushort)ci;
        }
    }

    /// <summary>Side-effect-free register read for debuggers.</summary>
    public byte PeekRegister(ushort addr)
    {
        switch (addr & 7)
        {
            case 2: return (byte)((Status & 0xE0) | (_latch & 0x1F));
            case 4: return Oam[OamAddr];
            case 7: return _readBuffer;
            default: return _latch;
        }
    }

    /// <summary>Side-effect-free read of PPU address space $0000-$3FFF (viewers).</summary>
    public byte PeekVram(ushort addr)
    {
        addr &= 0x3FFF;
        if (addr >= 0x3F00) return PaletteRam[PaletteIndex(addr)];
        return _nes.Mapper.PpuPeek(addr);
    }

    public static int PaletteIndex(ushort addr)
    {
        int i = addr & 0x1F;
        if ((i & 0x13) == 0x10) i &= 0x0F;
        return i;
    }

    /// <summary>64-entry NTSC system palette, ARGB32.</summary>
    public static readonly uint[] SystemPalette = new uint[64];
}
