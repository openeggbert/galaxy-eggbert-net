// The uploaded meshes of cna-engine (CnaEngine::Graphics::GpuMesh), MIT License,
// Copyright (c) 2026 Robert Vokac and the cna-engine contributors; see LICENSES/cna-engine.txt.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GalaxyEggbert.Engine;

/// <summary>What a vertex holds, in this order: position, normal, colour, one or two texture coordinates.</summary>
public sealed class VertexLayout
{
    public static readonly VertexLayout PositionColor = new(VertexAttributes.Position | VertexAttributes.Color);
    public static readonly VertexLayout PositionTexture = new(VertexAttributes.Position | VertexAttributes.TexCoord0);
    public static readonly VertexLayout PositionColorTexture =
        new(VertexAttributes.Position | VertexAttributes.Color | VertexAttributes.TexCoord0);
    public static readonly VertexLayout PositionNormalTexture =
        new(VertexAttributes.Position | VertexAttributes.Normal | VertexAttributes.TexCoord0);
    public static readonly VertexLayout PositionNormalColorTexture =
        new(VertexAttributes.Position | VertexAttributes.Normal | VertexAttributes.Color | VertexAttributes.TexCoord0);

    public readonly VertexAttributes Attributes;
    public readonly VertexDeclaration Declaration;
    public readonly int Stride;

    private VertexLayout(VertexAttributes attributes)
    {
        Attributes = attributes;
        var elements = new List<VertexElement>();
        void Add(VertexAttributes which, VertexElementFormat format, VertexElementUsage usage, int index, int size)
        {
            if ((attributes & which) == 0) return;
            elements.Add(new VertexElement(Offset, format, usage, index));
            Offset += size;
        }
        Add(VertexAttributes.Position, VertexElementFormat.Vector3, VertexElementUsage.Position, 0, 12);
        Add(VertexAttributes.Normal, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0, 12);
        Add(VertexAttributes.Color, VertexElementFormat.Color, VertexElementUsage.Color, 0, 4);
        Add(VertexAttributes.TexCoord0, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0, 8);
        Add(VertexAttributes.TexCoord1, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1, 8);
        Stride = Offset;
        Declaration = new VertexDeclaration(Stride, elements.ToArray());
    }

    private int Offset;

    /// <summary>The mesh's vertices one after another; an attribute it has not is an upward normal, white or zero.</summary>
    public byte[] Interleave(MeshData mesh)
    {
        var bytes = new byte[mesh.VertexCount * Stride];
        var at = bytes.AsSpan();
        for (int i = 0; i < mesh.VertexCount; ++i)
        {
            Put(ref at, mesh.Positions[i]);
            if ((Attributes & VertexAttributes.Normal) != 0) Put(ref at, mesh.Normals.Count != 0 ? mesh.Normals[i] : Vector3.UnitY);
            if ((Attributes & VertexAttributes.Color) != 0) Put(ref at, mesh.Colors.Count != 0 ? mesh.Colors[i].PackedValue : ~0u);
            if ((Attributes & VertexAttributes.TexCoord0) != 0) Put(ref at, mesh.TexCoords0.Count != 0 ? mesh.TexCoords0[i] : Vector2.Zero);
            if ((Attributes & VertexAttributes.TexCoord1) != 0) Put(ref at, mesh.TexCoords1.Count != 0 ? mesh.TexCoords1[i] : Vector2.Zero);
        }
        return bytes;
    }

    private static void Put<T>(ref Span<byte> at, T value) where T : unmanaged
    {
        MemoryMarshal.Write(at, in value);
        at = at[Marshal.SizeOf<T>()..];
    }
}

public sealed class GpuMesh : IDisposable
{
    private readonly VertexBuffer vertices_;
    private readonly IndexBuffer indices_;

    public int VertexCount { get; }
    public int PrimitiveCount { get; }
    public BoundingBox Bounds { get; }

    private GpuMesh(VertexBuffer vertices, IndexBuffer indices, int vertexCount, int primitiveCount, BoundingBox bounds)
    {
        vertices_ = vertices;
        indices_ = indices;
        VertexCount = vertexCount;
        PrimitiveCount = primitiveCount;
        Bounds = bounds;
    }

    public static GpuMesh Upload(GraphicsDevice device, MeshData mesh, VertexLayout layout)
    {
        if (mesh.Empty) throw new ArgumentException("GpuMesh.Upload: mesh has no triangles");
        var bytes = layout.Interleave(mesh);
        var vertices = new VertexBuffer(device, layout.Declaration, mesh.VertexCount, BufferUsage.WriteOnly);
        vertices.SetData(bytes);
        int count = mesh.Indices.Count;
        IndexBuffer indices;
        if (mesh.VertexCount <= 65536)
        {
            var narrow = new ushort[count];
            for (int i = 0; i < count; ++i) narrow[i] = (ushort)mesh.Indices[i];
            indices = new IndexBuffer(device, IndexElementSize.SixteenBits, count, BufferUsage.WriteOnly);
            indices.SetData(narrow);
        }
        else
        {
            indices = new IndexBuffer(device, IndexElementSize.ThirtyTwoBits, count, BufferUsage.WriteOnly);
            indices.SetData(mesh.Indices.ToArray());
        }
        return new GpuMesh(vertices, indices, mesh.VertexCount, mesh.TriangleCount, mesh.Bounds());
    }

    /// <summary>Drawn with whatever effect is applied.</summary>
    public void Draw(GraphicsDevice device)
    {
        device.SetVertexBuffer(vertices_);
        device.Indices = indices_;
        device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, VertexCount, 0, PrimitiveCount);
    }

    public void Draw(GraphicsDevice device, Effect effect)
    {
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            Draw(device);
        }
    }

    public void Dispose()
    {
        vertices_.Dispose();
        indices_.Dispose();
    }

    /// <summary>A new mesh in a holder's place; the old one's buffers are given back at once.</summary>
    public static void Replace(ref GpuMesh? held, GpuMesh? next)
    {
        held?.Dispose();
        held = next;
    }
}
