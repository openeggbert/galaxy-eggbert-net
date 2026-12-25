using System;
using System.Collections.Generic;
using System.Linq;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>What the effect levels add to the world's picture.</summary>
public sealed partial class WorldRenderer
{
    private readonly SurfaceShaders m_surfaces = new();
    private readonly SceneShaders m_scene = new();
    /// <summary>The terrain is drawn by the scene's shaders; the models, cubes and pictures too.</summary>
    private bool m_sceneShading, m_modelShading;
    private BasicEffect? m_shadowEffect;
    private Texture2D? m_shadowTexture;
    private GpuMesh? m_shadowMesh;
    private uint m_shadowFrame;
    private readonly List<GpuMesh> m_glowMeshes = [];
    private readonly Dictionary<SkinnedModel.Part, SmoothPart?> m_smoothParts = [];

    private sealed record SmoothPart(VertexBuffer Vertices, IndexBuffer Indices, int VertexCount, int PrimitiveCount);

    private static readonly bool s_reliefGi = !(Environment.GetEnvironmentVariable("GALAXY_RELIEF_GI") ?? "").StartsWith('0');

    public SceneShaders Scene => m_scene;
    public bool TerrainShadersReady(GraphicsDevice device) => m_scene.Prepare(device);

    private void DisposeEffects()
    {
        m_surfaces.Dispose();
        m_scene.Dispose();
        m_shadowEffect?.Dispose();
        m_shadowTexture?.Dispose();
        m_shadowMesh?.Dispose();
        foreach (var mesh in m_glowMeshes) mesh.Dispose();
        foreach (var smooth in m_smoothParts.Values)
        {
            smooth?.Vertices.Dispose();
            smooth?.Indices.Dispose();
        }
    }

    private static void SetFog(IEffectFog? effect, SceneEffects effects)
    {
        if (effect == null) return;
        effect.FogEnabled = effects.Enabled;
        if (!effects.Enabled) return;
        effect.FogColor = effects.FogColor;
        effect.FogStart = effects.FogStart;
        effect.FogEnd = effects.FogEnd;
    }

    private static void ApplyFog(SceneFrame frame, WorldRenderAssets assets)
    {
        foreach (var effect in (IEffectFog?[])
                 [
                     assets.Terrain, assets.Grass, assets.Cubes, assets.Models, assets.Element, assets.ObjectM, assets.Explo, assets.Blupi,
                     assets.Blupi1, assets.BigDecor,
                 ]) SetFog(effect, frame.Effects);
    }

    private static MeshBuilder ColoredQuadBuilder() =>
        new(VertexAttributes.Position | VertexAttributes.Color | VertexAttributes.TexCoord0);

    private static GpuMesh UploadColored(GraphicsDevice device, MeshData mesh) => GpuMesh.Upload(device, mesh, VertexLayout.PositionColorTexture);

    private static float SquaredDistance(Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return dx * dx + dy * dy + dz * dz;
    }

    private TerrainShading PrepareShading(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets, BasicEffect terrain)
    {
        var effects = frame.Effects;
        var ultra = effects.Ultra ? assets.Ultra : null;
        var shading = new TerrainShading();
        if (effects.Surfaces && m_surfaces.Prepare(device))
        {
            m_surfaces.Update(device, terrain, frame, ultra);
            shading.Lava = m_surfaces.Lava;
            shading.Water = m_surfaces.Water;
        }
        m_sceneShading = (effects.Occlusion || effects.ShadowMap || effects.PointLights) && m_scene.Prepare(device);
        m_modelShading = m_sceneShading && (effects.ShadowMap || effects.PointLights);
        if (!m_sceneShading) return shading;
        m_scene.SetFrame(device, frame, terrain, ultra);
        shading.Occluded = m_scene.Occluded;
        shading.Lit = m_scene.Lit;
        shading.Cutout = m_scene.Cutout;
        if (m_scene.UltraActive && s_reliefGi) shading.ReliefGi = m_scene.SetReliefGi;
        return shading;
    }

    /// <summary>Low and Medium: the round shadows under what stands or flies; the shadow map has the real ones.</summary>
    private void DrawShadows(GraphicsDevice device, SceneFrame frame)
    {
        if (frame.Effects.Shadows.Count == 0) return;
        if (m_shadowEffect == null)
        {
            const int kSize = 64;
            var texels = new Color[kSize * kSize];
            for (int y = 0; y < kSize; ++y)
            {
                for (int x = 0; x < kSize; ++x)
                {
                    float dx = (x + 0.5f) / kSize * 2.0f - 1.0f;
                    float dy = (y + 0.5f) / kSize * 2.0f - 1.0f;
                    float t = Std.Clamp((MathF.Sqrt(dx * dx + dy * dy) - 0.45f) / 0.55f, 0.0f, 1.0f);
                    texels[y * kSize + x] = new Color(0, 0, 0, Std.Lround((1.0f - t * t * (3.0f - 2.0f * t)) * 255.0f));
                }
            }
            m_shadowTexture = new Texture2D(device, kSize, kSize);
            m_shadowTexture.SetData(texels);
            m_shadowEffect = new BasicEffect(device) { VertexColorEnabled = true, TextureEnabled = true, Texture = m_shadowTexture };
        }
        if (m_scene.ShadowMapped) return;
        const float kLift = 0.015f;
        var mesh = ColoredQuadBuilder();
        foreach (var shadow in frame.Effects.Shadows)
        {
            mesh.SetColor(new Color(255, 255, 255, Std.Lround(Std.Clamp(shadow.Strength, 0.0f, 1.0f) * 255.0f)));
            mesh.AddBillboard(shadow.Center + new Vector3(0.0f, kLift, 0.0f), new Vector2(shadow.Radius * 2.0f), new Vector3(1.0f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -1.0f), UvRect.Full);
        }
        GpuMesh.Replace(ref m_shadowMesh, UploadColored(device, mesh.Mesh));
        SetCamera(m_shadowEffect, frame.Camera);
        device.BlendState = BlendState.NonPremultiplied;
        device.DepthStencilState = DepthStencilState.DepthRead;
        device.RasterizerState = RasterizerState.CullCounterClockwise;
        m_shadowMesh!.Draw(device, m_shadowEffect);
        device.DepthStencilState = DepthStencilState.Default;
        device.BlendState = BlendState.Opaque;
    }

    /// <summary>What the sun sees, before the frame's own target: the terrain, the cubes, the flat pictures turned across the sun, the
    /// models. The far cascade every third frame.</summary>
    public void RenderShadowMap(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets)
    {
        if (!frame.World || !frame.Effects.ShadowMap || !m_scene.Prepare(device))
        {
            m_scene.DropShadowMap();
            return;
        }
        var sun = SceneShaders.SunDirection;
        var across = new Vector3(-sun.Z, 0.0f, sun.X);
        float length = MathF.Sqrt(across.X * across.X + across.Z * across.Z);
        across = length > 0.001f ? across * (1.0f / length) : new Vector3(1.0f, 0.0f, 0.0f);
        List<(Texture2D Texture, GpuMesh Mesh)> sprites = [];
        void AddSprites(BasicEffect? effect, List<SceneQuad> quads)
        {
            if (effect?.Texture == null || quads.Count == 0) return;
            var mesh = ColoredQuadBuilder();
            foreach (var quad in quads) mesh.AddBillboard(quad.Center, quad.Size, across, Vector3.Up, quad.Uv);
            sprites.Add((effect.Texture, UploadColored(device, mesh.Mesh)));
        }
        foreach (var batch in frame.Billboards) AddSprites(SheetEffect(batch.Sheet, assets), batch.Quads);
        AddSprites(assets.ObjectM, frame.Marine);
        var cubes = MakeLitTexturedMeshBuilder();
        foreach (var cube in frame.Cubes) AddCenteredBox(cubes, cube.Center, cube.Size, cube.Faces);
        using var cubeMesh = cubes.Mesh.Empty ? null : UploadLitTexturedMesh(device, cubes.Mesh);

        bool farDue = frame.Effects.SteadyShadows || m_shadowFrame++ % 3 == 0 || !m_scene.ShadowMapped;
        for (int cascade = 0; cascade < SceneShaders.kCascades && (cascade == 0 || farDue); ++cascade)
        {
            m_scene.BeginShadowPass(device, frame, cascade);
            if (!m_scene.Casting) break;
            device.BlendState = BlendState.Opaque;
            device.DepthStencilState = DepthStencilState.Default;
            device.RasterizerState = RasterizerState.CullNone;
            var solid = m_scene.DepthSolid;
            var cutout = m_scene.DepthCutout;
            if (frame.Terrain && assets is { TerrainRenderer: not null, Terrain: not null })
            {
                cutout.SetTexture(0, assets.Terrain.Texture);
                assets.TerrainRenderer.DrawShadowCasters(device, solid, cutout);
                cubeMesh?.Draw(device, solid);
            }
            foreach (var (texture, mesh) in sprites)
            {
                cutout.SetTexture(0, texture);
                mesh.Draw(device, cutout);
            }
            if (assets.Models == null) continue;
            float reach = cascade == 0 ? 32.0f : 110.0f;
            foreach (var models in (List<SceneModel>[])[frame.OpaqueModels, frame.ObjectModels, frame.TranslucentModels])
                foreach (var model in models)
                    if (model is { Model: not null, Translucent: false } &&
                        !(SquaredDistance(model.World.Translation, frame.Camera.Target) > reach * reach))
                        DrawPlain(device, model, false);
        }
        foreach (var (_, mesh) in sprites) mesh.Dispose();
        m_scene.EndShadowPass(device);
        device.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    /// <summary>A model's parts for the shadow map or the geometry pass.</summary>
    private void DrawPlain(GraphicsDevice device, SceneModel model, bool geometry)
    {
        model.Model!.ComputeBoneTransforms(model.Clip, TimeSpan.FromSeconds(model.Seconds), model.Loop, ref m_bones);
        var program = geometry ? m_scene.SkinnedGeometry(m_bones, model.World) : m_scene.SkinnedCaster(m_bones, model.World);
        if (program == null) return;
        foreach (var part in model.Model.Parts)
        {
            if (!PartShown(model, part)) continue;
            program.CurrentTechnique.Passes[0].Apply();
            if (!geometry || !DrawSmoothPart(device, part)) part.Draw(device);
        }
    }

    /// <summary>Ultra: what each pixel shows (its normal, its distance, how much of a mirror it is), into the target that is set.</summary>
    public bool DrawGeometry(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets)
    {
        if (!frame.World || !frame.Effects.Ultra || !m_scene.BeginGeometry(device, frame)) return false;
        device.BlendState = BlendState.Opaque;
        device.DepthStencilState = DepthStencilState.Default;
        device.RasterizerState = RasterizerState.CullNone;
        var solid = m_scene.GeometrySolid;
        var cutout = m_scene.GeometryCutout;
        if (frame.Terrain && assets is { TerrainRenderer: not null, Terrain: not null })
        {
            cutout.SetTexture(0, assets.Terrain.Texture);
            if (assets.Ultra?.TerrainSurface != null)
            {
                m_scene.GeometryOccluded.SetTexture(4, assets.Ultra.TerrainSurface);
                m_scene.GeometryLit.SetTexture(4, assets.Ultra.TerrainSurface);
                device.SamplerStates[4] = SamplerState.LinearWrap;
                assets.TerrainRenderer.DrawGeometryPass(device, m_scene.GeometryOccluded, m_scene.GeometryLit, cutout);
            }
            else assets.TerrainRenderer.DrawShadowCasters(device, solid, cutout);
            var cubes = MakeLitTexturedMeshBuilder();
            foreach (var cube in frame.Cubes) AddCenteredBox(cubes, cube.Center, cube.Size, cube.Faces);
            if (!cubes.Mesh.Empty)
            {
                using var gpu = UploadLitTexturedMesh(device, cubes.Mesh);
                gpu.Draw(device, solid);
            }
            var water = m_scene.GeometryWater;
            water.Set("uReflect", 0.85f);
            assets.TerrainRenderer.DrawWater(device, water);
            water.Set("uReflect", 0.0f);
        }
        if (assets.Models != null)
            foreach (var models in (List<SceneModel>[])[frame.OpaqueModels, frame.ObjectModels])
                foreach (var model in models)
                    if (model is { Model: not null, Translucent: false } &&
                        !(SquaredDistance(model.World.Translation, frame.Camera.Position) > 150.0f * 150.0f))
                        DrawPlain(device, model, true);
        device.RasterizerState = RasterizerState.CullCounterClockwise;
        return true;
    }

    /// <summary>A model by the scene's shader, which PrepareModel has set.</summary>
    private void DrawShadedModel(GraphicsDevice device, SceneFrame frame, SkinnedEffect effect, SceneModel model)
    {
        if (model.Translucent)
        {
            device.BlendState = BlendState.AlphaBlend;
            device.DepthStencilState = DepthStencilState.DepthRead;
        }
        var program = m_scene.Model;
        for (int i = 0; i < model.Model!.Parts.Count; ++i)
        {
            var part = model.Model.Parts[i];
            if (!PartShown(model, part)) continue;
            program.SetTexture(0, (i < model.PartTextures.Count ? model.PartTextures[i] : null) ?? part.Texture);
            m_scene.SetPartMaterial(model.PartMaterials != null && i < model.PartMaterials.Count ? model.PartMaterials[i] : null);
            program.CurrentTechnique.Passes[0].Apply();
            if (!m_scene.UltraActive || !DrawSmoothPart(device, part)) part.Draw(device);
            if (model.Counted) m_statistics.ModelTriangles += part.PrimitiveCount;
        }
        if (model.Translucent)
        {
            device.BlendState = BlendState.Opaque;
            device.DepthStencilState = DepthStencilState.Default;
        }
        if (model.EditorSelected)
        {
            effect.World = model.World;
            effect.View = frame.Camera.View;
            effect.Projection = PixelCentre.Apply(frame.Camera.Projection, device);
            effect.SetBoneTransforms(m_bones);
            var raster = device.RasterizerState;
            // The overlay a little nearer: the stock effect's depths differ from the shader's in the last bits.
            using var biased = new RasterizerState { CullMode = raster.CullMode, DepthBias = -0.00002f, SlopeScaleDepthBias = -1.0f };
            device.RasterizerState = biased;
            DrawSelectionOverlay(device, effect, model);
            device.RasterizerState = raster;
        }
        if (model.Counted) ++m_statistics.ModelDraws;
    }

    /// <summary>Ultra: a model's part made smoother (ModelSubdivision); false where it could not be.</summary>
    private bool DrawSmoothPart(GraphicsDevice device, SkinnedModel.Part part)
    {
        if (!m_smoothParts.TryGetValue(part, out var smooth))
        {
            if (part.PrimitiveCount is > 0 and <= 60000)
            {
                var (vertices, indices) = ModelSubdivision.Subdivide(part.Vertices, part.Indices, part.PrimitiveCount <= 4000 ? 3 : 2);
                if (vertices.Length != 0 && indices.Length != 0)
                {
                    var vertexBuffer = new VertexBuffer(device, SkinnedModel.Vertex.Declaration, vertices.Length, BufferUsage.WriteOnly);
                    vertexBuffer.SetData(vertices);
                    var indexBuffer = new IndexBuffer(device, IndexElementSize.ThirtyTwoBits, indices.Length, BufferUsage.WriteOnly);
                    indexBuffer.SetData(indices);
                    smooth = new SmoothPart(vertexBuffer, indexBuffer, vertices.Length, indices.Length / 3);
                }
            }
            m_smoothParts[part] = smooth;
        }
        if (smooth == null) return false;
        device.SetVertexBuffer(smooth.Vertices);
        device.Indices = smooth.Indices;
        device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, smooth.VertexCount, 0, smooth.PrimitiveCount);
        return true;
    }

    private static List<float> DistinctGlows(List<SceneQuad> quads) => quads.Select(q => q.Glow).Distinct().Order().ToList();

    private static Vector3 MeanGi(List<SceneQuad> quads)
    {
        var sum = Vector3.Zero;
        foreach (var quad in quads) sum += quad.Gi;
        return quads.Count == 0 ? Vector3.One : sum / quads.Count;
    }

    /// <summary>Ultra's flat pictures: those that shine alike together, each with the light from around it in its vertices.</summary>
    private void DrawUltraBillboards(GraphicsDevice device, SceneBillboardBatch batch, BasicEffect effect)
    {
        static float Half(float v) => Std.Clamp(v * 0.5f, 0.0f, 1.0f);
        foreach (float glow in DistinctGlows(batch.Quads))
        {
            var mesh = ColoredQuadBuilder();
            foreach (var quad in batch.Quads)
            {
                if (quad.Glow != glow) continue;
                mesh.SetColor(Xna.Color(Half(quad.Gi.X), Half(quad.Gi.Y), Half(quad.Gi.Z)));
                mesh.AddBillboard(quad.Center, quad.Size, quad.Right, quad.Up, quad.Uv);
            }
            if (m_scene.UltraParticleWith(effect.Texture, glow, Vector3.One, true, batch.Alpha) is not { } program) continue;
            var gpu = UploadColored(device, mesh.Mesh);
            m_glowMeshes.Add(gpu);
            gpu.Draw(device, program);
        }
    }

    private void DrawParticles(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets)
    {
        if (frame.Effects.Particles.Count == 0) return;
        device.DepthStencilState = DepthStencilState.DepthRead;
        foreach (var batch in frame.Effects.Particles)
        {
            var effect = SheetEffect(batch.Sheet, assets);
            if (effect == null || batch.Quads.Count == 0) continue;
            GpuMesh Build(float? glow)
            {
                var mesh = ColoredQuadBuilder();
                foreach (var quad in batch.Quads)
                {
                    if (glow != null && quad.Glow != glow) continue;
                    mesh.SetColor(quad.Color);
                    mesh.AddBillboard(quad.Center, quad.Size, quad.Right, quad.Up, quad.Uv, new Vector2(0.5f, 0.5f), quad.Rotation);
                }
                var gpu = UploadColored(device, mesh.Mesh);
                m_glowMeshes.Add(gpu);
                return gpu;
            }
            if (m_scene.UltraParticles)
            {
                foreach (float glow in DistinctGlows(batch.Quads))
                    Build(glow).Draw(device, m_scene.UltraParticleWith(effect.Texture, glow, MeanGi(batch.Quads.FindAll(q => q.Glow == glow)))!);
                continue;
            }
            SetCamera(effect, frame.Camera);
            bool vertexColors = effect.VertexColorEnabled;
            effect.VertexColorEnabled = true;
            Build(null).Draw(device, effect);
            effect.VertexColorEnabled = vertexColors;
        }
        device.DepthStencilState = DepthStencilState.Default;
    }
}
