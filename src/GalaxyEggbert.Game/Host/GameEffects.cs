using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>The passes round the world's picture at the levels above Off: the shadow map before it, the finish after it.</summary>
public sealed partial class GalaxyEggbertGame
{
    private static readonly Color kSkyClear = new(0, 35, 98);

    private enum Finish { None, Film, Ultra }

    /// <summary>The passes before the world's own; the world's drawing then goes into the finish's target, or straight on the screen (None).</summary>
    private Finish BeginEffects(GraphicsDevice device, WorldRenderAssets assets, int width, int height)
    {
        var effects = sceneFrame_.Effects;
        worldRenderer_.RenderShadowMap(device, sceneFrame_, assets);
        // Ultra: first what each pixel shows, and the screen's occlusion of it for the world's shaders.
        ultraAssets_.ScreenOcclusion = null;
        if (effects.Ultra && ultraFinish_.BeginGeometry(device, width, height))
        {
            if (worldRenderer_.DrawGeometry(device, sceneFrame_, assets))
                ultraAssets_.ScreenOcclusion = ultraFinish_.EndGeometry(device, sceneFrame_, SceneShaders.SunDirection);
            else device.SetRenderTarget(null);
        }
        if (effects.Ultra && ultraFinish_.Begin(device, kSkyClear, width, height)) return Finish.Ultra;
        if ((effects.Smoothing || effects.Glow) && postProcess_.Begin(device, kSkyClear)) return Finish.Film;
        if (effects.Enabled) device.Clear(kSkyClear); // the screen again after the shadow map
        return Finish.None;
    }

    /// <summary>Brings the world from the effects' target to the screen.</summary>
    private void EndEffects(GraphicsDevice device, Finish finish)
    {
        if (finish == Finish.Film) postProcess_.End(device, sceneFrame_.Effects.Glow);
        if (finish != Finish.Ultra) return;
        var scene = worldRenderer_.Scene;
        ultraFinish_.End(device, sceneFrame_, new UltraSun
        {
            Shadowed = scene.ShadowMapped, ShadowNear = scene.ShadowMap(0), ShadowFar = scene.ShadowMap(1),
            NearViewProjection = scene.LightViewProjection(0), FarViewProjection = scene.LightViewProjection(1), Direction = SceneShaders.SunDirection,
        });
    }

    /// <summary>What Ultra lights the world with, its textures made on its first frame; null at the other levels.</summary>
    private UltraSceneAssets? UltraAssetsForFrame(GraphicsDevice device)
    {
        if (!sceneFrame_.Effects.Ultra || ultraSkyData_ == null) return null;
        if (ultraSky_ == null)
        {
            var sky = ultraSkyData_;
            ultraSky_ = new Texture2D(device, sky.Width, sky.Height, true, SurfaceFormat.Color);
            ultraAssets_.EnvironmentLevels = Std.Min(ultraSky_.LevelCount, sky.Levels.Count);
            for (int level = 0; level < ultraAssets_.EnvironmentLevels; ++level)
            {
                var colors = (byte[])sky.Levels[level].Clone();
                for (int i = 3; i < colors.Length; i += 4) colors[i] = 255;
                ultraSky_.SetData(level, null, colors, 0, colors.Length);
            }
            ultraAssets_.Environment = ultraSky_;
        }
        if (ultraAssets_.TerrainNormals == null) BuildUltraTerrainMaps(device);
        return ultraAssets_;
    }

    /// <summary>The light of the world's background picture: its softer and softer levels for the reflections, its irradiance.</summary>
    private void BuildUltraSky(byte[]? rgba, int width, int height)
    {
        ultraSkyData_ = SkyEnvironment.Build(rgba, width, height, 4.0f, backgroundHaze_);
        ultraSky_?.Dispose();
        ultraSky_ = null;
        ultraAssets_.Environment = null;
        ultraAssets_.Irradiance = ultraSkyData_.Irradiance;
    }

    private void BuildUltraTerrainMaps(GraphicsDevice device)
    {
        double started = Clock.Now;
        var padded = terrainSheet_.Atlas.Padded;
        int width = padded.Width, height = padded.Height, scale = terrainSheet_.Atlas.Scale;
        Texture2D Upload(byte[] level, int w, int h)
        {
            var texture = new Texture2D(device, w, h, true, SurfaceFormat.Color);
            for (int mip = 0; ; ++mip)
            {
                texture.SetData(mip, null, level, 0, w * h * 4);
                if (mip + 1 == texture.LevelCount) return texture;
                level = TileAtlas.DownsampleHalf(level, w, h);
                w = Std.Max(1, w / 2);
                h = Std.Max(1, h / 2);
            }
        }
        // A sheet of twice the texels: its slopes per texel are half as steep, and it is fine enough as it is.
        var (normals, surface) = TerrainMaps.BuildSurfaceMaps(terrainSheet_.Texels, width, height, padded.Pitch, 3.0f * scale);
        ultraAssets_.TerrainNormals = Upload(normals, width, height);
        ultraAssets_.TerrainSurface = Upload(surface, width, height);
        var fine = scale > 1 ? (Width: width, Height: height) : TerrainMaps.UpscaledSize(width, height);
        if (scale == 1)
            ultraAssets_.TerrainAlbedo = Upload(TerrainMaps.Upscale(terrainSheet_.Texels, width, height, fine.Width, fine.Height), fine.Width, fine.Height);
        Log($"Ultra's terrain maps made ({fine.Width}x{fine.Height} colours, {width}x{height} normals and surface) in {(Clock.Now - started) * 1000.0:0} ms.");
    }
}
