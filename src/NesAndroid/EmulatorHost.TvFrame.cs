using Android.Graphics;
using Android.Opengl;
using Android.Runtime;
using Java.Nio;
using NesCore.Display;

namespace NesAndroid;

/// <summary>
/// Retro TV frame around the CRT picture (NesCore TvFrame): the frame image is generated once per style / surface size and
/// copied into a direct buffer, then drawn over the picture as a GL texture (uploaded only when it changes) or, on the Canvas
/// path, as a bitmap. Emulation thread only (both paths draw from Present).
/// </summary>
public sealed unsafe partial class EmulatorHost
{
    readonly TvFrameCache _tv = new();
    ByteBuffer? _tvBuf;
    uint* _tvPix;
    int _tvBufVersion, _tvGlVersion, _texTv, _tvTexW, _tvTexH;
    Bitmap? _tvBmp;
    int _tvBmpVersion;
    Paint? _tvPaint;

    /// <summary>Updates the frame for this surface; false when none is shown. Converts a new image to Android's RGBA byte order.</summary>
    bool TvFrameReady(DisplayOptions o, int sw, int sh)
    {
        if (!_tv.Update(o, sw, sh)) return false;
        if (_tvBufVersion == _tv.Version) return true;
        int n = sw * sh;
        if (_tvBuf == null || _tvBuf.Capacity() != n * 4)
        {
            _tvBuf = ByteBuffer.AllocateDirect(n * 4)!;
            _tvBuf.Order(ByteOrder.NativeOrder()!);
            _tvPix = (uint*)JNIEnv.GetDirectBufferAddress(_tvBuf.Handle);
        }
        // premultiplied 0xAARRGGBB -> R,G,B,A bytes (0xAABBGGRR little-endian), which both GL and ARGB_8888 bitmaps store premultiplied
        uint* d = _tvPix;
        fixed (uint* s = _tv.Pixels)
            for (int i = 0; i < n; i++) { uint v = s[i]; d[i] = (v & 0xFF00FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu); }
        _tvBufVersion = _tv.Version;
        return true;
    }

    /// <summary>GL path: blends the frame texture over the whole surface.</summary>
    void GlDrawTvFrame(DisplayOptions o, int sw, int sh)
    {
        if (!TvFrameReady(o, sw, sh)) return;
        if (_texTv == 0)
        {
            var ids = new int[1];
            GLES20.GlGenTextures(1, ids, 0);
            _texTv = ids[0];
            GLES20.GlBindTexture(GLES20.GlTexture2d, _texTv);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMinFilter, GLES20.GlNearest);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMagFilter, GLES20.GlNearest);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapS, GLES20.GlClampToEdge);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapT, GLES20.GlClampToEdge);
            _tvTexW = _tvTexH = 0;
        }
        if (_tvGlVersion != _tv.Version || _tvTexW != sw || _tvTexH != sh)
        {
            GlUpload(_texTv, ref _tvTexW, ref _tvTexH, sw, sh, _tvBuf!);
            _tvGlVersion = _tv.Version;
        }
        // only the parts that aren't fully transparent (most of the picture inside the opening is left alone), the opaque
        // TV body without blending: a full-screen blended pass was a large part of a phone GPU's frame
        var u = _glParams;
        GLES20.GlBlendFunc(GLES20.GlOne, GLES20.GlOneMinusSrcAlpha);
        foreach (var r in _tv.Regions)
        {
            Array.Clear(u);
            u[2] = sw; u[3] = sh;
            u[4] = sw; u[5] = sh; u[6] = 1f / sw; u[7] = 1f / sh;
            u[8] = r.Rect.W; u[9] = r.Rect.H; u[10] = 1f / r.Rect.W; u[11] = 1f / r.Rect.H;
            u[14] = r.Rect.X; u[15] = r.Rect.Y; // where this part starts in the frame image
            if (r.Opaque) GLES20.GlDisable(GLES20.GlBlend); else GLES20.GlEnable(GLES20.GlBlend);
            GlDraw(NesCore.Display.ShaderSources.Overlay, _texTv, r.Rect.X, r.Rect.Y, r.Rect.W, r.Rect.H, sh);
        }
        GLES20.GlDisable(GLES20.GlBlend);
    }

    /// <summary>Canvas path: draws the frame bitmap (refreshed from the buffer only when the image changed).</summary>
    void DrawTvFrame(Canvas c, int sw, int sh, DisplayOptions o)
    {
        if (!TvFrameReady(o, sw, sh)) return;
        if (_tvBmp == null || _tvBmp.Width != sw || _tvBmp.Height != sh)
        {
            var old = _tvBmp;
            _tvBmp = Bitmap.CreateBitmap(sw, sh, Bitmap.Config.Argb8888!)!;
            old?.Recycle();
            _tvBmpVersion = 0;
        }
        if (_tvBmpVersion != _tv.Version)
        {
            _tvBuf!.Rewind();
            _tvBmp.CopyPixelsFromBuffer(_tvBuf);
            _tvBmpVersion = _tv.Version;
        }
        _tvPaint ??= new Paint { FilterBitmap = false };
        c.DrawBitmap(_tvBmp, 0, 0, _tvPaint);
    }
}
