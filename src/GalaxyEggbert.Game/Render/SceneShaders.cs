using System;
using System.Collections.Generic;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>The world's shaders of the levels from Medium up: the dark corners, the sun's shadow map in two cascades, the lights round the fires
/// and the lava, the fog; at Ultra the physically based light and the pass of what each pixel shows.</summary>
public sealed class SceneShaders : IDisposable
{
    public const int kMaxBones = 56;
    public const int kMaxLights = 8;
    public const int kShadowSize = 1024;
    public const int kCascades = 2;
    public const float kNearSpan = 44.0f;
    public const float kFarSpan = 160.0f;

    /// <summary>The way the sunlight goes.</summary>
    public static readonly Vector3 SunDirection = Normalized(new Vector3(kTerrainLight.DirectionX, kTerrainLight.DirectionY, kTerrainLight.DirectionZ));

    private bool m_tried, m_ready, m_shadowValid, m_farReady;
    private bool m_ultraTried, m_ultraReady, m_ultraActive, m_ultraScreenOcclusion;
    private float m_debug;
    private readonly Matrix[] m_lightViewProjection = new Matrix[kCascades];
    private readonly RenderTarget2D?[] m_shadowMaps = new RenderTarget2D?[kCascades];
    private Viewport m_savedViewport;
    private ShaderProgram? m_depthSolid, m_depthCutout, m_depthSkinned, m_occluded, m_lit, m_cutout, m_model, m_sprite;
    private ShaderProgram? m_ultraOccluded, m_ultraLit, m_ultraModel, m_ultraSprite, m_ultraParticle;
    private ShaderProgram? m_geometrySolid, m_geometryCutout, m_geometrySkinned, m_geometryOccluded, m_geometryLit, m_geometryWater;
    private Texture2D? m_white;
    private SamplerState? m_envSampler;
    private UltraSurface m_modelSurface = new();
    private readonly Vector3[] m_lightPositions = new Vector3[kMaxLights], m_lightColors = new Vector3[kMaxLights];
    private readonly float[] m_lightRadii = new float[kMaxLights];

    /// <summary>Whether casters can be drawn into the shadow map now.</summary>
    public bool Casting { get; private set; }
    public bool ShadowMapped => m_shadowValid;
    public bool UltraActive => m_ultraActive;
    public bool UltraParticles => m_ultraActive && m_ultraParticle != null;
    public ShaderProgram DepthSolid => m_depthSolid!;
    public ShaderProgram DepthCutout => m_depthCutout!;
    public ShaderProgram? Occluded => m_ultraActive ? m_ultraOccluded : m_occluded;
    public ShaderProgram? Lit => m_ultraActive ? m_ultraLit : m_lit;
    public ShaderProgram? Cutout => m_cutout;
    public ShaderProgram Model => m_ultraActive ? m_ultraModel! : m_model!;
    public ShaderProgram GeometrySolid => m_geometrySolid!;
    public ShaderProgram GeometryCutout => m_geometryCutout!;
    public ShaderProgram GeometryOccluded => m_geometryOccluded!;
    public ShaderProgram GeometryLit => m_geometryLit!;
    public ShaderProgram GeometryWater => m_geometryWater ?? m_geometrySolid!;
    public RenderTarget2D? ShadowMap(int cascade) => m_shadowMaps[cascade];
    public Matrix LightViewProjection(int cascade) => m_lightViewProjection[cascade];
    public void DropShadowMap() => m_shadowValid = m_farReady = false;

    public void Dispose()
    {
        foreach (var program in (ShaderProgram?[])
                 [
                     m_depthSolid, m_depthCutout, m_depthSkinned, m_occluded, m_lit, m_cutout, m_model, m_sprite, m_ultraOccluded, m_ultraLit,
                     m_ultraModel, m_ultraSprite, m_ultraParticle, m_geometrySolid, m_geometryCutout, m_geometrySkinned, m_geometryOccluded,
                     m_geometryLit, m_geometryWater,
                 ]) program?.Dispose();
        foreach (var map in m_shadowMaps) map?.Dispose();
        m_white?.Dispose();
        m_envSampler?.Dispose();
    }

    private static Vector3 Normalized(Vector3 v)
    {
        float length = MathF.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return length > 0.0f ? new Vector3(v.X / length, v.Y / length, v.Z / length) : new Vector3(0.0f, -1.0f, 0.0f);
    }

    /// <summary>How many times the background goes round the horizon (WorldRenderer.DrawBackground).</summary>
    public static float SkyRepeats(in SceneCamera camera)
    {
        const float kTwoPi = 6.28318530718f;
        float horizontalFov = 2.0f * MathF.Atan(MathF.Tan(camera.FieldOfView * 0.5f) * camera.AspectRatio);
        return Std.Max(1.0f, Std.Round(kTwoPi / Std.Max(horizontalFov, 0.01f)));
    }

    public bool Prepare(GraphicsDevice device)
    {
        if (m_tried) return m_ready;
        m_tried = true;
        m_depthSolid = ShaderProgram.Load(device, "DepthSolid");
        m_depthCutout = ShaderProgram.Load(device, "DepthCutout");
        m_depthSkinned = ShaderProgram.Load(device, "DepthSkinned");
        m_occluded = ShaderProgram.Load(device, "TerrainOccluded");
        m_lit = ShaderProgram.Load(device, "TerrainLit");
        m_cutout = ShaderProgram.Load(device, "Cutout");
        m_model = ShaderProgram.Load(device, "Model");
        m_sprite = ShaderProgram.Load(device, "Sprite");
        m_ready = m_depthSolid != null && m_depthCutout != null && m_depthSkinned != null && m_occluded != null && m_lit != null &&
                  m_cutout != null && m_model != null && m_sprite != null;
        if (!m_ready) return false;
        // The terrain as one factor alone, in grey; `sprites`: the light the pictures take, magenta what shines.
        m_debug = Environment.GetEnvironmentVariable("GALAXY_EFFECTS_DEBUG") switch
        {
            "shadow" => 1.0f,
            "occlusion" => 2.0f,
            "gi" => 3.0f,
            "sprites" => 4.0f,
            _ => 0.0f,
        };
        try
        {
            for (int i = 0; i < kCascades; ++i)
                m_shadowMaps[i] = new RenderTarget2D(device, kShadowSize, kShadowSize, false, SurfaceFormat.Color, DepthFormat.Depth24);
        }
        catch (Exception error)
        {
            Console.WriteLine($"GalaxyEggbertCNA: 3D effects: no shadow map ({error.Message}).");
            for (int i = 0; i < kCascades; ++i)
            {
                m_shadowMaps[i]?.Dispose();
                m_shadowMaps[i] = null;
            }
        }
        return m_ready;
    }

    /// <summary>The sun looking from far up its way at a square of the world: the near cascade round the camera's target, the far one ahead of the
    /// camera; moved by whole texels only, so that the shadows do not crawl.</summary>
    public void BeginShadowPass(GraphicsDevice device, SceneFrame frame, int cascade)
    {
        if (cascade == 0) m_shadowValid = false;
        var map = m_shadowMaps[cascade];
        Casting = m_ready && map != null;
        if (!Casting) return;
        var focus = frame.Camera.Target;
        float span = kNearSpan;
        if (cascade == 1)
        {
            var ahead = new Vector3(frame.Camera.Target.X - frame.Camera.Position.X, 0.0f, frame.Camera.Target.Z - frame.Camera.Position.Z);
            float length = MathF.Sqrt(ahead.X * ahead.X + ahead.Z * ahead.Z);
            if (length > 0.001f) focus += ahead * (kFarSpan * 0.3f / length);
            span = kFarSpan;
        }
        const float kBack = 120.0f;
        var view = Matrix.CreateLookAt(focus - SunDirection * kBack, focus, Vector3.Up);
        float texel = span / kShadowSize;
        var centre = Vector3.Transform(focus, view);
        view *= Matrix.CreateTranslation(MathF.Floor(centre.X / texel) * texel - centre.X, MathF.Floor(centre.Y / texel) * texel - centre.Y, 0.0f);
        var projection = Matrix.CreateOrthographic(span, span, 1.0f, 260.0f);
        m_lightViewProjection[cascade] = view * projection;
        if (cascade == 0) m_savedViewport = device.Viewport;
        device.SetRenderTarget(map);
        device.Clear(Color.White); // the farthest depth there is
        foreach (var program in (ShaderProgram[])[m_depthSolid!, m_depthCutout!, m_depthSkinned!])
        {
            program.World = Matrix.Identity;
            program.View = view;
            program.Projection = projection;
        }
        if (cascade == kCascades - 1) m_farReady = true;
        m_shadowValid = m_farReady;
    }

    public void EndShadowPass(GraphicsDevice device)
    {
        device.SetRenderTarget(null);
        device.Viewport = m_savedViewport;
        Casting = false;
    }

    private static ShaderProgram? Skinned(ShaderProgram? program, Matrix[] bones, in Matrix world)
    {
        if (program == null || bones.Length is 0 or > kMaxBones) return null;
        program.World = world;
        program.Set("uBones", bones);
        return program;
    }

    public ShaderProgram? SkinnedCaster(Matrix[] bones, in Matrix world) => Casting ? Skinned(m_depthSkinned, bones, world) : null;
    public ShaderProgram? SkinnedGeometry(Matrix[] bones, in Matrix world) => m_ultraReady ? Skinned(m_geometrySkinned, bones, world) : null;

    private void SetCommon(ShaderProgram program, SceneFrame frame)
    {
        var effects = frame.Effects;
        program.View = frame.Camera.View;
        program.Projection = frame.Camera.Projection;
        program.Set("uLightViewProj", m_lightViewProjection[0]);
        program.Set("uLightViewProjFar", m_lightViewProjection[1]);
        const float texel = 1.0f / kShadowSize;
        program.Set("uShadow", m_shadowValid ? 1.0f : 0.0f, texel, 0.00008f, 0.55f);
        program.Set("uShadowFar", texel, 0.0003f);
        program.Set("uCascades", effects.Cascades && m_shadowValid ? 1.0f : 0.0f);
        program.SetTexture(1, m_shadowValid ? m_shadowMaps[0] : null);
        program.SetTexture(2, m_shadowValid ? m_shadowMaps[1] : null);
        program.Set("uFogColor", effects.FogColor);
        program.Set("uFog", effects.FogStart, effects.FogEnd, effects.Enabled ? 1.0f : 0.0f);
        // A light that is not there is black.
        for (int i = 0; i < kMaxLights; ++i)
        {
            bool shines = i < effects.Lights.Count;
            m_lightPositions[i] = shines ? effects.Lights[i].Position : Vector3.Zero;
            m_lightColors[i] = shines ? effects.Lights[i].Color : Vector3.Zero;
            m_lightRadii[i] = shines ? Std.Max(0.01f, effects.Lights[i].Radius) : 1.0f;
        }
        program.Set("uPointPos", m_lightPositions);
        program.Set("uPointColor", m_lightColors);
        program.Set("uPointRadius", m_lightRadii);
    }

    /// <summary>The frame's camera, light and textures for all the programs.</summary>
    public void SetFrame(GraphicsDevice device, SceneFrame frame, BasicEffect terrain, UltraSceneAssets? ultra)
    {
        m_ultraActive = false;
        if (!m_ready) return;
        if (ultra != null && frame.Effects.Ultra) m_ultraActive = PrepareUltra(device);
        // The shadow maps hold packed depth: read texel by texel, never blended.
        device.SamplerStates[1] = SamplerState.PointClamp;
        device.SamplerStates[2] = SamplerState.PointClamp;
        void SetTerrain(ShaderProgram program)
        {
            SetCommon(program, frame);
            program.World = terrain.World;
            program.SetTexture(0, terrain.Texture);
            program.Set("uLightDir", SunDirection);
            program.Set("uLight", kTerrainLight.Ambient, kTerrainLight.Diffuse);
            program.Set("uDebug", m_debug);
        }
        SetTerrain(m_occluded!);
        SetTerrain(m_lit!);
        SetTerrain(m_cutout!);
        SetCommon(m_sprite!, frame);
        m_sprite!.Set("uLightDir", SunDirection);
        SetCommon(m_model!, frame);
        m_model!.Set("uEye", frame.Camera.Position);
        if (!m_ultraActive) return;
        SetTerrain(m_ultraOccluded!);
        SetTerrain(m_ultraLit!);
        SetCommon(m_ultraModel!, frame);
        foreach (var program in (ShaderProgram?[])[m_ultraSprite, m_ultraParticle])
        {
            if (program == null) continue;
            SetCommon(program, frame);
            program.Set("uLightDir", SunDirection);
            program.Set("uDebug", m_debug);
        }
        SetUltra(device, frame, ultra!);
    }

    public bool PrepareUltra(GraphicsDevice device)
    {
        if (!m_ready) return false;
        if (m_ultraTried) return m_ultraReady;
        m_ultraTried = true;
        m_ultraOccluded = ShaderProgram.Load(device, "TerrainUltraOccluded");
        m_ultraLit = ShaderProgram.Load(device, "TerrainUltraLit");
        m_ultraModel = ShaderProgram.Load(device, "ModelUltra");
        m_geometrySolid = ShaderProgram.Load(device, "GeometrySolid");
        m_geometryCutout = ShaderProgram.Load(device, "GeometryCutout");
        m_geometrySkinned = ShaderProgram.Load(device, "GeometrySkinned");
        m_geometryOccluded = ShaderProgram.Load(device, "GeometryTerrain");
        m_geometryLit = ShaderProgram.Load(device, "GeometryTerrain");
        m_geometryWater = ShaderProgram.Load(device, "GeometryWater");
        m_ultraReady = m_ultraOccluded != null && m_ultraLit != null && m_ultraModel != null && m_geometrySolid != null &&
                       m_geometryCutout != null && m_geometrySkinned != null && m_geometryOccluded != null && m_geometryLit != null;
        // Without these two High's sprite shader and the stock effect draw the pictures.
        m_ultraSprite = ShaderProgram.Load(device, "SpriteUltra");
        m_ultraParticle = ShaderProgram.Load(device, "ParticleUltra");
        if (!m_ultraReady) return false;
        m_white = new Texture2D(device, 1, 1);
        m_white.SetData([Color.White]);
        m_envSampler = new SamplerState
        {
            Filter = TextureFilter.Linear, AddressU = TextureAddressMode.Wrap, AddressV = TextureAddressMode.Clamp, AddressW = TextureAddressMode.Clamp,
        };
        return true;
    }

    public bool BeginGeometry(GraphicsDevice device, SceneFrame frame)
    {
        if (!Prepare(device) || !PrepareUltra(device)) return false;
        foreach (var program in (ShaderProgram?[])
                 [m_geometrySolid, m_geometryCutout, m_geometrySkinned, m_geometryOccluded, m_geometryLit, m_geometryWater])
        {
            if (program == null) continue;
            program.World = Matrix.Identity;
            program.View = frame.Camera.View;
            program.Projection = frame.Camera.Projection;
            program.Set("uReflect", 0.0f);
            program.Set("uTime", frame.Effects.Seconds);
        }
        return true;
    }

    private void SetUltra(GraphicsDevice device, SceneFrame frame, UltraSceneAssets ultra)
    {
        m_ultraScreenOcclusion = ultra.ScreenOcclusion != null;
        float repeats = SkyRepeats(frame.Camera);
        foreach (var program in (ShaderProgram[])[m_ultraOccluded!, m_ultraLit!, m_ultraModel!])
        {
            program.Set("uSunDir", SunDirection);
            program.Set("uSunLight", kUltraSun, 1.0f);
            program.Set("uEyePos", frame.Camera.Position);
            program.Set("uSh", ultra.Irradiance);
            program.Set("uEnvInfo", repeats, Std.Max(0, ultra.EnvironmentLevels - 1), 0.0f, 0.0f);
            program.Set("uMaps", ultra.TerrainNormals != null ? 1.0f : 0.0f, ultra.TerrainSurface != null ? 1.0f : 0.0f,
                m_ultraScreenOcclusion ? 1.0f : 0.0f, 0.0f);
            program.Set("uScreenTexel", 1.0f / Std.Max(1, device.Viewport.Width), 1.0f / Std.Max(1, device.Viewport.Height));
            program.SetTexture(3, ultra.Environment ?? m_white);
            if (program != m_ultraModel && ultra.TerrainAlbedo != null) program.SetTexture(0, ultra.TerrainAlbedo); // the atlas, finer
            program.SetTexture(4, ultra.TerrainSurface ?? m_white);
            program.SetTexture(5, ultra.TerrainNormals ?? m_white);
            program.SetTexture(6, ultra.ScreenOcclusion ?? m_white);
        }
        foreach (var program in (ShaderProgram?[])[m_ultraSprite, m_ultraParticle])
        {
            if (program == null) continue;
            program.Set("uSunDir", SunDirection);
            program.Set("uSunLight", kUltraSun, 1.0f);
            program.Set("uSh", ultra.Irradiance);
            program.Set("uMaps", 0.0f, 0.0f, 0.0f, 0.0f);
        }
        device.SamplerStates[3] = m_envSampler!;
        device.SamplerStates[4] = SamplerState.LinearWrap;
        device.SamplerStates[5] = SamplerState.LinearWrap;
        device.SamplerStates[6] = SamplerState.PointClamp;
        device.SamplerStates[7] = SamplerState.PointClamp;
    }

    /// <summary>The program of the flat pictures.</summary>
    /// <param name="glow">Above 1 (Ultra): it shines.</param>
    /// <param name="gi">Ultra: the light from around.</param>
    public ShaderProgram SpriteWith(Texture2D? texture, float alpha, float glow, Vector3 gi)
    {
        if (UltraSprite(m_ultraSprite, texture, glow, gi, false, alpha) is { } ultra) return ultra;
        m_sprite!.SetTexture(0, texture);
        m_sprite.Set("uAlpha", alpha);
        return m_sprite;
    }

    /// <param name="colorIsGi">The vertices' colours are the light from around, halved, and not a tint.</param>
    public ShaderProgram? UltraParticleWith(Texture2D? texture, float glow, Vector3 gi, bool colorIsGi = false, float alpha = 1.0f) =>
        UltraSprite(m_ultraParticle, texture, glow, gi, colorIsGi, alpha);

    private ShaderProgram? UltraSprite(ShaderProgram? program, Texture2D? texture, float glow, Vector3 gi, bool colorIsGi, float alpha)
    {
        if (!m_ultraActive || program == null) return null;
        program.SetTexture(0, texture);
        program.Set("uGlow", glow);
        program.Set("uAlpha", alpha);
        program.Set("uGi", gi);
        program.Set("uColorIsGi", colorIsGi ? 1.0f : 0.0f);
        return program;
    }

    /// <summary>Ultra: the light round the relief chunk that is drawn next, null for what follows the reliefs.</summary>
    public void SetReliefGi(Texture2D? table, Vector3 boxMin)
    {
        if (!m_ultraActive) return;
        if (table != null) m_ultraLit!.SetTexture(7, table);
        m_ultraLit!.Set("uReliefGiBox", table != null ? new Vector4(boxMin, 1.0f) : Vector4.Zero);
    }

    /// <summary>The program of what is lit as the terrain but has its own texture: the cubes, the grass.</summary>
    public ShaderProgram LitWith(Texture2D? texture, in Matrix world)
    {
        var lit = Lit!;
        // The atlas's maps do not fit another texture.
        if (m_ultraActive) lit.Set("uMaps", 0.0f, 0.0f, m_ultraScreenOcclusion ? 1.0f : 0.0f, 0.0f);
        lit.World = world;
        lit.SetTexture(0, texture);
        return lit;
    }

    /// <summary>The model's program with the stock effect's lights; false: the stock effect has to draw it.</summary>
    public bool PrepareModel(SkinnedEffect stock, Matrix[] bones, in Matrix world, float alpha, bool tinted, Vector3 tint)
    {
        if (!m_ready || Skinned(Model, bones, world) is not { } program) return false;
        program.Set("uAmbient", stock.AmbientLightColor);
        var key = stock.DirectionalLight0;
        program.Set("uKeyDir", Normalized(key.Direction));
        program.Set("uKeyColor", key.Enabled ? key.DiffuseColor : Vector3.Zero);
        program.Set("uKeySpecular", key.Enabled ? key.SpecularColor : Vector3.Zero);
        var fill = stock.DirectionalLight1;
        program.Set("uFillDir", Normalized(fill.Direction));
        program.Set("uFillColor", fill.Enabled ? fill.DiffuseColor : Vector3.Zero);
        program.Set("uDiffuse", tinted ? tint : stock.DiffuseColor);
        program.Set("uSpecular", tinted ? Vector3.Zero : stock.SpecularColor);
        program.Set("uEmissive", stock.EmissiveColor);
        program.Set("uMaterial", Std.Max(1.0f, stock.SpecularPower), alpha);
        if (m_ultraActive) m_modelSurface = UltraSurface.FromSpecularPower(stock.SpecularPower);
        return true;
    }

    /// <summary>The Ray Dream material of the model's part that is drawn next; null: its texture alone.</summary>
    public void SetPartMaterial(ProceduralMaterial? material)
    {
        var program = Model;
        if (m_ultraActive)
        {
            bool own = material is { HasSurface: true };
            var surface = own ? UltraSurface.FromRayDream(material!.Highlight, material.Shininess, material.Reflection) : m_modelSurface;
            program.Set("uSurface", surface.Roughness, surface.Metalness, surface.Specular, 0.0f);
            program.Set("uGlow", own ? material!.Glow * 2.5f : Vector3.Zero);
        }
        if (material == null || (!material.HasColour && material.Bump == MaterialBump.None))
        {
            program.Set("uMatInfo", Vector4.Zero);
            return;
        }
        program.Set("uMatInfo", material.HasColour ? material.LayerCount : 0.0f, (float)material.Bump, material.BumpAmplitude, material.BumpThreshold);
        program.Set("uMatColour0", material.Colour);
        var first = material.Layers[0];
        var second = material.Layers[Std.Clamp(material.LayerCount - 1, 0, 1)];
        program.Set("uMatColour1", first.Colour);
        program.Set("uMatLayer0", (float)first.Pattern, first.Scale, first.Spacing, first.Perturbation);
        program.Set("uMatColour2", second.Colour);
        program.Set("uMatLayer1", (float)second.Pattern, second.Scale, second.Spacing, second.Perturbation);
        program.Set("uMatAxes", first.Axis, first.Blend, second.Axis, second.Blend);
    }
}
