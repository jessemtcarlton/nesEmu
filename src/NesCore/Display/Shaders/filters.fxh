// Shared filter shader body. It is compiled both as HLSL (Direct3D 11, desktop: prelude.hlsl) and as GLSL ES 3.00
// (Android: prelude.glsl); the preludes map types, intrinsics and resources. Keep to the common subset:
//   HLSL type names (float2.., int2), lerp / frac / saturate, explicit float literals (1.0, never 1), no implicit
//   int -> float conversions, no 'static const' (use #define), no single-scalar vector constructors (float3(x)).
//
// Inputs provided by the prelude:
//   uSrcRect  picture rectangle in the source texture, texels (x, y, w, h) - the overscan crop
//   uTexSize  source texture size (w, h, 1/w, 1/h)
//   uOutSize  destination rectangle size in pixels (w, h, 1/w, 1/h)
//   uParams   x = scanline strength 0..1, y = CRT curvature 0..1, zw unused
//   FETCH(int2 texel) unfiltered texel, TEX_LINEAR(float2 uv) bilinear sample (normalized coordinates)
// FILTER selects the program: 0 nearest, 1 smooth (bilinear), 2 scanlines, 3 CRT, 4 NTSC (the CPU-decoded composite image,
// scaled with sharp bilinear), 5 sharp bilinear, 9 overlay (premultiplied RGBA at output resolution).

// position inside the cropped picture in source pixels (0..w, 0..h) for a uv over the destination rectangle
float2 SrcPos(float2 uv) { return uv * uSrcRect.zw; }

// texel at a (cropped) source position, clamped to the picture
float4 FetchCropped(float2 p)
{
    float2 c = clamp(floor(p), float2(0.0, 0.0), uSrcRect.zw - float2(1.0, 1.0));
    return FETCH(int2(c + uSrcRect.xy));
}

// bilinear sample at a cropped source position; clamped to texel centres so nothing bleeds in from outside the crop
float3 Bilinear(float2 p)
{
    float2 q = clamp(p, float2(0.5, 0.5), uSrcRect.zw - float2(0.5, 0.5)) + uSrcRect.xy;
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

float2 Prescale() { return max(floor(uOutSize.xy / uSrcRect.zw), float2(1.0, 1.0)); }

float3 SharpBilinear(float2 uv) { return Bilinear(SharpCoord(SrcPos(uv), Prescale())); }

// Scanlines: each source line is drawn sharp-bilinear horizontally and darkened towards its edges (the same profile as
// the CPU filter: the darkest output row reaches 1 - strength). Below 2.5 output rows per line a symmetric profile
// would darken every row alike, so the last row of each line takes the darkening instead.
float3 Scanlines(float2 uv)
{
    float2 p = SrcPos(uv);
    float2 sc = SharpCoord(p, Prescale());
    float3 c = Bilinear(float2(sc.x, floor(p.y) + 0.5));
    float k = uOutSize.y / uSrcRect.w;
    float f = frac(p.y);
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
#define BLOOM_AMOUNT 0.15
#define MASK_DARK 0.5
#define MASK_LIGHT 1.5
#define WARP_X 0.031
#define WARP_Y 0.041

float ToLinear1(float c) { return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4); }
float3 ToLinear(float3 c) { return float3(ToLinear1(c.r), ToLinear1(c.g), ToLinear1(c.b)); }
float ToSrgb1(float c) { return c < 0.0031308 ? c * 12.92 : 1.055 * pow(c, 0.41666) - 0.055; }
float3 ToSrgb(float3 c) { return float3(ToSrgb1(c.r), ToSrgb1(c.g), ToSrgb1(c.b)); }

// nearest texel at pos (0..1 over the picture) offset by whole texels
float3 CrtFetch(float2 pos, float2 off) { return ToLinear(FetchCropped(pos * uSrcRect.zw + off).rgb); }
// distance to the nearest texel centre, in texels
float2 CrtDist(float2 pos) { float2 p = pos * uSrcRect.zw; return -((p - floor(p)) - float2(0.5, 0.5)); }
// exp2(scale * |pos|^2) (Lottes' 'shape' = 2)
float Gaus(float pos, float scale) { return exp2(scale * pos * pos); }

float3 Horz3(float2 pos, float off)
{
    float3 b = CrtFetch(pos, float2(-1.0, off));
    float3 c = CrtFetch(pos, float2(0.0, off));
    float3 d = CrtFetch(pos, float2(1.0, off));
    float dst = CrtDist(pos).x;
    float wb = Gaus(dst - 1.0, HARD_PIX);
    float wc = Gaus(dst + 0.0, HARD_PIX);
    float wd = Gaus(dst + 1.0, HARD_PIX);
    return (b * wb + c * wc + d * wd) / (wb + wc + wd);
}

float3 Horz5(float2 pos, float off)
{
    float3 a = CrtFetch(pos, float2(-2.0, off));
    float3 b = CrtFetch(pos, float2(-1.0, off));
    float3 c = CrtFetch(pos, float2(0.0, off));
    float3 d = CrtFetch(pos, float2(1.0, off));
    float3 e = CrtFetch(pos, float2(2.0, off));
    float dst = CrtDist(pos).x;
    float wa = Gaus(dst - 2.0, HARD_PIX);
    float wb = Gaus(dst - 1.0, HARD_PIX);
    float wc = Gaus(dst + 0.0, HARD_PIX);
    float wd = Gaus(dst + 1.0, HARD_PIX);
    float we = Gaus(dst + 2.0, HARD_PIX);
    return (a * wa + b * wb + c * wc + d * wd + e * we) / (wa + wb + wc + wd + we);
}

float3 Horz7(float2 pos, float off)
{
    float3 a = CrtFetch(pos, float2(-3.0, off));
    float3 b = CrtFetch(pos, float2(-2.0, off));
    float3 c = CrtFetch(pos, float2(-1.0, off));
    float3 d = CrtFetch(pos, float2(0.0, off));
    float3 e = CrtFetch(pos, float2(1.0, off));
    float3 f = CrtFetch(pos, float2(2.0, off));
    float3 g = CrtFetch(pos, float2(3.0, off));
    float dst = CrtDist(pos).x;
    float wa = Gaus(dst - 3.0, HARD_BLOOM_PIX);
    float wb = Gaus(dst - 2.0, HARD_BLOOM_PIX);
    float wc = Gaus(dst - 1.0, HARD_BLOOM_PIX);
    float wd = Gaus(dst + 0.0, HARD_BLOOM_PIX);
    float we = Gaus(dst + 1.0, HARD_BLOOM_PIX);
    float wf = Gaus(dst + 2.0, HARD_BLOOM_PIX);
    float wg = Gaus(dst + 3.0, HARD_BLOOM_PIX);
    return (a * wa + b * wb + c * wc + d * wd + e * we + f * wf + g * wg) / (wa + wb + wc + wd + we + wf + wg);
}

float HardScan() { return -2.0 - 10.0 * uParams.x; } // strength 40% -> -6; Lottes' default -8 is ~60%
float Scan(float2 pos, float off) { return Gaus(CrtDist(pos).y + off, HardScan()); }
float BloomScan(float2 pos, float off) { return Gaus(CrtDist(pos).y + off, HARD_BLOOM_SCAN); }

float3 Tri(float2 pos)
{
    float3 a = Horz3(pos, -1.0);
    float3 b = Horz5(pos, 0.0);
    float3 c = Horz3(pos, 1.0);
    return a * Scan(pos, -1.0) + b * Scan(pos, 0.0) + c * Scan(pos, 1.0);
}

float3 Bloom(float2 pos)
{
    float3 a = Horz5(pos, -2.0);
    float3 b = Horz7(pos, -1.0);
    float3 c = Horz7(pos, 0.0);
    float3 d = Horz7(pos, 1.0);
    float3 e = Horz5(pos, 2.0);
    return a * BloomScan(pos, -2.0) + b * BloomScan(pos, -1.0) + c * BloomScan(pos, 0.0) + d * BloomScan(pos, 1.0) + e * BloomScan(pos, 2.0);
}

// barrel distortion: screen position (0..1) -> picture position (0..1); outside 0..1 = beyond the tube edge
float2 Warp(float2 pos, float amount)
{
    pos = pos * 2.0 - float2(1.0, 1.0);
    pos *= float2(1.0 + (pos.y * pos.y) * WARP_X * amount, 1.0 + (pos.x * pos.x) * WARP_Y * amount);
    return pos * 0.5 + float2(0.5, 0.5);
}

// aperture grille: vertical R/G/B stripes, one output pixel each
float3 Mask(float2 px)
{
    float3 m = float3(MASK_DARK, MASK_DARK, MASK_DARK);
    float x = frac(floor(px.x) * (1.0 / 3.0) + 0.1);
    if (x < 0.333) m.r = MASK_LIGHT; else if (x < 0.666) m.g = MASK_LIGHT; else m.b = MASK_LIGHT;
    return m;
}

float3 Crt(float2 uv)
{
    float2 pos = Warp(uv, uParams.y);
    if (pos.x < 0.0 || pos.y < 0.0 || pos.x > 1.0 || pos.y > 1.0) return float3(0.0, 0.0, 0.0);
    float3 c = Tri(pos) + Bloom(pos) * BLOOM_AMOUNT;
    float k = uOutSize.y / uSrcRect.w;
    float3 mask = lerp(float3(1.0, 1.0, 1.0), Mask(uv * uOutSize.xy), saturate(k - 2.0));
    return ToSrgb(saturate(c * mask));
}

// ---------------------------------------------------------------------------------------------------------------------
// Overlay pass (Lua drawing, FPS counter): premultiplied colours at output resolution, one texel per pixel. uSrcRect is
// the picture rectangle in the view and uOutSize the view size; with CRT curvature the part over the picture is warped
// like the picture so drawings stay on the things they mark.
float4 OverlayPixel(float2 uv)
{
    float2 px = uv * uOutSize.xy;
    if (uParams.y > 0.0)
    {
        float2 d = (px - uSrcRect.xy) / uSrcRect.zw;
        if (d.x >= 0.0 && d.y >= 0.0 && d.x <= 1.0 && d.y <= 1.0)
        {
            d = Warp(d, uParams.y);
            if (d.x < 0.0 || d.y < 0.0 || d.x > 1.0 || d.y > 1.0) return float4(0.0, 0.0, 0.0, 0.0);
            px = uSrcRect.xy + d * uSrcRect.zw;
        }
    }
    float2 c = clamp(floor(px), float2(0.0, 0.0), uOutSize.xy - float2(1.0, 1.0));
    return FETCH(int2(c));
}

float4 FilterMain(float2 uv)
{
#if FILTER == 9
    return OverlayPixel(uv);
#elif FILTER == 0
    return float4(FetchCropped(SrcPos(uv)).rgb, 1.0);
#elif FILTER == 1
    return float4(Bilinear(SrcPos(uv)), 1.0);
#elif FILTER == 2
    return float4(Scanlines(uv), 1.0);
#elif FILTER == 3
    return float4(Crt(uv), 1.0);
#else
    return float4(SharpBilinear(uv), 1.0);
#endif
}
