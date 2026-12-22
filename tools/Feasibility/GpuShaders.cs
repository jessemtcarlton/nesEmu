namespace Feasibility;

/// <summary>HLSL (cs_5_0) for the GPU render stubs.</summary>
static class GpuShaders
{
    /// <summary>
    /// Triangles, in submission order per pixel: a bin pass sets one bit per (8x8 tile, triangle) for the tiles a
    /// triangle's bounding box touches; the raster pass runs one 8x8 group per tile, each thread one pixel, walking the set
    /// bits in order and blending into a register, so the result is the same as drawing the triangles one after another (what
    /// an emulator needs; no atomics on colour). RDP: 16-bit RGBA5551 + bilinear; otherwise GS: 32-bit, point sampled.
    /// Macros: W, H, TILESX, COUNT, WORDS, RDP.
    /// </summary>
    public const string Triangles = """
        RWStructuredBuffer<float> Tris : register(u0);
        RWStructuredBuffer<uint> Tex : register(u1);
        RWStructuredBuffer<uint> Fb : register(u2);
        RWStructuredBuffer<uint> Zb : register(u3);
        RWStructuredBuffer<uint> Bins : register(u4);

        [numthreads(64, 1, 1)]
        void Bin(uint3 id : SV_DispatchThreadID)
        {
            uint t = id.x;
            if (t >= COUNT) return;
            uint o = t * 30;
            float x0 = Tris[o], y0 = Tris[o + 1], x1 = Tris[o + 10], y1 = Tris[o + 11], x2 = Tris[o + 20], y2 = Tris[o + 21];
            int tx0 = max(0, (int)floor(min(x0, min(x1, x2))) / 8), tx1 = min(TILESX - 1, (int)ceil(max(x0, max(x1, x2))) / 8);
            int ty0 = max(0, (int)floor(min(y0, min(y1, y2))) / 8), ty1 = min((H + 7) / 8 - 1, (int)ceil(max(y0, max(y1, y2))) / 8);
            for (int ty = ty0; ty <= ty1; ty++)
                for (int tx = tx0; tx <= tx1; tx++)
                    InterlockedOr(Bins[(ty * TILESX + tx) * WORDS + t / 32], 1u << (t % 32));
        }

        uint Blend(uint s, uint d, uint a)
        {
        #if RDP
            int3 sc = int3((s >> 11) & 31, (s >> 6) & 31, (s >> 1) & 31), dc = int3((d >> 11) & 31, (d >> 6) & 31, (d >> 1) & 31);
            int3 r = dc + (((sc - dc) * (int)a) >> 8);
            return (uint)(r.x << 11 | r.y << 6 | r.z << 1 | 1);
        #else
            int3 sc = int3(s & 255, (s >> 8) & 255, (s >> 16) & 255), dc = int3(d & 255, (d >> 8) & 255, (d >> 16) & 255);
            int3 r = dc + (((sc - dc) * (int)a) >> 8);
            return (uint)(r.x | r.y << 8 | r.z << 16) | 0xFF000000;
        #endif
        }

        void Shade(uint t, float px, float py, inout uint color, inout uint z)
        {
            uint o = t * 30;
            float3 a = float3(Tris[o], Tris[o + 1], 0), b = float3(Tris[o + 10], Tris[o + 11], 0), c = float3(Tris[o + 20], Tris[o + 21], 0);
            float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            if (area == 0) return;
            float e0 = (c.x - b.x) * (py - b.y) - (c.y - b.y) * (px - b.x);
            float e1 = (a.x - c.x) * (py - c.y) - (a.y - c.y) * (px - c.x);
            float e2 = (b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x);
            if (area < 0) { e0 = -e0; e1 = -e1; e2 = -e2; area = -area; }
            if (e0 < 0 || e1 < 0 || e2 < 0) return;
            float b0 = e0 / area, b1 = e1 / area, b2 = 1 - b0 - b1;
        #if RDP
            uint nz = (uint)((b0 * Tris[o + 2] + b1 * Tris[o + 12] + b2 * Tris[o + 22]) * 65535);
        #else
            uint nz = (uint)((b0 * Tris[o + 2] + b1 * Tris[o + 12] + b2 * Tris[o + 22]) * 16777215);
        #endif
            if (nz >= z) return;
            float iw0 = 1 / Tris[o + 3], iw1 = 1 / Tris[o + 13], iw2 = 1 / Tris[o + 23];
            float rw = 1 / (b0 * iw0 + b1 * iw1 + b2 * iw2);
            float u = (b0 * Tris[o + 4] * iw0 + b1 * Tris[o + 14] * iw1 + b2 * Tris[o + 24] * iw2) * rw;
            float v = (b0 * Tris[o + 5] * iw0 + b1 * Tris[o + 15] * iw1 + b2 * Tris[o + 25] * iw2) * rw;
            float4 shade = b0 * float4(Tris[o + 6], Tris[o + 7], Tris[o + 8], Tris[o + 9])
                + b1 * float4(Tris[o + 16], Tris[o + 17], Tris[o + 18], Tris[o + 19])
                + b2 * float4(Tris[o + 26], Tris[o + 27], Tris[o + 28], Tris[o + 29]);
        #if RDP
            int ui = (int)(u * 256), vi = (int)(v * 256), fu = ui & 255, fv = vi & 255;
            int tx = (ui >> 8) & 31, ty = (vi >> 8) & 31, tx1 = (tx + 1) & 31, ty1 = (ty + 1) & 31;
            uint t00 = Tex[ty * 32 + tx], t01 = Tex[ty * 32 + tx1], t10 = Tex[ty1 * 32 + tx], t11 = Tex[ty1 * 32 + tx1];
            int3 c00 = int3((t00 >> 11) & 31, (t00 >> 6) & 31, (t00 >> 1) & 31), c01 = int3((t01 >> 11) & 31, (t01 >> 6) & 31, (t01 >> 1) & 31);
            int3 c10 = int3((t10 >> 11) & 31, (t10 >> 6) & 31, (t10 >> 1) & 31), c11 = int3((t11 >> 11) & 31, (t11 >> 6) & 31, (t11 >> 1) & 31);
            int3 top = c00 * 256 + (c01 - c00) * fu, bottom = c10 * 256 + (c11 - c10) * fu;
            int3 tc = (top * 256 + (bottom - top) * fv) >> 16;
            int3 sc = (tc * (int3)shade.rgb) >> 8;
            uint s = (uint)(sc.x << 11 | sc.y << 6 | sc.z << 1 | 1);
        #else
            uint tex = Tex[(((int)v) & 63) * 64 + (((int)u) & 63)];
            int3 tc = int3(tex & 255, (tex >> 8) & 255, (tex >> 16) & 255);
            int3 sc = (tc * (int3)shade.rgb) >> 8;
            uint s = (uint)(sc.x | sc.y << 8 | sc.z << 16);
        #endif
            color = Blend(s, color, (uint)shade.a);
            z = nz;
        }

        groupshared uint words[64];

        [numthreads(8, 8, 1)]
        void Raster(uint3 gid : SV_GroupID, uint3 tid : SV_GroupThreadID, uint gi : SV_GroupIndex)
        {
            uint tile = gid.y * TILESX + gid.x;
            uint px = gid.x * 8 + tid.x, py = gid.y * 8 + tid.y;
            bool inside = px < W && py < H;
            uint pix = py * W + px;
            uint color = inside ? Fb[pix] : 0, z = inside ? Zb[pix] : 0xFFFFFFFF;
            for (uint base = 0; base < WORDS; base += 64)
            {
                GroupMemoryBarrierWithGroupSync();
                words[gi] = base + gi < WORDS ? Bins[tile * WORDS + base + gi] : 0;
                GroupMemoryBarrierWithGroupSync();
                for (uint w = 0; w < 64; w++)
                {
                    uint m = words[w];
                    while (m != 0)
                    {
                        uint b = firstbitlow(m);
                        m &= m - 1;
                        if (inside) Shade((base + w) * 32 + b, px + 0.5, py + 0.5, color, z);
                    }
                }
            }
            if (inside) { Fb[pix] = color; Zb[pix] = z; }
        }
        """;

    /// <summary>
    /// Forward-mapped quads, one thread per (primitive, line): VDP1 lines between the A-D and B-C edges, or 3DO CEL source
    /// rows. Each pixel is written with InterlockedMax of (primitive + 1) &lt;&lt; 16 | colour, so the last primitive wins as
    /// in drawing order; that is exact for opaque pixels only (half-transparency and PIXC blending would need the tile
    /// approach above). Macros: W, H, COUNT, LINES, CEL, SRC (CEL source size).
    /// </summary>
    public const string Quads = """
        RWStructuredBuffer<float> Prims : register(u0);
        RWStructuredBuffer<uint> Tex : register(u1);
        RWStructuredBuffer<uint> Fb : register(u2);

        [numthreads(64, 1, 1)]
        void Lines(uint3 id : SV_DispatchThreadID)
        {
            uint prim = id.x / LINES, l = id.x % LINES;
            if (prim >= COUNT) return;
            uint o = prim * 8;
            uint key = (prim + 1) << 16;
        #if CEL
            // x0, y0, hdx, hdy (vdx = -hdy, vdy = hdx)
            if (l >= SRC) return;
            float hdx = Prims[o + 2], hdy = Prims[o + 3];
            float x = Prims[o] + l * -hdy, y = Prims[o + 1] + l * hdx;
            for (uint c = 0; c < SRC; c++)
            {
                uint texel = Tex[l * SRC + c] & 0xFFFF;
                int ix = (int)x, iy = (int)y;
                if (texel != 0 && ix >= 0 && iy >= 0 && ix < W && iy < H) InterlockedMax(Fb[iy * W + ix], key | texel);
                x += hdx;
                y += hdy;
            }
        #else
            float ax = Prims[o], ay = Prims[o + 1], bx = Prims[o + 2], by = Prims[o + 3];
            float cx = Prims[o + 4], cy = Prims[o + 5], dx = Prims[o + 6], dy = Prims[o + 7];
            uint lines = (uint)max(max(abs(dx - ax), abs(dy - ay)), max(abs(cx - bx), abs(cy - by))) + 1;
            if (l >= lines) return;
            float t = l / (float)lines;
            float px = ax + (dx - ax) * t, py = ay + (dy - ay) * t, qx = bx + (cx - bx) * t, qy = by + (cy - by) * t;
            uint trow = (uint)(t * 32) * 32;
            uint steps = (uint)max(abs(qx - px), abs(qy - py)) + 1;
            float sx = (qx - px) / steps, sy = (qy - py) / steps, su = 32.0 / steps;
            float x = px, y = py, u = 0;
            for (uint s = 0; s < steps; s++)
            {
                int ix = (int)x, iy = (int)y;
                uint texel = Tex[trow + (((int)u) & 31)] & 0xFFFF;
                if (texel != 0 && ix >= 0 && iy >= 0 && ix < W && iy < H) InterlockedMax(Fb[iy * W + ix], key | texel);
                x += sx;
                y += sy;
                u += su;
            }
        #endif
        }
        """;
}
