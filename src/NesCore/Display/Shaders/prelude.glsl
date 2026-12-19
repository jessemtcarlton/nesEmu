// OpenGL ES 3.00 fragment prelude for filters.fxh ("#version" and FILTER are prepended by ShaderSources).
precision highp float;
precision highp int;
uniform vec4 uSrcRect;
uniform vec4 uTexSize;
uniform vec4 uOutSize;
uniform vec4 uParams;
uniform vec4 uOrient;
uniform highp sampler2D uSrc;
in vec2 vUv;
out vec4 fragColor;
#define float2 vec2
#define float3 vec3
#define float4 vec4
#define int2 ivec2
#define lerp mix
#define frac fract
#define saturate(x) clamp((x), 0.0, 1.0)
#define FETCH(p) texelFetch(uSrc, (p), 0)
#define TEX_LINEAR(uv) texture(uSrc, (uv))
