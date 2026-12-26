// Ultra: what each pixel shows, the models. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

float4x4 uBones[56];
float4x4 World;
float4x4 View;
float4x4 Projection;
float uReflect;

static float3 vView;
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
    float4 view = mul((mul((mul(float4(aPosition, 1.0), Skin(aIndices, aWeights))), World)), View);
    vView = view.xyz;
    gl_Position = mul(view, Projection);
}

float2 OctEncode(float3 n)
{
    n /= abs(n.x) + abs(n.y) + abs(n.z);
    float2 s = float2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
    return n.z >= 0.0 ? n.xy : (1.0 - abs(n.yx)) * s;
}
float4 Geometry()
{
    float3 n = normalize(cross(ddx(vView), -ddy(vView)));
    return float4(OctEncode(n), -vView.z, uReflect);
}

void PixelMain()
{
    FragColor = Geometry();
}

void VS(float3 aPosition_ : POSITION0, float3 aNormal_ : NORMAL0, float2 aTexCoord_ : TEXCOORD0, float4 aWeights_ : BLENDWEIGHT0, float4 aIndices_ : BLENDINDICES0, out float4 position_ : POSITION0, out float3 vView_ : TEXCOORD0)
{
    aPosition = aPosition_;
    aNormal = aNormal_;
    aTexCoord = aTexCoord_;
    aWeights = aWeights_;
    aIndices = aIndices_;
    VertexMain();
    position_ = gl_Position;
    vView_ = vView;
}

float4 PS(float3 vView_ : TEXCOORD0) : COLOR0
{
    vView = vView_;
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
