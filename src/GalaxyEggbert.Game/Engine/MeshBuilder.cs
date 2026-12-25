// The mesh builder of cna-engine (CnaEngine::Graphics::MeshBuilder), MIT License,
// Copyright (c) 2026 Robert Vokac and the cna-engine contributors; see LICENSES/cna-engine.txt.
// The parts the game uses. Front faces are clockwise seen from their side, as XNA's default culling has them.
using System;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Engine;

public struct BuilderVertex
{
    public Vector3 Position;
    public Vector3 Normal = Vector3.UnitY;
    public Color Color = Color.White;
    public Vector2 TexCoord0;
    public Vector2 TexCoord1;

    public BuilderVertex()
    {
    }
}

/// <summary>The faces' order in BoxFaces.</summary>
public enum BoxFace
{
    PositiveZ,
    NegativeZ,
    PositiveX,
    NegativeX,
    PositiveY,
    NegativeY,
}

public record struct BoxFaceStyle(bool Visible, UvRect Uv)
{
    public BoxFaceStyle() : this(true, UvRect.Full)
    {
    }
}

[System.Runtime.CompilerServices.InlineArray(6)]
public struct BoxFaces
{
    private BoxFaceStyle _first;

    public BoxFaces()
    {
        for (int i = 0; i < 6; ++i) this[i] = new BoxFaceStyle();
    }

    public static BoxFaces All(UvRect uv)
    {
        BoxFaces faces = new();
        for (int i = 0; i < 6; ++i) faces[i] = new BoxFaceStyle(true, uv);
        return faces;
    }
}

public enum PlateAxis
{
    Z,
    X,
    Y,
}

public sealed class MeshBuilder
{
    private readonly VertexAttributes attributes_;
    private MeshData mesh_ = new();
    private Color color_ = Color.White;

    public MeshBuilder(VertexAttributes attributes = VertexAttributes.Position | VertexAttributes.Normal | VertexAttributes.TexCoord0)
    {
        attributes_ = attributes | VertexAttributes.Position;
    }

    public VertexAttributes Attributes => attributes_;
    public MeshData Mesh => mesh_;
    public void SetColor(Color color) => color_ = color;

    public MeshData Take()
    {
        var result = mesh_;
        mesh_ = new MeshData();
        return result;
    }

    public uint AddVertex(in BuilderVertex vertex)
    {
        mesh_.Positions.Add(vertex.Position);
        if ((attributes_ & VertexAttributes.Normal) != 0) mesh_.Normals.Add(vertex.Normal);
        if ((attributes_ & VertexAttributes.Color) != 0) mesh_.Colors.Add(vertex.Color);
        if ((attributes_ & VertexAttributes.TexCoord0) != 0) mesh_.TexCoords0.Add(vertex.TexCoord0);
        if ((attributes_ & VertexAttributes.TexCoord1) != 0) mesh_.TexCoords1.Add(vertex.TexCoord1);
        return (uint)(mesh_.Positions.Count - 1);
    }

    public void AddTriangle(uint a, uint b, uint c)
    {
        uint count = (uint)mesh_.Positions.Count;
        if (a >= count || b >= count || c >= count) throw new ArgumentOutOfRangeException(nameof(a));
        mesh_.Indices.Add(a);
        mesh_.Indices.Add(b);
        mesh_.Indices.Add(c);
    }

    public void AddQuad(uint a, uint b, uint c, uint d)
    {
        AddTriangle(a, b, c);
        AddTriangle(a, c, d);
    }

    private BuilderVertex Vertex(Vector3 position, Vector3 normal, Vector2 uv) =>
        new() { Position = position, Normal = normal, TexCoord0 = uv, Color = color_ };

    public void AddBox(Vector3 min, Vector3 max) => AddBox(min, max, new BoxFaces());

    public void AddBox(Vector3 min, Vector3 max, in BoxFaces faces)
    {
        for (int f = 0; f < 6; ++f)
        {
            var style = faces[f];
            if (!style.Visible) continue;
            Vector3 a, b, c, d, normal;
            switch ((BoxFace)f)
            {
                case BoxFace.PositiveZ:
                    (a, b, c, d) = (new(min.X, max.Y, max.Z), new(max.X, max.Y, max.Z), new(max.X, min.Y, max.Z), new(min.X, min.Y, max.Z));
                    normal = Vector3.UnitZ;
                    break;
                case BoxFace.NegativeZ:
                    (a, b, c, d) = (new(max.X, max.Y, min.Z), new(min.X, max.Y, min.Z), new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z));
                    normal = -Vector3.UnitZ;
                    break;
                case BoxFace.PositiveX:
                    (a, b, c, d) = (new(max.X, max.Y, max.Z), new(max.X, max.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, min.Y, max.Z));
                    normal = Vector3.UnitX;
                    break;
                case BoxFace.NegativeX:
                    (a, b, c, d) = (new(min.X, max.Y, min.Z), new(min.X, max.Y, max.Z), new(min.X, min.Y, max.Z), new(min.X, min.Y, min.Z));
                    normal = -Vector3.UnitX;
                    break;
                case BoxFace.PositiveY:
                    (a, b, c, d) = (new(min.X, max.Y, min.Z), new(max.X, max.Y, min.Z), new(max.X, max.Y, max.Z), new(min.X, max.Y, max.Z));
                    normal = Vector3.UnitY;
                    break;
                default:
                    (a, b, c, d) = (new(min.X, min.Y, max.Z), new(max.X, min.Y, max.Z), new(max.X, min.Y, min.Z), new(min.X, min.Y, min.Z));
                    normal = -Vector3.UnitY;
                    break;
            }
            var uv = style.Uv;
            uint tl = AddVertex(Vertex(a, normal, new Vector2(uv.U0, uv.V0)));
            uint tr = AddVertex(Vertex(b, normal, new Vector2(uv.U1, uv.V0)));
            uint br = AddVertex(Vertex(c, normal, new Vector2(uv.U1, uv.V1)));
            uint bl = AddVertex(Vertex(d, normal, new Vector2(uv.U0, uv.V1)));
            AddQuad(tl, tr, br, bl);
        }
    }

    /// <summary>Four corners, bottom left first and anticlockwise; the back shows the picture unmirrored too.</summary>
    public void AddDoubleSidedQuad(ReadOnlySpan<Vector3> corners, ReadOnlySpan<Vector2> texCoords)
    {
        var n = Xna.Normalize(Xna.Cross(corners[2] - corners[0], corners[1] - corners[0]));
        Span<uint> index = stackalloc uint[4];
        for (int side = 0; side < 2; ++side)
        {
            bool reversed = side == 1;
            for (int i = 0; i < 4; ++i)
                index[i] = AddVertex(Vertex(corners[i], reversed ? -n : n, texCoords[reversed ? i : i ^ 1]));
            if (!reversed)
            {
                AddTriangle(index[0], index[1], index[2]);
                AddTriangle(index[0], index[2], index[3]);
            }
            else
            {
                AddTriangle(index[0], index[2], index[1]);
                AddTriangle(index[0], index[3], index[2]);
            }
        }
    }

    public void AddPlate(Vector3 center, float width, float height, PlateAxis axis, UvRect uv)
    {
        float halfW = width * 0.5f;
        float halfH = height * 0.5f;
        Span<Vector3> corners = stackalloc Vector3[4];
        switch (axis)
        {
            case PlateAxis.Z:
                corners[0] = new Vector3(center.X - halfW, center.Y - halfH, center.Z);
                corners[1] = new Vector3(center.X + halfW, center.Y - halfH, center.Z);
                corners[2] = new Vector3(center.X + halfW, center.Y + halfH, center.Z);
                corners[3] = new Vector3(center.X - halfW, center.Y + halfH, center.Z);
                break;
            case PlateAxis.X:
                corners[0] = new Vector3(center.X, center.Y - halfH, center.Z - halfW);
                corners[1] = new Vector3(center.X, center.Y - halfH, center.Z + halfW);
                corners[2] = new Vector3(center.X, center.Y + halfH, center.Z + halfW);
                corners[3] = new Vector3(center.X, center.Y + halfH, center.Z - halfW);
                break;
            default:
                corners[0] = new Vector3(center.X - halfW, center.Y, center.Z + halfH);
                corners[1] = new Vector3(center.X + halfW, center.Y, center.Z + halfH);
                corners[2] = new Vector3(center.X + halfW, center.Y, center.Z - halfH);
                corners[3] = new Vector3(center.X - halfW, center.Y, center.Z - halfH);
                break;
        }
        AddDoubleSidedQuad(corners, [new(uv.U0, uv.V1), new(uv.U1, uv.V1), new(uv.U1, uv.V0), new(uv.U0, uv.V0)]);
    }

    /// <summary>Upright plates through one middle, evenly turned about it.</summary>
    public void AddCrossedPlates(Vector3 center, float width, float height, int planes, UvRect uv)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(planes, 1);
        const float pi = 3.14159265358979323846f;
        float halfW = width * 0.5f;
        float halfH = height * 0.5f;
        ReadOnlySpan<Vector2> texCoords = [new(uv.U0, uv.V1), new(uv.U1, uv.V1), new(uv.U1, uv.V0), new(uv.U0, uv.V0)];
        Span<Vector3> corners = stackalloc Vector3[4];
        float step = 180.0f / planes;
        for (int i = 0; i < planes; ++i)
        {
            float radians = i * step * pi / 180.0f;
            float dx = MathF.Cos(radians) * halfW;
            float dz = MathF.Sin(radians) * halfW;
            corners[0] = new Vector3(center.X - dx, center.Y - halfH, center.Z - dz);
            corners[1] = new Vector3(center.X + dx, center.Y - halfH, center.Z + dz);
            corners[2] = new Vector3(center.X + dx, center.Y + halfH, center.Z + dz);
            corners[3] = new Vector3(center.X - dx, center.Y + halfH, center.Z - dz);
            AddDoubleSidedQuad(corners, texCoords);
        }
    }

    public void AddBillboard(Vector3 position, Vector2 size, Vector3 cameraRight, Vector3 cameraUp, UvRect uv) =>
        AddBillboard(position, size, cameraRight, cameraUp, uv, new Vector2(0.5f, 0.5f), 0.0f);

    public void AddBillboard(Vector3 position, Vector2 size, Vector3 cameraRight, Vector3 cameraUp, UvRect uv, Vector2 origin,
        float rotation)
    {
        ReadOnlySpan<Vector2> corners = [new(0.0f, 0.0f), new(1.0f, 0.0f), new(1.0f, 1.0f), new(0.0f, 1.0f)];
        ReadOnlySpan<Vector2> texCoords = [new(uv.U0, uv.V1), new(uv.U1, uv.V1), new(uv.U1, uv.V0), new(uv.U0, uv.V0)];
        float cosR = MathF.Cos(rotation);
        float sinR = MathF.Sin(rotation);
        var normal = Xna.Normalize(Xna.Cross(cameraRight, cameraUp));
        Span<uint> index = stackalloc uint[4];
        for (int i = 0; i < 4; ++i)
        {
            float du = (corners[i].X - origin.X) * size.X;
            float dv = (corners[i].Y - origin.Y) * size.Y;
            float rdu = du * cosR - dv * sinR;
            float rdv = du * sinR + dv * cosR;
            index[i] = AddVertex(Vertex(position + cameraRight * rdu + cameraUp * rdv, normal, texCoords[i]));
        }
        AddTriangle(index[0], index[2], index[1]);
        AddTriangle(index[0], index[3], index[2]);
    }
}
