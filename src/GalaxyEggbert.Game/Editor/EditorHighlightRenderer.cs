using System;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Editor;

/// <summary>The box round the cell under the cursor (blue), a chosen box of cells (yellow) or a chosen object (red).</summary>
public sealed class EditorHighlightRenderer : IDisposable
{
    private const float kHalf = 0.5f + 0.10f * 0.5f; // a cell and the padding that keeps the box off its faces

    private static readonly RasterizerState kWireframe = new() { CullMode = CullMode.None, FillMode = FillMode.WireFrame };

    private BasicEffect? effect_;
    private GpuMesh? mesh_;
    private bool visible_, hasWireframeEdges_;
    private (Vector3 Min, Vector3 Max)? last_;

    public void ShowCell(GraphicsDevice device, float centerX, float centerY, float centerZ)
    {
        Rebuild(device, new Vector3(centerX - kHalf, centerY - kHalf, centerZ - kHalf),
            new Vector3(centerX + kHalf, centerY + kHalf, centerZ + kHalf), new Vector3(0.05f, 0.85f, 1.0f));
        hasWireframeEdges_ = true;
    }

    public void ShowBox(GraphicsDevice device, float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
    {
        Rebuild(device, new Vector3(minX - kHalf, minY - kHalf, minZ - kHalf),
            new Vector3(maxX + kHalf, maxY + kHalf, maxZ + kHalf), new Vector3(1.0f, 0.9f, 0.2f));
        hasWireframeEdges_ = false;
    }

    public void ShowSelectedObject(GraphicsDevice device, float centerX, float centerY, float centerZ)
    {
        Rebuild(device, new Vector3(centerX - kHalf, centerY - kHalf, centerZ - kHalf),
            new Vector3(centerX + kHalf, centerY + kHalf, centerZ + kHalf), new Vector3(1.0f, 0.05f, 0.05f));
        hasWireframeEdges_ = true;
    }

    public void Hide() => visible_ = false;

    // As in the original, a box of the same bounds keeps the colour it was first shown with.
    private void Rebuild(GraphicsDevice device, Vector3 min, Vector3 max, Vector3 color)
    {
        if (visible_ && last_ == (min, max)) return;
        effect_ ??= new BasicEffect(device) { TextureEnabled = false, VertexColorEnabled = false, Alpha = 0.35f };
        effect_.DiffuseColor = color;
        var mesh = MakeTexturedMeshBuilder();
        AddCenteredBox(mesh, new Vector3((min.X + max.X) * 0.5f, (min.Y + max.Y) * 0.5f, (min.Z + max.Z) * 0.5f),
            new Vector3(max.X - min.X, max.Y - min.Y, max.Z - min.Z), UvRect.Full);
        GpuMesh.Replace(ref mesh_, UploadTexturedMesh(device, mesh.Mesh));
        last_ = (min, max);
        visible_ = true;
    }

    public void Draw(GraphicsDevice device, Camera camera)
    {
        if (!visible_ || mesh_ == null || effect_ == null) return;
        effect_.World = Matrix.Identity;
        effect_.View = camera.View;
        effect_.Projection = PixelCentre.Apply(camera.Projection, device);
        device.BlendState = BlendState.NonPremultiplied;
        device.DepthStencilState = DepthStencilState.DepthRead;
        // The edges carry the shape of a single cell, whose inside stays nearly clear.
        effect_.Alpha = hasWireframeEdges_ ? 0.08f : 0.35f;
        mesh_.Draw(device, effect_);
        if (hasWireframeEdges_)
        {
            device.RasterizerState = kWireframe;
            effect_.Alpha = 1.0f;
            mesh_.Draw(device, effect_);
            device.RasterizerState = RasterizerState.CullCounterClockwise;
        }
        device.DepthStencilState = DepthStencilState.Default;
        device.BlendState = BlendState.Opaque;
    }

    public void Dispose()
    {
        mesh_?.Dispose();
        effect_?.Dispose();
    }
}
