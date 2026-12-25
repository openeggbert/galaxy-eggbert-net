using System;
using System.Collections.Generic;
using GalaxyEggbert.Engine;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Game;

/// <summary>Ultra's rounder models: each triangle becomes a curved patch (a PN triangle, Vlachos et al. 2001) of `level` x `level` smaller ones.
/// Edges sharper than 40 degrees stay straight; the vertices' own normals shade it.</summary>
public static class ModelSubdivision
{
    private const float kCreaseDegrees = 40.0f;

    private static float Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    private static Vector3 Normalized(Vector3 a)
    {
        float l = MathF.Sqrt(Dot(a, a));
        return l > 1e-12f ? a * (1.0f / l) : new Vector3(0.0f, 1.0f, 0.0f);
    }

    private static (int, int, int) Key(Vector3 p) => (Std.Lround(p.X * 1e4f), Std.Lround(p.Y * 1e4f), Std.Lround(p.Z * 1e4f));

    public static (SkinnedModel.Vertex[] Vertices, uint[] Indices) Subdivide(SkinnedModel.Vertex[] vertices, ushort[] indices, int level)
    {
        level = Std.Max(1, level);
        // What stands at one place is one corner of the shape, however many vertices it has.
        var places = new Dictionary<(int, int, int), (Vector3 Sum, List<Vector3> Normals)>();
        foreach (ref readonly var v in vertices.AsSpan())
        {
            var n = Normalized(v.Normal);
            var key = Key(v.Position);
            var entry = places.TryGetValue(key, out var found) ? found : (Vector3.Zero, []);
            entry.Normals.Add(n);
            places[key] = (entry.Sum + n, entry.Normals);
        }
        float creaseCos = MathF.Cos(kCreaseDegrees * 3.14159265f / 180.0f);
        var shape = new Dictionary<(int, int, int), (Vector3 Normal, bool Sharp)>();
        foreach (var (key, (sum, normals)) in places)
        {
            var average = Normalized(sum);
            shape[key] = (average, normals.Exists(n => Dot(n, average) < creaseCos));
        }
        var outVertices = new List<SkinnedModel.Vertex>(indices.Length / 3 * ((level + 1) * (level + 2) / 2));
        var outIndices = new List<uint>(indices.Length * level * level);
        Span<Vector3> p = stackalloc Vector3[3], n3 = stackalloc Vector3[3];
        Span<bool> sharp = stackalloc bool[3];
        Span<float> bary = stackalloc float[3];
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            for (int k = 0; k < 3; ++k)
            {
                p[k] = vertices[indices[t + k]].Position;
                (n3[k], sharp[k]) = shape[Key(p[k])];
            }
            Vector3 b210 = Inner(p, n3, sharp, 0, 1), b120 = Inner(p, n3, sharp, 1, 0), b021 = Inner(p, n3, sharp, 1, 2);
            Vector3 b012 = Inner(p, n3, sharp, 2, 1), b102 = Inner(p, n3, sharp, 2, 0), b201 = Inner(p, n3, sharp, 0, 2);
            var e = (b210 + b120 + b021 + b012 + b102 + b201) * (1.0f / 6.0f);
            var centre = (p[0] + p[1] + p[2]) * (1.0f / 3.0f);
            var b111 = e + (e - centre) * 0.5f;
            uint first = (uint)outVertices.Count;
            for (int r = 0; r <= level; ++r)
            {
                for (int s = 0; s <= level - r; ++s)
                {
                    float v = (float)r / level, u = (float)s / level, w = 1.0f - u - v;
                    bary[0] = w;
                    bary[1] = u;
                    bary[2] = v;
                    var vertex = vertices[indices[t + (w >= u && w >= v ? 0 : u >= v ? 1 : 2)]];
                    vertex.Position = p[0] * (w * w * w) + p[1] * (u * u * u) + p[2] * (v * v * v) + b210 * (3.0f * w * w * u) +
                                      b120 * (3.0f * w * u * u) + b201 * (3.0f * w * w * v) + b021 * (3.0f * u * u * v) +
                                      b102 * (3.0f * w * v * v) + b012 * (3.0f * u * v * v) + b111 * (6.0f * w * u * v);
                    var shading = Vector3.Zero;
                    var uv = Vector2.Zero;
                    for (int k = 0; k < 3; ++k)
                    {
                        ref readonly var corner = ref vertices[indices[t + k]];
                        shading += Normalized(corner.Normal) * bary[k];
                        uv += corner.TextureCoordinate * bary[k];
                    }
                    vertex.Normal = Normalized(shading);
                    vertex.TextureCoordinate = uv;
                    BlendBones(ref vertex, vertices, indices.AsSpan(t, 3), bary);
                    outVertices.Add(vertex);
                }
            }
            uint Index(int r, int s)
            {
                int offset = 0;
                for (int k = 0; k < r; ++k) offset += level + 1 - k;
                return first + (uint)(offset + s);
            }
            for (int r = 0; r < level; ++r)
            {
                for (int s = 0; s < level - r; ++s)
                {
                    outIndices.AddRange([Index(r, s), Index(r, s + 1), Index(r + 1, s)]);
                    if (s + 1 < level - r) outIndices.AddRange([Index(r, s + 1), Index(r + 1, s + 1), Index(r + 1, s)]);
                }
            }
        }
        return (outVertices.ToArray(), outIndices.ToArray());
    }

    private static Vector3 Inner(Span<Vector3> p, Span<Vector3> n, Span<bool> sharp, int i, int j)
    {
        if (sharp[i] || sharp[j]) return (p[i] * 2.0f + p[j]) * (1.0f / 3.0f);
        float w = Dot(p[j] - p[i], n[i]);
        return (p[i] * 2.0f + p[j] - n[i] * w) * (1.0f / 3.0f);
    }

    private static float Weight(in Vector4 weights, int i) => i switch { 0 => weights.X, 1 => weights.Y, 2 => weights.Z, _ => weights.W };

    /// <summary>The corners' bones by their share in the place: the four strongest.</summary>
    private static void BlendBones(ref SkinnedModel.Vertex vertex, SkinnedModel.Vertex[] vertices, Span<ushort> corners, Span<float> bary)
    {
        var influence = new SortedDictionary<int, float>();
        for (int k = 0; k < 3; ++k)
        {
            ref readonly var corner = ref vertices[corners[k]];
            for (int b = 0; b < 4; ++b)
            {
                float weight = Weight(corner.Weights, b);
                int bone = (int)(corner.Bones >> (8 * b)) & 0xFF;
                if (weight > 0.0f) influence[bone] = influence.GetValueOrDefault(bone) + weight * bary[k];
            }
        }
        List<(float Weight, int Bone)> strongest = [];
        foreach (var (bone, weight) in influence) strongest.Add((weight, bone));
        strongest.Sort((a, b) => a.Weight != b.Weight ? b.Weight.CompareTo(a.Weight) : a.Bone.CompareTo(b.Bone));
        Span<float> weights = stackalloc float[4];
        weights.Clear();
        uint bones = 0;
        float total = 0.0f;
        for (int b = 0; b < 4 && b < strongest.Count; ++b)
        {
            weights[b] = strongest[b].Weight;
            bones |= (uint)strongest[b].Bone << (8 * b);
            total += weights[b];
        }
        if (!(total > 0.0f)) return;
        vertex.Weights = new Vector4(weights[0] / total, weights[1] / total, weights[2] / total, weights[3] / total);
        vertex.Bones = bones;
    }
}
