// The edges smoothed (FXAA). From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

sampler2D uTexture : register(s0);
float2 uTexel;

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

float Luma(float3 c) { return dot(c, float3(0.299, 0.587, 0.114)); }
void PixelMain()
{
    float3 rgbNW = tex2D(uTexture, TexCoord + float2(-1.0, -1.0) * uTexel).rgb;
    float3 rgbNE = tex2D(uTexture, TexCoord + float2(1.0, -1.0) * uTexel).rgb;
    float3 rgbSW = tex2D(uTexture, TexCoord + float2(-1.0, 1.0) * uTexel).rgb;
    float3 rgbSE = tex2D(uTexture, TexCoord + float2(1.0, 1.0) * uTexel).rgb;
    float3 rgbM = tex2D(uTexture, TexCoord).rgb;
    float lumaNW = Luma(rgbNW);
    float lumaNE = Luma(rgbNE);
    float lumaSW = Luma(rgbSW);
    float lumaSE = Luma(rgbSE);
    float lumaM = Luma(rgbM);
    float lumaMin = min(lumaM, min(min(lumaNW, lumaNE), min(lumaSW, lumaSE)));
    float lumaMax = max(lumaM, max(max(lumaNW, lumaNE), max(lumaSW, lumaSE)));
    if (lumaMax - lumaMin < max(0.0312, lumaMax * 0.125))
    {
        FragColor = float4(rgbM, 1.0);
        return;
    }
    float2 dir = float2(-((lumaNW + lumaNE) - (lumaSW + lumaSE)), (lumaNW + lumaSW) - (lumaNE + lumaSE));
    float reduce = max((lumaNW + lumaNE + lumaSW + lumaSE) * (0.25 / 8.0), 1.0 / 128.0);
    float rcpDirMin = 1.0 / (min(abs(dir.x), abs(dir.y)) + reduce);
    dir = clamp(dir * rcpDirMin, ((float2)(-8.0)), ((float2)(8.0))) * uTexel;
    float3 rgbA = 0.5 * (tex2D(uTexture, TexCoord + dir * (1.0 / 3.0 - 0.5)).rgb +
                       tex2D(uTexture, TexCoord + dir * (2.0 / 3.0 - 0.5)).rgb);
    float3 rgbB = rgbA * 0.5 + 0.25 * (tex2D(uTexture, TexCoord - dir * 0.5).rgb +
                                     tex2D(uTexture, TexCoord + dir * 0.5).rgb);
    float lumaB = Luma(rgbB);
    FragColor = float4((lumaB < lumaMin || lumaB > lumaMax) ? rgbA : rgbB, 1.0);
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
