// Ultra: what each pixel shows, the terrain. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

float4x4 World;
float4x4 View;
float4x4 Projection;
float uReflect;
sampler2D uSurfaceMap : register(s4); // unit 4: roughness, metalness, cavity

static float3 vView;
static float2 vUv;
static float4 gl_Position;
static float4 FragColor;
static float3 aPosition;
static float2 aTexCoord;

void VertexMain()
{
    float4 view = mul((mul(float4(aPosition, 1.0), World)), View);
    vView = view.xyz;
    vUv = aTexCoord;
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
    float4 surface = tex2D(uSurfaceMap, vUv);
    float mirror = clamp(surface.g * (1.0 - surface.r) * 1.1 + max(0.0, 0.42 - surface.r) * 1.2, 0.0, 0.7);
    float4 g = Geometry();
    FragColor = float4(g.rgb, max(uReflect, mirror));
}

void VS(float3 aPosition_ : POSITION0, float2 aTexCoord_ : TEXCOORD0, out float4 position_ : POSITION0, out float3 vView_ : TEXCOORD0, out float2 vUv_ : TEXCOORD1)
{
    aPosition = aPosition_;
    aTexCoord = aTexCoord_;
    VertexMain();
    position_ = gl_Position;
    vView_ = vView;
    vUv_ = vUv;
}

float4 PS(float3 vView_ : TEXCOORD0, float2 vUv_ : TEXCOORD1) : COLOR0
{
    vView = vView_;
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
