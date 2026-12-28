using NesCore;
using NesCore.Display;

namespace VbCore;

// The display procedure as the host sees it: when an eye's scan starts, the shown frame buffer is turned into LED intensities
// with an "apparent brightness" model (Column Table: a pixel's light is its brightness duration times the column's repeat
// count, and about 128 already looks fully bright); level C is A + B + C. Compose turns the two eyes into the host picture.
public sealed partial class Vip
{
    /// <summary>The column table entry the display starts each eye with (the middle 96 of 256 entries are the ones the servo
    /// prefers; lower entries are further right).</summary>
    const int CtaStart = 0xAF;

    /// <summary>The intensity (0-255) of every pixel of each eye as last shown, left eye first.</summary>
    [NonState] readonly byte[] _eyes = new byte[2 * Width * Height];
    [NonState] readonly byte[] _shade = new byte[4 * 96];

    ushort Cta(long now)
    {
        // during an eye's scan the pointer moves one entry right every 4 columns (unless LOCK is set)
        int l = CtaStart, r = CtaStart;
        if ((DpCtrl & 0x400) == 0)
        {
            long t = now - _frameAt;
            if (t is >= LeftStart and < LeftEnd) l = CtaStart - (int)((t - LeftStart) * 96 / (LeftEnd - LeftStart));
            else if (t is >= RightStart and < RightEnd) r = CtaStart - (int)((t - RightStart) * 96 / (RightEnd - RightStart));
        }
        return (ushort)(r << 8 | l);
    }

    void RenderEye(int eye)
    {
        var dst = _eyes.AsSpan(eye * Width * Height, Width * Height);
        if (!DisplayOn)
        {
            dst.Clear();
            return;
        }
        int levelC = BrtA + BrtB + BrtC;
        int table = eye == 0 ? 0x3DC00 : 0x3DE00;
        for (int g = 0; g < 96; g++)
        {
            int entry = (CtaStart - g) & 0xFF;
            int repeat = (R16(table + entry * 2) >> 8) + 1;
            for (int v = 0; v < 4; v++)
            {
                int level = v switch { 0 => 0, 1 => BrtA, 2 => BrtB, _ => levelC };
                _shade[g * 4 + v] = (byte)Math.Min(255, level * repeat * 255 / 128);
            }
        }
        int fb = (eye == 0 ? 0 : 0x10000) + (_displayBuf == 0 ? 0 : 0x8000);
        var mem = _viewEdit ? _viewFb : Vram; // the layer switches' picture (Vip.View.cs)
        for (int x = 0; x < Width; x++)
        {
            int col = fb + x * 64, sh = (x >> 2) * 4;
            for (int y = 0; y < Height; y++)
            {
                int v = (mem[col + (y >> 2)] >> ((y & 3) * 2)) & 3;
                dst[y * Width + x] = _shade[sh + v];
            }
        }
    }

    /// <summary>The last two eyes as pictures, red on black (0xAARRGGBB, 384x224 each): left first, then right.</summary>
    [NonState] readonly uint[] _eyePictures = new uint[2 * Width * Height];

    /// <summary>The last picture of one eye, red on black (<see cref="NesCore.Systems.IStereoCore.EyePicture"/>).</summary>
    public ReadOnlySpan<uint> EyePicture(bool right) => _eyePictures.AsSpan(right ? Width * Height : 0, Width * Height);

    /// <summary>The host picture of the last two eyes in <paramref name="view"/> (rows of 384 or 768 pixels): the eye pictures
    /// are made red on black, then composed by the shared <see cref="StereoComposer"/>.</summary>
    public void Compose(uint[] picture, StereoView view)
    {
        ArgumentNullException.ThrowIfNull(picture);
        for (int i = 0; i < _eyes.Length; i++) _eyePictures[i] = 0xFF000000u | (uint)_eyes[i] << 16;
        StereoComposer.Compose(EyePicture(false), EyePicture(true), Width, Height, view, redMonochrome: true, picture);
    }
}
