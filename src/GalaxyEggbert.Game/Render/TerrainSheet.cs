using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>The tiles' sheet made ready for the terrain: what each tile covers, its clear texels filled, and the atlas with borders
/// and mip maps.</summary>
public sealed class TerrainSheet : IDisposable
{
    /// <summary>object-m.png itself, for flat pictures.</summary>
    public readonly Texture2D Sheet;
    public readonly Texture2D Mipped;
    public readonly TileAtlas Atlas;
    public readonly List<TileCoverage> Coverage;
    /// <summary>The atlas's first level, RGBA.</summary>
    public readonly byte[] Texels;

    /// <summary>A PNG as it is, its colours not multiplied by the alpha.</summary>
    public static Texture2D LoadTexture(GraphicsDevice device, string path)
    {
        using var file = File.OpenRead(path);
        return Texture2D.FromStream(device, file);
    }

    public static byte[] ReadTexels(Texture2D texture)
    {
        var rgba = new byte[texture.Width * texture.Height * 4];
        texture.GetData(rgba);
        return rgba;
    }

    public TerrainSheet(GraphicsDevice device, string objectM)
    {
        string path = TextureScale.ScaledContentPath(objectM, out int scale);
        Sheet = LoadTexture(device, path);
        TextureScale.Set(Sheet, scale);
        Atlas = new TileAtlas(TileAtlas.Layout.Padded, scale);
        int width = Sheet.Width, height = Sheet.Height;
        var rgba = ReadTexels(Sheet);
        var alpha = new byte[width * height];
        for (int i = 0; i < alpha.Length; ++i) alpha[i] = rgba[i * 4 + 3];
        Coverage = ClassifyTileSheet(alpha, width, height, scale);
        MarkSeeThroughTiles(Coverage);
        FillBrickEdgesFromWholeBrick(rgba, width, height, scale);
        FillOpaqueTilesClearTexels(rgba, width, height, Coverage, scale);
        Sheet.SetData(rgba);
        var padded = Atlas.Padded;
        var level = Texels = TileAtlas.BuildPaddedSheet(rgba, width, height, scale);
        Mipped = new Texture2D(device, padded.Width, padded.Height, true, SurfaceFormat.Color);
        int w = padded.Width, h = padded.Height;
        for (int mip = 0; mip < Mipped.LevelCount; ++mip)
        {
            Mipped.SetData(mip, null, level, 0, w * h * 4);
            if (mip + 1 == Mipped.LevelCount) break;
            level = TileAtlas.DownsampleHalf(level, w, h);
            w = Std.Max(1, w / 2);
            h = Std.Max(1, h / 2);
        }
    }

    /// <summary>Each icon's mean colour, linear (Ultra's light from around).</summary>
    public Vector3[] TileAlbedos()
    {
        var padded = Atlas.Padded;
        var albedos = new Vector3[1024];
        for (int type = 0; type < albedos.Length; ++type)
        {
            albedos[type] = new Vector3(0.2f, 0.2f, 0.2f);
            if (type == 0) continue;
            var uv = Atlas.GetTileUv(type);
            if (uv.U1 <= uv.U0 || uv.V1 <= uv.V0) continue;
            albedos[type] = TileAlbedo(Texels, padded.Width, (int)(uv.U0 * padded.Width), (int)(uv.V0 * padded.Height),
                (int)(uv.U1 * padded.Width), (int)(uv.V1 * padded.Height));
        }
        return albedos;
    }

    /// <summary>The mean colour of an animated tile's frames, linear, with its mean alpha (the effects' water).</summary>
    public Vector4 MeanTint(params int[] icons)
    {
        var padded = Atlas.Padded;
        var sum = Vector4.Zero;
        int frames = 0;
        foreach (int icon in icons)
        {
            int x0 = padded.Border + icon % TileAtlas.kPaddedColumns * padded.Pitch;
            int y0 = padded.Border + icon / TileAtlas.kPaddedColumns * padded.Pitch;
            var t = TileTint(Texels, padded.Width, x0, y0, x0 + padded.Tile, y0 + padded.Tile);
            if (t.W <= 0.0f) continue;
            sum += t;
            ++frames;
        }
        return frames > 0 ? sum / frames : sum;
    }

    public void Dispose()
    {
        Sheet.Dispose();
        Mipped.Dispose();
    }
}
