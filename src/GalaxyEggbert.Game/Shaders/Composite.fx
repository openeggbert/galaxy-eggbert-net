// The glow laid over the picture. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

sampler2D uTexture : register(s0);
sampler2D uBloom : register(s1);

static float2 TexCoord;
static float4 gl_Position;
static float4 FragColor;
static float3 aPos;
static float2 aTexCoord;

void VertexMain()
{
    gl_Position = float4(aPos, 1.0);
    TexCoord = aTexCoord;
}

void PixelMain()
{
    float3 scene = tex2D(uTexture, TexCoord).rgb;
    float3 glow = tex2D(uBloom, TexCoord).rgb * 0.9;
    float3 c = 1.0 - (1.0 - scene) * (1.0 - clamp(glow, 0.0, 1.0));
    float grey = dot(c, float3(0.2126, 0.7152, 0.0722));
    c = lerp(((float3)(grey)), c, 1.08);
    float2 d = TexCoord - 0.5;
    c *= 1.0 - dot(d, d) * 0.32;
    FragColor = float4(clamp(c, 0.0, 1.0), 1.0);
}

void VS(float3 aPos_ : POSITION0, float2 aTexCoord_ : TEXCOORD0, out float4 position_ : POSITION0, out float2 TexCoord_ : TEXCOORD0)
{
    aPos = aPos_;
    aTexCoord = aTexCoord_;
    VertexMain();
    position_ = gl_Position;
    TexCoord_ = TexCoord;
}

float4 PS(float2 TexCoord_ : TEXCOORD0) : COLOR0
{
    TexCoord = TexCoord_;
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
