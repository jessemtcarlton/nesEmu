using NesCore.HdPacks;
using NesCore.Systems;

namespace NesEmu;

// HD packs on the tile-based systems other than the NES (NesCore/HdPacks/HdTileSession.cs): the pack found for the running
// game, the composed picture handed to the display under FrontLock, and Record HD pack.
public sealed partial class EmulatorHost
{
    HdTileSession? _hdTiles;
    uint[] _tileHdBack = [];
    int _tileHdScale, _tileHdW, _tileHdH;
    /// <summary>A composed picture waits in <see cref="_tileHdBack"/> (emulation thread; published under FrontLock).</summary>
    bool _tileHdReady;

    /// <summary>The running core takes HD packs through a tile capture (Super NES, Game Boy / Color, GBA, Master System, Game
    /// Gear, Mega Drive, PC Engine).</summary>
    public bool TileHdSupported => !NesActive && _core is IHdTileCore;

    /// <summary>The running game's pack or recording on a tile-based system (null = none).</summary>
    public HdTileSession? HdTiles => _hdTiles;

    /// <summary>Record HD pack is on (any system that has it).</summary>
    public bool RecordingHdPack => _hdTiles?.Recorder != null || _nesRecorder != null;

    /// <summary>Record HD pack works for the running game (a NES game, or a tile-based system's).</summary>
    public bool HdRecordSupported => (NesActive && Nes.Cart != null) || TileHdSupported;

    /// <summary>Distinct tiles of the recording in progress (null: none).</summary>
    public int? HdRecordCount => _nesRecorder?.Count ?? _hdTiles?.Recorder?.Count;

    // the NES: the PPU's own capture (HdFrameInfo, NesCore/Ppu.Hd.cs) feeds the recorder; a pack's session shares its capture
    HdPackRecorder? _nesRecorder;
    NesCore.HdPacks.HdFrameInfo? _nesRecordCapture;

    /// <summary>Emulation thread, after a NES frame: feeds the recording (the capture is put back if a pack's session took it away).</summary>
    void FeedNesRecording()
    {
        if (_nesRecorder == null) return;
        lock (EmuLock)
        {
            if (_nesRecorder == null || !NesActive) return;
            var cap = Nes.Ppu.HdCapture;
            if (cap == null) Nes.Ppu.HdCapture = _nesRecordCapture ??= new NesCore.HdPacks.HdFrameInfo();
            else _nesRecorder.FeedNes(cap, Nes.Ppu.FrameBuffer);
        }
    }

    /// <summary>Ends the NES recording (EmuLock): its own capture is taken off the PPU.</summary>
    HdPackRecorder? StopNesRecordingLocked()
    {
        var r = _nesRecorder;
        _nesRecorder = null;
        if (_nesRecordCapture != null && Nes.Ppu.HdCapture == _nesRecordCapture) Nes.Ppu.HdCapture = null;
        _nesRecordCapture = null;
        return r;
    }

    /// <summary>Finds and attaches the pack of the running tile-based game (or drops the session), keeping a recording going.
    /// Call outside EmuLock (the pack is read from disk).</summary>
    void ReloadTileHd()
    {
        HdPack? pack = null;
        HdPackStatus = null;
        bool supported = TileHdSupported;
        if (supported && UseHdPacks && RomPath != null) pack = FindHdPack(RomPath, RomName);
        lock (EmuLock)
        {
            var recorder = _hdTiles?.StopRecording();
            DetachTileHdLocked();
            if (!supported) return;
            var core = (IHdTileCore)_core;
            if (pack != null)
            {
                try
                {
                    _hdTiles = new HdTileSession(core, pack);
                    HdPackStatus = $"HD pack: {Path.GetFileName(pack.Location.TrimEnd('\\', '/'))} ({pack.Scale}x, {pack.Tiles.Count} tiles"
                                   + $"{(pack.Warnings.Count > 0 ? $", {pack.Warnings.Count} warnings" : "")})";
                }
                catch (InvalidDataException ex) { pack.Dispose(); HdPackStatus = "HD pack not loaded (" + ex.Message + ")"; }
            }
            if (recorder != null)
            {
                _hdTiles ??= new HdTileSession(core, null);
                _hdTiles.ResumeRecording(recorder);
            }
            if (!UseHdPacks) HdPackStatus = "HD packs off";
            else if (_hdTiles?.Pack == null) HdPackStatus ??= "No HD pack for " + RomName;
        }
    }

    /// <summary>Ends the tile session (EmuLock): the core stops capturing. A recording in progress is dropped.</summary>
    void DetachTileHdLocked()
    {
        StopNesRecordingLocked();
        _hdTiles?.Dispose();
        _hdTiles = null;
        _tileHdReady = false;
    }

    /// <summary>Starts Record HD pack for the running game at <paramref name="scale"/>; the status line.</summary>
    public string StartHdRecording(int scale)
    {
        if (!HdRecordSupported || RomPath == null) return "Record HD pack works on NES, Super NES, Game Boy, Game Boy Advance, Master System, Game Gear, Mega Drive and PC Engine games";
        lock (EmuLock)
        {
            if (NesActive)
            {
                _nesRecorder = new HdPackRecorder("nes", scale);
                if (Nes.Ppu.HdCapture == null) Nes.Ppu.HdCapture = _nesRecordCapture = new NesCore.HdPacks.HdFrameInfo();
                return $"Recording HD pack tiles at {scale}x: play the game, then stop the recording";
            }
            _hdTiles ??= new HdTileSession((IHdTileCore)_core, null);
            _hdTiles.StartRecording(scale);
        }
        return $"Recording HD pack tiles at {scale}x: play the game, then stop the recording";
    }

    /// <summary>Stops Record HD pack and writes the pack into <paramref name="root"/>/&lt;game&gt; (a new folder if a pack is
    /// there); the status line.</summary>
    public string StopHdRecording(string root)
    {
        HdPackRecorder? rec;
        lock (EmuLock)
        {
            rec = StopNesRecordingLocked() ?? _hdTiles?.StopRecording();
            if (_hdTiles is { Pack: null }) DetachTileHdLocked();
        }
        if (rec == null) return "No HD pack recording";
        string dir = HdPackRecorder.NewFolder(root, RomName);
        try
        {
            int n = rec.Save(dir);
            return $"HD pack recorded: {n} tiles in {dir}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "HD pack not saved (" + ex.Message + ")";
        }
    }

    /// <summary>Emulation thread, after a completed frame of a tile-based core: feeds the recording and composes the HD picture.</summary>
    bool ComposeTileHd()
    {
        var hd = _hdTiles;
        if (hd == null) return false;
        var c = _core;
        lock (EmuLock)
        {
            if (!ReferenceEquals(c, hd.Core)) return false;
            int w = c.FrameWidth, h = c.FrameHeight;
            hd.AfterFrame(c.FrameBuffer, w);
            if (!hd.HasGraphics) return false;
            // a picture wider than 256 (the Mega Drive's 320, the PC Engine's 342 and 512) keeps its width: the renderers spread
            // the HD picture's width over the front's 256 columns, as they do the console's own wide picture; a double-resolution
            // one (448 lines) its 480 rows, as FrontFrame.CopyWide lays it out
            int s = hd.Scale, stride = Math.Max(NesCore.Ppu.Width, w) * s, rows = NesCore.Display.FrontFrame.HdRows(h) * s;
            int n = stride * rows;
            if (_tileHdBack.Length != n) _tileHdBack = new uint[n];
            if (!hd.Render(c.FrameBuffer, w, h, _tileHdBack, stride)) return false;
            if (w > NesCore.Ppu.Width && h * s < rows) _tileHdBack.AsSpan(h * s * stride).Fill(0xFF000000u); // below a 224 / 448-line picture
            _tileHdScale = s; _tileHdW = w; _tileHdH = h;
        }
        _tileHdReady = true;
        return true;
    }

    /// <summary>Under FrontLock, from <see cref="CopyShownFrame"/>: shows the composed picture of a tile-based core. False when
    /// there is none (the caller shows the console's own picture).</summary>
    bool PublishTileHd()
    {
        if (!_tileHdReady) return false; // a frame shown again outside the frame loop (rewind, a state load): the console's own
        _tileHdReady = false;
        (HdFront, _tileHdBack) = (_tileHdBack, HdFront);
        int s = _tileHdScale;
        HdW = Math.Max(NesCore.Ppu.Width, _tileHdW) * s; HdH = NesCore.Display.FrontFrame.HdRows(_tileHdH) * s; HdScale = HdH / NesCore.Ppu.Height;
        HdValid = true; HdIsConsolePicture = false;
        HdShownNarrow = _tileHdW < NesCore.Ppu.Width || _tileHdH < NesCore.Ppu.Height ? (_tileHdW * s, _tileHdH * s) : (0, 0);
        return true;
    }
}
