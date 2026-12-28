using System.Diagnostics;
using Android.Graphics;
using Android.Opengl;
using Java.Nio;
using NesCore.Display;
using NesCore.Pacing;

namespace NesAndroid;

/// <summary>
/// Slowdown indicator (as on the desktop): a red mark at the picture's top left for half a second whenever the emulation fell
/// behind real time. What counts, for frames paced at 100% speed or slower (not fast-forward, unlimited or rewind):
/// <list type="bullet">
/// <item>slowed - timer pacing: a frame started more than one frame late, so the next ran back to back to catch up; vsync-locked:
/// more vblanks passed between two frames than the pacing interval, so the display showed a frame twice (a steady one-vblank
/// phase lag, e.g. a Canvas present that waits for the vblank, repeats nothing and does not count).</item>
/// <item>dropped - timer pacing: more than 100 ms behind, the schedule was restarted; vsync-locked: more than two vblanks late,
/// the pacer resynchronised to the display. Either way that time is lost (the game ran slower than real time).</item>
/// <item>audio gaps - AudioTrack underruns during continuous playback (EmulatorHost.AudioLatency.cs).</item>
/// </list>
/// Also the rules for locked on-screen fast-forward / rewind buttons (InputState.ReleaseLocks).
/// </summary>
public sealed partial class EmulatorHost
{
    /// <summary>Counts and indicator state; <see cref="SlowdownMonitor.Enabled"/> is the settings toggle.</summary>
    public readonly SlowdownMonitor Slowdown = new();
    bool _slowArmed;
    long _prevFrameVsync; // vblank counter after the previous vsync-locked frame
    volatile bool _alertShown; // the last presented picture carries the mark
    Paint? _alertPaint;
    ByteBuffer? _alertTex;
    const int AlertTexMax = 64; // a mark's side in texels: 3 game pixels at up to 21x

    bool AlertLit => Slowdown.AlertActive(Stopwatch.GetTimestamp());

    /// <summary>
    /// Whether this frame's pacing is watched: paced at 100% or slower and not rewinding, this frame and the one before (the
    /// first frame after a pause, fast-forward or a speed change starts a new schedule, so its lateness means nothing).
    /// </summary>
    bool WatchSlowdown(bool ff, int speed)
    {
        bool paced = !ff && speed is > 0 and <= 100 && !IsRewinding;
        bool watch = paced && _slowArmed;
        _slowArmed = paced;
        if (!watch) Slowdown.OnTime();
        return watch;
    }

    /// <summary>Vsync-locked, after each frame's wait: <paramref name="count"/> = vblank counter now, <paramref name="lateVblanks"/> =
    /// vblanks past the one this frame was due for (more than two: the pacer resynchronised).</summary>
    void TrackVsyncLateness(long count, long lateVblanks, bool watch, int held = 0)
    {
        long gap = count - _prevFrameVsync;
        _prevFrameVsync = count;
        if (!watch) return;
        long now = Stopwatch.GetTimestamp();
        if (lateVblanks > 2) Slowdown.Dropped(lateVblanks * 1000.0 / Math.Max(30.0, DisplayRefreshHz), now);
        else if (gap > _pacer.Interval + held) Slowdown.Late(now); // held: a netplay time-sync hold, not a slowdown
        else Slowdown.OnTime();
    }

    /// <summary>Top of each frame: locked fast-forward / rewind buttons let go when that is not available (netplay: neither;
    /// rewind: hardcore, switched off, movie, NSF or debugger), as holding them would do nothing.</summary>
    void ReleaseUnavailableLocks(bool netplay, bool hardcore)
    {
        if (netplay) _input.ReleaseLocks();
        else if (_input.RewindLock && (hardcore || !RewindEnabled || Movies.Active || MusicMode || NesDebugger != null || CpuDebug != null))
            _input.ReleaseRewindLock();
    }

    /// <summary>Canvas path: the mark over the drawn picture (<see cref="_dst"/> = the visible, cropped frame).</summary>
    void DrawAlertCanvas(Canvas c, DisplayOptions o)
    {
        _alertShown = false;
        if (!AlertLit || _dst.Width() <= 0) return;
        _alertShown = true;
        _alertPaint ??= new Paint { Color = new Color(unchecked((int)SlowdownMark.Argb)) };
        if (TvAlertRect(o) is { } a) { c.DrawRect(a.X, a.Y, a.X + a.W, a.Y + a.H, _alertPaint); return; } // over the TV glass
        // at the drawn picture's top left (the Canvas draws a turned picture turned, so screen and picture corners differ)
        float s = (float)Math.Ceiling(SlowdownMark.Size * _dst.Height() / (double)Math.Max(1, DisplayGeometry.ScreenRows(o)));
        c.DrawRect(_dst.Left, _dst.Top, _dst.Left + s, _dst.Top + s, _alertPaint);
    }

    /// <summary>With a TV frame the mark goes on the glass, inset from the picture's corner (the bezel's rounding covers the corner itself).</summary>
    IntRect? TvAlertRect(DisplayOptions o)
    {
        if (o.ActiveTvFrame == TvFrameStyle.None || !_tv.Layout.Valid) return null;
        var a = _tv.Layout.AlertRect(SlowdownMark.Size, DisplayGeometry.ScreenRows(o));
        return a.W > 0 && a.H > 0 ? a : null;
    }

    /// <summary>GL: the mark as a scissored clear after the TV frame was drawn (no texture, no shader).</summary>
    void GlAlertOverTvFrame(DisplayOptions o, int sh)
    {
        if (!AlertLit || TvAlertRect(o) is not { } a) return;
        _alertShown = true;
        const uint v = SlowdownMark.Argb;
        GLES20.GlEnable(GLES20.GlScissorTest);
        GLES20.GlScissor(a.X, sh - a.Y - a.H, a.W, a.H);
        GLES20.GlClearColor(((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f, 1f);
        GLES20.GlClear(GLES20.GlColorBufferBit);
        GLES20.GlDisable(GLES20.GlScissorTest);
    }

    /// <summary>
    /// GL path: paints the mark into the texture just uploaded (still bound) - a picture of <paramref name="w"/> x <paramref name="h"/>
    /// whose texel (0, 0) is game pixel (<paramref name="originX"/>, <paramref name="originY"/>) at <paramref name="scale"/>
    /// texels per game pixel horizontally (<paramref name="scaleY"/> vertically) - so it follows filters and CRT curvature.
    /// </summary>
    void GlMarkAlert(DisplayOptions o, int w, int h, int originX, int originY, double scale, double scaleY)
    {
        _alertShown = false;
        if (!AlertLit) return;
        if (o.ActiveTvFrame != TvFrameStyle.None) return; // drawn over the frame instead (GlAlertOverTvFrame): the corner is under the bezel
        var r = SlowdownMark.Rect(w, h, o, originX, originY, scale, scaleY);
        if (r.W <= 0 || r.H <= 0) return;
        _alertShown = true;
        int rw = Math.Min(r.W, AlertTexMax), rh = Math.Min(r.H, AlertTexMax);
        if (_alertTex == null)
        {
            _alertTex = ByteBuffer.AllocateDirect(AlertTexMax * AlertTexMax * 4)!;
            _alertTex.Order(ByteOrder.LittleEndian!);
            // GL_RGBA bytes R, G, B, A: 0xAARRGGBB -> 0xAABBGGRR as a little-endian int
            const uint v = SlowdownMark.Argb;
            int rgba = unchecked((int)(0xFF000000u | ((v & 0xFFu) << 16) | (v & 0xFF00u) | ((v >> 16) & 0xFFu)));
            for (int i = 0; i < AlertTexMax * AlertTexMax; i++) _alertTex.PutInt(rgba);
        }
        _alertTex.Rewind();
        GLES20.GlTexSubImage2D(GLES20.GlTexture2d, 0, r.X, r.Y, rw, rh, GLES20.GlRgba, GLES20.GlUnsignedByte, _alertTex);
    }
}
