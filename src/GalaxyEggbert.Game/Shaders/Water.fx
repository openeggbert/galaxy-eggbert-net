// The water. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

float4x4 World;
float4x4 View;
float4x4 Projection;
sampler2D uTexture : register(s0);
float3 uLightDir;
float2 uLight; // ambient, diffuse
float3 uCamera;
float3 uFogColor;
float3 uFog; // start, end, on
float3 uSky;
float uTime;
float4 uWater1; // Water1's body: linear colour, clearness (w 0: the tile as it is)
float4 uWater2; // Water2's

static float2 vUv;
static float3 vNormal;
static float3 vWorld;
static float vDepth;
static float4 gl_Position;
static float4 FragColor;
static float3 aPosition;
static float3 aNormal;
static float2 aTexCoord;

void VertexMain()
{
    float4 world = mul(float4(aPosition, 1.0), World);
    float4 view = mul(world, View);
    gl_Position = mul(view, Projection);
    vUv = aTexCoord;
    vNormal = mul(aNormal, (float3x3)World);
    vWorld = world.xyz;
    vDepth = -view.z;
}

float3 Lit(float3 albedo, float3 n)
{
    return albedo * (uLight.x + uLight.y * max(0.0, dot(n, -uLightDir)));
}
float4 Fogged(float4 color)
{
    if (uFog.z > 0.5)
    {
        float f = clamp((vDepth - uFog.x) / max(0.001, uFog.y - uFog.x), 0.0, 1.0);
        color.rgb = lerp(color.rgb, uFogColor * color.a, f);
    }
    return color;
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
float Hash(float2 p)
{
    return frac(ExactSin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}
float Noise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash(i), Hash(i + float2(1.0, 0.0)), u.x), lerp(Hash(i + float2(0.0, 1.0)), Hash(i + float2(1.0, 1.0)), u.x), u.y);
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

float4 WaterBodyLinear()
{
    float2 cell = floor(vUv * float2(20.0, 22.0)); // the padded atlas (TileAtlas.hpp): 20 x 22 tiles
    float icon = cell.y * 20.0 + cell.x;
    float4 body = icon >= 91.5 && icon <= 95.5 ? uWater1 : uWater2;
    if (body.w <= 0.0)
    {
        float4 tex = tex2D(uTexture, vUv);
        return float4(pow(max(tex.rgb, ((float3)(0.0))), ((float3)(2.2))), tex.a);
    }
    return body;
}

void PixelMain()
{
    float4 water = WaterBodyLinear();
    float3 n = normalize(vNormal);
    float top = clamp(n.y, 0.0, 1.0);
    float3 waved = top > 0.5 ? WaveNormal(vWorld.xz, uTime, vDepth) : n;
    float3 toEye = normalize(uCamera - vWorld);
    bool inside = dot(n, uCamera - vWorld) < 0.0;
    float nv = max(dot(inside ? -waved : waved, toEye), 0.0);
    float fresnel = 0.02 + 0.98 * pow(1.0 - nv, 5.0);
    float3 color = Lit(pow(water.rgb, ((float3)(1.0 / 2.2))), waved);
    float2 q = vWorld.xz;
    float t = uTime;
    float dance = sin(q.x * 5.3 + t * 2.1) * sin(q.y * 4.7 - t * 1.7) + sin((q.x - q.y) * 3.1 + t * 1.3) * 0.5;
    color *= 1.0 + 0.06 * dance * top;
    float alpha;
    if (inside)
    {
        color *= 0.75;
        alpha = 0.85;
    }
    else
    {
        color = lerp(color, float3(0.8, 0.9, 1.0) * (uLight.x + uLight.y), fresnel * 0.3 * top);
        float3 halfway = normalize(-uLightDir + toEye);
        color += float3(1.0, 0.97, 0.9) * pow(max(0.0, dot(waved, halfway)), 120.0) * 0.45 * top;
        alpha = clamp(lerp(water.a * 1.2, 1.0, fresnel * 0.85), 0.0, 1.0);
    }
    FragColor = Fogged(float4(color, alpha));
}

void VS(float3 aPosition_ : POSITION0, float3 aNormal_ : NORMAL0, float2 aTexCoord_ : TEXCOORD0, out float4 position_ : POSITION0, out float2 vUv_ : TEXCOORD0, out float3 vNormal_ : TEXCOORD1, out float3 vWorld_ : TEXCOORD2, out float vDepth_ : TEXCOORD3)
{
    aPosition = aPosition_;
    aNormal = aNormal_;
    aTexCoord = aTexCoord_;
    VertexMain();
    position_ = gl_Position;
    vUv_ = vUv;
    vNormal_ = vNormal;
    vWorld_ = vWorld;
    vDepth_ = vDepth;
}

float4 PS(float2 vUv_ : TEXCOORD0, float3 vNormal_ : TEXCOORD1, float3 vWorld_ : TEXCOORD2, float vDepth_ : TEXCOORD3) : COLOR0
{
    vUv = vUv_;
    vNormal = vNormal_;
    vWorld = vWorld_;
    vDepth = vDepth_;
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
