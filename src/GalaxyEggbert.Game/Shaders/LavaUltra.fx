// Ultra: the lava. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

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

void PixelMain()
{
    float4 tex = tex2D(uTexture, vUv);
    float3 n = normalize(vNormal);
    float3 color = ToLinear(Lit(tex.rgb, n));
    float t = uTime;
    float2 q = vWorld.xz * 1.7 + float2(t * 0.11, -t * 0.07);
    float heat = Noise(q) * 0.6 + Noise(q * 2.3 - float2(t * 0.17, t * 0.13)) * 0.4;
    float pulse = 0.5 + 0.5 * sin(t * 2.1 + Noise(vWorld.xz * 0.6) * 6.2831);
    float3 glow = ToLinear(tex.rgb) * (0.6 + 0.5 * pulse);
    glow += float3(1.0, 0.42, 0.06) * smoothstep(0.55, 0.95, heat) * 2.6;
    FragColor = Fogged(float4(ToDisplay(color + glow), tex.a));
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
