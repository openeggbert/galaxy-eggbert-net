using System;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Game;

/// <summary>The kinds of mesh the game builds: positions with a texture (the HUD, billboards) or with normals too
/// (the terrain and what stands in it, lit).</summary>
public static class TexturedMesh
{
    public static MeshBuilder MakeTexturedMeshBuilder() => new(VertexAttributes.Position | VertexAttributes.TexCoord0);

    public static MeshBuilder MakeLitTexturedMeshBuilder() =>
        new(VertexAttributes.Position | VertexAttributes.Normal | VertexAttributes.TexCoord0);

    public static BuilderVertex TexturedVertex(Vector3 position, Vector2 uv) => new() { Position = position, TexCoord0 = uv };

    public static void AddCenteredBox(MeshBuilder mesh, Vector3 center, Vector3 size, in BoxFaces faces)
    {
        Vector3 half = size * 0.5f;
        mesh.AddBox(center - half, center + half, faces);
    }

    public static void AddCenteredBox(MeshBuilder mesh, Vector3 center, Vector3 size, UvRect uv) =>
        AddCenteredBox(mesh, center, size, BoxFaces.All(uv));

    private static readonly Vector3[] normals_ = [new(0, 0, 1), new(0, 0, -1), new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0)];
    private static readonly Vector3[] right_ = [new(1, 0, 0), new(-1, 0, 0), new(0, 0, -1), new(0, 0, 1), new(1, 0, 0), new(1, 0, 0)];
    private static readonly Vector3[] up_ = [new(0, 1, 0), new(0, 1, 0), new(0, 1, 0), new(0, 1, 0), new(0, 0, -1), new(0, 0, 1)];

    /// <summary>An open cube whose inner faces show too: each face has a reverse copy with an upright picture.</summary>
    public static void AddDoubleSidedCenteredBox(MeshBuilder mesh, Vector3 center, in BoxFaces faces)
    {
        for (int face = 0; face < 6; ++face)
        {
            var style = faces[face];
            if (!style.Visible) continue;
            Vector3 c = center + normals_[face] * 0.5f, r = right_[face] * 0.5f, u = up_[face] * 0.5f;
            var uv = style.Uv;
            mesh.AddDoubleSidedQuad([c - r - u, c + r - u, c + r + u, c - r + u],
                [new(uv.U0, uv.V1), new(uv.U1, uv.V1), new(uv.U1, uv.V0), new(uv.U0, uv.V0)]);
        }
    }

    public static GpuMesh UploadTexturedMesh(GraphicsDevice device, MeshData mesh) =>
        GpuMesh.Upload(device, mesh, VertexLayout.PositionTexture);

    public static GpuMesh UploadLitTexturedMesh(GraphicsDevice device, MeshData mesh) =>
        GpuMesh.Upload(device, mesh, VertexLayout.PositionNormalTexture);

    public static GpuMesh UploadLitColoredTexturedMesh(GraphicsDevice device, MeshData mesh) =>
        GpuMesh.Upload(device, mesh, VertexLayout.PositionNormalColorTexture);

    /// <summary>A lit mesh for an effect without lights (AlphaTestEffect): each vertex takes the brightness the terrain's
    /// light gives its normal; colours it already has (the ambient occlusion) stay as a factor. Changes the mesh.</summary>
    public static GpuMesh UploadBakedLitTexturedMesh(GraphicsDevice device, MeshData mesh)
    {
        BakeLight(mesh);
        return GpuMesh.Upload(device, mesh, VertexLayout.PositionColorTexture);
    }

    public static void BakeLight(MeshData mesh)
    {
        bool occluded = mesh.Colors.Count == mesh.Positions.Count;
        if (!occluded)
        {
            mesh.Colors.Clear();
            for (int i = 0; i < mesh.Positions.Count; ++i) mesh.Colors.Add(Color.White);
        }
        for (int i = 0; i < mesh.Normals.Count && i < mesh.Colors.Count; ++i)
        {
            var normal = mesh.Normals[i];
            float brightness = TerrainFaceBrightness(normal.X, normal.Y, normal.Z);
            if (occluded) brightness *= mesh.Colors[i].R / 255.0f;
            mesh.Colors[i] = Xna.Color(brightness, brightness, brightness);
        }
    }
}
