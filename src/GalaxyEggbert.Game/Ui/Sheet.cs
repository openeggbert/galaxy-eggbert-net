using System;
using System.Collections.Generic;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>A picture of the overlays with its effect and the buffers of what is drawn from it.</summary>
public sealed class Sheet : IDisposable
{
    public readonly Texture2D Texture;
    public readonly BasicEffect Effect;
    public readonly int Scale;
    public readonly float Width, Height;
    private GpuMesh? mesh_;

    public Sheet(GraphicsDevice device, string path)
    {
        Texture = TerrainSheet.LoadTexture(device, TextureScale.ScaledContentPath(path, out Scale));
        TextureScale.Set(Texture, Scale);
        Width = TextureScale.LogicalWidth(Texture);
        Height = TextureScale.LogicalHeight(Texture);
        Effect = new BasicEffect(device) { TextureEnabled = true, Texture = Texture };
    }

    /// <summary>No picture: one colour, the effect's.</summary>
    public Sheet(GraphicsDevice device)
    {
        Texture = null!;
        Effect = new BasicEffect(device);
    }

    /// <summary>The same picture in white, so that the effect's colour is the drawn one.</summary>
    public Sheet(GraphicsDevice device, Sheet other)
    {
        var texels = new Color[other.Texture.Width * other.Texture.Height];
        other.Texture.GetData(texels);
        for (int i = 0; i < texels.Length; ++i) texels[i] = new Color(255, 255, 255, (int)texels[i].A);
        Texture = new Texture2D(device, other.Texture.Width, other.Texture.Height);
        Texture.SetData(texels);
        (Scale, Width, Height) = (other.Scale, other.Width, other.Height);
        TextureScale.Set(Texture, Scale);
        Effect = new BasicEffect(device) { TextureEnabled = true, Texture = Texture };
    }

    public void Flush(GraphicsDevice device, List<Quad> quads, int viewportW, int viewportH, float alpha) =>
        FlushQuads(device, Effect, ref mesh_, quads, viewportW, viewportH, alpha);

    /// <summary>A mesh in screen pixels (a turned picture). The colour is not divided by the alpha, as the original leaves it.</summary>
    public void DrawMesh(GraphicsDevice device, MeshData mesh, int viewportW, int viewportH, float alpha)
    {
        Effect.World = Effect.View = Matrix.Identity;
        Effect.Projection = PixelCentre.Apply(Matrix.CreateOrthographicOffCenter(0.0f, viewportW, viewportH, 0.0f, 0.0f, 1.0f), viewportW, viewportH);
        Effect.Alpha = alpha;
        GpuMesh.Replace(ref mesh_, TexturedMesh.UploadTexturedMesh(device, mesh));
        mesh_!.Draw(device, Effect);
        Effect.Alpha = 1.0f;
    }

    /// <summary>A tile of a sheet of equal tiles, without an inset.</summary>
    public Quad Tile(float x0, float y0, float x1, float y1, int icon, float size, int columns)
    {
        int column = icon % columns, row = icon / columns;
        return new Quad(x0, y0, x1, y1, column * size / Width, row * size / Height, (column + 1) * size / Width, (row + 1) * size / Height);
    }

    /// <summary>A cell with half a texel cut off, so that nothing of its neighbours is filtered in.</summary>
    public Quad Cell(float x0, float y0, float x1, float y1, int icon, float size, int columns)
    {
        var uv = TextMetrics.AtlasCellUv(icon, columns, size, size, Width, Height, Scale);
        return new Quad(x0, y0, x1, y1, uv.U0, uv.V0, uv.U1, uv.V1);
    }

    /// <summary>Appends a line of text (this is the font's sheet): the pen's x in pixels, the scale of a glyph's cell.</summary>
    public void AppendText(List<Quad> quads, string text, float x, float y, float glyphScale)
    {
        float cell = 32.0f * glyphScale;
        for (int at = 0; at < text.Length;)
        {
            int glyph = TextMetrics.NextGlyph(text, ref at);
            var uv = TextMetrics.GlyphUv(glyph, Width, Height, Scale);
            quads.Add(new Quad(x, y, x + cell, y + cell, uv.U0, uv.V0, uv.U1, uv.V1));
            x += TextMetrics.GlyphAdvance(glyph) * glyphScale;
        }
    }

    public void Dispose()
    {
        mesh_?.Dispose();
        Effect.Dispose();
        Texture?.Dispose();
    }
}
