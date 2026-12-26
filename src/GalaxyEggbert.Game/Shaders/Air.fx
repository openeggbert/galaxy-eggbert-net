// The air (half the size): 20 steps through a height fog, at each the sun's light where the shadow map lets it through, the sky's haze everywhere. From the original's GLSL (UltraFinish.cpp), by hand.
#include "UltraGeometry.fxh"
sampler2D uShadowNear : register(s1);
sampler2D uShadowFar : register(s2);
float4x4 uInvView;
float4x4 uLightNear;
float4x4 uLightFar;
float3 uSunDir;   // the way the sunlight goes (world)
float3 uSunColor; // linear
float3 uFogColor; // linear: the sky's haze
float4 uFogInfo;  // density a block, falloff a block up, the reference height, the shadow map on

float UnpackDepth(float4 c) { return dot(c, float4(1.0, 1.0 / 255.0, 1.0 / 65025.0, 1.0 / 16581375.0)); }
float Lit(sampler2D map, float4x4 light, float3 w, out float inside)
{
    float4 p = mul(float4(w, 1.0), light);
    float3 n = p.xyz / p.w;
    float2 uv = n.xy * 0.5 + 0.5;
    inside = uv.x > 0.0 && uv.y > 0.0 && uv.x < 1.0 && uv.y < 1.0 && n.z < 1.0 ? 1.0 : 0.0;
    float shadow = n.z - 0.003 <= UnpackDepth(tex2Dlod(map, Place(uv))) ? 1.0 : 0.0;
    return inside > 0.5 ? shadow : 1.0;
}
float SunAt(float3 w)
{
    float inside, insideFar;
    float nearAt = Lit(uShadowNear, uLightNear, w, inside);
    float farAt = Lit(uShadowFar, uLightFar, w, insideFar);
    return uFogInfo.w < 0.5 ? 1.0 : (inside > 0.5 ? nearAt : farAt);
}
void PixelMain()
{
    float2 at = clamp(floor(FragCoord * 2.0), 0.0, uSize - 1.0);
    float2 uv = (at + 1.0) / uSize;
    float depth = Fetch(uTexture, at, uSize).b;
    float3 eye = mul(float4(0.0, 0.0, 0.0, 1.0), uInvView).xyz;
    float3 end = mul(float4(ViewAt(uv, min(depth, 100.0)), 1.0), uInvView).xyz;
    float3 ray = end - eye;
    float len = length(ray);
    float3 dir = ray / max(len, 0.0001);
    float stepLength = len / 20.0;
    float jitter = Noise(FragCoord);
    const float g = 0.65;
    float hg = (1.0 - g * g) / pow(1.0 + g * g - 2.0 * g * dot(dir, -uSunDir), 1.5);
    float phase = lerp(0.6, hg, 0.75);
    float3 scattered = 0.0;
    float transmittance = 1.0;
    [loop] for (int i = 0; i < 20; ++i)
    {
        float3 w = eye + dir * (((float)i + jitter) * stepLength);
        float density = uFogInfo.x * exp(-max(w.y - uFogInfo.z, 0.0) * uFogInfo.y);
        float3 light = uSunColor * (SunAt(w) * phase) + uFogColor * 0.6;
        scattered += transmittance * density * stepLength * light;
        transmittance *= exp(-density * stepLength);
    }
    // The sky: its picture is painted with its own air.
    FragColor = depth <= 0.0 ? float4(0.0, 0.0, 0.0, 1.0) : float4(scattered, transmittance);
}
