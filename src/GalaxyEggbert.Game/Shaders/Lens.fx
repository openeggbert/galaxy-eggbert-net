// The last touches, onto the screen: the far scenery out of focus, the camera's own motion blurred, film grain. From the original's GLSL (UltraFinish.cpp), by hand.
#include "UltraGeometry.fxh"
sampler2D uGeometry : register(s1);
float4x4 uInvView;
float4x4 uPrevViewProj;
float4 uFocus;  // the focus distance, the sharp range beyond it, the most blur (pixels), on
float2 uMotion; // the shutter (fraction of a frame), on
float uGrain;

float DepthAt(float2 uv)
{
    float d = Fetch(uGeometry, floor(uv * uSize), uSize).b;
    return d <= 0.0 ? 1000.0 : d;
}
float Blur(float depth) { return uFocus.w * saturate((depth - uFocus.x - uFocus.y) / max(depth, 1.0) * 2.5) * uFocus.z; }

void PixelMain()
{
    float2 uv = TexCoord;
    float depth = DepthAt(uv);
    float3 color = tex2Dlod(uTexture, Place(uv)).rgb;
    // Far only: what Blupi stands in front of stays sharp; nearer pixels are kept out of a farther one's blur.
    float radius = Blur(depth);
    if (radius > 0.5)
    {
        float3 sum = color;
        float total = 1.0;
        [loop] for (int i = 0; i < 12; ++i)
        {
            float r = sqrt(((float)i + 0.5) / 12.0) * radius;
            float a = (float)i * 2.3999632;
            float2 at = uv + float2(cos(a), sin(a)) * r / uSize;
            float w = Blur(DepthAt(at)) >= r * 0.5 ? 1.0 : 0.0;
            sum += tex2Dlod(uTexture, Place(at)).rgb * w;
            total += w;
        }
        color = sum / total;
    }
    if (uMotion.y > 0.5)
    {
        float4 world = mul(float4(ViewAt(uv, depth), 1.0), uInvView);
        float4 previous = mul(float4(world.xyz, 1.0), uPrevViewProj);
#ifdef MGFX
        // MonoGame's compiler misplaces what follows a register that is not read (tools/shaders/check_mgfx.py): read them all.
        previous.w += previous.z * 1e-20;
#endif
        float2 back = previous.xy / previous.w * 0.5 + 0.5;
        float2 velocity = (uv - back) * uMotion.x;
        float pixels = length(velocity * uSize);
        if (pixels > 1.0)
        {
            velocity *= min(1.0, 24.0 / pixels);
            float3 sum = color;
            [loop] for (int i = 1; i < 8; ++i) sum += tex2Dlod(uTexture, Place(uv - velocity * ((float)i / 7.0 - 0.5))).rgb;
            color = sum / 8.0;
        }
    }
    // Film grain: finer in the light.
    float grain = Noise(FragCoord) - 0.5;
    color += grain * uGrain * (1.0 - 0.6 * dot(color, 0.3333));
    FragColor = float4(saturate(color), 1.0);
}
