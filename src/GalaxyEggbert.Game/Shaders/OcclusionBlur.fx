// The occlusion smoothed along uStep where the surface is the same. From the original's GLSL (UltraFinish.cpp), by hand.
#include "UltraGeometry.fxh"
sampler2D uGeometry : register(s1);
float2 uStep;

void PixelMain()
{
    float2 at = floor(FragCoord);
    float4 g0 = Fetch(uGeometry, at, uSize);
    float d0 = g0.b;
    float3 n0 = OctDecode(g0.rg);
    float2 sum = 0.0;
    float total = 0.0;
    for (int i = -4; i <= 4; ++i)
    {
        float2 q = at + uStep * i;
        float4 g = Fetch(uGeometry, q, uSize);
        // Turned alike and near in depth (a surface seen edge on changes depth fast from pixel to pixel; its normal does not).
        float w = exp(-(float)(i * i) / 10.0) * pow(max(dot(OctDecode(g.rg), n0), 0.0), 8.0) * exp(-abs(g.b - d0) / (0.1 * d0 + 0.1));
        sum += Fetch(uTexture, q, uSize).rg * w;
        total += w;
    }
    FragColor = float4(sum / max(total, 0.0001), 0.0, 1.0);
}
