using System;
using System.Collections.Generic;

namespace GalaxyEggbert.Game;

/// <summary>The brick wall's edge pieces: 262 (left), 263 (right) and 283 (both sides) end their four courses of bricks short
/// of the tile on their clear side. In 3D such a cell is drawn as four courses, each ending where its bricks do, on every clear
/// side that is the end of a wall: the side borders air, so does a side across it, and for 262 and 263 the wall goes on
/// opposite. Every other side is a whole cube's.</summary>
public static class BrickEdges
{
    public const int kTileTexels = 64;
    public const int kCourseCount = 4;

    /// <summary>A course is the texel rows from its entry up to the next one's, top first.</summary>
    public static readonly int[] kCourseRows = [0, 17, 33, 48, 64];

    /// <summary>How far each course stops short of the tile's left and right edge, in texels.</summary>
    public sealed record TileInsets(int Icon, int[] Left, int[] Right);

    public static readonly TileInsets[] kTiles =
    [
        new(262, [5, 0, 8, 2], [0, 0, 0, 0]),
        new(263, [0, 0, 0, 0], [0, 1, 10, 3]),
        new(283, [7, 3, 0, 5], [5, 1, 3, 0]),
    ];

    public static TileInsets? FindTile(int icon)
    {
        foreach (var tile in kTiles)
            if (tile.Icon == icon) return tile;
        return null;
    }

    public static bool IsBrickEdgeIcon(int icon) => icon is 262 or 263 or 283;

    // The four horizontal sides, in BoxFace's order.
    public const int PositiveZ = 0;
    public const int NegativeZ = 1;
    public const int PositiveX = 2;
    public const int NegativeX = 3;
    public static readonly int[] kSideDx = [0, 0, 1, -1];
    public static readonly int[] kSideDz = [1, -1, 0, 0];

    public static int OppositeSide(int side) => side ^ 1;
    public static bool IsLeftSide(int side) => side is NegativeZ or NegativeX;

    public enum Neighbour : byte
    {
        Air,
        Solid,
        /// <summary>Beyond the world's edge.</summary>
        Outside,
    }

    public struct Shape
    {
        public bool Ragged;
        public byte RaggedSides; // a bit a side
        public ShapeInsets Inset; // [course * 4 + side], in cells
    }

    [System.Runtime.CompilerServices.InlineArray(kCourseCount * 4)]
    public struct ShapeInsets
    {
        private float _first;
    }

    public static Shape ShapeFor(int icon, Func<int, Neighbour> neighbour)
    {
        Shape shape = default;
        var tile = FindTile(icon);
        if (tile == null) return shape;
        for (int side = 0; side < 4; ++side)
        {
            bool left = IsLeftSide(side);
            bool clearSide = icon == 283 || (icon == 262) == left;
            if (!clearSide || neighbour(side) != Neighbour.Air) continue;
            // A wall's end, not its face: open across too.
            int across = side < 2 ? PositiveX : PositiveZ;
            if (neighbour(across) != Neighbour.Air && neighbour(OppositeSide(across)) != Neighbour.Air) continue;
            if (icon != 283 && neighbour(OppositeSide(side)) != Neighbour.Solid) continue;
            var texels = left ? tile.Left : tile.Right;
            bool any = false;
            for (int course = 0; course < kCourseCount; ++course)
            {
                shape.Inset[course * 4 + side] = texels[course] / (float)kTileTexels;
                any = any || texels[course] > 0;
            }
            if (!any) continue;
            shape.RaggedSides = (byte)(shape.RaggedSides | (1u << side));
        }
        if (shape.RaggedSides == 0) shape.Inset = default;
        shape.Ragged = shape.RaggedSides != 0;
        return shape;
    }

    /// <summary>A rectangle of the cell's horizontal section, 0..1 on X and Z.</summary>
    public readonly record struct Section(float X0, float Z0, float X1, float Z1);

    public const float kSliver = 1e-4f;

    public static Section CourseRect(in Shape shape, int course)
    {
        int row = course * 4;
        return new Section(shape.Inset[row + NegativeX], shape.Inset[row + NegativeZ], 1.0f - shape.Inset[row + PositiveX],
            1.0f - shape.Inset[row + PositiveZ]);
    }

    /// <summary>The first without the second: up to four rectangles, slivers dropped.</summary>
    public static List<Section> Subtract(Section a, Section b)
    {
        List<Section> parts = [];
        void Keep(Section r)
        {
            if (r.X1 - r.X0 > kSliver && r.Z1 - r.Z0 > kSliver) parts.Add(r);
        }
        float ox0 = Std.Max(a.X0, b.X0), ox1 = Std.Min(a.X1, b.X1);
        float oz0 = Std.Max(a.Z0, b.Z0), oz1 = Std.Min(a.Z1, b.Z1);
        if (ox1 - ox0 <= kSliver || oz1 - oz0 <= kSliver)
        {
            Keep(a);
            return parts;
        }
        Keep(new Section(a.X0, a.Z0, ox0, a.Z1));
        Keep(new Section(ox1, a.Z0, a.X1, a.Z1));
        Keep(new Section(ox0, a.Z0, ox1, oz0));
        Keep(new Section(ox0, oz1, ox1, a.Z1));
        return parts;
    }

    /// <summary>[0, 1] without [from, to].</summary>
    public static List<(float From, float To)> Outside(float from, float to)
    {
        List<(float, float)> parts = [];
        if (from > kSliver) parts.Add((0.0f, from));
        if (to < 1.0f - kSliver) parts.Add((to, 1.0f));
        return parts;
    }

    /// <summary>Each course's most common clear run from the tile's left or right edge, in texels, from the tile's alpha bytes
    /// (rows a stride apart).</summary>
    public static int[] MeasureCourseInsets(ReadOnlySpan<byte> alpha, int stride, bool left, int threshold)
    {
        var insets = new int[kCourseCount];
        Span<int> votes = stackalloc int[kTileTexels + 1];
        for (int course = 0; course < kCourseCount; ++course)
        {
            votes.Clear();
            for (int row = kCourseRows[course]; row < kCourseRows[course + 1]; ++row)
            {
                int run = 0;
                while (run < kTileTexels)
                {
                    int column = left ? run : kTileTexels - 1 - run;
                    if (alpha[row * stride + column] >= threshold) break;
                    ++run;
                }
                ++votes[run];
            }
            int best = 0;
            for (int i = 1; i < votes.Length; ++i)
                if (votes[i] > votes[best]) best = i;
            insets[course] = best;
        }
        return insets;
    }
}
