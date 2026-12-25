using System;
using System.Collections.Generic;
using System.Diagnostics;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>The host's effects and textures the world is drawn with; null leaves that part out.</summary>
public sealed class WorldRenderAssets
{
    public BasicEffect? Background, Terrain, Grass, Cubes, Element, ObjectM, Explo, Blupi, Blupi1, BigDecor;
    public SkinnedEffect? Models;
    public TerrainRenderer? TerrainRenderer;
    /// <summary>What Ultra lights the world with; null at the other levels.</summary>
    public UltraSceneAssets? Ultra;
}

public struct WorldRenderStatistics
{
    public long ModelDraws, ModelTriangles, ModelsCulled;
}

/// <summary>Draws a SceneFrame: with XNA's stock effects at Off, with the fog, the round shadows and the particles at Low, with the shaders
/// (SceneShaders, SurfaceShaders) at the levels above. What the effects add is in WorldEffects.cs.</summary>
public sealed partial class WorldRenderer : IDisposable
{
    private readonly List<GpuMesh?> m_billboardMeshes = [];
    private GpuMesh? m_backgroundMesh, m_cubeMesh, m_marineMesh;
    private BasicEffect? m_decalEffect, m_aidEffect;
    private Texture2D? m_tintTexture;
    private Matrix[] m_bones = [];
    private readonly DebugDraw m_aidLines = new();
    private WorldRenderStatistics m_statistics;

    public WorldRenderStatistics Statistics => m_statistics;
    public void ResetStatistics() => m_statistics = default;

    public void Dispose()
    {
        foreach (var mesh in m_billboardMeshes) mesh?.Dispose();
        m_backgroundMesh?.Dispose();
        m_cubeMesh?.Dispose();
        m_marineMesh?.Dispose();
        m_decalEffect?.Dispose();
        m_aidEffect?.Dispose();
        m_tintTexture?.Dispose();
        DisposeEffects();
    }

    private static void SetCamera(BasicEffect effect, in SceneCamera camera)
    {
        effect.View = camera.View;
        effect.Projection = PixelCentre.Apply(camera.Projection, effect.GraphicsDevice);
        effect.World = Matrix.Identity;
    }

    private static MeshData QuadMesh(List<SceneQuad> quads)
    {
        var mesh = MakeTexturedMeshBuilder();
        foreach (var quad in quads) mesh.AddBillboard(quad.Center, quad.Size, quad.Right, quad.Up, quad.Uv);
        return mesh.Mesh;
    }

    /// <summary>A mesh that is drawn once.</summary>
    private static void DrawOnce(GraphicsDevice device, MeshData mesh, Effect effect)
    {
        if (mesh.Empty) return;
        using var gpu = UploadTexturedMesh(device, mesh);
        gpu.Draw(device, effect);
    }

    private static bool PartShown(SceneModel model, SkinnedModel.Part part) =>
        !(model.SawSeconds >= 0.0f && !IsVisibleSawPart(part.Name, model.SawSeconds)) && !(model.BoothFrontOnly && IsBoothBodyPart(part.Name));

    /// <summary>The hook runs when the terrain and the models are there, before the flat pictures.</summary>
    public void Draw(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets, Action<GraphicsDevice>? terrainDrawn = null)
    {
        if (!frame.World) return;
        ApplyFog(frame, assets);
        DrawBackground(device, frame, assets);
        if (frame.Terrain && assets is { TerrainRenderer: not null, Terrain: not null })
            DrawTerrainPass(device, frame, assets, assets.TerrainRenderer, assets.Terrain, terrainDrawn);
        device.BlendState = BlendState.NonPremultiplied;
        DrawBillboards(device, frame, assets);
        if (frame.Effects.Enabled) DrawParticles(device, frame, assets);
    }

    /// <summary>The panorama: a quad far away whose part of the picture turns with the camera, a whole number of pictures round
    /// the horizon.</summary>
    private void DrawBackground(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets)
    {
        if (assets.Background == null) return;
        var camera = frame.Camera;
        var invView = Matrix.Invert(camera.View);
        const float kBackgroundDistance = 900.0f;
        const float kBackgroundMargin = 1.3f;
        float halfHeight = kBackgroundDistance * MathF.Tan(camera.FieldOfView * 0.5f) * kBackgroundMargin;
        float halfWidth = halfHeight * camera.AspectRatio;
        var camPos = camera.Position;
        Vector3 forward = Xna.Normalize(camera.Target - camPos);
        Vector3 quadCenter = camPos + forward * kBackgroundDistance;
        const float kTwoPi = 6.28318530718f;
        float verticalFov = camera.FieldOfView;
        float horizontalFov = 2.0f * MathF.Atan(MathF.Tan(verticalFov * 0.5f) * camera.AspectRatio);
        float repeats = Std.Max(1.0f, Std.Round(kTwoPi / horizontalFov));
        float imageAngleWide = kTwoPi / repeats;
        float imageAngleHigh = imageAngleWide * 0.75f;
        float quadAngleWide = 2.0f * MathF.Atan(halfWidth / kBackgroundDistance);
        float quadAngleHigh = 2.0f * MathF.Atan(halfHeight / kBackgroundDistance);
        float yaw = MathF.Atan2(forward.X, -forward.Z);
        float pitch = MathF.Asin(Std.Clamp(forward.Y, -1.0f, 1.0f));
        float uWidth = quadAngleWide / imageAngleWide;
        float vHeight = quadAngleHigh / imageAngleHigh;
        float uCenter = yaw / imageAngleWide;
        const float kParallax = 2.0f / 3.0f;
        float vCenter = 0.5f - camPos.Y * 64.0f * kParallax / 480.0f - pitch / imageAngleHigh;
        var mesh = MakeTexturedMeshBuilder();
        mesh.AddBillboard(quadCenter, new Vector2(halfWidth * 2.0f, halfHeight * 2.0f), invView.Right, invView.Up,
            new UvRect(uCenter - uWidth * 0.5f, vCenter - vHeight * 0.5f, uCenter + uWidth * 0.5f, vCenter + vHeight * 0.5f));
        GpuMesh.Replace(ref m_backgroundMesh, UploadTexturedMesh(device, mesh.Mesh));
        SetCamera(assets.Background, camera);
        device.SamplerStates[0] = SamplerState.LinearWrap;
        m_backgroundMesh!.Draw(device, assets.Background);
    }

    private void DrawTerrainPass(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets, TerrainRenderer terrain, BasicEffect effect,
        Action<GraphicsDevice>? terrainDrawn)
    {
        SetCamera(effect, frame.Camera);
        var shading = PrepareShading(device, frame, assets, effect);
        long reliefStart = Stopwatch.GetTimestamp();
        int shownBefore = terrain.ReliefChunksShown;
        terrain.UpdateRelief(device, frame.ReliefTarget, frame.ReliefRadius, frame.ReliefBudget);
        if (frame.ReportReliefTiming)
            Console.WriteLine($"GalaxyEggbert: relief: {terrain.ReliefChunksShown - shownBefore} chunk(s), {terrain.ReliefPrimitiveCount} " +
                              $"triangles built in {Stopwatch.GetElapsedTime(reliefStart).TotalMilliseconds} ms.");
        terrain.DrawOpaque(device, effect, shading);
        if (frame.Effects.Enabled) DrawShadows(device, frame);
        DrawCubes(device, frame, assets);
        if (assets.Grass != null)
        {
            SetCamera(assets.Grass, frame.Camera);
            terrain.DrawGrass(device, m_modelShading ? m_scene.LitWith(assets.Grass.Texture, Matrix.Identity) : assets.Grass);
        }
        if (assets.Models != null)
        {
            for (int i = 0; i < frame.OpaqueModels.Count; ++i)
            {
                if (i == frame.VehiclePassStart) device.RasterizerState = RasterizerState.CullCounterClockwise;
                DrawModel(device, frame, assets.Models, frame.OpaqueModels[i]);
            }
            if (frame.VehiclePassStart == frame.OpaqueModels.Count) device.RasterizerState = RasterizerState.CullCounterClockwise;
            foreach (var model in frame.ObjectModels) DrawModel(device, frame, assets.Models, model);
            if (frame.ObjectModelPass) device.RasterizerState = RasterizerState.CullCounterClockwise;
        }
        DrawDecals(device, frame, assets);
        if (assets.Models != null)
        {
            foreach (var model in frame.TranslucentModels) DrawModel(device, frame, assets.Models, model);
            foreach (var model in frame.EditorStarts) DrawModel(device, frame, assets.Models, model);
        }
        device.RasterizerState = RasterizerState.CullCounterClockwise;
        terrain.DrawTransparent(device, effect, shading);
        terrainDrawn?.Invoke(device);
    }

    private void DrawCubes(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets)
    {
        if (assets.Cubes == null) return;
        SetCamera(assets.Cubes, frame.Camera);
        Effect CubeEffect(in Matrix world)
        {
            if (m_modelShading) return m_scene.LitWith(assets.Cubes.Texture, world);
            assets.Cubes.World = world;
            return assets.Cubes;
        }
        var cubeMesh = MakeLitTexturedMeshBuilder();
        foreach (var cube in frame.Cubes) AddCenteredBox(cubeMesh, cube.Center, cube.Size, cube.Faces);
        if (!cubeMesh.Mesh.Empty)
        {
            GpuMesh.Replace(ref m_cubeMesh, UploadLitTexturedMesh(device, cubeMesh.Mesh));
            m_cubeMesh!.Draw(device, CubeEffect(Matrix.Identity));
        }
        foreach (var piece in frame.CubePieces)
        {
            var pieceMesh = MakeLitTexturedMeshBuilder();
            AddCenteredBox(pieceMesh, Vector3.Zero, Vector3.One, piece.Uv);
            using var gpu = UploadLitTexturedMesh(device, pieceMesh.Mesh);
            gpu.Draw(device, CubeEffect(piece.World));
        }
        assets.Cubes.World = Matrix.Identity;
    }

    private void DrawModel(GraphicsDevice device, SceneFrame frame, SkinnedEffect effect, SceneModel model)
    {
        if (model.Model == null) return;
        if (model.CullRadius >= 0.0f)
        {
            var frustum = new BoundingFrustum(frame.Camera.View * frame.Camera.Projection);
            if (frustum.Contains(new BoundingSphere(model.CullCenter, model.CullRadius)) == ContainmentType.Disjoint)
            {
                ++m_statistics.ModelsCulled;
                return;
            }
        }
        model.Model.ComputeBoneTransforms(model.Clip, TimeSpan.FromSeconds(model.Seconds), model.Loop, ref m_bones);
        device.RasterizerState = model.Cull == SceneCull.Clockwise ? RasterizerState.CullClockwise : RasterizerState.CullCounterClockwise;
        if (m_modelShading && m_scene.PrepareModel(effect, m_bones, model.World, model.Alpha, model.Tinted, model.Tint))
        {
            DrawShadedModel(device, frame, effect, model);
            return;
        }
        effect.World = model.World;
        effect.View = frame.Camera.View;
        effect.Projection = PixelCentre.Apply(frame.Camera.Projection, device);
        effect.SetBoneTransforms(m_bones);
        if (model.Translucent)
        {
            device.BlendState = BlendState.AlphaBlend;
            device.DepthStencilState = DepthStencilState.DepthRead;
        }
        effect.Alpha = model.Alpha;
        if (model.Tinted)
        {
            effect.DiffuseColor = model.Tint;
            effect.SpecularColor = Vector3.Zero;
        }
        for (int i = 0; i < model.Model.Parts.Count; ++i)
        {
            var part = model.Model.Parts[i];
            if (!PartShown(model, part)) continue;
            effect.Texture = (i < model.PartTextures.Count ? model.PartTextures[i] : null) ?? part.Texture;
            effect.CurrentTechnique.Passes[0].Apply();
            part.Draw(device);
            if (model.Counted) m_statistics.ModelTriangles += part.PrimitiveCount;
        }
        if (model.Tinted)
        {
            effect.DiffuseColor = Vector3.One;
            effect.SpecularColor = Vector3.One;
        }
        effect.Alpha = 1.0f;
        if (model.Translucent)
        {
            device.BlendState = BlendState.Opaque;
            device.DepthStencilState = DepthStencilState.Default;
        }
        if (model.EditorSelected) DrawSelectionOverlay(device, effect, model);
        if (model.Counted) ++m_statistics.ModelDraws;
    }

    /// <summary>The editor's selected thing, shaded red.</summary>
    private void DrawSelectionOverlay(GraphicsDevice device, SkinnedEffect effect, SceneModel model)
    {
        if (m_tintTexture == null)
        {
            m_tintTexture = new Texture2D(device, 1, 1);
            m_tintTexture.SetData([Color.White]);
        }
        var diffuse = effect.DiffuseColor;
        float alpha = effect.Alpha;
        var emission = effect.EmissiveColor;
        effect.EmissiveColor = new Vector3(1.0f, 0.0f, 0.0f);
        effect.DiffuseColor = Vector3.Zero;
        effect.Alpha = 0.35f;
        effect.Texture = m_tintTexture;
        device.BlendState = BlendState.NonPremultiplied;
        device.DepthStencilState = DepthStencilState.DepthRead;
        foreach (var part in model.Model!.Parts)
        {
            if (!PartShown(model, part)) continue;
            effect.CurrentTechnique.Passes[0].Apply();
            if (!m_scene.UltraActive || !DrawSmoothPart(device, part)) part.Draw(device);
        }
        effect.DiffuseColor = diffuse;
        effect.Alpha = alpha;
        effect.EmissiveColor = emission;
        device.BlendState = BlendState.Opaque;
        device.DepthStencilState = DepthStencilState.Default;
    }

    private void DrawDecals(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets)
    {
        void DrawList(List<SceneDecal> decals, BasicEffect effect)
        {
            foreach (var decal in decals)
            {
                effect.Texture = decal.Texture;
                DrawOnce(device, QuadMesh(decal.Quads), effect);
            }
        }
        m_decalEffect ??= new BasicEffect(device) { VertexColorEnabled = false, TextureEnabled = true };
        SetFog(m_decalEffect, frame.Effects);
        SetCamera(m_decalEffect, frame.Camera);
        if (frame.SignDecalPass)
        {
            device.BlendState = BlendState.AlphaBlend;
            device.RasterizerState = RasterizerState.CullCounterClockwise;
            DrawList(frame.SignDecals, m_decalEffect);
            device.BlendState = BlendState.Opaque;
        }
        if (frame.GlueStrands != null && assets.Element != null)
        {
            SetCamera(assets.Element, frame.Camera);
            DrawOnce(device, frame.GlueStrands, assets.Element);
        }
        if (frame.ElectrodeSparks.Count == 0 && frame.DynamiteSparks.Count == 0) return;
        device.BlendState = BlendState.AlphaBlend;
        device.RasterizerState = RasterizerState.CullNone;
        DrawList(frame.ElectrodeSparks, m_decalEffect);
        DrawList(frame.DynamiteSparks, m_decalEffect);
        device.RasterizerState = RasterizerState.CullCounterClockwise;
        device.BlendState = BlendState.Opaque;
    }

    private static BasicEffect? SheetEffect(SceneSheet sheet, WorldRenderAssets assets) => sheet switch
    {
        SceneSheet.Element => assets.Element,
        SceneSheet.ObjectM => assets.ObjectM,
        SceneSheet.Explo => assets.Explo,
        SceneSheet.Blupi => assets.Blupi,
        SceneSheet.Blupi1 => assets.Blupi1,
        _ => assets.BigDecor,
    };

    private void DrawBillboards(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets)
    {
        bool shadowed = m_modelShading && m_scene.ShadowMapped;
        foreach (var mesh in m_glowMeshes) mesh.Dispose();
        m_glowMeshes.Clear();
        while (m_billboardMeshes.Count < frame.Billboards.Count) m_billboardMeshes.Add(null);
        for (int i = 0; i < frame.Billboards.Count; ++i)
        {
            var batch = frame.Billboards[i];
            var effect = SheetEffect(batch.Sheet, assets);
            if (effect == null || batch.Quads.Count == 0) continue;
            if (shadowed && m_scene.UltraActive)
            {
                DrawUltraBillboards(device, batch, effect);
                continue;
            }
            var next = UploadTexturedMesh(device, QuadMesh(batch.Quads));
            m_billboardMeshes[i]?.Dispose();
            m_billboardMeshes[i] = next;
            if (shadowed)
            {
                next.Draw(device, m_scene.SpriteWith(effect.Texture, batch.Alpha, 1.0f, Vector3.One));
                continue;
            }
            SetCamera(effect, frame.Camera);
            if (batch.Alpha != 1.0f) effect.Alpha = batch.Alpha;
            next.Draw(device, effect);
            if (batch.Alpha != 1.0f) effect.Alpha = 1.0f;
        }
        if (assets.ObjectM == null || frame.Marine.Count == 0) return;
        GpuMesh.Replace(ref m_marineMesh, UploadTexturedMesh(device, QuadMesh(frame.Marine)));
        if (shadowed)
        {
            m_marineMesh!.Draw(device, m_scene.SpriteWith(assets.ObjectM.Texture, 1.0f, 1.0f, MeanGi(frame.Marine)));
            return;
        }
        SetCamera(assets.ObjectM, frame.Camera);
        m_marineMesh!.Draw(device, assets.ObjectM);
    }

    /// <summary>The display aids over everything: boxes, lines and the hidden things' pictures.</summary>
    public void DrawAids(GraphicsDevice device, SceneFrame frame, WorldRenderAssets assets)
    {
        if (frame.AidBoxes.Count == 0 && frame.AidLines.Count == 0 && frame.XrayMarkers.Count == 0) return;
        var inv = Matrix.Invert(frame.Camera.View);
        Vector3 right = inv.Right, up = inv.Up, forward = -inv.Backward;
        float pixelSize = 2.0f * MathF.Tan(frame.Camera.FieldOfView * 0.5f) / Std.Max(1, device.Viewport.Height);
        m_aidLines.Clear();
        foreach (var box in frame.AidBoxes) m_aidLines.Box(box.Center, box.Size, box.Color);
        foreach (var line in frame.AidLines) m_aidLines.Line(line.From, line.To, line.Color);
        var oldDepth = device.DepthStencilState;
        var oldBlend = device.BlendState;
        var oldRaster = device.RasterizerState;
        device.DepthStencilState = DepthStencilState.None;
        device.BlendState = BlendState.NonPremultiplied;
        device.RasterizerState = RasterizerState.CullNone;
        m_aidEffect ??= new BasicEffect(device) { TextureEnabled = true, LightingEnabled = false, FogEnabled = false };
        SetCamera(m_aidEffect, frame.Camera);
        foreach (var sheet in (SceneSheet[])[SceneSheet.Element, SceneSheet.ObjectM])
        {
            var mesh = MakeTexturedMeshBuilder();
            foreach (var marker in frame.XrayMarkers)
            {
                if (marker.Sheet != sheet) continue;
                float depth = Xna.Dot(marker.Center - frame.Camera.Position, forward);
                if (depth <= 0.05f) continue;
                float size = Std.Max(0.65f, 24.0f * pixelSize * depth);
                mesh.AddBillboard(marker.Center, new Vector2(size, size), right, up, marker.Uv);
                Vector3 r = right * (size * 0.75f), u = up * (size * 0.75f);
                m_aidLines.Line(marker.Center + r, marker.Center + u, marker.Color);
                m_aidLines.Line(marker.Center + u, marker.Center - r, marker.Color);
                m_aidLines.Line(marker.Center - r, marker.Center - u, marker.Color);
                m_aidLines.Line(marker.Center - u, marker.Center + r, marker.Color);
            }
            if (SheetEffect(sheet, assets) is not { } effect) continue;
            m_aidEffect.Texture = effect.Texture;
            DrawOnce(device, mesh.Mesh, m_aidEffect);
        }
        m_aidLines.Draw(device, frame.Camera.View, frame.Camera.Projection, false);
        device.DepthStencilState = oldDepth;
        device.BlendState = oldBlend;
        device.RasterizerState = oldRaster;
    }
}
