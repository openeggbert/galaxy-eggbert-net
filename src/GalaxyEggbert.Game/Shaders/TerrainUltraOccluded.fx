// Ultra: the terrain with the light from around it. From the original's GLSL (tools/shaders/glsl2fx.py), kept by hand since.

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
sampler2D uEnv : register(s3); // unit 3: the sky picture, its levels ever softer
sampler2D uSurfaceMap : register(s4); // unit 4: roughness, metalness, cavity
sampler2D uNormalMap : register(s5); // unit 5: the surface's normals (uv space)
sampler2D uScreenOcclusion : register(s6); // unit 6: r ambient, g contact shadow
float3 uSh[9];
float4 uEnvInfo; // repeats, the levels' last, -, -
float4 uMaps; // normal map, surface map, screen occlusion (on 1), -
float2 uScreenTexel;
float3 uSunDir;
float2 uSunLight; // the sun's light, the sky's (multiplying the irradiance)
float3 uEyePos;
float uDebug;
sampler2D uReliefGi : register(s7); // unit 7: a relief chunk's light from around (TerrainGi.hpp ReliefChunkGi)
float4 uReliefGiBox; // its lowest corner, on (w)

static float4 vGi;
static float2 vUv;
static float3 vNormal;
static float3 vWorld;
static float vDepth;
static float4 vLightPos;
static float4 vLightPosFar;
static float vOcclusion;
static float4 gl_Position;
static float4 FragColor;
static float2 gl_FragCoord; // the pixel, whole
static float3 aPosition;
static float3 aNormal;
static float4 aColor;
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
    vLightPos = mul(float4(world.xyz + normalize(vNormal) * 0.04, 1.0), uLightViewProj);
    vLightPosFar = mul(float4(world.xyz + normalize(vNormal) * 0.12, 1.0), uLightViewProjFar);
    vGi = aColor;
    vOcclusion = aColor.r;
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

static const float PI = 3.14159265;
float3 ToLinear(float3 c) { return pow(max(c, ((float3)(0.0))), ((float3)(2.2))); }
float3 ToDisplay(float3 c) { return pow(max(c, ((float3)(0.0))), ((float3)(1.0 / 2.2))); }
float3 Irradiance(float3 n)
{
    float3 e = uSh[0] * 0.282095;
    e += uSh[1] * (0.488603 * n.y) + uSh[2] * (0.488603 * n.z) + uSh[3] * (0.488603 * n.x);
    e += uSh[4] * (1.092548 * n.x * n.y) + uSh[5] * (1.092548 * n.y * n.z) + uSh[6] * (0.315392 * (3.0 * n.z * n.z - 1.0));
    e += uSh[7] * (1.092548 * n.x * n.z) + uSh[8] * (0.546274 * (n.x * n.x - n.y * n.y));
    return max(e, ((float3)(0.0))) * uSunLight.y;
}
float3 Environment(float3 d, float roughness)
{
    float wide = 6.2831853 / max(1.0, uEnvInfo.x);
    float2 uv = float2(atan2(d.x, -d.z) / wide, 0.5 - asin(clamp(d.y, -1.0, 1.0)) / (wide * 0.75));
    return ToLinear(tex2Dlod(uEnv, float4(uv, 0.0, roughness * uEnvInfo.y)).rgb);
}
float4 ScreenOcclusion()
{
    if (uMaps.z < 0.5) return ((float4)(1.0));
    return tex2Dlod(uScreenOcclusion, float4((gl_FragCoord + 0.5) * uScreenTexel, 0.0, 0.0));
}
// The normal map's normal on a surface turned n at uv (the frame from the screen-space derivatives).
float3 NormalMapped(float3 n, float2 uv)
{
    if (uMaps.x < 0.5) return n;
    float3 m = tex2D(uNormalMap, uv).xyz * 2.0 - 1.0;
    float3 dp1 = ddx(vWorld);
    float3 dp2 = -ddy(vWorld);
    float2 duv1 = ddx(uv);
    float2 duv2 = -ddy(uv);
    float3 dp2perp = cross(dp2, n);
    float3 dp1perp = cross(n, dp1);
    float3 t = dp2perp * duv1.x + dp1perp * duv2.x;
    float3 b = dp2perp * duv1.y + dp1perp * duv2.y;
    float scale = max(dot(t, t), dot(b, b));
    if (scale <= 0.0) return n;
    scale = rsqrt(scale);
    return normalize(t * (m.x * scale) + b * (m.y * scale) + n * m.z);
}
// What one light (from l) gives a surface: Lambert's diffuse and the GGX highlight, times n.l.
float3 Direct(float3 diffuse, float3 f0, float3 n, float3 v, float3 l, float a, float nv)
{
    float nl = max(dot(n, l), 0.0);
    if (nl <= 0.0) return ((float3)(0.0));
    float3 h = normalize(l + v);
    float nh = max(dot(n, h), 0.0);
    float vh = max(dot(v, h), 0.0);
    float3 f = f0 + (1.0 - f0) * pow(1.0 - vh, 5.0);
    float a2 = a * a;
    float d = nh * nh * (a2 - 1.0) + 1.0;
    float D = a2 / (PI * d * d);
    float k = a * 0.5;
    float V = 0.25 / ((nl * (1.0 - k) + k) * (nv * (1.0 - k) + k));
    return (diffuse * (1.0 - f) + D * V * f * PI) * nl;
}
// Karis' analytic fit of the split-sum's scale and bias.
float3 EnvironmentBrdf(float3 f0, float roughness, float nv)
{
    const float4 c0 = float4(-1.0, -0.0275, -0.572, 0.022);
    const float4 c1 = float4(1.0, 0.0425, 1.04, -0.04);
    float4 r = roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * nv)) * r.x + r.y;
    float2 ab = float2(-1.04, 1.04) * a004 + r.zw;
    return f0 * ab.x + ab.y;
}
// A surface's light: albedo (linear), its normal, the way to the eye, roughness, metalness, its
// dielectric reflectance's scale (1: 4 %), the sun's share reaching it (shadow), the ambient's (occlusion)
// and the light from around (gi: 1 the open sky; the bake's colour).
float3 Shade(float3 albedo, float3 n, float3 v, float roughness, float metalness, float specular, float sun, float ao, float3 gi)
{
    roughness = clamp(roughness, 0.04, 1.0);
    float3 f0 = lerp(((float3)(0.04 * specular)), albedo, metalness);
    float3 diffuse = albedo * (1.0 - metalness);
    float a = roughness * roughness;
    float nv = max(dot(n, v), 0.0001);
    float3 color = Direct(diffuse, f0, n, v, -uSunDir, a, nv) * (uSunLight.x * sun);
    for (int i = 0; i < 8; ++i)
    {
        float3 toLight = uPointPos[i] - vWorld;
        float distance = length(toLight);
        float reach = clamp(1.0 - distance / uPointRadius[i], 0.0, 1.0);
        color += Direct(diffuse, f0, n, v, toLight / max(distance, 0.001), a, nv) * ToLinear(uPointColor[i]) * (reach * reach * 1.4);
    }
    float sky = clamp(dot(gi, ((float3)(0.3333))), 0.0, 1.0);
    color += diffuse * Irradiance(n) * gi * ao;
    color += Environment(reflect(-v, n), roughness) * EnvironmentBrdf(f0, roughness, nv) * (ao * sky);
    return color;
}

// A relief's light from around: its chunk's faces round its cell as an ambient cube (each axis's face
// toward the normal, weighted by the normal's square along it), the bake's halving undone.
float3 ReliefRow(float across, float row)
{
    return tex2Dlod(uReliefGi, float4((across + 0.5) / 64.0, (row + 0.5) / 48.0, 0.0, 0.0)).rgb;
}
float3 ReliefGi(float3 n)
{
    float3 c = clamp(floor(vWorld - n * 0.3 - uReliefGiBox.xyz), 0.0, 7.0);
    float3 w = n * n;
    float across = c.x + 8.0 * c.z;
    float3 gx = ReliefRow(across, c.y + 8.0 * (n.x > 0.0 ? 1.0 : 0.0));
    float3 gy = ReliefRow(across, c.y + 8.0 * (n.y > 0.0 ? 3.0 : 2.0));
    float3 gz = ReliefRow(across, c.y + 8.0 * (n.z > 0.0 ? 5.0 : 4.0));
    return (gx * w.x + gy * w.y + gz * w.z) * 2.0;
}
void PixelMain()
{
    float4 tex = tex2D(uTexture, vUv);
    float4 surface = uMaps.y > 0.5 ? tex2D(uSurfaceMap, vUv) : float4(0.75, 0.0, 1.0, 1.0);
    float3 n = NormalMapped(normalize(vNormal), vUv);
    float4 screen = ScreenOcclusion();
    float sun = SunLight() * screen.g;
    float3 gi = uReliefGiBox.w > 0.5 ? ReliefGi(normalize(vNormal)) : vGi.rgb * 2.0;
    if (uDebug > 2.5 && uDebug < 3.5) { FragColor = float4(gi * 0.5, 1.0); return; }
    if (uDebug > 0.5 && uDebug < 2.5) { FragColor = float4(((float3)(uDebug > 1.5 ? vGi.a * screen.r : sun)), 1.0); return; }
    float3 v = normalize(uEyePos - vWorld);
    float3 color = Shade(ToLinear(tex.rgb), n, v, surface.r, surface.g, 1.0, sun, vGi.a * screen.r * surface.b, gi);
    FragColor = Fogged(float4(ToDisplay(color), tex.a));
}

void VS(float3 aPosition_ : POSITION0, float3 aNormal_ : NORMAL0, float4 aColor_ : COLOR0, float2 aTexCoord_ : TEXCOORD0, out float4 position_ : POSITION0, out float4 vGi_ : TEXCOORD0, out float2 vUv_ : TEXCOORD1, out float3 vNormal_ : TEXCOORD2, out float3 vWorld_ : TEXCOORD3, out float vDepth_ : TEXCOORD4, out float4 vLightPos_ : TEXCOORD5, out float4 vLightPosFar_ : TEXCOORD6, out float vOcclusion_ : TEXCOORD7)
{
    aPosition = aPosition_;
    aNormal = aNormal_;
    aColor = aColor_;
    aTexCoord = aTexCoord_;
    VertexMain();
    position_ = gl_Position;
    vGi_ = vGi;
    vUv_ = vUv;
    vNormal_ = vNormal;
    vWorld_ = vWorld;
    vDepth_ = vDepth;
    vLightPos_ = vLightPos;
    vLightPosFar_ = vLightPosFar;
    vOcclusion_ = vOcclusion;
}

float4 PS(float2 pixel_ : VPOS, float4 vGi_ : TEXCOORD0, float2 vUv_ : TEXCOORD1, float3 vNormal_ : TEXCOORD2, float3 vWorld_ : TEXCOORD3, float vDepth_ : TEXCOORD4, float4 vLightPos_ : TEXCOORD5, float4 vLightPosFar_ : TEXCOORD6, float vOcclusion_ : TEXCOORD7) : COLOR0
{
    gl_FragCoord = floor(pixel_); // whole in Direct3D, the middle in MojoShader
    vGi = vGi_;
    vUv = vUv_;
    vNormal = vNormal_;
    vWorld = vWorld_;
    vDepth = vDepth_;
    vLightPos = vLightPos_;
    vLightPosFar = vLightPosFar_;
    vOcclusion = vOcclusion_;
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
