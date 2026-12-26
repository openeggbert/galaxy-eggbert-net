// Ambient occlusion (r: twelve rays over the hemisphere, a turn per pixel) and the sun's contact shadow (g: a march towards the sun). From the original's GLSL (UltraFinish.cpp), by hand.
#include "UltraGeometry.fxh"
float3 uSunView; // the way to the sun, in view space
float3 uUpView;  // the world's up, in view space

float4 At(float2 uv) { return Fetch(uTexture, floor(uv * uSize), uSize); }

void PixelMain()
{
    float4 g = Fetch(uTexture, floor(FragCoord), uSize);
    float2 uv = (floor(FragCoord) + 0.5) / uSize;
    float3 p = ViewAt(uv, g.b);
    float3 n = OctDecode(g.rg);
    float noise = Noise(FragCoord);
    float3 t = normalize(abs(n.y) < 0.99 ? cross(n, float3(0.0, 1.0, 0.0)) : cross(n, float3(1.0, 0.0, 0.0)));
    float3 b = cross(n, t);
    float angle = noise * 6.2831853;
    t = t * cos(angle) + b * sin(angle);
    b = cross(n, t);
    const float radius = 0.7;
    float occluded = 0.0;
    for (int i = 0; i < 12; ++i)
    {
        float fi = (float)i;
        float r = (fi + 0.5) / 12.0;
        float phi = fi * 2.3999632;
        float3 dir = t * (cos(phi) * sqrt(r)) + b * (sin(phi) * sqrt(r)) + n * sqrt(1.0 - r);
        float3 s = p + n * 0.03 + dir * (radius * lerp(0.2, 1.0, frac(fi * 0.618034 + noise)));
        float2 suv = Project(s);
        float d = At(suv).b;
        float diff = -s.z - d;
        if (!Outside(suv) && d > 0.0 && diff > 0.02) occluded += 1.0 - smoothstep(radius * 0.5, radius * 1.5, diff);
    }
    float ao = pow(saturate(1.0 - occluded / 12.0), 1.4);
    float contact = 1.0;
    // On what faces up only: on walls seen edge on and on round bodies the march finds their own surface again.
    if (dot(n, uSunView) > 0.2 && dot(n, uUpView) > 0.6 && g.b < 40.0)
    {
        // Thin occluders only (a tenth of a block), nearer the camera than the point itself, and turned another way.
        const float step = 0.04;
        float travelled = step * (1.0 + noise * 0.5);
        float going = 1.0;
        [loop] for (int i = 0; i < 16; ++i)
        {
            float3 q = p + n * 0.04 + uSunView * travelled;
            float2 quv = Project(q);
            float4 h = At(quv);
            float d = h.b;
            float behind = -q.z - d;
            if (Outside(quv)) going = 0.0;
            if (going > 0.5 && d > 0.0 && d < g.b - 0.02 && behind > 0.02 && behind < 0.06 && dot(OctDecode(h.rg), n) < 0.85)
            {
                contact = lerp(0.5, 1.0, travelled / 0.6);
                going = 0.0;
            }
            travelled += step;
        }
        contact = lerp(contact, 1.0, smoothstep(25.0, 40.0, g.b));
    }
    FragColor = g.b <= 0.0 ? 1.0 : float4(ao, contact, 0.0, 1.0);
}
