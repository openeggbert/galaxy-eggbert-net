// The shadow map: the models. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

float4x4 uBones[56];
float4x4 World;
float4x4 View;
float4x4 Projection;

static float vDepth;
static float4 gl_Position;
static float4 FragColor;
static float3 aPosition;
static float3 aNormal;
static float2 aTexCoord;
static float4 aWeights;
static float4 aIndices;

float4x4 Skin(float4 indices, float4 weights)
{
    return uBones[(int)(indices.x)] * weights.x + uBones[(int)(indices.y)] * weights.y +
           uBones[(int)(indices.z)] * weights.z + uBones[(int)(indices.w)] * weights.w;
}

void VertexMain()
{
    float4 local = mul(float4(aPosition, 1.0), Skin(aIndices, aWeights));
    gl_Position = mul(mul(mul(local, World), View), Projection);
    vDepth = gl_Position.z / gl_Position.w;
}

float4 PackDepth(float depth)
{
    float4 e = frac(clamp(depth, 0.0, 0.999999) * float4(1.0, 255.0, 65025.0, 16581375.0));
    return e - e.yzww * float4(1.0 / 255.0, 1.0 / 255.0, 1.0 / 255.0, 0.0);
}

void PixelMain()
{
    FragColor = PackDepth(vDepth);
}

void VS(float3 aPosition_ : POSITION0, float3 aNormal_ : NORMAL0, float2 aTexCoord_ : TEXCOORD0, float4 aWeights_ : BLENDWEIGHT0, float4 aIndices_ : BLENDINDICES0, out float4 position_ : POSITION0, out float vDepth_ : TEXCOORD0)
{
    aPosition = aPosition_;
    aNormal = aNormal_;
    aTexCoord = aTexCoord_;
    aWeights = aWeights_;
    aIndices = aIndices_;
    VertexMain();
    position_ = gl_Position;
    vDepth_ = vDepth;
}

float4 PS(float vDepth_ : TEXCOORD0) : COLOR0
{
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
