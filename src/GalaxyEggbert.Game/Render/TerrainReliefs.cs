using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Game;

/// <summary>One tile's sculpted face (a .gtr file): right, up and out of the face's square.</summary>
public sealed class TerrainRelief
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct Vertex
    {
        public float X, Y, Z, Nx, Ny, Nz, U, V;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct Triangle
    {
        public uint A, B, C;
    }

    public Vertex[] Vertices = [];
    public Triangle[] Triangles = [];
    /// <summary>A bit a side a triangle hangs over: 1 right, 2 left, 4 up, 8 down.</summary>
    public byte[] Overhang = [];
    public float Depth;

    public static TerrainRelief? Read(string path)
    {
        if (!File.Exists(path)) return null;
        ReadOnlySpan<byte> file = File.ReadAllBytes(path);
        if (file.Length < 12 || !file[..4].SequenceEqual("GTR1"u8)) return null;
        uint vertices = MemoryMarshal.Read<uint>(file[4..]);
        uint triangles = MemoryMarshal.Read<uint>(file[8..]);
        if (vertices == 0 || triangles == 0 || vertices > 1u << 22 || triangles > 1u << 22) return null;
        int vertexBytes = (int)vertices * 32, triangleBytes = (int)triangles * 12;
        file = file[12..];
        if (file.Length < vertexBytes + triangleBytes + (int)triangles) return null;
        var relief = new TerrainRelief
        {
            Vertices = MemoryMarshal.Cast<byte, Vertex>(file[..vertexBytes]).ToArray(),
            Triangles = MemoryMarshal.Cast<byte, Triangle>(file.Slice(vertexBytes, triangleBytes)).ToArray(),
            Overhang = file.Slice(vertexBytes + triangleBytes, (int)triangles).ToArray(),
        };
        float lowest = 0.0f;
        foreach (ref readonly var v in relief.Vertices.AsSpan()) lowest = Std.Min(lowest, v.Z);
        relief.Depth = -lowest;
        foreach (var t in relief.Triangles)
            if (t.A >= vertices || t.B >= vertices || t.C >= vertices) return null;
        return relief;
    }
}

/// <summary>Which tiles have a relief, from a folder's index.txt.</summary>
public sealed class TerrainReliefTable
{
    private readonly Dictionary<string, TerrainRelief?> m_files = [];
    private readonly Dictionary<ushort, TerrainRelief> m_icons = [];
    private readonly Dictionary<ushort, ushort> m_textures = [];

    public int Load(string directory)
    {
        m_files.Clear();
        m_icons.Clear();
        m_textures.Clear();
        string index = Path.Combine(directory, "index.txt");
        if (!File.Exists(index)) return 0;
        foreach (string line in File.ReadLines(index))
        {
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 3 || words[0] != "icon" || !ushort.TryParse(words[1], NumberStyles.None, null, out ushort icon)) continue;
            if (words.Length > 3 && ushort.TryParse(words[3], NumberStyles.None, null, out ushort texture)) m_textures[icon] = texture;
            string file = words[2];
            if (!m_files.TryGetValue(file, out var relief)) m_files[file] = relief = TerrainRelief.Read(Path.Combine(directory, file));
            if (relief != null) m_icons[icon] = relief;
        }
        return m_icons.Count;
    }

    public TerrainRelief? Find(ushort icon) => m_icons.GetValueOrDefault(icon);
    public ushort TextureIcon(ushort icon) => m_textures.TryGetValue(icon, out ushort texture) ? texture : icon;
    public bool Empty => m_icons.Count == 0;
}

public static class TerrainReliefs
{
    /// <summary>A face's outward, right and up direction, in BoxFace's order.</summary>
    public readonly record struct ReliefFaceFrame((int X, int Y, int Z) N, (int X, int Y, int Z) R, (int X, int Y, int Z) U);

    public static readonly ReliefFaceFrame[] kReliefFaceFrames =
    [
        new((0, 0, 1), (1, 0, 0), (0, 1, 0)),
        new((0, 0, -1), (-1, 0, 0), (0, 1, 0)),
        new((1, 0, 0), (0, 0, -1), (0, 1, 0)),
        new((-1, 0, 0), (0, 0, 1), (0, 1, 0)),
        new((0, 1, 0), (1, 0, 0), (0, 0, -1)),
        new((0, -1, 0), (1, 0, 0), (0, 0, 1)),
    ];

    /// <summary>Around a face, where no solid block is: 1 right, 2 left, 4 up, 8 down, then the corners.</summary>
    public static byte ReliefAirSides(int face, Func<int, int, int, bool> solid)
    {
        var (_, r, u) = kReliefFaceFrames[face];
        int air = 0;
        if (!solid(r.X, r.Y, r.Z)) air |= 1;
        if (!solid(-r.X, -r.Y, -r.Z)) air |= 2;
        if (!solid(u.X, u.Y, u.Z)) air |= 4;
        if (!solid(-u.X, -u.Y, -u.Z)) air |= 8;
        if (!solid(r.X + u.X, r.Y + u.Y, r.Z + u.Z)) air |= 16;
        if (!solid(-r.X + u.X, -r.Y + u.Y, -r.Z + u.Z)) air |= 32;
        if (!solid(r.X - u.X, r.Y - u.Y, r.Z - u.Z)) air |= 64;
        if (!solid(-r.X - u.X, -r.Y - u.Y, -r.Z - u.Z)) air |= 128;
        return (byte)air;
    }

    /// <summary>Grass keeps its overhang upwards.</summary>
    public const byte kGrassAirMask = unchecked((byte)~(4 | 16 | 32));

    public static bool IsBallCubeIcon(ushort icon) => icon is >= 215 and <= 218;

    private const float kBackingReach = 0.5f;

    private static Vector3 ToVector((int X, int Y, int Z) v) => new(v.X, v.Y, v.Z);

    /// <summary>The corner a triangle hangs into (both a side's bit and up or down): its diagonal bit.</summary>
    private static int CornerBit(int sides)
    {
        bool right = (sides & 1) != 0, left = (sides & 2) != 0, up = (sides & 4) != 0, down = (sides & 8) != 0;
        int bits = 0;
        if (right && up) bits |= 16;
        if (left && up) bits |= 32;
        if (right && down) bits |= 64;
        if (left && down) bits |= 128;
        return bits;
    }

    /// <summary>One face of a cell as its relief, without the parts that would hang into air; the backing closes the gaps behind
    /// it, half a cell into each solid neighbour.</summary>
    public static void AppendReliefFace(MeshBuilder mesh, TerrainRelief relief, Vector3 center, int face, UvRect tile, byte airSides,
        bool backing)
    {
        var frame = kReliefFaceFrames[face];
        Vector3 n = ToVector(frame.N), r = ToVector(frame.R), u = ToVector(frame.U);
        Vector3 origin = center + n * 0.5f;
        float du = tile.U1 - tile.U0;
        float dv = tile.V1 - tile.V0;
        const uint kUnset = uint.MaxValue;
        var remap = System.Buffers.ArrayPool<uint>.Shared.Rent(relief.Vertices.Length);
        remap.AsSpan(0, relief.Vertices.Length).Fill(kUnset);
        uint VertexOf(uint i)
        {
            if (remap[i] == kUnset)
            {
                ref readonly var v = ref relief.Vertices[i];
                remap[i] = mesh.AddVertex(new BuilderVertex
                {
                    Position = origin + r * v.X + u * v.Y + n * v.Z,
                    Normal = r * v.Nx + u * v.Ny + n * v.Nz,
                    TexCoord0 = new Vector2(tile.U0 + v.U * du, tile.V0 + v.V * dv),
                });
            }
            return remap[i];
        }
        for (int t = 0; t < relief.Triangles.Length; ++t)
        {
            int hangs = relief.Overhang[t];
            if ((hangs & airSides & 15) != 0 || (CornerBit(hangs) & airSides) != 0) continue;
            var triangle = relief.Triangles[t];
            // The arguments' order the original's compiler works them out in: last first.
            uint third = VertexOf(triangle.B);
            uint second = VertexOf(triangle.C);
            uint first = VertexOf(triangle.A);
            mesh.AddTriangle(first, second, third);
        }
        System.Buffers.ArrayPool<uint>.Shared.Return(remap);
        if (!backing) return;
        Vector3 back = origin - n * (relief.Depth * 0.9f);
        float reachRight = (airSides & 1) != 0 ? 0.0f : kBackingReach, reachLeft = (airSides & 2) != 0 ? 0.0f : kBackingReach;
        float reachUp = (airSides & 4) != 0 ? 0.0f : kBackingReach, reachDown = (airSides & 8) != 0 ? 0.0f : kBackingReach;
        for (int ry = -1; ry <= 1; ++ry)
        {
            for (int rx = -1; rx <= 1; ++rx)
            {
                float x0 = rx < 0 ? -0.5f - reachLeft : rx == 0 ? -0.5f : 0.5f;
                float x1 = rx < 0 ? -0.5f : rx == 0 ? 0.5f : 0.5f + reachRight;
                float y0 = ry < 0 ? -0.5f - reachDown : ry == 0 ? -0.5f : 0.5f;
                float y1 = ry < 0 ? -0.5f : ry == 0 ? 0.5f : 0.5f + reachUp;
                if (x1 - x0 <= 0.0f || y1 - y0 <= 0.0f) continue;
                if (rx != 0 && ry != 0)
                {
                    int diagonal = rx > 0 ? (ry > 0 ? 16 : 64) : ry > 0 ? 32 : 128;
                    if ((airSides & diagonal) != 0) continue;
                }
                uint Corner(float x, float y) => mesh.AddVertex(new BuilderVertex
                {
                    Position = back + r * x + u * y,
                    Normal = n,
                    TexCoord0 = new Vector2(tile.U0 + (x + 0.5f - rx) * du, tile.V0 + (0.5f - y + ry) * dv),
                });
                uint topLeft = Corner(x0, y1), topRight = Corner(x1, y1);
                uint bottomRight = Corner(x1, y0), bottomLeft = Corner(x0, y0);
                mesh.AddTriangle(topLeft, topRight, bottomRight);
                mesh.AddTriangle(topLeft, bottomRight, bottomLeft);
            }
        }
    }
}
