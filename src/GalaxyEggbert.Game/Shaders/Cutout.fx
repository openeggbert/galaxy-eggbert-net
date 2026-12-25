// The terrain's cutouts. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

float4x4 World;
float4x4 View;
float4x4 Projection;
float4x4 uLightViewProj;
float4x4 uLightViewProjFar;
sampler2D uTexture : register(s0);
sampler2D uShadowMap : register(s1); // the near cascade (44 blocks round the target)
sampler2D uShadowMapFar : register(s2); // the far one (160 blocks, ahead of the camera)
float4 uShadow; // on, the near map's texel, bias, how dark (0..1) a shadow makes the sun's part
float2 uShadowFar; // the far map's texel, bias
float uCascades; // the `cascades` cheat: 1 tints by the cascade that shadows (CascadeTint)
float3 uFogColor;
float3 uFog; // start, end, on
float3 uPointPos[8];
float3 uPointColor[8];
float uPointRadius[8];
int uPointCount;
float2 uLight;

static float2 vUv;
static float3 vWorld;
static float vDepth;
static float4 vLightPos;
static float4 vLightPosFar;
static float4 vColor;
static float4 gl_Position;
static float4 FragColor;
static float3 aPosition;
static float4 aColor;
static float2 aTexCoord;

void VertexMain()
{
    float4 world = mul(float4(aPosition, 1.0), World);
    float4 view = mul(world, View);
    gl_Position = mul(view, Projection);
    vUv = aTexCoord;
    vWorld = world.xyz;
    vDepth = -view.z;
    vLightPos = mul(world, uLightViewProj);
    vLightPosFar = mul(world, uLightViewProjFar);
    vColor = aColor;
}

// A place on a shadow map: its first row is the top one.
float2 MapPlace(float3 p)
{
    return p.xy * float2(0.5, -0.5) + 0.5;
}
float UnpackDepth(float4 c)
{
    return dot(c, float4(1.0, 1.0 / 255.0, 1.0 / 65025.0, 1.0 / 16581375.0));
}
// One map's light at p (its clip space): a 3x3 tent of comparisons, bilinearly weighted (16 samples),
// so a shadow's edge is soft, not stepped.
float Pcf(sampler2D map, float3 p, float texel, float bias, float2 slope)
{
    float2 at = MapPlace(p);
    float2 coord = at / texel - 0.5;
    float2 base = floor(coord);
    float2 f = coord - base;
    float lit = 0.0;
    for (int y = 0; y < 4; ++y)
    {
        float wy = y == 0 ? 1.0 - f.y : (y == 3 ? f.y : 1.0);
        for (int x = 0; x < 4; ++x)
        {
            float wx = x == 0 ? 1.0 - f.x : (x == 3 ? f.x : 1.0);
            float2 uv = (base + float2((float)(x) - 1.0, (float)(y) - 1.0) + 0.5) * texel;
            float stored = UnpackDepth(tex2Dlod(map, float4(uv, 0.0, 0.0)));
            // Compare each tap at the receiver's depth there. A constant bias large enough for
            // the whole filter on a sloping face loses contacts and small self-shadows.
            float receiver = p.z + dot(slope, uv - at);
            lit += (receiver - bias <= stored ? 1.0 : 0.0) * wx * wy;
        }
    }
    return lit / 9.0;
}
// Receiver-plane depth gradient in shadow UV space. Evaluate before the cascade branches so
// neighbouring fragments supply derivatives even where they choose different cascades.
float2 ReceiverSlope(float3 p)
{
    float3 dx = ddx(p), dy = ddy(p);
    float det = dx.x * dy.y - dx.y * dy.x;
    if (abs(det) < 1e-10) return ((float2)(0.0));
    return float2(2.0, -2.0) * float2(dy.y * dx.z - dx.y * dy.z, dx.x * dy.z - dy.x * dx.z) / det;
}
// How farAt inside a map's square p is (0 at its edge, 1 a tenth in).
float Inside(float3 p)
{
    float2 uv = MapPlace(p);
    if (uv.x <= 0.0 || uv.y <= 0.0 || uv.x >= 1.0 || uv.y >= 1.0 || p.z >= 1.0) return 0.0;
    float2 edge = min(uv, 1.0 - uv);
    return clamp(min(edge.x, edge.y) * 10.0, 0.0, 1.0);
}
// 1 in the sun, down to 0 in shadow; the nearAt map where it reaches, blended into the farAt one at its
// edge, 1 beyond both.
float SunLight()
{
    if (uShadow.x < 0.5) return 1.0;
    float3 nearAt = vLightPos.xyz / vLightPos.w;
    float3 farAt = vLightPosFar.xyz / vLightPosFar.w;
    float2 nearSlope = ReceiverSlope(nearAt), farSlope = ReceiverSlope(farAt);
    float inNear = Inside(nearAt);
    float inFar = Inside(farAt);
    float farLight = inFar > 0.0 ? lerp(1.0, Pcf(uShadowMapFar, farAt, uShadowFar.x, uShadowFar.y, farSlope), inFar) : 1.0;
    if (inNear <= 0.0) return farLight;
    return lerp(farLight, Pcf(uShadowMap, nearAt, uShadow.y, uShadow.z, nearSlope), inNear);
}
// The point lights on a surface turned `n` (or facing them all when hasNormal is false).
float3 PointLights(float3 n, bool hasNormal)
{
    float3 sum = ((float3)(0.0));
    for (int i = 0; i < 8; ++i)
    {
        float3 toLight = uPointPos[i] - vWorld;
        float distance = length(toLight);
        float reach = clamp(1.0 - distance / uPointRadius[i], 0.0, 1.0);
        float facing = hasNormal ? max(0.0, dot(n, toLight / max(distance, 0.001))) : 0.6;
        sum += uPointColor[i] * reach * reach * facing;
    }
    return min(sum, ((float3)(0.9)));
}
// The `cascades` cheat (brief E): the nearAt cascade red, the farAt one green, each as much as SunLight()
// takes from it (the nearAt's outer tenth fading into the farAt, the farAt's into none: the seams are the
// gradients), beyond both unchanged; over the finished colour (premultiplied by its alpha).
float3 CascadeTint(float3 color, float alpha)
{
    float inNear = Inside(vLightPos.xyz / vLightPos.w);
    float inFar = (1.0 - inNear) * Inside(vLightPosFar.xyz / vLightPosFar.w);
    float shown = inNear + inFar;
    if (shown <= 0.0) return color;
    float3 tint = (float3(1.0, 0.12, 0.08) * inNear + float3(0.12, 1.0, 0.15) * inFar) / shown;
    return lerp(color, tint * alpha, 0.55 * shown);
}
// Every main-pass program's last step: the fog, then the `cascades` cheat's tint. Off (uCascades 0,
// the same for every pixel of a draw) the tint's branch is never taken.
float4 Fogged(float4 color)
{
    if (uFog.z > 0.5)
    {
        float f = clamp((vDepth - uFog.x) / max(0.001, uFog.y - uFog.x), 0.0, 1.0);
        color.rgb = lerp(color.rgb, uFogColor * color.a, f);
    }
    if (uCascades > 0.5 && uShadow.x > 0.5) color.rgb = CascadeTint(color.rgb, color.a);
    return color;
}

void PixelMain()
{
    float4 tex = tex2D(uTexture, vUv);
    if (tex.a < 0.5) discard;
    float baked = vColor.r;
    float shade = lerp(1.0, SunLight(), uShadow.w);
    float light = min(baked, uLight.x) + max(0.0, baked - uLight.x) * shade;
    FragColor = Fogged(float4(tex.rgb * (light + PointLights(float3(0.0, 1.0, 0.0), false)), 1.0));
}

void VS(float3 aPosition_ : POSITION0, float4 aColor_ : COLOR0, float2 aTexCoord_ : TEXCOORD0, out float4 position_ : POSITION0, out float2 vUv_ : TEXCOORD0, out float3 vWorld_ : TEXCOORD1, out float vDepth_ : TEXCOORD2, out float4 vLightPos_ : TEXCOORD3, out float4 vLightPosFar_ : TEXCOORD4, out float4 vColor_ : TEXCOORD5)
{
    aPosition = aPosition_;
    aColor = aColor_;
    aTexCoord = aTexCoord_;
    VertexMain();
    position_ = gl_Position;
    vUv_ = vUv;
    vWorld_ = vWorld;
    vDepth_ = vDepth;
    vLightPos_ = vLightPos;
    vLightPosFar_ = vLightPosFar;
    vColor_ = vColor;
}

float4 PS(float2 vUv_ : TEXCOORD0, float3 vWorld_ : TEXCOORD1, float vDepth_ : TEXCOORD2, float4 vLightPos_ : TEXCOORD3, float4 vLightPosFar_ : TEXCOORD4, float4 vColor_ : TEXCOORD5) : COLOR0
{
    vUv = vUv_;
    vWorld = vWorld_;
    vDepth = vDepth_;
    vLightPos = vLightPos_;
    vLightPosFar = vLightPosFar_;
    vColor = vColor_;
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
