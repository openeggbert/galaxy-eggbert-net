// The glow: blurred one way. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

sampler2D uTexture : register(s0);
float2 uStep;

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
    float3 sum = tex2D(uTexture, TexCoord).rgb * 0.227027;
    sum += (tex2D(uTexture, TexCoord + uStep * 1.3846).rgb + tex2D(uTexture, TexCoord - uStep * 1.3846).rgb) * 0.3162162;
    sum += (tex2D(uTexture, TexCoord + uStep * 3.2308).rgb + tex2D(uTexture, TexCoord - uStep * 3.2308).rgb) * 0.0702703;
    FragColor = float4(sum, 1.0);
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
