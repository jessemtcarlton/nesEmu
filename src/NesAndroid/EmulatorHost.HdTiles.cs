using Android.Graphics;
using Android.Runtime;
using Java.Nio;
using NesCore;
using NesCore.Display;
using NesCore.HdPacks;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>
/// HD packs on the tile-based systems other than the NES (NesCore/HdPacks/HdTileSession.cs), as the desktop host has them
/// (BeamRacer.Host/EmulatorHost.HdTiles.cs): the running Super NES or Game Boy game's pack, found as the NES's, composed after
/// each converted frame into the HD picture buffer; and Record HD pack, written into the first HdPacks folder.
/// </summary>
public sealed unsafe partial class EmulatorHost
{
    HdTileSession? _hdTiles;

    /// <summary>The running core takes HD packs through a tile capture (Super NES, Game Boy / Color, GBA, Master System, Game
    /// Gear, Mega Drive, PC Engine).</summary>
    public bool TileHdSupported => !NesActive && _core is IHdTileCore;

    /// <summary>The running game's pack or recording on a tile-based system (null = none).</summary>
    public HdTileSession? HdTiles => _hdTiles;

    /// <summary>Record HD pack is on.</summary>
    public bool RecordingHdPack => _hdTiles?.Recorder != null;

    /// <summary>Finds and attaches the running tile-based game's pack (outside EmuLock), keeping a recording going.</summary>
    void ReloadTileHd()
    {
        bool supported = TileHdSupported;
        HdPackStatus = null;
        var pack = supported && UseHdPacks && RomName != null ? FindHdPack(RomName) : null;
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
                    HdPackStatus = $"HD pack: {pack.Scale}x, {pack.Tiles.Count} tiles";
                }
                catch (InvalidDataException ex) { pack.Dispose(); HdPackStatus = "HD pack not loaded: " + ex.Message; }
            }
            if (recorder != null)
            {
                _hdTiles ??= new HdTileSession(core, null);
                _hdTiles.ResumeRecording(recorder);
            }
            if (!UseHdPacks) HdPackStatus = "HD packs off";
            else if (_hdTiles?.Pack == null) HdPackStatus ??= "No HD pack for " + RomName;
            _redraw = true;
        }
    }

    /// <summary>Ends the tile session (EmuLock).</summary>
    void DetachTileHdLocked()
    {
        _hdTiles?.Dispose();
        _hdTiles = null;
    }

    /// <summary>Starts Record HD pack at <paramref name="scale"/>; the message for the user.</summary>
    public string StartHdRecording(int scale)
    {
        if (!TileHdSupported || RomName == null) return "Record HD pack works on Super NES, Game Boy, Game Boy Advance, Master System, Game Gear, Mega Drive and PC Engine games";
        lock (EmuLock)
        {
            _hdTiles ??= new HdTileSession((IHdTileCore)_core, null);
            _hdTiles.StartRecording(Math.Clamp(scale, 1, HdTileRenderer.MaxScale));
        }
        return $"Recording HD pack tiles at {scale}x: play the game, then stop the recording";
    }

    /// <summary>Stops Record HD pack and writes the pack into HdPacks/&lt;game&gt; of the first pack folder; the message.</summary>
    public string StopHdRecording()
    {
        HdPackRecorder? rec;
        lock (EmuLock)
        {
            rec = _hdTiles?.StopRecording();
            if (_hdTiles is { Pack: null }) DetachTileHdLocked();
        }
        if (rec == null || RomName == null) return "No HD pack recording";
        var root = HdPackRoots.FirstOrDefault();
        if (root == null) return "No storage folder";
        string dir = HdPackRecorder.NewFolder(System.IO.Path.Combine(root, "HdPacks"), RomBase(RomName));
        try { return $"HD pack recorded: {rec.Save(dir)} tiles in {dir}"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "HD pack not saved: " + ex.Message; }
    }

    /// <summary>ConvertCoreFrame (under EmuLock): feeds the recording and composes the pack's picture into the HD picture buffer.
    /// False when there is no pack picture (the console's own picture is shown).</summary>
    bool ConvertTileHd(uint[] src, int w, int h)
    {
        var hd = _hdTiles;
        if (hd == null || !ReferenceEquals(hd.Core, _core)) return false;
        hd.AfterFrame(src, w);
        if (!hd.HasGraphics || !hd.Capture.Valid || w != hd.Capture.W || h != hd.Capture.H) return false; // nothing to compose (a Super NES hi-res frame)
        // a picture wider than 256 (the Mega Drive's 320, the PC Engine's 342 and 512) keeps its width, as the console's own wide picture
        // a double-resolution one (448 lines) its 480 rows, as FrontFrame.CopyWide lays it out
        int s = hd.Scale, stride = Math.Max(Ppu.Width, w) * s, hh = FrontFrame.HdRows(h) * s, n = stride * hh;
        if (_hdTmp.Length != n) _hdTmp = new uint[n];
        if (!hd.Render(src, w, h, _hdTmp, stride)) return false;
        if (w > Ppu.Width && h * s < hh) _hdTmp.AsSpan(h * s * stride).Fill(0xFF000000u); // below a 224 / 448-line picture
        if (_hdBuf == null || _hdW != stride || _hdH != hh)
        {
            _hdBuf = ByteBuffer.AllocateDirect(n * 4)!;
            _hdBuf.Order(ByteOrder.NativeOrder()!);
            _hdPix = (uint*)JNIEnv.GetDirectBufferAddress(_hdBuf.Handle);
            var old = _hdBmp;
            _hdBmp = Bitmap.CreateBitmap(stride, hh, Bitmap.Config.Argb8888!)!;
            old?.Recycle();
            _hdW = stride; _hdH = hh;
        }
        _hdScale = hh / Ppu.Height;
        uint* d = _hdPix;
        for (int i = 0; i < n; i++) d[i] = Swap(_hdTmp[i]);
        _hdNarrow = w < Ppu.Width || h < Ppu.Height ? (w * s, h * s) : (0, 0);
        _hdIsConsole = false;
        _hdValid = true;
        return true;
    }
}
