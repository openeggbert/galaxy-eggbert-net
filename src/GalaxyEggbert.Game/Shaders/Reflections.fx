// Screen-space reflections: the view reflected off each mirror pixel, marched through the depth in growing steps, the crossing refined by halving. From the original's GLSL (UltraFinish.cpp), by hand.
#include "UltraGeometry.fxh"
sampler2D uGeometry : register(s1);

float DepthAt(float2 uv) { return Fetch(uGeometry, floor(uv * uSize), uSize).b; }

void PixelMain()
{
    float2 at = floor(FragCoord);
    float4 g = Fetch(uGeometry, at, uSize);
    FragColor = 0.0;
    if (g.a >= 0.01 && g.b > 0.0)
    {
        float3 p = ViewAt((at + 0.5) / uSize, g.b);
        float3 n = OctDecode(g.rg);
        float3 v = normalize(-p);
        float3 r = reflect(-v, n);
        float stepLength = 0.25;
        float t = stepLength * (0.5 + Noise(FragCoord));
        float going = 1.0;
        float lo = 0.0;
        float hi = 0.0;
        [loop] for (int i = 0; i < 40; ++i)
        {
            if (going > 0.5)
            {
                float3 q = p + r * t;
                float2 quv = Project(q);
                float d = DepthAt(quv);
                float behind = -q.z - d;
                if (q.z > -0.05 || Outside(quv)) going = 0.0;
                else if (d > 0.0 && behind > 0.0 && behind < stepLength * 1.5 + 0.15)
                {
                    lo = t - stepLength;
                    hi = t;
                    going = 0.0;
                }
                t += stepLength;
                stepLength *= 1.12;
            }
        }
        if (hi > 0.0)
        {
            [loop] for (int k = 0; k < 5; ++k)
            {
                float mid = (lo + hi) * 0.5;
                float3 m = p + r * mid;
                if (-m.z - DepthAt(Project(m)) > 0.0) hi = mid;
                else lo = mid;
            }
            float2 huv = Project(p + r * hi);
            float2 edge = min(huv, 1.0 - huv);
            float fade = saturate(min(edge.x, edge.y) * 10.0) * (1.0 - smoothstep(30.0, 60.0, hi));
            float fresnel = 0.02 + 0.98 * pow(1.0 - max(dot(n, v), 0.0), 5.0);
            FragColor = float4(Fetch(uTexture, floor(huv * uSize), uSize).rgb, g.a * fade * lerp(0.25, 1.0, fresnel));
        }
    }
}
