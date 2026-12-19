// Direct3D 11 (shader model 4.0) prelude for filters.fxh. FILTER is defined by the compiler call.
cbuffer Params : register(b0)
{
    float4 uSrcRect;
    float4 uTexSize;
    float4 uOutSize;
    float4 uParams;
    float4 uOrient;
};
Texture2D<float4> tSrc : register(t0);
SamplerState sLinear : register(s0);
#define FETCH(p) tSrc.Load(int3((p), 0))
#define TEX_LINEAR(uv) tSrc.SampleLevel(sLinear, (uv), 0.0)

struct VsOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

// full-viewport quad from the vertex id (4-vertex triangle strip, no vertex buffer)
VsOut VSMain(uint id : SV_VertexID)
{
    VsOut o;
    float2 t = float2((float)(id & 1), (float)(id >> 1));
    o.uv = t;
    o.pos = float4(t.x * 2.0 - 1.0, 1.0 - t.y * 2.0, 0.0, 1.0);
    return o;
}
