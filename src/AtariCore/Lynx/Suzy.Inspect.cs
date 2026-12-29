using NesCore;

namespace AtariCore;

// What the sprite viewer needs of Suzy (Lynx.Inspect.cs). Suzy paints sprites into RAM and keeps no list of them, so once a viewer
// has asked, each sprite control block drawn is noted with the registers it was drawn with; a frame's list is kept when the
// frame ends. A copy of the chip draws one noted sprite again for the viewer, its pixels sent to the viewer instead of RAM.
// Until a viewer asks nothing is noted (one null check a sprite, one a pixel).
public sealed partial class Suzy
{
    /// <summary>A sprite as Suzy drew it: its control block and the registers then.</summary>
    internal sealed record SpriteEntry(int Scb, byte Ctl0, byte Ctl1, byte Coll, int Data, int HPos, int VPos, int HSiz, int VSiz,
        int Stretch, int Tilt, byte[] Pens, int HOff, int VOff, int VidBas, byte Sys);

    [NonState] List<SpriteEntry>? _scbLog;
    [NonState] List<SpriteEntry> _scbShown = [];
    [NonState] Action<int, int, int>? _plotHook;

    /// <summary>The sprites of the last finished frame (empty until <see cref="LogSprites"/> and a frame).</summary>
    internal IReadOnlyList<SpriteEntry> LastFrameSprites => _scbShown;

    /// <summary>Starts noting the sprites drawn (from the next one).</summary>
    internal void LogSprites() => _scbLog ??= [];

    void LogSprite() => _scbLog!.Add(new SpriteEntry(ScbAdr, SprCtl0, SprCtl1, SprColl, SprDLine, HPosStrt, VPosStrt, SprHSiz, SprVSiz,
        Stretch, Tilt, (byte[])PenIndex.Clone(), HOff, VOff, VidBas, SprSys));

    /// <summary>The frame is over: its sprites become the list the viewer shows.</summary>
    internal void EndLogFrame()
    {
        if (_scbLog == null) return;
        _scbShown = _scbLog;
        _scbLog = new List<SpriteEntry>(_scbShown.Count);
    }

    /// <summary>Draws <paramref name="e"/> again on this copy of the chip, each pixel to <paramref name="plot"/> (x, y, pen) and not
    /// to RAM; no collision is written.</summary>
    internal void Redraw(SpriteEntry e, Action<int, int, int> plot)
    {
        SprCtl0 = e.Ctl0; SprCtl1 = e.Ctl1; SprColl = (byte)(e.Coll | 0x20); ScbAdr = e.Scb;
        SprDLine = e.Data; HPosStrt = e.HPos; VPosStrt = e.VPos; SprHSiz = e.HSiz; SprVSiz = e.VSiz; Stretch = e.Stretch; Tilt = e.Tilt;
        e.Pens.CopyTo(PenIndex, 0);
        HOff = e.HOff; VOff = e.VOff; VidBas = e.VidBas; SprSys = (byte)(e.Sys | 0x20);
        _plotHook = plot;
        try { DrawSprite(); }
        finally { _plotHook = null; }
    }
}
