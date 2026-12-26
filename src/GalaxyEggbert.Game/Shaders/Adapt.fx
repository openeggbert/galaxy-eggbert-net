// The exposure the picture wants (half of the way to mid grey: night stays night), followed over time. From the original's GLSL (UltraFinish.cpp), by hand.
#include "Ultra.fxh"
sampler2D uPrevious : register(s1);
float uRate;

void PixelMain()
{
    float mean = exp(tex2Dlod(uTexture, float4(0.5, 0.5, 0.0, 0.0)).r);
    float target = clamp(1.35 * sqrt(0.17 / max(mean, 0.001)), 0.85, 1.8);
    float previous = tex2Dlod(uPrevious, float4(0.5, 0.5, 0.0, 0.0)).r;
    FragColor = float4(uRate >= 1.0 ? target : lerp(previous, target, uRate), 0.0, 0.0, 1.0);
}
