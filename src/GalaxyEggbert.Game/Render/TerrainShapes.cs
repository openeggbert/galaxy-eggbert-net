using System;
using System.Collections.Generic;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Game;

/// <summary>The geometry of single terrain cells that are not plain cubes.</summary>
internal static class TerrainShapes
{
    private const float kInnerFlatPlateHeight = 0.9f;
    public const float kInnerFlatPlateWidth = 0.75f;
    private const float kTripleCrossWidth = 0.8f;
    private const float kTripleCrossHeight = 1.0f;
    private const float kTipBaseSize = 0.7f;
    private const float kTipHeight = 0.6f;
    public static readonly Vector3 UnitCube = new(1.0f, 1.0f, 1.0f);

    /// <summary>The teleporter's point below its block: a pyramid upside down.</summary>
    private static void AddPyramidTip(MeshBuilder mesh, Vector3 topCenter, float baseSize, float height, UvRect uv)
    {
        float half = baseSize * 0.5f;
        ReadOnlySpan<Vector3> corners =
        [
            new(topCenter.X - half, topCenter.Y, topCenter.Z + half),
            new(topCenter.X + half, topCenter.Y, topCenter.Z + half),
            new(topCenter.X + half, topCenter.Y, topCenter.Z - half),
            new(topCenter.X - half, topCenter.Y, topCenter.Z - half),
        ];
        Vector3 apex = new(topCenter.X, topCenter.Y - height, topCenter.Z);
        uint top0 = mesh.AddVertex(TexturedVertex(corners[0], new Vector2(uv.U0, uv.V0)));
        uint top1 = mesh.AddVertex(TexturedVertex(corners[1], new Vector2(uv.U1, uv.V0)));
        uint top2 = mesh.AddVertex(TexturedVertex(corners[2], new Vector2(uv.U1, uv.V1)));
        uint top3 = mesh.AddVertex(TexturedVertex(corners[3], new Vector2(uv.U0, uv.V1)));
        mesh.AddQuad(top0, top1, top2, top3);
        Vector2 uvA = new(uv.U0, uv.V0), uvB = new(uv.U1, uv.V0), uvApex = new((uv.U0 + uv.U1) * 0.5f, uv.V1);
        for (int i = 0; i < 4; ++i)
        {
            uint a = mesh.AddVertex(TexturedVertex(corners[i], uvA));
            uint b = mesh.AddVertex(TexturedVertex(corners[(i + 1) % 4], uvB));
            uint c = mesh.AddVertex(TexturedVertex(apex, uvApex));
            mesh.AddTriangle(a, b, c);
        }
    }

    public static bool IsTeleporterTipIcon(int icon) => GetBlockDefinition(icon).TeleporterTip;

    private static UvRect TeleporterTipUv(UvRect tile) => new(tile.U0, tile.V0 + (tile.V1 - tile.V0) / 3.0f, tile.U1, tile.V1);
    private static UvRect TeleporterPanelUv(UvRect tile) => new(tile.U0, tile.V0, tile.U1, tile.V0 + (tile.V1 - tile.V0) / 3.0f);

    /// <summary>Appends a cell of any shape but the plain cube; false for that one.</summary>
    public static bool AppendSpecialGeometry(BlockDefinition definition, UvRect tileUv, UvRect icon107Uv, Vector3 center, bool plateRotated,
        MeshBuilder mesh, int hiddenFaces = 0, int texturedSide = -1)
    {
        int icon = definition.Type;
        switch (definition.RenderMode)
        {
            case BlockRenderMode.DirectionalCube:
            {
                BoxFaces faces = new();
                ConfigureDirectionalCubeFaces(icon, tileUv, icon107Uv, ref faces, texturedSide);
                for (int face = 0; face < 6; ++face)
                    if ((hiddenFaces & (1 << face)) != 0) faces[face].Visible = false;
                bool tip = IsTeleporterTipIcon(icon);
                if (tip)
                    for (int side = 0; side < 4; ++side) faces[side].Uv = TeleporterPanelUv(tileUv);
                if (definition.DoubleSidedCutout) AddDoubleSidedCenteredBox(mesh, center, faces);
                else AddCenteredBox(mesh, center, UnitCube, faces);
                if (tip) AddPyramidTip(mesh, new Vector3(center.X, center.Y - 0.5f, center.Z), kTipBaseSize, kTipHeight, TeleporterTipUv(tileUv));
                return true;
            }
            case BlockRenderMode.InnerPillarBox:
                AddCenteredBox(mesh, center, new Vector3(kInnerPillarWidth, kInnerPillarHeight, kInnerPillarWidth), InnerPillarBoxFaces(icon, tileUv));
                return true;
            case BlockRenderMode.ThinBar:
                AddCenteredBox(mesh, center, new Vector3(1.0f, kThinBarThickness, kThinBarThickness), ThinBarFaces(icon, tileUv));
                return true;
            case BlockRenderMode.InnerFlatPlate:
                mesh.AddPlate(center, kInnerFlatPlateWidth, kInnerFlatPlateHeight, GetInnerFlatPlateAxis(icon, plateRotated), tileUv);
                return true;
            case BlockRenderMode.TripleCrossBillboard:
                mesh.AddCrossedPlates(center, kTripleCrossWidth, kTripleCrossHeight, 3, tileUv);
                return true;
            default:
                return false;
        }
    }

    public static bool IsOccluderBlock(World world, int blocksPerAxis, int x, int y, int z, List<TileCoverage> tileCoverage, int towardFace = -1)
    {
        if (x < 0 || y < 0 || z < 0 || x >= blocksPerAxis || y >= blocksPerAxis || z >= blocksPerAxis) return false;
        var block = world.GetBlock(x, y, z);
        return towardFace < 0 ? IsTerrainOccluder(block, tileCoverage) : IsTerrainOccluderFace(block, tileCoverage, towardFace);
    }

    /// <summary>The neighbours in BoxFace's order.</summary>
    public static readonly (int X, int Y, int Z)[] kFaceOffsets = [(0, 0, 1), (0, 0, -1), (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0)];

    /// <summary>A cube's faces a neighbour hides, a bit a face.</summary>
    public static int HiddenFaceMask(World world, int blocksPerAxis, int x, int y, int z, List<TileCoverage> tileCoverage)
    {
        int mask = 0;
        for (int face = 0; face < 6; ++face)
        {
            var (dx, dy, dz) = kFaceOffsets[face];
            if (IsOccluderBlock(world, blocksPerAxis, x + dx, y + dy, z + dz, tileCoverage, face ^ 1)) mask |= 1 << face;
        }
        return mask;
    }

    public enum BrickNeighbour : byte
    {
        Open,
        Whole,
        Ragged,
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    /// <summary>A brick cell with ragged ends: its four courses, each ending where its bricks do, and what shows in the
    /// gaps.</summary>
    public static void AppendRaggedBrick(MeshBuilder mesh, Vector3 center, BrickEdges.Shape shape, UvRect side, UvRect whole, UvRect top,
        UvRect bottom, BrickNeighbour[] across, BrickEdges.Shape above, BrickEdges.Shape below)
    {
        Vector3 origin = center - new Vector3(0.5f, 0.5f, 0.5f);
        bool raggedX = (shape.RaggedSides & ((1 << BrickEdges.PositiveX) | (1 << BrickEdges.NegativeX))) != 0;
        bool raggedZ = (shape.RaggedSides & ((1 << BrickEdges.PositiveZ) | (1 << BrickEdges.NegativeZ))) != 0;

        // One face of the box from lo to hi (in the cell), its picture cut to it.
        void Face(BoxFace f, Vector3 lo, Vector3 hi, bool cap = false)
        {
            bool alongX = f is BoxFace.PositiveZ or BoxFace.NegativeZ;
            var rect = !cap && (alongX ? raggedX : raggedZ) ? side : whole;
            float SideU(float l) => Lerp(rect.U0, rect.U1, l);
            float SideV(float ly) => Lerp(rect.V0, rect.V1, 1.0f - ly);
            UvRect uv = f switch
            {
                BoxFace.PositiveZ => new(SideU(lo.X), SideV(hi.Y), SideU(hi.X), SideV(lo.Y)),
                BoxFace.NegativeZ => new(SideU(hi.X), SideV(hi.Y), SideU(lo.X), SideV(lo.Y)),
                BoxFace.PositiveX => new(SideU(hi.Z), SideV(hi.Y), SideU(lo.Z), SideV(lo.Y)),
                BoxFace.NegativeX => new(SideU(lo.Z), SideV(hi.Y), SideU(hi.Z), SideV(lo.Y)),
                BoxFace.PositiveY => new(Lerp(top.U0, top.U1, lo.X), Lerp(top.V0, top.V1, lo.Z), Lerp(top.U0, top.U1, hi.X),
                    Lerp(top.V0, top.V1, hi.Z)),
                _ => new(Lerp(bottom.U0, bottom.U1, lo.X), Lerp(bottom.V0, bottom.V1, 1.0f - hi.Z), Lerp(bottom.U0, bottom.U1, hi.X),
                    Lerp(bottom.V0, bottom.V1, 1.0f - lo.Z)),
            };
            BoxFaces faces = default;
            faces[(int)f] = new BoxFaceStyle(true, uv);
            mesh.AddBox(origin + lo, origin + hi, faces);
        }

        void Flat(BoxFace f, BrickEdges.Section r, float y) => Face(f, new Vector3(r.X0, y, r.Z0), new Vector3(r.X1, y, r.Z1));

        BrickEdges.Section cell = new(0.0f, 0.0f, 1.0f, 1.0f);
        for (int course = 0; course < BrickEdges.kCourseCount; ++course)
        {
            float yTop = 1.0f - (float)BrickEdges.kCourseRows[course] / BrickEdges.kTileTexels;
            float yBottom = 1.0f - (float)BrickEdges.kCourseRows[course + 1] / BrickEdges.kTileTexels;
            var r = BrickEdges.CourseRect(shape, course);
            for (int s = 0; s < 4; ++s)
            {
                bool onBoundary = shape.Inset[course * 4 + s] <= BrickEdges.kSliver;
                if (!onBoundary || across[s] != BrickNeighbour.Whole)
                {
                    Face((BoxFace)s, new Vector3(r.X0, yBottom, r.Z0), new Vector3(r.X1, yTop, r.Z1));
                    continue;
                }
                // The whole neighbour's face shows where this course does not reach: its cap.
                bool alongX = s is BrickEdges.PositiveZ or BrickEdges.NegativeZ;
                float plane = s is BrickEdges.PositiveZ or BrickEdges.PositiveX ? 1.0f : 0.0f;
                var gaps = alongX ? BrickEdges.Outside(r.X0, r.X1) : BrickEdges.Outside(r.Z0, r.Z1);
                var inward = (BoxFace)BrickEdges.OppositeSide(s);
                foreach (var (a, b) in gaps)
                {
                    if (alongX) Face(inward, new Vector3(a, yBottom, plane), new Vector3(b, yTop, plane), true);
                    else Face(inward, new Vector3(plane, yBottom, a), new Vector3(plane, yTop, b), true);
                }
            }
            if (course == 0)
            {
                var up = across[(int)BoxFace.PositiveY];
                if (up == BrickNeighbour.Open)
                    Flat(BoxFace.PositiveY, r, yTop);
                else
                {
                    var cover = up == BrickNeighbour.Whole ? cell : BrickEdges.CourseRect(above, BrickEdges.kCourseCount - 1);
                    foreach (var part in BrickEdges.Subtract(r, cover)) Flat(BoxFace.PositiveY, part, yTop);
                    if (up == BrickNeighbour.Whole)
                        foreach (var part in BrickEdges.Subtract(cell, r)) Flat(BoxFace.NegativeY, part, yTop);
                }
            }
            else
            {
                foreach (var part in BrickEdges.Subtract(r, BrickEdges.CourseRect(shape, course - 1))) Flat(BoxFace.PositiveY, part, yTop);
            }
            if (course == BrickEdges.kCourseCount - 1)
            {
                var down = across[(int)BoxFace.NegativeY];
                if (down == BrickNeighbour.Open)
                    Flat(BoxFace.NegativeY, r, yBottom);
                else
                {
                    var cover = down == BrickNeighbour.Whole ? cell : BrickEdges.CourseRect(below, 0);
                    foreach (var part in BrickEdges.Subtract(r, cover)) Flat(BoxFace.NegativeY, part, yBottom);
                    if (down == BrickNeighbour.Whole)
                        foreach (var part in BrickEdges.Subtract(cell, r)) Flat(BoxFace.PositiveY, part, yBottom);
                }
            }
            else
            {
                foreach (var part in BrickEdges.Subtract(r, BrickEdges.CourseRect(shape, course + 1))) Flat(BoxFace.NegativeY, part, yBottom);
            }
        }
    }
}
