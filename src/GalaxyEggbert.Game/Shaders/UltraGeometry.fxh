// The geometry pass's pixels: the normal in view space (octahedral), the distance along the view (0: nothing, the sky), how much of a mirror.
#include "Ultra.fxh"
float2 uTanHalf; // tan(fov / 2) * aspect, tan(fov / 2)
float uFrame;    // the frame's index: the noise turns with it

float3 OctDecode(float2 e)
{
    float3 n = float3(e, 1.0 - abs(e.x) - abs(e.y));
    if (n.z < 0.0) n.xy = (1.0 - abs(n.yx)) * float2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
    return normalize(n);
}
float3 ViewAt(float2 uv, float depth) { return float3((uv * 2.0 - 1.0) * uTanHalf * depth, -depth); }
float2 Project(float3 p) { return p.xy / (-p.z) / uTanHalf * 0.5 + 0.5; }
// Interleaved gradient noise (Jimenez): even, cheap, a new pattern each frame.
float Noise(float2 p) { return frac(52.9829189 * frac(dot(p + uFrame * 5.588238, float2(0.06711056, 0.00583715)))); }
bool Outside(float2 uv) { return uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0; }
