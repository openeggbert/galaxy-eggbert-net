// Ultra: the water. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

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
sampler2D uEnv : register(s3); // unit 3: the sky picture, its levels ever softer
float4 uEnvInfo; // repeats, the levels' last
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

float ExactSin(float x)
{
    float k = floor(x * 0.15915494 + 0.5);
    float small = k * 0.00390625;
    float r = ((x - k * 6.28125) - k * 0.001953125) + small * 0.00456136202;
    r = r > 1.5707963 ? 3.1415927 - r : (r < -1.5707963 ? -3.1415927 - r : r);
    float s = r * r;
    return r * (1.0 - s * 0.16666667 * (1.0 - s * 0.05 * (1.0 - s * 0.023809524 * (1.0 - s * 0.013888889 * (1.0 - s * 0.0090909091)))));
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

float3 ToLinear(float3 c) { return pow(max(c, ((float3)(0.0))), ((float3)(2.2))); }
float3 ToDisplay(float3 c) { return pow(max(c, ((float3)(0.0))), ((float3)(1.0 / 2.2))); }
float3 Environment(float3 d, float roughness)
{
    float wide = 6.2831853 / max(1.0, uEnvInfo.x);
    float2 uv = float2(atan2(d.x, -d.z) / wide, 0.5 - asin(clamp(d.y, -1.0, 1.0)) / (wide * 0.75));
    return ToLinear(tex2Dlod(uEnv, float4(uv, 0.0, roughness * uEnvInfo.y)).rgb);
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
    float3 toEye = normalize(uCamera - vWorld);
    float top = clamp(n.y, 0.0, 1.0);
    float detail = clamp(1.0 - vDepth / 40.0, 0.0, 1.0);
    float3 waved = top > 0.5 ? WaveNormal(vWorld.xz, uTime, vDepth) : n;
    bool inside = dot(n, uCamera - vWorld) < 0.0;
    float3 facing = inside ? -waved : waved;
    float nv = max(dot(facing, toEye), 0.0);
    float fresnel = 0.02 + 0.98 * pow(1.0 - nv, 5.0);
    // The body: its colour, the sun through it, the light from around.
    float3 body = water.rgb * ToLinear(((float3)(uLight.x + uLight.y * max(0.0, dot(waved, -uLightDir)))));
    float dance = sin(vWorld.x * 5.3 + uTime * 2.1) * sin(vWorld.z * 4.7 - uTime * 1.7) +
                  sin((vWorld.x - vWorld.z) * 3.1 + uTime * 1.3) * 0.5;
    body *= 1.0 + 0.07 * dance * top * detail;
    float3 color;
    float alpha;
    if (inside)
    {
        // Snell's window: the sky within about 49 degrees of straight up, the water's depth beyond it.
        float window = smoothstep(0.62, 0.72, nv);
        float3 sky = Environment(refract(-toEye, facing, 1.33), 0.2);
        color = lerp(body * 0.55, sky * 0.9 + body * 0.2, window);
        alpha = lerp(0.92, 0.6, window);
    }
    else
    {
        // The sky's reflection, half of Fresnel's: the picture stands farAt off, not over the water (a
        // room's pool would show it through its ceiling); what does stand round it, the screen-space
        // reflections.
        float3 sky = Environment(reflect(-toEye, waved), 0.06);
        color = lerp(body, sky, fresnel * 0.5 * top);
        // The sun's glint: GGX, roughness 0.1, its light 0.75 (UltraLogic.hpp kUltraSun), above white.
        float3 h = normalize(-uLightDir + toEye);
        float nh = max(dot(waved, h), 0.0);
        float a2 = 0.1 * 0.1 * 0.1 * 0.1;
        float d = nh * nh * (a2 - 1.0) + 1.0;
        color += float3(1.0, 0.97, 0.9) * (a2 / (3.14159 * d * d)) * 0.3 * fresnel * max(0.0, dot(waved, -uLightDir)) * top;
        // Clear looked down into, hiding what lies in it at a glancing view.
        alpha = clamp(lerp(water.a * 1.2, 1.0, fresnel * 0.85), 0.0, 1.0);
    }
    FragColor = Fogged(float4(ToDisplay(color), alpha));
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
