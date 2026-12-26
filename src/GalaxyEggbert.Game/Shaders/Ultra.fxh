// What Ultra's passes over the whole picture share. The original's are OpenGL's: a picture's first row is its lowest there, the highest here.
// Places and pixels are OpenGL's below (y upwards); only Fetch() and Place() know how the pictures lie.
sampler2D uTexture : register(s0);
float2 uSize;   // the size of uTexture
float2 uTarget; // the size of what is drawn into
static float2 TexCoord;
static float2 FragCoord; // the pixel's middle
static float4 FragColor;

float3 Linear(float3 c) { return pow(max(c, 0.0), 2.2); }
float Luminance(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }
float4 Place(float2 uv) { return float4(uv.x, 1.0 - uv.y, 0.0, 0.0); }
float4 Fetch(sampler2D s, float2 p, float2 size)
{
    p = clamp(p, 0.0, size - 1.0);
    return tex2Dlod(s, Place((p + 0.5) / size));
}
float4 Bilinear(sampler2D s, float2 uv, float2 size)
{
    float2 p = uv * size - 0.5;
    float2 i = floor(p);
    float2 f = p - i;
    return lerp(lerp(Fetch(s, i, size), Fetch(s, i + float2(1.0, 0.0), size), f.x),
                lerp(Fetch(s, i + float2(0.0, 1.0), size), Fetch(s, i + float2(1.0, 1.0), size), f.x), f.y);
}

void VS(float4 position : POSITION0, float2 uv : TEXCOORD0, out float4 position_ : POSITION0, out float2 uv_ : TEXCOORD0)
{
    position_ = position;
    uv_ = uv;
}

void PixelMain();

float4 PS(float2 pixel : VPOS, float2 uv : TEXCOORD0) : COLOR0
{
    TexCoord = float2(uv.x, 1.0 - uv.y);
    pixel = floor(pixel); // whole in Direct3D, the middle in MojoShader
    FragCoord = float2(pixel.x + 0.5, uTarget.y - pixel.y - 0.5);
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
