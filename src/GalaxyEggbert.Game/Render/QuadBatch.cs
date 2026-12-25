using System;
using System.Collections.Generic;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>Flat pictures on the screen, collected by texture and drawn as one mesh.</summary>
public static class QuadBatch
{
    public record struct Rect(float X0, float Y0, float X1, float Y1);

    /// <summary>Corners in pixels, the texture's part, and a turn in degrees about the middle, clockwise.</summary>
    public record struct Quad(float X0, float Y0, float X1, float Y1, float U0, float V0, float U1, float V1, float Rotation = 0.0f);

    public static bool InRect(float x, float y, Rect r) => x >= r.X0 && x < r.X1 && y >= r.Y0 && y < r.Y1;

    public static void AppendQuadUv(MeshBuilder mesh, float x0, float y0, float x1, float y1, float u0, float v0, float u1, float v1)
    {
        uint c0 = mesh.AddVertex(TexturedVertex(new Vector3(x0, y0, 0.0f), new Vector2(u0, v0)));
        uint c1 = mesh.AddVertex(TexturedVertex(new Vector3(x1, y0, 0.0f), new Vector2(u1, v0)));
        uint c2 = mesh.AddVertex(TexturedVertex(new Vector3(x1, y1, 0.0f), new Vector2(u1, v1)));
        uint c3 = mesh.AddVertex(TexturedVertex(new Vector3(x0, y1, 0.0f), new Vector2(u0, v1)));
        mesh.AddQuad(c0, c1, c2, c3);
    }

    public static void AppendRotatedQuadUv(MeshBuilder mesh, float centerX, float centerY, float halfW, float halfH, float rotationDegrees,
        float u0, float v0, float u1, float v1)
    {
        float rad = rotationDegrees * (3.14159265f / 180.0f);
        float c = MathF.Cos(rad);
        float s = MathF.Sin(rad);
        Vector3 Rotate(float dx, float dy) => new(centerX + dx * c - dy * s, centerY + dx * s + dy * c, 0.0f);
        uint c0 = mesh.AddVertex(TexturedVertex(Rotate(-halfW, -halfH), new Vector2(u0, v0)));
        uint c1 = mesh.AddVertex(TexturedVertex(Rotate(halfW, -halfH), new Vector2(u1, v0)));
        uint c2 = mesh.AddVertex(TexturedVertex(Rotate(halfW, halfH), new Vector2(u1, v1)));
        uint c3 = mesh.AddVertex(TexturedVertex(Rotate(-halfW, halfH), new Vector2(u0, v1)));
        mesh.AddQuad(c0, c1, c2, c3);
    }

    public static void AppendQuad(MeshBuilder mesh, in Quad q)
    {
        if (q.Rotation != 0.0f)
            AppendRotatedQuadUv(mesh, (q.X0 + q.X1) * 0.5f, (q.Y0 + q.Y1) * 0.5f, (q.X1 - q.X0) * 0.5f, (q.Y1 - q.Y0) * 0.5f, q.Rotation,
                q.U0, q.V0, q.U1, q.V1);
        else
            AppendQuadUv(mesh, q.X0, q.Y0, q.X1, q.Y1, q.U0, q.V0, q.U1, q.V1);
    }

    /// <summary>Draws the quads in pixels of a viewport with the effect's texture. The holder keeps the buffers until the next
    /// call.</summary>
    public static void FlushQuads(GraphicsDevice device, BasicEffect effect, ref GpuMesh? renderer, List<Quad> quads, int viewportW,
        int viewportH, float alpha)
    {
        if (quads.Count == 0) return;
        var mesh = MakeTexturedMeshBuilder();
        foreach (var q in quads) AppendQuad(mesh, q);
        effect.World = Matrix.Identity;
        effect.View = Matrix.Identity;
        effect.Projection = PixelCentre.Apply(Matrix.CreateOrthographicOffCenter(0.0f, viewportW, viewportH, 0.0f, 0.0f, 1.0f), viewportW, viewportH);
        effect.Alpha = alpha;
        // BasicEffect multiplies its colour by Alpha and the overlays' blend (NonPremultiplied) does so again: the colour is
        // divided by it first.
        var diffuse = effect.DiffuseColor;
        if (alpha > 0.0f && alpha < 1.0f) effect.DiffuseColor = diffuse * (1.0f / alpha);
        GpuMesh.Replace(ref renderer, UploadTexturedMesh(device, mesh.Mesh));
        renderer!.Draw(device, effect);
        effect.Alpha = 1.0f;
        effect.DiffuseColor = diffuse;
    }
}
