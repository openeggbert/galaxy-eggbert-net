using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Engine;

/// <summary>Unlit coloured lines (cna-engine's DebugDraw, the part the game uses).</summary>
public sealed class DebugDraw
{
    private readonly List<VertexPositionColor> vertices_ = [];
    private BasicEffect? effect_;

    public void Clear() => vertices_.Clear();

    public void Line(Vector3 from, Vector3 to, Color color)
    {
        vertices_.Add(new VertexPositionColor(from, color));
        vertices_.Add(new VertexPositionColor(to, color));
    }

    public void Box(Vector3 center, Vector3 size, Color color)
    {
        var a = center - size * 0.5f;
        var b = center + size * 0.5f;
        ReadOnlySpan<Vector3> corners =
        [
            new(a.X, a.Y, a.Z), new(b.X, a.Y, a.Z), new(b.X, b.Y, a.Z), new(a.X, b.Y, a.Z),
            new(a.X, a.Y, b.Z), new(b.X, a.Y, b.Z), new(b.X, b.Y, b.Z), new(a.X, b.Y, b.Z),
        ];
        ReadOnlySpan<int> edges = [0, 1, 1, 2, 2, 3, 3, 0, 4, 5, 5, 6, 6, 7, 7, 4, 0, 4, 1, 5, 2, 6, 3, 7];
        for (int i = 0; i < edges.Length; i += 2) Line(corners[edges[i]], corners[edges[i + 1]], color);
    }

    public void Draw(GraphicsDevice device, Matrix view, Matrix projection, bool depthTest)
    {
        if (vertices_.Count == 0) return;
        effect_ ??= new BasicEffect(device)
        {
            VertexColorEnabled = true, LightingEnabled = false, TextureEnabled = false, FogEnabled = false,
        };
        effect_.World = Matrix.Identity;
        effect_.View = view;
        effect_.Projection = PixelCentre.Apply(projection, device);
        var blend = device.BlendState;
        var depth = device.DepthStencilState;
        var rasterizer = device.RasterizerState;
        device.BlendState = BlendState.AlphaBlend;
        device.DepthStencilState = depthTest ? DepthStencilState.DepthRead : DepthStencilState.None;
        device.RasterizerState = RasterizerState.CullNone;
        var lines = vertices_.ToArray();
        foreach (var pass in effect_.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawUserPrimitives(PrimitiveType.LineList, lines, 0, lines.Length / 2);
        }
        device.BlendState = blend;
        device.DepthStencilState = depth;
        device.RasterizerState = rasterizer;
    }
}
