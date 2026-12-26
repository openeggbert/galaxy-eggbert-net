// The exposure: a quarter of the size, the mean of each 4x4 block. From the original's GLSL (UltraFinish.cpp), by hand.
#include "Ultra.fxh"
void PixelMain()
{
    float2 base = floor(FragCoord) * 4.0;
    float sum = 0.0;
    for (int y = 0; y < 4; ++y)
        for (int x = 0; x < 4; ++x) sum += Fetch(uTexture, base + float2(x, y), uSize).r;
    FragColor = float4(sum / 16.0, 0.0, 0.0, 1.0);
}
