// The glow: half the size, a binomial 4x4. From the original's GLSL (UltraFinish.cpp), by hand.
#include "Ultra.fxh"
static const float kWeights[4] = { 1.0, 3.0, 3.0, 1.0 };

void PixelMain()
{
    float2 base = floor(TexCoord * uSize - 1.0);
    float3 sum = 0.0;
    [unroll] for (int y = 0; y < 4; ++y)
        [unroll] for (int x = 0; x < 4; ++x) sum += Fetch(uTexture, base + float2(x, y), uSize).rgb * (kWeights[x] * kWeights[y]);
    FragColor = float4(sum / 64.0, 1.0);
}
