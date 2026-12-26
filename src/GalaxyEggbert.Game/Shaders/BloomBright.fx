// The glow: half the size, a binomial 4x4 of the exposed scene, each texel weighted down by its own brightness (Karis), then what is above white. From the original's GLSL (UltraFinish.cpp), by hand.
#include "Ultra.fxh"
sampler2D uExposure : register(s1);
static const float kWeights[4] = { 1.0, 3.0, 3.0, 1.0 };

void PixelMain()
{
    float exposure = tex2Dlod(uExposure, float4(0.5, 0.5, 0.0, 0.0)).r;
    float2 base = floor(TexCoord * uSize - 1.0);
    float3 sum = 0.0;
    float total = 0.0;
    [unroll] for (int y = 0; y < 4; ++y)
        [unroll] for (int x = 0; x < 4; ++x)
        {
            float3 s = Linear(Fetch(uTexture, base + float2(x, y), uSize).rgb) * exposure;
            float weight = kWeights[x] * kWeights[y] / (1.0 + Luminance(s));
            sum += s * weight;
            total += weight;
        }
    float3 c = sum / total;
    float l = Luminance(c);
    const float threshold = 1.0;
    const float knee = 0.5;
    float soft = clamp(l - threshold + knee, 0.0, 2.0 * knee);
    soft = soft * soft / (4.0 * knee + 0.00001);
    FragColor = float4(c * (max(soft, l - threshold) / max(l, 0.00001)), 1.0);
}
