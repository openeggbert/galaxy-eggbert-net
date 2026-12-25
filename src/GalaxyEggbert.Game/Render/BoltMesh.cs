using System;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;
using static GalaxyEggbert.Game.BoltPaths;

namespace GalaxyEggbert.Game;

/// <summary>Lightning in 3D: the drawn bolt's lines as tubes.</summary>
public static class BoltMesh
{
    public const int kBoltSides = 6;

    /// <summary>The lines of a range as tubes, all in one colour; the function puts a point into the world.</summary>
    public static void AppendPolylineTubes(MeshBuilder mesh, BoltPoint[] points, BoltPolyline[] polylines, BoltPolyline range, Vector2 uv,
        Vector3 normal, Func<Vector3, Vector3> place)
    {
        Span<uint> ring = stackalloc uint[2 * kBoltSides];
        for (int line = range.First; line < range.First + range.Count; ++line)
        {
            var poly = polylines[line];
            for (int k = poly.First; k + 1 < poly.First + poly.Count; ++k)
            {
                var a = points[k];
                var b = points[k + 1];
                Vector3 pa = new(a.X, a.Y, 0.0f), pb = new(b.X, b.Y, 0.0f);
                Vector3 dir = pb - pa;
                if (Xna.Length(dir) < 1e-5f) continue;
                dir = Xna.Normalize(dir);
                Vector3 n1 = new(0.0f, 0.0f, 1.0f);
                Vector3 n2 = Xna.Normalize(Xna.Cross(dir, n1));
                Vector3 RingPoint(Vector3 p, float r, int i)
                {
                    float t = 6.2831853f * i / kBoltSides;
                    return place(p + (n1 * MathF.Cos(t) + n2 * MathF.Sin(t)) * r);
                }
                for (int end = 0; end < 2; ++end)
                {
                    for (int i = 0; i < kBoltSides; ++i)
                    {
                        var v = new BuilderVertex
                        {
                            Position = RingPoint(end == 0 ? pa : pb, end == 0 ? a.HalfWidth : b.HalfWidth, i),
                            Normal = normal,
                            TexCoord0 = uv,
                        };
                        ring[end * kBoltSides + i] = mesh.AddVertex(v);
                    }
                }
                Vector3 axisMid = place((pa + pb) * 0.5f);
                // Outward faces, whichever way the placing turns them.
                void Triangle(uint i0, uint i1, uint i2, Vector3 p0, Vector3 p1, Vector3 p2)
                {
                    Vector3 outward = (p0 + p1 + p2) * (1.0f / 3.0f) - axisMid;
                    if (Xna.Dot(Xna.Cross(p1 - p0, p2 - p0), outward) > 0.0f) mesh.AddTriangle(i0, i2, i1);
                    else mesh.AddTriangle(i0, i1, i2);
                }
                for (int i = 0; i < kBoltSides; ++i)
                {
                    int j = (i + 1) % kBoltSides;
                    Vector3 a0 = RingPoint(pa, a.HalfWidth, i), a1 = RingPoint(pa, a.HalfWidth, j);
                    Vector3 b0 = RingPoint(pb, b.HalfWidth, i), b1 = RingPoint(pb, b.HalfWidth, j);
                    Triangle(ring[i], ring[j], ring[kBoltSides + j], a0, a1, b1);
                    Triangle(ring[i], ring[kBoltSides + j], ring[kBoltSides + i], a0, b1, b0);
                }
            }
        }
    }

    /// <summary>One cell's bolt, turned about its middle; the normal is the light's own, so it is fully lit.</summary>
    public static void AppendBoltCell(MeshBuilder mesh, Vector3 center, int frame, UvRect tile, float yawRadians)
    {
        frame = Std.Clamp(frame, 0, 2);
        var core = kBoltCoreTexel[frame];
        Vector2 uv = new(tile.U0 + core.U * (tile.U1 - tile.U0), tile.V0 + core.V * (tile.V1 - tile.V0));
        Vector3 lit = Xna.Normalize(new Vector3(-kTerrainLight.DirectionX, -kTerrainLight.DirectionY, -kTerrainLight.DirectionZ));
        float c = MathF.Cos(yawRadians), s = MathF.Sin(yawRadians);
        AppendPolylineTubes(mesh, kBoltPoints, kBoltPolylines, kBoltFrames[frame], uv, lit,
            p => new Vector3(center.X + p.X * c + p.Z * s, center.Y + p.Y, center.Z - p.X * s + p.Z * c));
    }

    /// <summary>The cell's own turn; a column's eight cells share it, so its bolt goes through.</summary>
    public static float BoltCellYaw(int x, int y, int z)
    {
        uint h = unchecked((uint)x * 73856093u ^ (uint)z * 19349663u ^ (uint)(y / 8) * 83492791u);
        return h % 360u * 0.0174533f;
    }
}
