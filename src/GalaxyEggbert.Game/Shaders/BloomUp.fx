// The glow: twice the size, a 3x3 tent of the level below, added to what the level above holds. From the original's GLSL (UltraFinish.cpp), by hand.
#include "Ultra.fxh"
float uWeight;

float3 At(float x, float y) { return Bilinear(uTexture, TexCoord + float2(x, y) / uSize, uSize).rgb; }

void PixelMain()
{
    float3 sum = At(0.0, 0.0) * 4.0;
    sum += (At(1.0, 0.0) + At(-1.0, 0.0) + At(0.0, 1.0) + At(0.0, -1.0)) * 2.0;
    sum += At(1.0, 1.0) + At(-1.0, -1.0) + At(1.0, -1.0) + At(-1.0, 1.0);
    FragColor = float4(sum / 16.0 * uWeight, 1.0);
}
