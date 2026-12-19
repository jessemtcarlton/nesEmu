using Android.Graphics;
using Android.Opengl;
using Android.Runtime;
using Java.Nio;
using NesCore.Display;

namespace NesAndroid;

/// <summary>
/// Retro TV frame around the CRT picture (NesCore TvFrame). The frame image for a style and surface size is generated on a
/// background thread (<see cref="TvFrameBaker"/>), already in GL byte order and copied into a direct buffer there, so a
/// rotation or a resize never stops the emulation thread: until the new image is ready (a fraction of a second, mostly
/// under the system's rotation animation) the picture is drawn without its frame. The images for both orientations are
/// kept, each with its own GL texture, so turning the phone back costs nothing. Drawn from Present (emulation thread).
/// </summary>
public sealed unsafe partial class EmulatorHost
{
    readonly TvFrameBaker _tv = new(rgbaOrder: true, prepare: PrepareTvImage, keepPixels: false);
    // one GL texture per kept image (TvFrameBaker.Keep), by image version; the least recently drawn one is replaced
    readonly int[] _tvTex = new int[TvFrameBaker.Keep], _tvTexVer = new int[TvFrameBaker.Keep], _tvTexW = new int[TvFrameBaker.Keep],
                   _tvTexH = new int[TvFrameBaker.Keep];
    int _tvTexLast;
    Bitmap? _tvBmp;
    int _tvBmpVersion;
    Paint? _tvPaint;

    /// <summary>Background thread (TvFrameBaker): the pixels, already R,G,B,A, into a direct buffer for the upload or the bitmap.</summary>
    static void PrepareTvImage(TvFrameImage img)
    {
        int n = img.Width * img.Height;
        var buf = ByteBuffer.AllocateDirect(n * 4)!;
        buf.Order(ByteOrder.NativeOrder()!);
        fixed (uint* s = img.Pixels)
            System.Buffer.MemoryCopy(s, (void*)JNIEnv.GetDirectBufferAddress(buf.Handle), (long)n * 4, (long)n * 4);
        img.HostData = buf;
    }

    /// <summary>The frame image for this surface, or null: none shown, or still being generated (drawn without it meanwhile).</summary>
    TvFrameImage? TvFrameReady(DisplayOptions o, int sw, int sh) =>
        _tv.Get(o, sw, sh) is { HostData: ByteBuffer } img ? img : null;

    /// <summary>GL path: blends the frame texture over the whole surface.</summary>
    void GlDrawTvFrame(DisplayOptions o, int sw, int sh)
    {
        if (TvFrameReady(o, sw, sh) is not { } img) return;
        int tex = GlTvTexture(img);
        // only the parts that aren't fully transparent (most of the picture inside the opening is left alone), the opaque
        // TV body without blending: a full-screen blended pass was a large part of a phone GPU's frame
        var u = _glParams;
        GLES20.GlBlendFunc(GLES20.GlOne, GLES20.GlOneMinusSrcAlpha);
        foreach (var r in img.Regions)
        {
            Array.Clear(u);
            u[2] = sw; u[3] = sh;
            u[4] = sw; u[5] = sh; u[6] = 1f / sw; u[7] = 1f / sh;
            u[8] = r.Rect.W; u[9] = r.Rect.H; u[10] = 1f / r.Rect.W; u[11] = 1f / r.Rect.H;
            u[14] = r.Rect.X; u[15] = r.Rect.Y; // where this part starts in the frame image
            if (r.Opaque) GLES20.GlDisable(GLES20.GlBlend); else GLES20.GlEnable(GLES20.GlBlend);
            GlDraw(NesCore.Display.ShaderSources.Overlay, tex, r.Rect.X, r.Rect.Y, r.Rect.W, r.Rect.H, sh);
        }
        GLES20.GlDisable(GLES20.GlBlend);
    }

    /// <summary>The texture holding this image: one already uploaded, or the least recently drawn slot, uploaded now (once per image).</summary>
    int GlTvTexture(TvFrameImage img)
    {
        int slot = Array.IndexOf(_tvTexVer, img.Version);
        if (slot < 0 || _tvTex[slot] == 0)
        {
            slot = slot >= 0 ? slot : (_tvTexLast + 1) % _tvTex.Length;
            if (_tvTex[slot] == 0)
            {
                var ids = new int[1];
                GLES20.GlGenTextures(1, ids, 0);
                _tvTex[slot] = ids[0];
                GLES20.GlBindTexture(GLES20.GlTexture2d, ids[0]);
                GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMinFilter, GLES20.GlNearest);
                GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMagFilter, GLES20.GlNearest);
                GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapS, GLES20.GlClampToEdge);
                GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapT, GLES20.GlClampToEdge);
                _tvTexW[slot] = _tvTexH[slot] = 0;
            }
            GlUpload(_tvTex[slot], ref _tvTexW[slot], ref _tvTexH[slot], img.Width, img.Height, (ByteBuffer)img.HostData!);
            _tvTexVer[slot] = img.Version;
        }
        _tvTexLast = slot;
        return _tvTex[slot];
    }

    /// <summary>GL torn down: the textures went with the context.</summary>
    void GlTvForget()
    {
        Array.Clear(_tvTex); Array.Clear(_tvTexVer); Array.Clear(_tvTexW); Array.Clear(_tvTexH);
    }

    /// <summary>Canvas path: draws the frame bitmap (refreshed from the image's buffer only when the image changed).</summary>
    void DrawTvFrame(Canvas c, int sw, int sh, DisplayOptions o)
    {
        if (TvFrameReady(o, sw, sh) is not { } img) return;
        if (_tvBmp == null || _tvBmp.Width != img.Width || _tvBmp.Height != img.Height)
        {
            var old = _tvBmp;
            _tvBmp = Bitmap.CreateBitmap(img.Width, img.Height, Bitmap.Config.Argb8888!)!;
            old?.Recycle();
            _tvBmpVersion = 0;
        }
        if (_tvBmpVersion != img.Version)
        {
            var buf = (ByteBuffer)img.HostData!;
            buf.Rewind();
            _tvBmp.CopyPixelsFromBuffer(buf);
            _tvBmpVersion = img.Version;
        }
        _tvPaint ??= new Paint { FilterBitmap = false };
        c.DrawBitmap(_tvBmp, 0, 0, _tvPaint);
    }
}
