// Temporal anti-aliasing: this frame's pixel blended with the last one's at the same point of the world, held within the colours round it. From the original's GLSL (UltraFinish.cpp), by hand.
#include "UltraGeometry.fxh"
sampler2D uHistory : register(s1);  // the last result (bilinear)
sampler2D uGeometry : register(s2);
float4x4 uInvView;
float4x4 uPrevViewProj;
float uHistoryValid;

void PixelMain()
{
    float2 at = floor(TexCoord * uSize);
    float3 current = Fetch(uTexture, at, uSize).rgb;
    float3 low = current;
    float3 high = current;
    for (int y = -1; y <= 1; ++y)
        for (int x = -1; x <= 1; ++x)
        {
            float3 c = Fetch(uTexture, at + float2(x, y), uSize).rgb;
            low = min(low, c);
            high = max(high, c);
        }
    float depth = Fetch(uGeometry, at, uSize).b;
    if (depth <= 0.0) depth = 1000.0;
    float2 uv = (at + 0.5) / uSize;
    float4 world = mul(float4(ViewAt(uv, depth), 1.0), uInvView);
    float4 previous = mul(float4(world.xyz, 1.0), uPrevViewProj);
#ifdef MGFX
    // MonoGame's compiler misplaces what follows a register that is not read (tools/shaders/check_mgfx.py): read them all.
    previous.w += previous.z * 1e-20;
#endif
    float2 back = previous.xy / previous.w * 0.5 + 0.5;
    float valid = uHistoryValid * (back.x > 0.0 && back.y > 0.0 && back.x < 1.0 && back.y < 1.0 ? 1.0 : 0.0);
    float3 history = clamp(tex2Dlod(uHistory, Place(back)).rgb, low, high);
    FragColor = float4(lerp(current, history, 0.88 * valid), 1.0);
}
