// Exposed, the glow added, ACES (Hill's fit), back to display colour, graded by the world's table, the corners a little darker; the reflections and the air first. From the original's GLSL (UltraFinish.cpp), by hand.
#include "Ultra.fxh"
sampler2D uBloom : register(s1);
sampler2D uExposure : register(s2);
sampler2D uGrade : register(s3);
sampler2D uReflection : register(s4); // rgb, weight
sampler2D uOcclusion : register(s5);  // shown by GALAXY_ULTRA_DEBUG 6, 7
sampler2D uAir : register(s6);        // half the size: rgb scattered in, a left through
float2 uBloomSize;
float2 uAirSize;
float uBloomStrength;
float uDebug;

float3 Aces(float3 v)
{
    v = float3(dot(v, float3(0.59719, 0.35458, 0.04823)), dot(v, float3(0.07600, 0.90834, 0.01566)), dot(v, float3(0.02840, 0.13383, 0.83777)));
    v = (v * (v + 0.0245786) - 0.000090537) / (v * (0.983729 * v + 0.4329510) + 0.238081);
    v = float3(dot(v, float3(1.60475, -0.53108, -0.07367)), dot(v, float3(-0.10208, 1.10813, -0.00605)), dot(v, float3(-0.00327, -0.07276, 1.07602)));
    return saturate(v);
}
// The table is a texture of ours, not a picture drawn: its first row is the first in both.
float3 Grade(float3 c)
{
    const float n = 32.0;
    float slice = c.b * (n - 1.0);
    float s0 = floor(slice);
    float s1 = min(s0 + 1.0, n - 1.0);
    float2 uv = float2((c.r * (n - 1.0) + 0.5) / (n * n), (c.g * (n - 1.0) + 0.5) / n);
    return lerp(tex2Dlod(uGrade, float4(uv + float2(s0 / n, 0.0), 0.0, 0.0)).rgb, tex2Dlod(uGrade, float4(uv + float2(s1 / n, 0.0), 0.0, 0.0)).rgb, slice - s0);
}
bool Shown(float what) { return abs(uDebug - what) < 0.5; }

void PixelMain()
{
    float2 at = floor(TexCoord * uSize);
    float3 c = Linear(Fetch(uTexture, at, uSize).rgb);
    float4 reflection = Fetch(uReflection, at, uSize);
    c = lerp(c, Linear(reflection.rgb), saturate(reflection.a));
    float4 air = Bilinear(uAir, TexCoord, uAirSize);
    c = c * air.a + air.rgb;
    float exposure = tex2Dlod(uExposure, float4(0.5, 0.5, 0.0, 0.0)).r;
    if (Shown(3.0)) exposure = 1.35;
    float3 hdr = c * exposure + (Shown(2.0) ? 0.0 : Bilinear(uBloom, TexCoord, uBloomSize).rgb * uBloomStrength);
    float3 display = pow(min(Aces(hdr) / 0.79, 1.0), 1.0 / 2.2);
    if (!Shown(1.0)) display = Grade(display);
    if (Shown(4.0)) display = pow(c, 1.0 / 2.2);
    if (Shown(5.0)) display = exposure / 3.0;
    if (Shown(6.0)) display = Fetch(uOcclusion, at, uSize).r;
    if (Shown(7.0)) display = Fetch(uOcclusion, at, uSize).g;
    if (Shown(8.0)) display = reflection.a;
    if (Shown(9.0)) display = air.rgb * 4.0;
    float2 d = TexCoord - 0.5;
    display *= 1.0 - dot(d, d) * 0.35;
    FragColor = float4(saturate(display), 1.0);
}
