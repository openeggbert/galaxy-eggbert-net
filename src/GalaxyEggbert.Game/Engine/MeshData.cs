// The mesh containers of cna-engine (CnaEngine::Graphics), MIT License,
// Copyright (c) 2026 Robert Vokac and the cna-engine contributors; see LICENSES/cna-engine.txt.
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Engine;

[Flags]
public enum VertexAttributes
{
    Position = 1,
    Normal = 2,
    Color = 4,
    TexCoord0 = 8,
    TexCoord1 = 16,
}

/// <summary>A texture rectangle, v downwards.</summary>
public record struct UvRect(float U0, float V0, float U1, float V1)
{
    public static UvRect Full => new(0.0f, 0.0f, 1.0f, 1.0f);
}

/// <summary>Triangles on the CPU: one list a vertex attribute, all as long as the positions or empty.</summary>
public sealed class MeshData
{
    public readonly List<Vector3> Positions = [];
    public readonly List<Vector3> Normals = [];
    public readonly List<Color> Colors = [];
    public readonly List<Vector2> TexCoords0 = [];
    public readonly List<Vector2> TexCoords1 = [];
    public readonly List<uint> Indices = [];

    public int VertexCount => Positions.Count;
    public int TriangleCount => Indices.Count / 3;
    public bool Empty => Indices.Count == 0;

    public VertexAttributes Attributes =>
        (Positions.Count != 0 ? VertexAttributes.Position : 0) | (Normals.Count != 0 ? VertexAttributes.Normal : 0) |
        (Colors.Count != 0 ? VertexAttributes.Color : 0) | (TexCoords0.Count != 0 ? VertexAttributes.TexCoord0 : 0) |
        (TexCoords1.Count != 0 ? VertexAttributes.TexCoord1 : 0);

    public void Clear()
    {
        Positions.Clear();
        Normals.Clear();
        Colors.Clear();
        TexCoords0.Clear();
        TexCoords1.Clear();
        Indices.Clear();
    }

    public void Append(MeshData other)
    {
        if (other.Positions.Count == 0) return;
        if (Positions.Count != 0 && Attributes != other.Attributes)
            throw new ArgumentException("MeshData.Append: attribute sets differ");
        uint start = (uint)Positions.Count;
        Positions.AddRange(other.Positions);
        Normals.AddRange(other.Normals);
        Colors.AddRange(other.Colors);
        TexCoords0.AddRange(other.TexCoords0);
        TexCoords1.AddRange(other.TexCoords1);
        Indices.EnsureCapacity(Indices.Count + other.Indices.Count);
        foreach (uint index in other.Indices) Indices.Add(start + index);
    }

    public BoundingBox Bounds()
    {
        if (Positions.Count == 0) return new BoundingBox(Vector3.Zero, Vector3.Zero);
        Vector3 min = Positions[0], max = Positions[0];
        foreach (var p in Positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return new BoundingBox(min, max);
    }
}
