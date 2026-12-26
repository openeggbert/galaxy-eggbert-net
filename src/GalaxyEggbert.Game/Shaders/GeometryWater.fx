// Ultra: what each pixel shows, the water. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

float4x4 World;
float4x4 View;
float4x4 Projection;
float uReflect;
float uTime;

static float3 vView;
static float3 vWorldPos;
static float4 gl_Position;
static float4 FragColor;
static float3 aPosition;

void VertexMain()
{
    float4 world = mul(float4(aPosition, 1.0), World);
    float4 view = mul(world, View);
    vView = view.xyz;
    vWorldPos = world.xyz;
    gl_Position = mul(view, Projection);
}

float ExactSin(float x)
{
    float k = floor(x * 0.15915494 + 0.5);
    float small = k * 0.00390625;
    float r = ((x - k * 6.28125) - k * 0.001953125) + small * 0.00456136202;
    r = r > 1.5707963 ? 3.1415927 - r : (r < -1.5707963 ? -3.1415927 - r : r);
    float s = r * r;
    return r * (1.0 - s * 0.16666667 * (1.0 - s * 0.05 * (1.0 - s * 0.023809524 * (1.0 - s * 0.013888889 * (1.0 - s * 0.0090909091)))));
}

float2 OctEncode(float3 n)
{
    n /= abs(n.x) + abs(n.y) + abs(n.z);
    float2 s = float2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
    return n.z >= 0.0 ? n.xy : (1.0 - abs(n.yx)) * s;
}
float4 Geometry()
{
    float3 n = normalize(cross(ddx(vView), -ddy(vView)));
    return float4(OctEncode(n), -vView.z, uReflect);
}

float WaveHash(float2 p)
{
    return frac(ExactSin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}
float WaveNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(WaveHash(i), WaveHash(i + float2(1.0, 0.0)), u.x),
               lerp(WaveHash(i + float2(0.0, 1.0)), WaveHash(i + float2(1.0, 1.0)), u.x), u.y);
}
float WaveHeight(float2 p, float t, float detail)
{
    float h = sin(dot(p, float2(0.82, 0.57)) * 1.9 + t * 1.25) * 0.045;
    h += sin(dot(p, float2(-0.43, 0.90)) * 2.7 + t * 1.6) * 0.03;
    h += sin(dot(p, float2(0.97, -0.24)) * 4.1 - t * 2.1) * 0.018;
    h += (WaveNoise(p * 3.1 + float2(t * 0.35, t * 0.21)) - 0.5) * 0.04 * detail;
    h += (WaveNoise(p * 7.3 - float2(t * 0.52, -t * 0.4)) - 0.5) * 0.02 * detail;
    return h;
}
// The surface's normal (world space, up) at p at time t, seen from `distance` blocks away.
float3 WaveNormal(float2 p, float t, float distance)
{
    float detail = clamp(1.0 - distance / 40.0, 0.0, 1.0);
    const float e = 0.03;
    float h = WaveHeight(p, t, detail);
    float2 slope = float2(WaveHeight(p + float2(e, 0.0), t, detail) - h, WaveHeight(p + float2(0.0, e), t, detail) - h) / e;
    slope *= lerp(0.35, 1.0, detail);
    return normalize(float3(-slope.x, 1.0, -slope.y));
}

void PixelMain()
{
    float4 g = Geometry();
    float3 n = normalize(cross(ddx(vView), -ddy(vView)));
    float3 up = mul(float3(0.0, 1.0, 0.0), (float3x3)View);
    float along = dot(n, up);
    if (abs(along) > 0.7)
    {
        float3 waved = mul(WaveNormal(vWorldPos.xz, uTime, -vView.z), (float3x3)View);
        g.xy = OctEncode(normalize(along > 0.0 ? waved : -waved));
    }
    FragColor = g;
}

void VS(float3 aPosition_ : POSITION0, out float4 position_ : POSITION0, out float3 vView_ : TEXCOORD0, out float3 vWorldPos_ : TEXCOORD1)
{
    aPosition = aPosition_;
    VertexMain();
    position_ = gl_Position;
    vView_ = vView;
    vWorldPos_ = vWorldPos;
}

float4 PS(float3 vView_ : TEXCOORD0, float3 vWorldPos_ : TEXCOORD1) : COLOR0
{
    vView = vView_;
    vWorldPos = vWorldPos_;
    PixelMain();
    return FragColor;
}

technique Main
{
    pass Pass0
    {
        VertexShader = compile vs_3_0 VS();
        PixelShader = compile ps_3_0 PS();
    }
}
