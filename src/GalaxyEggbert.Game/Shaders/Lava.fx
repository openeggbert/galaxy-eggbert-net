// The lava. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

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

void PixelMain()
{
    float4 tex = tex2D(uTexture, vUv);
    float3 n = normalize(vNormal);
    float3 color = Lit(tex.rgb, n);
    float t = uTime;
    float2 q = vWorld.xz * 1.7 + float2(t * 0.11, -t * 0.07);
    float heat = Noise(q) * 0.6 + Noise(q * 2.3 - float2(t * 0.17, t * 0.13)) * 0.4;
    float pulse = 0.5 + 0.5 * sin(t * 2.1 + Noise(vWorld.xz * 0.6) * 6.2831);
    color += tex.rgb * (0.08 + 0.1 * pulse);
    color += float3(1.0, 0.55, 0.12) * smoothstep(0.62, 0.95, heat) * 0.45;
    FragColor = Fogged(float4(min(color, ((float3)(1.0))), tex.a));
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
