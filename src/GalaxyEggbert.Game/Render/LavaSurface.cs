using System;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Game;

/// <summary>Lava in 3D: each cell a pool with a waving top from the original's own frames (LavaHeight), coloured from the
/// tile's opaque body, dark in the troughs and yellow on the crests.</summary>
public static class LavaSurface
{
    // A cell inside a pool draws its wave on a coarser grid: the whole pool is built again at every step.
    public const int kLavaInnerGridX = 4;
    public const int kLavaInnerGridZ = 3;

    /// <summary>On which sides lava goes on (no wall there), and whether anything is below.</summary>
    public record struct LavaNeighbours(bool PosX, bool NegX, bool PosZ, bool NegZ, bool Below);

    private const float kSampleTop = 0.30f;
    private const float kHighest = 0.50f;

    private static Vector2 Uv(UvRect tile, float u, float height)
    {
        float sampled = Std.Clamp(height, 0.0f, kHighest) * (kSampleTop / kHighest);
        return new Vector2(tile.U0 + Std.Clamp(u, 0.02f, 0.98f) * (tile.U1 - tile.U0), tile.V0 + (1.0f - sampled) * (tile.V1 - tile.V0));
    }

    public static void AppendLavaCell(MeshBuilder mesh, Vector3 center, int frame, UvRect tile, LavaNeighbours beside)
    {
        frame = Std.Clamp(frame, 0, kLavaFrames - 1);
        float x0 = center.X - 0.5f;
        float z0 = center.Z - 0.5f;
        float y0 = center.Y - 0.5f;
        bool inner = beside.PosX && beside.NegX && beside.PosZ && beside.NegZ;
        int nx = inner ? kLavaInnerGridX : kLavaGridX;
        int nz = inner ? kLavaInnerGridZ : kLavaGridZ;
        float HeightAt(int ix, int iz) => LavaSurfaceHeight(frame, ix / (float)(nx - 1), iz / (float)(nz - 1));
        uint first = 0;
        for (int iz = 0; iz < nz; ++iz)
        {
            for (int ix = 0; ix < nx; ++ix)
            {
                float u = ix / (float)(nx - 1);
                float w = iz / (float)(nz - 1);
                float dhdx = (HeightAt(Std.Min(ix + 1, nx - 1), iz) - HeightAt(Std.Max(ix - 1, 0), iz)) /
                             ((Std.Min(ix + 1, nx - 1) - Std.Max(ix - 1, 0)) / (float)(nx - 1));
                float dhdz = (HeightAt(ix, Std.Min(iz + 1, nz - 1)) - HeightAt(ix, Std.Max(iz - 1, 0))) /
                             ((Std.Min(iz + 1, nz - 1) - Std.Max(iz - 1, 0)) / (float)(nz - 1));
                uint index = mesh.AddVertex(new BuilderVertex
                {
                    Position = new Vector3(x0 + u, y0 + HeightAt(ix, iz), z0 + w),
                    Normal = Xna.Normalize(new Vector3(-dhdx, 1.0f, -dhdz)),
                    TexCoord0 = Uv(tile, u, HeightAt(ix, iz)),
                });
                if (ix == 0 && iz == 0) first = index;
            }
        }
        for (int iz = 0; iz + 1 < nz; ++iz)
        {
            for (int ix = 0; ix + 1 < nx; ++ix)
            {
                uint a = first + (uint)(iz * nx + ix);
                uint b = a + 1;
                uint c = a + (uint)nx;
                uint d = c + 1;
                mesh.AddTriangle(a, b, d);
                mesh.AddTriangle(a, d, c);
            }
        }
        float rim = y0 + kLavaRimHeight;
        // Along the bottom edge from left to right, seen from outside.
        void Wall(Vector3 p0, Vector3 p1, Vector3 normal)
        {
            uint start = mesh.AddVertex(new BuilderVertex { Normal = normal, Position = p0, TexCoord0 = Uv(tile, 0.0f, 0.0f) });
            mesh.AddVertex(new BuilderVertex { Normal = normal, Position = new Vector3(p1.X, p0.Y, p1.Z), TexCoord0 = Uv(tile, 1.0f, 0.0f) });
            mesh.AddVertex(new BuilderVertex { Normal = normal, Position = new Vector3(p1.X, rim, p1.Z), TexCoord0 = Uv(tile, 1.0f, kLavaRimHeight) });
            mesh.AddVertex(new BuilderVertex { Normal = normal, Position = new Vector3(p0.X, rim, p0.Z), TexCoord0 = Uv(tile, 0.0f, kLavaRimHeight) });
            mesh.AddTriangle(start, start + 2, start + 1);
            mesh.AddTriangle(start, start + 3, start + 2);
        }
        float x1 = x0 + 1.0f;
        float z1 = z0 + 1.0f;
        if (!beside.PosZ) Wall(new Vector3(x0, y0, z1), new Vector3(x1, y0, z1), new Vector3(0.0f, 0.0f, 1.0f));
        if (!beside.NegZ) Wall(new Vector3(x1, y0, z0), new Vector3(x0, y0, z0), new Vector3(0.0f, 0.0f, -1.0f));
        if (!beside.PosX) Wall(new Vector3(x1, y0, z1), new Vector3(x1, y0, z0), new Vector3(1.0f, 0.0f, 0.0f));
        if (!beside.NegX) Wall(new Vector3(x0, y0, z0), new Vector3(x0, y0, z1), new Vector3(-1.0f, 0.0f, 0.0f));
        if (beside.Below) return;
        var floor = new BuilderVertex { Normal = new Vector3(0.0f, -1.0f, 0.0f), TexCoord0 = Uv(tile, 0.5f, 0.0f), Position = new Vector3(x0, y0, z0) };
        uint corner = mesh.AddVertex(floor);
        floor.Position = new Vector3(x1, y0, z0);
        mesh.AddVertex(floor);
        floor.Position = new Vector3(x1, y0, z1);
        mesh.AddVertex(floor);
        floor.Position = new Vector3(x0, y0, z1);
        mesh.AddVertex(floor);
        mesh.AddTriangle(corner, corner + 2, corner + 1);
        mesh.AddTriangle(corner, corner + 3, corner + 2);
    }
}
