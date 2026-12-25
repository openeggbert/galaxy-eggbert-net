using System;
using System.Collections.Generic;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Game;

/// <summary>What the indirect light of the terrain is worked out from.</summary>
public sealed class TerrainGiSettings
{
    public const int kReach = 12;

    /// <summary>By icon, linear.</summary>
    public Vector3[] Albedo = [];
    public Vector3 SunDirection = new(0.0f, -1.0f, 0.0f);
    public float Minimum = 0.45f;
    public float Maximum = 2.0f;
    public int Reach = kReach;
}

/// <summary>The light worked out once into the terrain's vertex colours: the dark corners (the High level) and the light that
/// comes round corners (the Ultra level).</summary>
public static class TerrainLightBaking
{
    public const float kUltraAmbient = 0.3617f;
    public const float kUltraSun = 0.7516f;

    private static readonly float[] levels_ = [1.0f, 0.8f, 0.66f, 0.56f, 0.5f];

    private static bool OnHalf(float value) => MathF.Abs(value - MathF.Floor(value) - 0.5f) < 0.02f;

    private static float Component(Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

    /// <summary>Darkens the corners of the cubes' faces by the solid cells round each in front of the face.</summary>
    public static void BakeAmbientOcclusion(MeshData mesh, World world, List<TileCoverage> tileCoverage, int centerX, int centerZ)
    {
        int n = world.BlocksPerAxis;
        mesh.Colors.Clear();
        mesh.Colors.EnsureCapacity(mesh.Positions.Count);
        for (int i = 0; i < mesh.Positions.Count; ++i) mesh.Colors.Add(Color.White);
        Span<float> front = stackalloc float[3];
        Span<float> cell = stackalloc float[3];
        for (int i = 0; i < mesh.Positions.Count && i < mesh.Normals.Count; ++i)
        {
            var p = mesh.Positions[i];
            var normal = mesh.Normals[i];
            int axis = -1;
            for (int a = 0; a < 3; ++a)
                if (MathF.Abs(Component(normal, a)) > 0.99f) axis = a;
            if (axis < 0 || !OnHalf(p.X) || !OnHalf(p.Y) || !OnHalf(p.Z)) continue;
            front[0] = p.X;
            front[1] = p.Y;
            front[2] = p.Z;
            front[axis] += Component(normal, axis) > 0.0f ? 0.5f : -0.5f;
            int u = (axis + 1) % 3;
            int v = (axis + 2) % 3;
            int solid = 0;
            for (float du = -0.5f; du < 1.0f; du += 1.0f)
            {
                for (float dv = -0.5f; dv < 1.0f; dv += 1.0f)
                {
                    front.CopyTo(cell);
                    cell[u] += du;
                    cell[v] += dv;
                    int gx = Std.Lround(cell[0]) + centerX;
                    int gy = Std.Lround(cell[1]);
                    int gz = Std.Lround(cell[2]) + centerZ;
                    if (gx >= 0 && gy >= 0 && gz >= 0 && gx < n && gy < n && gz < n && IsTerrainOccluder(world.GetBlock(gx, gy, gz), tileCoverage))
                        ++solid;
                }
            }
            float level = levels_[solid];
            mesh.Colors[i] = Xna.Color(level, level, level);
        }
    }

    private static readonly Vector3[] hemisphere_ = HemisphereDirections();

    private static Vector3[] HemisphereDirections()
    {
        var directions = new Vector3[16];
        for (int i = 0; i < 16; ++i)
        {
            float u = (i + 0.5f) / 16.0f;
            uint bits = (uint)i;
            bits = (bits << 16) | (bits >> 16);
            bits = ((bits & 0x55555555u) << 1) | ((bits & 0xAAAAAAAAu) >> 1);
            bits = ((bits & 0x33333333u) << 2) | ((bits & 0xCCCCCCCCu) >> 2);
            bits = ((bits & 0x0F0F0F0Fu) << 4) | ((bits & 0xF0F0F0F0u) >> 4);
            bits = ((bits & 0x00FF00FFu) << 8) | ((bits & 0xFF00FF00u) >> 8);
            float v = bits * 2.3283064365386963e-10f;
            float radius = MathF.Sqrt(u);
            float angle = 6.28318530718f * v;
            directions[i] = new Vector3(radius * MathF.Cos(angle), radius * MathF.Sin(angle), MathF.Sqrt(Std.Max(0.0f, 1.0f - u)));
        }
        return directions;
    }

    private readonly record struct Cell(int X, int Y, int Z);

    private readonly struct Grid(World world, List<TileCoverage> coverage)
    {
        private readonly int n_ = world.BlocksPerAxis;
        public bool Inside(Cell c) => c.X >= 0 && c.Y >= 0 && c.Z >= 0 && c.X < n_ && c.Y < n_ && c.Z < n_;
        public ushort Type(Cell c) => world.GetBlock(c.X, c.Y, c.Z).Type;
        public bool Solid(Cell c) => Inside(c) && IsTerrainOccluder(world.GetBlock(c.X, c.Y, c.Z), coverage);
    }

    private enum Ray
    {
        Sky,
        Hit,
        Void,
    }

    private static Ray March(in Grid grid, float x, float y, float z, Vector3 d, int reach, out Cell hit, out Cell before)
    {
        hit = before = default;
        Cell last = new(Std.Lround(x), Std.Lround(y), Std.Lround(z));
        for (float t = 0.35f; t <= reach; t += 0.35f)
        {
            Cell c = new(Std.Lround(x + d.X * t), Std.Lround(y + d.Y * t), Std.Lround(z + d.Z * t));
            if (c == last) continue;
            if (!grid.Inside(c)) return c.Y < 0 ? Ray.Void : Ray.Sky;
            if (grid.Solid(c))
            {
                hit = c;
                before = last;
                return Ray.Hit;
            }
            last = c;
        }
        return Ray.Sky;
    }

    /// <summary>The sky and the light bounced once that a face in front of a cell gets, over the plain ambient light.</summary>
    public static Vector3 FaceIndirectLight(World world, List<TileCoverage> coverage, int x, int y, int z, Vector3 normal,
        TerrainGiSettings settings) => FaceIndirectLight(new Grid(world, coverage), new Cell(x, y, z), normal, settings);

    private static Vector3 FaceIndirectLight(in Grid grid, Cell cell, Vector3 normal, TerrainGiSettings settings)
    {
        Vector3 helper = MathF.Abs(normal.Y) < 0.9f ? new Vector3(0.0f, 1.0f, 0.0f) : new Vector3(1.0f, 0.0f, 0.0f);
        Vector3 t = Xna.Normalize(Xna.Cross(helper, normal));
        Vector3 b = Xna.Cross(normal, t);
        Vector3 toSun = new(-settings.SunDirection.X, -settings.SunDirection.Y, -settings.SunDirection.Z);
        float ox = cell.X - normal.X * 0.45f;
        float oy = cell.Y - normal.Y * 0.45f;
        float oz = cell.Z - normal.Z * 0.45f;
        float sky = 0.0f;
        Vector3 bounce = Vector3.Zero;
        foreach (var local in hemisphere_)
        {
            Vector3 d = new(t.X * local.X + b.X * local.Y + normal.X * local.Z, t.Y * local.X + b.Y * local.Y + normal.Y * local.Z,
                t.Z * local.X + b.Z * local.Y + normal.Z * local.Z);
            var ray = March(grid, ox, oy, oz, d, settings.Reach, out var hit, out var before);
            if (ray != Ray.Hit)
            {
                sky += ray == Ray.Sky ? 1.0f : 0.0f;
                continue;
            }
            Vector3 m = new(before.X - hit.X, before.Y - hit.Y, before.Z - hit.Z);
            float length = MathF.Sqrt(m.X * m.X + m.Y * m.Y + m.Z * m.Z);
            Vector3 face = length > 0.0f ? new Vector3(m.X / length, m.Y / length, m.Z / length) : normal;
            float sun = Std.Max(0.0f, face.X * toSun.X + face.Y * toSun.Y + face.Z * toSun.Z);
            if (sun > 0.0f && March(grid, before.X, before.Y, before.Z, toSun, 48, out _, out _) == Ray.Hit) sun = 0.0f;
            ushort type = grid.Type(hit);
            Vector3 albedo = type < settings.Albedo.Length ? settings.Albedo[type] : new Vector3(0.2f, 0.2f, 0.2f);
            float light = kUltraSun * sun + kUltraAmbient * 0.5f;
            bounce = new Vector3(bounce.X + albedo.X * light, bounce.Y + albedo.Y * light, bounce.Z + albedo.Z * light);
        }
        float count = hemisphere_.Length;
        float s = sky / count;
        float k = 1.0f / (count * kUltraAmbient);
        float Limit(float v) => Std.Clamp(v, settings.Minimum, settings.Maximum);
        return new Vector3(Limit(s + bounce.X * k), Limit(s + bounce.Y * k), Limit(s + bounce.Z * k));
    }

    /// <summary>The indirect light as the vertex colours (0.5 is the plain ambient light), the dark corners in alpha.</summary>
    public static void BakeGlobalIllumination(MeshData mesh, World world, List<TileCoverage> coverage, int centerX, int centerZ,
        TerrainGiSettings settings)
    {
        BakeAmbientOcclusion(mesh, world, coverage, centerX, centerZ);
        var occlusion = new float[mesh.Colors.Count];
        for (int i = 0; i < occlusion.Length; ++i)
        {
            occlusion[i] = mesh.Colors[i].R / 255.0f;
            mesh.Colors[i] = Xna.Color(0.5f, 0.5f, 0.5f, occlusion[i]);
        }
        var grid = new Grid(world, coverage);
        var faces = new Dictionary<(Cell, int), Vector3>();
        Vector3 LightOf(Cell cell, int axis, float sign)
        {
            var key = (cell, axis * 2 + (sign > 0.0f ? 1 : 0));
            if (faces.TryGetValue(key, out var light)) return light;
            Vector3 n = axis == 0 ? new Vector3(sign, 0.0f, 0.0f) : axis == 1 ? new Vector3(0.0f, sign, 0.0f) : new Vector3(0.0f, 0.0f, sign);
            return faces[key] = FaceIndirectLight(grid, cell, n, settings);
        }
        Span<float> front = stackalloc float[3];
        Span<float> at = stackalloc float[3];
        Span<int> around = stackalloc int[3];
        for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
        {
            int c0 = (int)mesh.Indices[t], c1 = (int)mesh.Indices[t + 1], c2 = (int)mesh.Indices[t + 2];
            if (c0 >= mesh.Positions.Count || c1 >= mesh.Positions.Count || c2 >= mesh.Positions.Count || c0 >= mesh.Normals.Count) continue;
            Vector3 a = mesh.Positions[c0], b = mesh.Positions[c1], c = mesh.Positions[c2];
            var normal = mesh.Normals[c0];
            int axis = 0;
            for (int k = 1; k < 3; ++k)
                if (MathF.Abs(Component(normal, k)) > MathF.Abs(Component(normal, axis))) axis = k;
            if (Component(normal, axis) == 0.0f) continue;
            float sign = Component(normal, axis) > 0.0f ? 1.0f : -1.0f;
            front[0] = (a.X + b.X + c.X) / 3.0f + centerX;
            front[1] = (a.Y + b.Y + c.Y) / 3.0f;
            front[2] = (a.Z + b.Z + c.Z) / 3.0f + centerZ;
            front[axis] += sign * 0.5f;
            Cell cell = new(Std.Lround(front[0]), Std.Lround(front[1]), Std.Lround(front[2]));
            var light = LightOf(cell, axis, sign);
            for (int corner = 0; corner < 3; ++corner)
            {
                int i = corner == 0 ? c0 : corner == 1 ? c1 : c2;
                Vector3 sum = Vector3.Zero;
                int count = 0;
                var p = mesh.Positions[i];
                at[0] = p.X + centerX;
                at[1] = p.Y;
                at[2] = p.Z + centerZ;
                int u = (axis + 1) % 3;
                int v = (axis + 2) % 3;
                if (OnHalf(at[u]) && OnHalf(at[v]))
                {
                    for (float du = -0.5f; du < 1.0f; du += 1.0f)
                    {
                        for (float dv = -0.5f; dv < 1.0f; dv += 1.0f)
                        {
                            around[0] = cell.X;
                            around[1] = cell.Y;
                            around[2] = cell.Z;
                            around[u] = Std.Lround(at[u] + du);
                            around[v] = Std.Lround(at[v] + dv);
                            Cell beside = new(around[0], around[1], around[2]);
                            if (!grid.Inside(beside) || grid.Solid(beside)) continue;
                            var near = LightOf(beside, axis, sign);
                            sum = new Vector3(sum.X + near.X, sum.Y + near.Y, sum.Z + near.Z);
                            ++count;
                        }
                    }
                }
                Vector3 smooth = count > 0 ? new Vector3(sum.X / count, sum.Y / count, sum.Z / count) : light;
                mesh.Colors[i] = Xna.Color(smooth.X * 0.5f, smooth.Y * 0.5f, smooth.Z * 0.5f, occlusion[i]);
            }
        }
    }

    public const int kReliefGiFaces = 6;

    /// <summary>The light of a relief chunk's cells as a small texture, by face and cell; a face that is not drawn takes its
    /// cell's mean, an empty cell the chunk's.</summary>
    public static Color[] ReliefChunkGi(MeshData baked, Vector3 boxMin, int cells)
    {
        int n = Std.Max(1, cells);
        int slots = n * n * n * kReliefGiFaces;
        var sum = new Vector3[slots];
        var count = new int[slots];
        int Slot(int x, int y, int z, int face) => ((face * n + y) * n + z) * n + x;
        for (int i = 0; i < baked.Positions.Count && i < baked.Normals.Count && i < baked.Colors.Count; ++i)
        {
            var normal = baked.Normals[i];
            int axis = 0;
            for (int k = 1; k < 3; ++k)
                if (MathF.Abs(Component(normal, k)) > MathF.Abs(Component(normal, axis))) axis = k;
            if (Component(normal, axis) == 0.0f) continue;
            var p = baked.Positions[i];
            const float inward = 0.25f;
            int x = (int)MathF.Floor(p.X - normal.X * inward - boxMin.X);
            int y = (int)MathF.Floor(p.Y - normal.Y * inward - boxMin.Y);
            int z = (int)MathF.Floor(p.Z - normal.Z * inward - boxMin.Z);
            if (x < 0 || y < 0 || z < 0 || x >= n || y >= n || z >= n) continue;
            var c = baked.Colors[i];
            int at = Slot(x, y, z, axis * 2 + (Component(normal, axis) > 0.0f ? 1 : 0));
            sum[at] = new Vector3(sum[at].X + c.R, sum[at].Y + c.G, sum[at].Z + c.B);
            ++count[at];
        }
        Vector3 chunkSum = Vector3.Zero;
        int chunkCount = 0;
        for (int at = 0; at < slots; ++at)
        {
            if (count[at] == 0) continue;
            sum[at] = new Vector3(sum[at].X / count[at], sum[at].Y / count[at], sum[at].Z / count[at]);
            chunkSum = new Vector3(chunkSum.X + sum[at].X, chunkSum.Y + sum[at].Y, chunkSum.Z + sum[at].Z);
            ++chunkCount;
        }
        Vector3 chunkMean = chunkCount > 0
            ? new Vector3(chunkSum.X / chunkCount, chunkSum.Y / chunkCount, chunkSum.Z / chunkCount)
            : new Vector3(127.5f, 127.5f, 127.5f);
        static int ToByte(float value) => Std.Clamp(Std.Lround(value), 0, 255);
        var table = new Color[slots];
        for (int z = 0; z < n; ++z)
        {
            for (int y = 0; y < n; ++y)
            {
                for (int x = 0; x < n; ++x)
                {
                    Vector3 cellSum = Vector3.Zero;
                    int drawn = 0;
                    for (int face = 0; face < kReliefGiFaces; ++face)
                    {
                        int at = Slot(x, y, z, face);
                        if (count[at] == 0) continue;
                        cellSum = new Vector3(cellSum.X + sum[at].X, cellSum.Y + sum[at].Y, cellSum.Z + sum[at].Z);
                        ++drawn;
                    }
                    Vector3 cellMean = drawn > 0 ? new Vector3(cellSum.X / drawn, cellSum.Y / drawn, cellSum.Z / drawn) : chunkMean;
                    for (int face = 0; face < kReliefGiFaces; ++face)
                    {
                        int at = Slot(x, y, z, face);
                        Vector3 v = count[at] > 0 ? sum[at] : cellMean;
                        table[(y + n * face) * (n * n) + x + n * z] = new Color(ToByte(v.X), ToByte(v.Y), ToByte(v.Z), 255);
                    }
                }
            }
        }
        return table;
    }

    /// <summary>A tile's mean colour, linear and weighted by alpha, with its mean alpha.</summary>
    public static Vector4 TileTint(ReadOnlySpan<byte> rgba, int width, int x0, int y0, int x1, int y1)
    {
        double r = 0.0, g = 0.0, b = 0.0, alpha = 0.0;
        long count = 0;
        for (int y = Std.Max(0, y0); y < y1; ++y)
        {
            for (int x = Std.Max(0, x0); x < x1 && x < width; ++x)
            {
                var t = rgba.Slice((y * width + x) * 4, 4);
                double a = t[3] / 255.0;
                r += Math.Pow(t[0] / 255.0, 2.2) * a;
                g += Math.Pow(t[1] / 255.0, 2.2) * a;
                b += Math.Pow(t[2] / 255.0, 2.2) * a;
                alpha += a;
                ++count;
            }
        }
        if (count == 0 || alpha <= 0.0) return Vector4.Zero;
        return new Vector4((float)(r / alpha), (float)(g / alpha), (float)(b / alpha), (float)(alpha / count));
    }

    /// <summary>A tile's mean colour over its opaque texels, linear.</summary>
    public static Vector3 TileAlbedo(ReadOnlySpan<byte> rgba, int width, int x0, int y0, int x1, int y1)
    {
        double r = 0.0, g = 0.0, b = 0.0;
        long count = 0;
        for (int y = Std.Max(0, y0); y < y1; ++y)
        {
            for (int x = Std.Max(0, x0); x < x1 && x < width; ++x)
            {
                var t = rgba.Slice((y * width + x) * 4, 4);
                if (t[3] < 128) continue;
                r += Math.Pow(t[0] / 255.0, 2.2);
                g += Math.Pow(t[1] / 255.0, 2.2);
                b += Math.Pow(t[2] / 255.0, 2.2);
                ++count;
            }
        }
        return count == 0 ? new Vector3(0.2f, 0.2f, 0.2f) : new Vector3((float)(r / count), (float)(g / count), (float)(b / count));
    }
}
