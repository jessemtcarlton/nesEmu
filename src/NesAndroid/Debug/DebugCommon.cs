using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using Java.Nio;
using NesCore;

namespace NesAndroid.Debug;

/// <summary>Shares the single emulator host between MainActivity and DebugActivity.</summary>
public static class DebugHub
{
    public static volatile EmulatorHost? Host;
}

/// <summary>One tab of the debug screen. Capture runs under EmuLock (copy only); Render runs on the UI thread without the lock.</summary>
public abstract class DebugPanel
{
    public abstract View View { get; }
    public bool Loaded;
    public abstract void Capture(Nes nes);
    public abstract void Render();
    /// <summary>Refresh period in ms while this panel is shown.</summary>
    public virtual int RefreshMs => 100;
    /// <summary>Called (under EmuLock) when the panel stops being shown; release any emulator-side hooks.</summary>
    public virtual void Detach(Nes nes) { }
}

/// <summary>A bitmap backed by a direct buffer so pixels are written without per-refresh array allocations.</summary>
public sealed unsafe class PixelBitmap
{
    public readonly int W, H;
    public readonly Bitmap Bitmap;
    public readonly uint* Px;
    readonly ByteBuffer _buf;

    public PixelBitmap(int w, int h)
    {
        W = w; H = h;
        _buf = ByteBuffer.AllocateDirect(w * h * 4)!;
        _buf.Order(ByteOrder.NativeOrder()!);
        Px = (uint*)JNIEnv.GetDirectBufferAddress(_buf.Handle);
        Bitmap = Bitmap.CreateBitmap(w, h, Bitmap.Config.Argb8888!)!;
    }

    public void Clear() => new Span<uint>(Px, W * H).Clear();
    public void Upload() { _buf.Rewind(); Bitmap.CopyPixelsFromBuffer(_buf); }
}

/// <summary>Shared PPU rendering helpers (colours are Android-native 0xAABBGGRR).</summary>
public static unsafe class Gfx
{
    public const uint Transparent = 0;

    /// <summary>0xAARRGGBB (any alpha) to opaque Android native memory order.</summary>
    public static uint ToNative(uint v) => 0xFF000000u | (v & 0x0000FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu);

    public static uint PalColor(byte[] palRam, int index) => ToNative(DebugHub.Host?.Nes.Ppu.Colorize(palRam[Ppu.PaletteIndex((ushort)(0x3F00 + index))])
                                                                                   ?? Ppu.SystemPalette[palRam[Ppu.PaletteIndex((ushort)(0x3F00 + index))] & 0x3F]);

    /// <summary>Fills 8 palettes x 4 colours (0-3 background, 4-7 sprite).</summary>
    public static void BuildColors(byte[] palRam, uint[] colors)
    {
        for (int i = 0; i < 32; i++) colors[i] = PalColor(palRam, i);
    }

    public static void RenderTable(uint* dst, int stride, byte[] chr, int baseAddr, uint[] colors, int cbase)
    {
        for (int t = 0; t < 256; t++)
        {
            int tx = (t & 15) * 8, ty = (t >> 4) * 8;
            for (int r = 0; r < 8; r++)
            {
                int lo = chr[baseAddr + t * 16 + r], hi = chr[baseAddr + t * 16 + r + 8];
                uint* o = dst + (ty + r) * stride + tx;
                for (int c = 0; c < 8; c++)
                {
                    int bit = 7 - c;
                    o[c] = colors[cbase + (((lo >> bit) & 1) | (((hi >> bit) & 1) << 1))];
                }
            }
        }
    }

    public static string Hex2(int v) => v.ToString("X2");
}

public static class UiUtil
{
    public static readonly Color Bg = Color.Rgb(0x20, 0x24, 0x30);
    public static readonly Color Panel = Color.Rgb(0x2A, 0x2F, 0x3E);
    public static readonly Color Fg = Color.Rgb(0xE0, 0xE4, 0xF0);
    public static readonly Color Dim = Color.Rgb(0x90, 0x98, 0xB0);
    public static readonly Color Accent = Color.Rgb(0x5C, 0x9D, 0xFF);

    public static TextView Mono(Context c, float sp = 12)
    {
        var t = new TextView(c) { Typeface = Typeface.Monospace, TextSize = sp };
        t.SetTextColor(Fg);
        return t;
    }

    public static Button Btn(Context c, string text)
    {
        var b = new Button(c) { Text = text };
        b.SetAllCaps(false);
        b.SetTextColor(Fg);
        b.SetBackgroundColor(Panel);
        b.SetMinWidth(0); b.SetMinimumWidth(0); b.SetMinHeight(0); b.SetMinimumHeight(0);
        float d = c.Resources!.DisplayMetrics!.Density;
        b.SetPadding((int)(10 * d), (int)(6 * d), (int)(10 * d), (int)(6 * d));
        return b;
    }
}
