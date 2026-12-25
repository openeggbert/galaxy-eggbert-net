// The shadow map: the cutouts, whose clear texels throw no shadow. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

float4x4 World;
float4x4 View;
float4x4 Projection;
sampler2D uTexture : register(s0);

static float vDepth;
static float2 vUv;
static float4 gl_Position;
static float4 FragColor;
static float3 aPosition;
static float4 aColor;
static float2 aTexCoord;

void VertexMain()
{
    gl_Position = mul(mul(mul(float4(aPosition, 1.0), World), View), Projection);
    vDepth = gl_Position.z / gl_Position.w;
    vUv = aTexCoord;
}

float4 PackDepth(float depth)
{
    float4 e = frac(clamp(depth, 0.0, 0.999999) * float4(1.0, 255.0, 65025.0, 16581375.0));
    return e - e.yzww * float4(1.0 / 255.0, 1.0 / 255.0, 1.0 / 255.0, 0.0);
}

void PixelMain()
{
    if (tex2D(uTexture, vUv).a < 0.5) discard;
    FragColor = PackDepth(vDepth);
}

void VS(float3 aPosition_ : POSITION0, float4 aColor_ : COLOR0, float2 aTexCoord_ : TEXCOORD0, out float4 position_ : POSITION0, out float vDepth_ : TEXCOORD0, out float2 vUv_ : TEXCOORD1)
{
    aPosition = aPosition_;
    aColor = aColor_;
    aTexCoord = aTexCoord_;
    VertexMain();
    position_ = gl_Position;
    vDepth_ = vDepth;
    vUv_ = vUv;
}

float4 PS(float vDepth_ : TEXCOORD0, float2 vUv_ : TEXCOORD1) : COLOR0
{
    vDepth = vDepth_;
    vUv = vUv_;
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
