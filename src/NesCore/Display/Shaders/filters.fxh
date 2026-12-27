// Shared filter shader body. It is compiled both as HLSL (Direct3D 11, desktop: prelude.hlsl) and as GLSL ES 3.00
// (Android: prelude.glsl); the preludes map types, intrinsics and resources. Keep to the common subset:
//   HLSL type names (float2.., int2), lerp / frac / saturate, explicit float literals (1.0, never 1), no implicit
//   int -> float conversions, no 'static const' (use #define), no single-scalar vector constructors (float3(x)).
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
// bilinear), 5 sharp bilinear, 6 the signal stage's RGB encoder (its own parameters, see SignalPixel), 9 overlay (premultiplied
// RGBA at output resolution). Programs 0-5 draw the console's pixels or a decoded signal picture (the screen stage).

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
struct CrtRow { float3 a; float3 b; float3 c; float3 d; float3 e; float3 f; float3 g; };

CrtRow CrtRow7(float2 pos, float off)
{
    CrtRow r;
    r.a = CrtFetch(pos, float2(-3.0, off)); r.b = CrtFetch(pos, float2(-2.0, off)); r.c = CrtFetch(pos, float2(-1.0, off));
    r.d = CrtFetch(pos, float2(0.0, off));
    r.e = CrtFetch(pos, float2(1.0, off)); r.f = CrtFetch(pos, float2(2.0, off)); r.g = CrtFetch(pos, float2(3.0, off));
    return r;
}

CrtRow CrtRow5(float2 pos, float off)
{
    CrtRow r;
    r.a = float3(0.0, 0.0, 0.0); r.g = float3(0.0, 0.0, 0.0);
    r.b = CrtFetch(pos, float2(-2.0, off)); r.c = CrtFetch(pos, float2(-1.0, off)); r.d = CrtFetch(pos, float2(0.0, off));
    r.e = CrtFetch(pos, float2(1.0, off)); r.f = CrtFetch(pos, float2(2.0, off));
    return r;
}

// gaussian weights of the texels at -3..+3 for the pixel's distance dst to the nearest texel centre
struct CrtWeights { float a; float b; float c; float d; float e; float f; float g; };

CrtWeights CrtWeigh(float dst, float hard)
{
    CrtWeights w;
    w.a = Gaus(dst - 3.0, hard); w.b = Gaus(dst - 2.0, hard); w.c = Gaus(dst - 1.0, hard); w.d = Gaus(dst + 0.0, hard);
    w.e = Gaus(dst + 1.0, hard); w.f = Gaus(dst + 2.0, hard); w.g = Gaus(dst + 3.0, hard);
    return w;
}

float3 Horz3(CrtRow r, CrtWeights w) { return (r.c * w.c + r.d * w.d + r.e * w.e) / (w.c + w.d + w.e); }
float3 Horz5(CrtRow r, CrtWeights w) { return (r.b * w.b + r.c * w.c + r.d * w.d + r.e * w.e + r.f * w.f) / (w.b + w.c + w.d + w.e + w.f); }
float3 Horz7(CrtRow r, CrtWeights w)
{
    return (r.a * w.a + r.b * w.b + r.c * w.c + r.d * w.d + r.e * w.e + r.f * w.f + r.g * w.g) / (w.a + w.b + w.c + w.d + w.e + w.f + w.g);
}

float HardScan() { return -2.0 - 10.0 * uParams.x; } // strength 40% -> -6; Lottes' default -8 is ~60%
float Scan(float2 pos, float off) { return Gaus(CrtDist(pos).y + off, HardScan()); }
float BloomScan(float2 pos, float off) { return Gaus(CrtDist(pos).y + off, HARD_BLOOM_SCAN); }

// the beam (3 rows, Lottes' Tri) plus the bloom (5 rows) * BLOOM_AMOUNT, from 31 fetches
float3 TriBloom(float2 pos)
{
    float dst = CrtDist(pos).x;
    CrtWeights wp = CrtWeigh(dst, HARD_PIX), wb = CrtWeigh(dst, HARD_BLOOM_PIX);
    CrtRow m2 = CrtRow5(pos, -2.0), m1 = CrtRow7(pos, -1.0), z = CrtRow7(pos, 0.0), p1 = CrtRow7(pos, 1.0), p2 = CrtRow5(pos, 2.0);
    float3 tri = Horz3(m1, wp) * Scan(pos, -1.0) + Horz5(z, wp) * Scan(pos, 0.0) + Horz3(p1, wp) * Scan(pos, 1.0);
    // scanline strength 0 fades the beam's rows out into the plain nearest row (no scanlines); from 25 % up it is Lottes'
    // beam alone, its hardness following the strength
    tri = lerp(Horz5(z, wp), tri, saturate(uParams.x * 4.0));
    float3 bloom = Horz5(m2, wp) * BloomScan(pos, -2.0) + Horz7(m1, wb) * BloomScan(pos, -1.0) + Horz7(z, wb) * BloomScan(pos, 0.0)
                 + Horz7(p1, wb) * BloomScan(pos, 1.0) + Horz5(p2, wp) * BloomScan(pos, 2.0);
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

// ---------------------------------------------------------------------------------------------------------------------
// The signal stage's RGB encoder (NesCore RgbSignal, the same steps): drawn into a texture of one texel per carrier sample
// (uOutSize: about 683 x the console's lines) from the console's picture (uSrcRect: the picture in the frame texture, its
// height one or more rows per line). Every output texel encodes the 12 samples around it from the picture's pixels (Y'IQ, or
// Y'UV with PAL's V turned over on odd lines) and decodes them as a TV does: the one-cycle notch for luma, sharpened with the
// signal less the recovered chroma (composite, RF), or the luma wire softened (S-Video); chroma demodulated and averaged over
// whole cycles. Parameters:
//   uParams   x = subcarrier cycles per source pixel, y = the carrier's advance per line (cycles), z = the frame's phase at
//             the first line (cycles), w = the next frame's phase (merged fields) or -1
//   uOrient   x = mode (1 S-Video, 2 composite, 3 RF) + 4 * PAL + 8 * (first line odd) + 16 * the noise seed (frame number),
//             y = sharpness 0..1 (RF's already lowered), z = tint (radians), w = colour (1 = as decoded)
#define SIG_RF_NOISE 0.05
#define SIG_IQ_TURN 0.0916667

float SigNoise(float m, float line, float frame)
{
    uint h = (uint(int(m)) * 0x9E3779B1u) ^ (uint(line) * 0x85EBCA77u) ^ (uint(frame) * 0xC2B2AE3Du);
    h = h ^ (h >> 15u); h = h * 0x2C1B3C6Du; h = h ^ (h >> 12u); h = h * 0x297A2D39u; h = h ^ (h >> 15u);
    return float(h & 0xFFFFu) / 32767.5 - 1.0;
}

// one source pixel's Y' and chroma axes: NTSC (I, Q), PAL (V turned over by vs, U)
float3 SigYab(float x, float row, float pal, float vs)
{
    float3 c = FETCH(int2(int(uSrcRect.x + x), int(uSrcRect.y + row))).rgb;
    float y = 0.299 * c.r + 0.587 * c.g + 0.114 * c.b;
    if (pal > 0.5) return float3(y, vs * 0.877 * (c.r - y), 0.492 * (c.b - y));
    return float3(y, 0.596 * c.r - 0.274 * c.g - 0.322 * c.b, 0.211 * c.r - 0.523 * c.g + 0.312 * c.b);
}

// sample n of one source row at carrier phase 'phase' (cycles): decoded Y', A, B
float3 SigDecode(float n, float row, float phase, float mode, float pal, float vs, float line, float seed)
{
    float spp = uParams.x * 4.0;
    float w = uSrcRect.z;
    float turn = phase + (pal > 0.5 ? 0.0 : SIG_IQ_TURN);
    float ha = mode > 2.5 ? 6.0 : 4.0;
    float hb = (mode > 2.5 || pal < 0.5) ? 6.0 : 4.0;
    float sum4 = 0.0; float sa = 0.0; float sb = 0.0;
    float y0 = 0.0; float ym = 0.0; float yp = 0.0; float sig0 = 0.0;
    for (int i = 0; i < 12; i++)
    {
        float d = float(i) - 6.0;
        float m = n + d;
        float x = clamp(floor((m + 0.5) / spp), 0.0, w - 1.0);
        float3 yab = SigYab(x, row, pal, vs);
        float a = 6.2831853 * (turn + m * 0.25);
        float cc = cos(a); float ss = sin(a);
        float chroma = yab.y * cc + yab.z * ss;
        float v = mode < 1.5 ? chroma : yab.x + chroma;
        if (mode > 2.5) v += SIG_RF_NOISE * SigNoise(m, line, seed);
        float luma = mode < 1.5 ? yab.x : v;
        if (d >= -2.0 && d < 2.0) sum4 += luma;
        if (d == -1.0) ym = luma;
        if (d == 0.0) { y0 = luma; sig0 = v; }
        if (d == 1.0) yp = luma;
        if (d >= -ha && d < ha) sa += 2.0 * v * cc;
        if (d >= -hb && d < hb) sb += 2.0 * v * ss;
    }
    float A = sa / (2.0 * ha); float B = sb / (2.0 * hb);
    float Y;
    if (mode < 1.5)
    {
        float soft = 0.25 * ym + 0.5 * y0 + 0.25 * yp;
        Y = soft + uOrient.y * (y0 - soft);
    }
    else
    {
        float a0 = 6.2831853 * (turn + n * 0.25);
        float wide = sum4 * 0.25;
        float fine = sig0 - (A * cos(a0) + B * sin(a0));
        Y = wide + uOrient.y * (fine - wide);
    }
    return float3(Y, A, B);
}

float4 SignalPixel(float2 uv)
{
    float n = floor(uv.x * uOutSize.x);
    float l = floor(uv.y * uOutSize.y);
    float rpl = clamp(floor(uSrcRect.w / uOutSize.y + 0.001), 1.0, 4.0);
    float seed = floor(uOrient.x / 16.0);
    float bits = uOrient.x - seed * 16.0;
    float mode = bits - 4.0 * floor(bits / 4.0);
    float pal = floor(bits / 4.0) - 2.0 * floor(bits / 8.0);
    float odd = floor(bits / 8.0);
    float line = l + odd;
    float vs = frac(line * 0.5) > 0.25 ? -1.0 : 1.0;
    float3 yab = float3(0.0, 0.0, 0.0);
    float fields = uParams.w < 0.0 ? 1.0 : 2.0;
    for (int j = 0; j < 4; j++)
    {
        if (float(j) < rpl)
        {
            float row = l * rpl + float(j);
            yab += SigDecode(n, row, frac(uParams.z + l * uParams.y), mode, pal, vs, line, seed);
            if (fields > 1.5) yab += SigDecode(n, row, frac(uParams.w + l * uParams.y), mode, pal, vs, line, seed + 1.0);
        }
    }
    yab /= rpl * fields;
    float A = pal > 0.5 ? yab.y * vs : yab.y;
    float ct = cos(uOrient.z) * uOrient.w; float st = sin(uOrient.z) * uOrient.w;
    float a = ct * A - st * yab.z; float b = st * A + ct * yab.z;
    float Y = yab.x;
    float3 rgb;
    if (pal > 0.5) rgb = float3(Y + 1.140 * a, Y - 0.395 * b - 0.581 * a, Y + 2.032 * b);
    else rgb = float3(Y + 0.956 * a + 0.621 * b, Y - 0.272 * a - 0.647 * b, Y - 1.106 * a + 1.703 * b);
    return float4(saturate(rgb), 1.0);
}

// uv: over the destination rectangle (the screen); every filter takes the same point in the tube
float4 FilterMain(float2 uv)
{
#if FILTER == 9
    return OverlayPixel(uv);
#elif FILTER == 6
    return SignalPixel(uv);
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
