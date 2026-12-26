// The exposure: the scene's mean log luminance in each cell of a 64x64 grid. From the original's GLSL (UltraFinish.cpp), by hand.
#include "Ultra.fxh"
void PixelMain()
{
    float2 cell = uSize / 64.0;
    float2 at = floor(FragCoord);
    float sum = 0.0;
    for (int y = 0; y < 4; ++y)
        for (int x = 0; x < 4; ++x)
        {
            float2 p = (at + (float2(x, y) + 0.5) / 4.0) * cell;
            sum += log(max(Luminance(Linear(Fetch(uTexture, floor(p), uSize).rgb)), 0.0001));
        }
    FragColor = float4(sum / 16.0, 0.0, 0.0, 1.0);
}
