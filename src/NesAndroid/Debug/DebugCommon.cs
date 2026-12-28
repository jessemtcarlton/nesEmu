using Android.Graphics;
using Android.Runtime;
using Android.Views;
using Java.Nio;
using NesCore;
using System.Globalization;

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
    /// <summary>Called (under EmuLock) when the panel stops being shown; release any emulator-side hooks.</summary>
    public virtual void Detach(Nes nes) { }

    /// <summary>True when the panel reads the running system: the NES's panels the NES (the default), the shared viewers and the
    /// processor debugger the other systems, the RAM search, chip debugger and strict tabs any.</summary>
    public virtual bool AppliesTo(bool nes) => nes;

    /// <summary>The Debug screen is closing (UI thread): give back sessions and stop sound the panel started.</summary>
    public virtual void Close() { }

    /// <summary>Set by the debug screen before each Capture: true while RetroAchievements hardcore or a netplay session applies,
    /// when a sound mute is refused and cleared (<see cref="NesCore.Inspect.DebugMutes"/>).</summary>
    public bool MutesRestricted { get; set; }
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

    public static string Hex2(int v) => v.ToString("X2", CultureInfo.InvariantCulture);
}
