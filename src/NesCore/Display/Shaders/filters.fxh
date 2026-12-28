// Shared filter shader body. It is compiled as HLSL (Direct3D 11, the Windows app: prelude.hlsl), as GLSL ES 3.00
// (Android: prelude.glsl) and as Skia SkSL (the cross-platform app: prelude.sksl, expanded by ShaderPreprocessor, as SkSL
// has no preprocessor); the preludes map types, intrinsics and resources. Keep to the common subset:
//   HLSL type names (float2.., int2), lerp / frac / saturate, explicit float literals (1.0, never 1), no implicit
//   int -> float conversions, no 'static const' (use #define), no single-scalar vector constructors (float3(x)),
//   no function returning a struct and no int2 parameter (SkSL; out parameters are fine), only object-like #define here.
//
// Inputs provided by the prelude:
//   uSrcRect  picture rectangle in the source texture, texels (x, y, w, h) - the overscan crop
//   uTexSize  source texture size (w, h, 1/w, 1/h)
//   uOutSize  destination rectangle size in pixels (w, h, 1/w, 1/h)
//   uParams   x = scanline strength 0..1, y = CRT curvature 0..1; CRT: z = phosphor mask type (whole part, CrtMask) plus
//             its strength 0..1 (fraction, scaled by 0.999), w = bloom 0..1 (0.5 = the original amount)
//   uOrient   x = quarter turns (clockwise) of the picture inside the tube, y = 1 when the tube is on its side (the screen is
//             the tube turned a quarter clockwise: vertical scanlines); z, w = texels per console pixel across and down the
//             source (1, 1 for the console's own pixels; the decoded TV signal has about 2.7 columns per pixel)
//   FETCH(int2 texel) unfiltered texel, TEX_LINEAR(float2 uv) bilinear sample (normalized coordinates)
// FILTER selects the program: 0 nearest, 1 smooth (bilinear), 2 scanlines, 3 CRT, 4 the old composite choice (sharp
// bilinear), 5 sharp bilinear, 9 overlay (premultiplied RGBA at output resolution). Programs 0-5 draw the console's pixels or
// the signal stage's decoded picture (made on the CPU, NesCore FrameFilter.RenderSignal).

// Orientation. Every filter works in the tube's own frame: its rows are the scanlines, its phosphor mask and curvature
// belong to it. A tube on its side is the screen turned a quarter clockwise. The picture in the tube is the cropped source
// turned by uOrient.x quarters; together the screen shows it turned as the user chose (DisplayOptions.Rotation). Below,
// "picture" positions are in that turned picture (PicSize() texels), "tube" positions in the tube (TubeOut() pixels).

// a uv over the destination rectangle (the screen) -> the same point in the tube, 0..1
float2 TubeUv(float2 uv) { return uOrient.y > 0.5 ? float2(uv.y, 1.0 - uv.x) : uv; }
// a point in the tube (0..1) -> the screen
float2 ScreenUv(float2 t) { return uOrient.y > 0.5 ? float2(1.0 - t.y, t.x) : t; }
// the destination size in the tube's frame
float2 TubeOut() { return uOrient.y > 0.5 ? uOutSize.yx : uOutSize.xy; }
// size of the picture in the tube (the crop, w and h swapped for a quarter turn)
float2 PicSize() { return (uOrient.x > 0.5 && uOrient.x < 1.5) || uOrient.x > 2.5 ? uSrcRect.wz : uSrcRect.zw; }
// a position in the turned picture -> the same point of the cropped source (texels): undoes the quarter turns
float2 Unturn(float2 p)
{
    if (uOrient.x < 0.5) return p;
    if (uOrient.x < 1.5) return float2(p.y, uSrcRect.w - p.x);
    if (uOrient.x < 2.5) return uSrcRect.zw - p;
    return float2(uSrcRect.z - p.y, p.x);
}

// position inside the picture in texels (0..w, 0..h) for a uv over the tube
float2 SrcPos(float2 t) { return t * PicSize(); }

// texels per console pixel of the picture in the tube, across and down the tube (uOrient.zw turned with the picture)
float2 PixTexels()
{
    bool side = (uOrient.x > 0.5 && uOrient.x < 1.5) || uOrient.x > 2.5;
    return max(side ? uOrient.wz : uOrient.zw, float2(0.001, 0.001));
}
// console lines down the tube: one scanline each, however many texels a decoded signal gives them
float Lines() { return PicSize().y / PixTexels().y; }

// texel at a picture position, clamped to the picture (the crop)
float4 FetchCropped(float2 p)
{
    float2 c = clamp(floor(p), float2(0.0, 0.0), PicSize() - float2(1.0, 1.0));
    return FETCH(int2(floor(Unturn(c + float2(0.5, 0.5))) + uSrcRect.xy));
}

// bilinear sample at a picture position; clamped to texel centres so nothing bleeds in from outside the crop
float3 Bilinear(float2 p)
{
    float2 q = Unturn(clamp(p, float2(0.5, 0.5), PicSize() - float2(0.5, 0.5))) + uSrcRect.xy;
    return TEX_LINEAR(q * uTexSize.zw).rgb;
}

// Sharp bilinear (the technique of libretro's "sharp-bilinear", public domain): equivalent to an integer nearest-neighbour
// prescale followed by a bilinear scale to the final size - crisp pixels without the uneven widths of plain nearest
// scaling at non-integer factors. Done analytically: inside a texel the coordinate is held at the centre, and only the
// outer 1/(2*prescale) band of each texel blends with the neighbour.
float2 SharpCoord(float2 p, float2 prescale)
{
    float2 fl = floor(p);
    float2 cd = p - fl - float2(0.5, 0.5);
    float2 range = float2(0.5, 0.5) - float2(0.5, 0.5) / prescale;
    return fl + (cd - clamp(cd, -range, range)) * prescale + float2(0.5, 0.5);
}

// whole output pixels per texel; the small bias keeps an exact ratio such as 720 / 240 from flooring to 2 (the GPU divides
// by multiplying with an approximate reciprocal)
float2 Prescale() { return max(floor(TubeOut() / PicSize() + float2(0.001, 0.001)), float2(1.0, 1.0)); }

float3 SharpBilinear(float2 t) { return Bilinear(SharpCoord(SrcPos(t), Prescale())); }

// Scanlines: each source line is drawn sharp-bilinear horizontally and darkened towards its edges (the same profile as
// the CPU filter: the darkest output row reaches 1 - strength). Below 2.5 output rows per line a symmetric profile
// would darken every row alike, so the last row of each line takes the darkening instead.
float3 Scanlines(float2 t)
{
    float2 p = SrcPos(t);
    float2 sc = SharpCoord(p, Prescale());
    float ty = PixTexels().y;
    float ly = p.y / ty; // in console lines
    float3 c = Bilinear(float2(sc.x, (floor(ly) + 0.5) * ty));
    float k = TubeOut().y / Lines();
    float f = frac(ly);
    float w;
    if (k < 2.5)
    {
        float last = 1.0 - 1.0 / max(k, 1.0);
        w = f >= last ? 1.0 - uParams.x : 1.0;
    }
    else
    {
        float d = 2.0 * abs(f - 0.5);
        float dmax = 1.0 - 1.0 / k;
        w = 1.0 - uParams.x * saturate(d * d / (dmax * dmax));
    }
    return c * w;
}

// ---------------------------------------------------------------------------------------------------------------------
// CRT: port of Timothy Lottes' CRT shader ("PUBLIC DOMAIN CRT STYLED SCAN-LINE SHADER", released into the public domain;
// as distributed in libretro glsl-shaders/crt/shaders/crt-lottes.glsl). Gaussian beam profile horizontally (hardPix) and
// vertically (hardScan, here driven by the scanline-strength setting), a wide gaussian bloom, optional barrel warp and
// an aperture-grille mask, all in linear light. Adapted: fetches go through the overscan crop, the mask fades out below
// 2x scale (where it can only produce moire), and the warp is the same function DisplayGeometry uses to aim the Zapper.
#define HARD_PIX -3.0
#define HARD_BLOOM_PIX -1.5
#define HARD_BLOOM_SCAN -2.0
#define BLOOM_AMOUNT 0.3
#define MASK_DARK 0.5
#define MASK_LIGHT 1.5
#define WARP_X 0.031
#define WARP_Y 0.041

float ToLinear1(float c) { return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4); }
float3 ToLinear(float3 c) { return float3(ToLinear1(c.r), ToLinear1(c.g), ToLinear1(c.b)); }
float ToSrgb1(float c) { return c < 0.0031308 ? c * 12.92 : 1.055 * pow(c, 0.41666) - 0.055; }
float3 ToSrgb(float3 c) { return float3(ToSrgb1(c.r), ToSrgb1(c.g), ToSrgb1(c.b)); }

// nearest texel at pos (0..1 over the picture) offset by whole texels, in linear light. With SRGB_TEXTURE the texture
// is an sRGB one, which the GPU decodes to linear on fetch (exactly, and for free), so no pow() is needed here.
// Across, offsets are in texels; down, in console lines (a decoded signal's texel rows are its lines unless the picture is
// turned in the tube, when its wide columns run down it: each line is then read at its centre).
float2 CrtTexel(float2 pos, float2 off)
{
    float2 p = pos * PicSize();
    float ty = PixTexels().y;
    return float2(p.x + off.x, (floor(p.y / ty) + off.y + 0.5) * ty);
}
#ifdef SRGB_TEXTURE
float3 CrtFetch(float2 pos, float2 off) { return FetchCropped(CrtTexel(pos, off)).rgb; }
#else
float3 CrtFetch(float2 pos, float2 off) { return ToLinear(FetchCropped(CrtTexel(pos, off)).rgb); }
#endif
// distance to the nearest texel centre across, to the nearest line centre down
float2 CrtDist(float2 pos) { float2 p = pos * PicSize() / float2(1.0, PixTexels().y); return -((p - floor(p)) - float2(0.5, 0.5)); }
// exp2(scale * |pos|^2) (Lottes' 'shape' = 2)
float Gaus(float pos, float scale) { return exp2(scale * pos * pos); }

// One source row around pos: the texels at -3..+3 (a..g) in linear light. The beam (Tri) and the bloom read the same
// rows, so each texel is fetched and converted once, and each gaussian weight is computed once per pixel (the result is
// the same as Lottes' separate Horz3 / Horz5 / Horz7 passes, which fetched and weighted them again for every call).
// Rows and weights come back through out parameters, never as a struct: Skia's SkSL (the cross-platform app) cannot
// return one.
void CrtRow7(float2 pos, float off, out float3 a, out float3 b, out float3 c, out float3 d, out float3 e, out float3 f, out float3 g)
{
    a = CrtFetch(pos, float2(-3.0, off)); b = CrtFetch(pos, float2(-2.0, off)); c = CrtFetch(pos, float2(-1.0, off));
    d = CrtFetch(pos, float2(0.0, off));
    e = CrtFetch(pos, float2(1.0, off)); f = CrtFetch(pos, float2(2.0, off)); g = CrtFetch(pos, float2(3.0, off));
}

void CrtRow5(float2 pos, float off, out float3 b, out float3 c, out float3 d, out float3 e, out float3 f)
{
    b = CrtFetch(pos, float2(-2.0, off)); c = CrtFetch(pos, float2(-1.0, off)); d = CrtFetch(pos, float2(0.0, off));
    e = CrtFetch(pos, float2(1.0, off)); f = CrtFetch(pos, float2(2.0, off));
}

// gaussian weights of the texels at -3..+3 for the pixel's distance dst to the nearest texel centre: w0 = (a, b, c, d),
// w1 = (e, f, g)
void CrtWeigh(float dst, float hard, out float4 w0, out float3 w1)
{
    w0 = float4(Gaus(dst - 3.0, hard), Gaus(dst - 2.0, hard), Gaus(dst - 1.0, hard), Gaus(dst + 0.0, hard));
    w1 = float3(Gaus(dst + 1.0, hard), Gaus(dst + 2.0, hard), Gaus(dst + 3.0, hard));
}

float3 Horz3(float3 c, float3 d, float3 e, float4 w0, float3 w1) { return (c * w0.z + d * w0.w + e * w1.x) / (w0.z + w0.w + w1.x); }
float3 Horz5(float3 b, float3 c, float3 d, float3 e, float3 f, float4 w0, float3 w1)
{
    return (b * w0.y + c * w0.z + d * w0.w + e * w1.x + f * w1.y) / (w0.y + w0.z + w0.w + w1.x + w1.y);
}
float3 Horz7(float3 a, float3 b, float3 c, float3 d, float3 e, float3 f, float3 g, float4 w0, float3 w1)
{
    return (a * w0.x + b * w0.y + c * w0.z + d * w0.w + e * w1.x + f * w1.y + g * w1.z) / (w0.x + w0.y + w0.z + w0.w + w1.x + w1.y + w1.z);
}

float HardScan() { return -2.0 - 10.0 * uParams.x; } // strength 40% -> -6; Lottes' default -8 is ~60%
float Scan(float2 pos, float off) { return Gaus(CrtDist(pos).y + off, HardScan()); }
float BloomScan(float2 pos, float off) { return Gaus(CrtDist(pos).y + off, HARD_BLOOM_SCAN); }

// the beam (3 rows, Lottes' Tri) plus the bloom (5 rows) * BLOOM_AMOUNT, from 31 fetches
float3 TriBloom(float2 pos)
{
    float dst = CrtDist(pos).x;
    float4 pw0; float3 pw1; float4 bw0; float3 bw1;
    CrtWeigh(dst, HARD_PIX, pw0, pw1);
    CrtWeigh(dst, HARD_BLOOM_PIX, bw0, bw1);
    // rows -2 (m2), -1 (m1), 0 (z), +1 (p1), +2 (p2)
    float3 m2b; float3 m2c; float3 m2d; float3 m2e; float3 m2f;
    float3 m1a; float3 m1b; float3 m1c; float3 m1d; float3 m1e; float3 m1f; float3 m1g;
    float3 za; float3 zb; float3 zc; float3 zd; float3 ze; float3 zf; float3 zg;
    float3 p1a; float3 p1b; float3 p1c; float3 p1d; float3 p1e; float3 p1f; float3 p1g;
    float3 p2b; float3 p2c; float3 p2d; float3 p2e; float3 p2f;
    CrtRow5(pos, -2.0, m2b, m2c, m2d, m2e, m2f);
    CrtRow7(pos, -1.0, m1a, m1b, m1c, m1d, m1e, m1f, m1g);
    CrtRow7(pos, 0.0, za, zb, zc, zd, ze, zf, zg);
    CrtRow7(pos, 1.0, p1a, p1b, p1c, p1d, p1e, p1f, p1g);
    CrtRow5(pos, 2.0, p2b, p2c, p2d, p2e, p2f);
    float3 z5 = Horz5(zb, zc, zd, ze, zf, pw0, pw1);
    float3 tri = Horz3(m1c, m1d, m1e, pw0, pw1) * Scan(pos, -1.0) + z5 * Scan(pos, 0.0) + Horz3(p1c, p1d, p1e, pw0, pw1) * Scan(pos, 1.0);
    // scanline strength 0 fades the beam's rows out into the plain nearest row (no scanlines); from 25 % up it is Lottes'
    // beam alone, its hardness following the strength
    tri = lerp(z5, tri, saturate(uParams.x * 4.0));
    float3 bloom = Horz5(m2b, m2c, m2d, m2e, m2f, pw0, pw1) * BloomScan(pos, -2.0)
                 + Horz7(m1a, m1b, m1c, m1d, m1e, m1f, m1g, bw0, bw1) * BloomScan(pos, -1.0)
                 + Horz7(za, zb, zc, zd, ze, zf, zg, bw0, bw1) * BloomScan(pos, 0.0)
                 + Horz7(p1a, p1b, p1c, p1d, p1e, p1f, p1g, bw0, bw1) * BloomScan(pos, 1.0)
                 + Horz5(p2b, p2c, p2d, p2e, p2f, pw0, pw1) * BloomScan(pos, 2.0);
    return tri + bloom * (BLOOM_AMOUNT * uParams.w);
}

// barrel distortion in the tube's frame: tube position (0..1) -> picture position (0..1); outside 0..1 = beyond the tube edge
float2 Warp(float2 pos, float amount)
{
    pos = pos * 2.0 - float2(1.0, 1.0);
    pos *= float2(1.0 + (pos.y * pos.y) * WARP_X * amount, 1.0 + (pos.x * pos.x) * WARP_Y * amount);
    return pos * 0.5 + float2(0.5, 0.5);
}

// the same warp for a screen position (0..1): bent as the tube is mounted (DisplayGeometry.CrtWarp)
float2 WarpScreen(float2 uv, float amount) { return ScreenUv(Warp(TubeUv(uv), amount)); }

// Phosphor masks, one output pixel per phosphor (uParams.z, NesCore CrtMask):
//   0 aperture grille (Trinitron): unbroken vertical R/G/B stripes;
//   1 slot mask (in-line gun sets): the stripes broken into slots, one dark row in four, staggered by two rows between
//     neighbouring triads, with a gain that keeps the average brightness of the grille;
//   2 shadow mask (delta-gun sets, arcade monitors): triads of two-pixel dots, every other pair of rows shifted by half a
//     triad, so the dots sit in the familiar triangular pattern.
float3 Mask(float2 px)
{
    float3 m = float3(MASK_DARK, MASK_DARK, MASK_DARK);
    float2 p = floor(px);
    float type = floor(uParams.z);
    float x;
    if (type > 1.5) x = frac((p.x + floor(p.y * 0.5) * 3.0) * (1.0 / 6.0) + 0.05);
    else x = frac(p.x * (1.0 / 3.0) + 0.1);
    if (x < 0.333) m.r = MASK_LIGHT; else if (x < 0.666) m.g = MASK_LIGHT; else m.b = MASK_LIGHT;
    if (type > 0.5 && type < 1.5)
    {
        float cell = floor(p.x * (1.0 / 3.0));
        float row = frac((p.y + 2.0 * cell) * 0.25);
        if (row > 0.7) m = float3(MASK_DARK, MASK_DARK, MASK_DARK);
        m *= 1.11;
    }
    return m;
}

float3 Crt(float2 t)
{
    float2 pos = Warp(t, uParams.y);
    if (pos.x < 0.0 || pos.y < 0.0 || pos.x > 1.0 || pos.y > 1.0) return float3(0.0, 0.0, 0.0);
    float3 c = TriBloom(pos);
    float k = TubeOut().y / Lines();
    float3 mask = lerp(float3(1.0, 1.0, 1.0), Mask(t * TubeOut()), saturate(k - 2.0) * frac(uParams.z) / 0.999);
    return ToSrgb(saturate(c * mask));
}

// ---------------------------------------------------------------------------------------------------------------------
// Overlay pass (Lua drawing, FPS counter): premultiplied colours at output resolution, one texel per pixel. uSrcRect is
// the picture rectangle in the view and uOutSize the view size; with CRT curvature the part over the picture is warped
// like the picture so drawings stay on the things they mark (uOrient.y: the tube is on its side; uOrient.x is 0 here).
float4 OverlayPixel(float2 uv)
{
    float2 px = uv * uOutSize.xy + uParams.zw; // zw: where this draw starts in the overlay (one part of it), else 0
    if (uParams.y > 0.0)
    {
        float2 d = (px - uSrcRect.xy) / uSrcRect.zw;
        if (d.x >= 0.0 && d.y >= 0.0 && d.x <= 1.0 && d.y <= 1.0)
        {
            d = WarpScreen(d, uParams.y);
            if (d.x < 0.0 || d.y < 0.0 || d.x > 1.0 || d.y > 1.0) return float4(0.0, 0.0, 0.0, 0.0);
            px = uSrcRect.xy + d * uSrcRect.zw;
        }
    }
    float2 c = clamp(floor(px), float2(0.0, 0.0), uOutSize.xy + uParams.zw - float2(1.0, 1.0));
    return FETCH(int2(c));
}

// uv: over the destination rectangle (the screen); every filter takes the same point in the tube
float4 FilterMain(float2 uv)
{
#if FILTER == 9
    return OverlayPixel(uv);
#elif FILTER == 0
    return float4(FetchCropped(SrcPos(TubeUv(uv))).rgb, 1.0);
#elif FILTER == 1
    return float4(Bilinear(SrcPos(TubeUv(uv))), 1.0);
#elif FILTER == 2
    return float4(Scanlines(TubeUv(uv)), 1.0);
#elif FILTER == 3
    return float4(Crt(TubeUv(uv)), 1.0);
#else
    return float4(SharpBilinear(TubeUv(uv)), 1.0);
#endif
}
