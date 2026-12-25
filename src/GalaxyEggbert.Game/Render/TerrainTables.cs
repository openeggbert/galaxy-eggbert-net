using System;
using System.Diagnostics;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Game;

/// <summary>The terrain's light: one directional light and the ambient one, the same for the cubes (BasicEffect)
/// and the baked faces.</summary>
public static class TerrainLighting
{
    public readonly record struct TerrainLight(float Ambient, float Diffuse, float DirectionX, float DirectionY, float DirectionZ);

    public static readonly TerrainLight kTerrainLight = new(0.63f, 0.42f, 0.3f, -1.0f, -0.45f);

    public static float TerrainFaceBrightness(float nx, float ny, float nz)
    {
        var light = kTerrainLight;
        float length = MathF.Sqrt(light.DirectionX * light.DirectionX + light.DirectionY * light.DirectionY +
                                  light.DirectionZ * light.DirectionZ);
        float facing = -(light.DirectionX * nx + light.DirectionY * ny + light.DirectionZ * nz) / length;
        return light.Ambient + light.Diffuse * Std.Max(0.0f, facing);
    }
}

/// <summary>The faces and shapes of the tiles that are not plain cubes.</summary>
public static class TileShapes
{
    // Where on a tile a plain swatch of its colour is taken: near its top, its bottom, its middle.
    public const float kTopSwatchV = 0.08f;
    public const float kBottomSwatchV = 0.92f;
    public const float kMidSwatchV = 0.5f;

    public static UvRect SwatchUv(UvRect tile, float vCenterFrac, float uCenterFrac = 0.5f)
    {
        const float kHalfSize = 1.5f / 64.0f;
        float uMid = tile.U0 + (tile.U1 - tile.U0) * uCenterFrac;
        float uHalf = (tile.U1 - tile.U0) * kHalfSize;
        float vSpan = tile.V1 - tile.V0;
        float vCenter = tile.V0 + vSpan * vCenterFrac;
        float vHalf = vSpan * kHalfSize;
        return new UvRect(uMid - uHalf, vCenter - vHalf, uMid + uHalf, vCenter + vHalf);
    }

    public const float kThinBarThickness = 0.3f;

    public static BoxFaces ThinBarFaces(int icon, UvRect tileUv)
    {
        if (icon != 202) throw new UnreachableException($"thin bar {icon}");
        var faces = BoxFaces.All(tileUv);
        faces[(int)BoxFace.PositiveX].Uv = SwatchUv(tileUv, kMidSwatchV);
        faces[(int)BoxFace.NegativeX].Uv = SwatchUv(tileUv, kMidSwatchV);
        return faces;
    }

    public static PlateAxis GetInnerFlatPlateAxis(int icon, bool rotated)
    {
        var axis = icon is >= 368 and <= 372 ? PlateAxis.Y : PlateAxis.Z;
        return rotated && axis == PlateAxis.Z ? PlateAxis.X : axis;
    }

    public const float kInnerPillarWidth = 0.35f;
    public const float kInnerPillarHeight = 0.9f;

    public static BoxFaces InnerPillarBoxFaces(int icon, UvRect tileUv)
    {
        switch (icon)
        {
            case 76:
            {
                var faces = BoxFaces.All(tileUv);
                faces[(int)BoxFace.PositiveY].Visible = false;
                faces[(int)BoxFace.NegativeY].Visible = false;
                return faces;
            }
            case 182:
            case 183:
            {
                // The rope's own columns of the tile, on every side.
                float du = tileUv.U1 - tileUv.U0;
                return BoxFaces.All(new UvRect(tileUv.U0 + du * (26.0f / 64.0f), tileUv.V0, tileUv.U0 + du * (38.0f / 64.0f), tileUv.V1));
            }
            case 384:
            case 385:
            {
                var faces = BoxFaces.All(SwatchUv(tileUv, kMidSwatchV));
                faces[(int)BoxFace.PositiveY].Uv = SwatchUv(tileUv, kTopSwatchV);
                faces[(int)BoxFace.NegativeY].Uv = SwatchUv(tileUv, kBottomSwatchV);
                faces[(int)BoxFace.PositiveZ].Uv = tileUv;
                return faces;
            }
            default: throw new UnreachableException($"inner pillar {icon}");
        }
    }

    public static int AnimDivisor(ushort icon)
    {
        var animation = BlockDefinitionRegistry.Instance.Get(icon).Animation;
        return animation.IsAnimated ? animation.Divisor : 3;
    }
}

/// <summary>A lift without a model: its bar and the stem under it, cut from the lift's tile.</summary>
public static class LiftVisual
{
    public readonly record struct LiftVisualPart(float CenterYOffset, float Width, float Height, float U0, float V0, float U1, float V1);

    public const float kLiftTileRows = 64.0f;
    public const float kLiftBarRows = 12.0f;
    public const float kLiftStemRows = 24.0f;
    public const float kLiftStemFirstCol = 23.0f;
    public const float kLiftStemCols = 18.0f;
    private const float Bar = kLiftBarRows / kLiftTileRows;
    private const float Stem = kLiftStemRows / kLiftTileRows;

    public static readonly LiftVisualPart[] LiftVisualParts =
    [
        new(0.5f - Bar * 0.5f, 1.0f, Bar, 0.0f, 0.0f, 1.0f, Bar),
        new(0.5f - Bar - Stem * 0.5f, kLiftStemCols / kLiftTileRows, Stem, kLiftStemFirstCol / kLiftTileRows, Bar,
            (kLiftStemFirstCol + kLiftStemCols) / kLiftTileRows, Bar + Stem),
    ];

    public enum LiftDrawPath
    {
        Model,
        BarAndStem,
        TileCube,
    }

    public const int kLiftTileIcon = 29;

    public static LiftDrawPath ChooseLiftDrawPath(int icon, bool tileHasModel) =>
        tileHasModel ? LiftDrawPath.Model : icon == kLiftTileIcon ? LiftDrawPath.BarAndStem : LiftDrawPath.TileCube;
}

public static class WaterSurface
{
    /// <summary>How deep in water a camera is, 0 to 1 (a point in cell coordinates).</summary>
    public static float WaterViewImmersion(World world, float x, float y, float z)
    {
        int size = world.BlocksPerAxis;
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) || x < -0.5f || y < -0.5f || z < -0.5f ||
            x >= size - 0.5f || y >= size - 0.5f || z >= size - 0.5f) return 0.0f;
        int gx = (int)MathF.Floor(x + 0.5f);
        int gy = (int)MathF.Floor(y + 0.5f);
        int gz = (int)MathF.Floor(z + 0.5f);
        if (!IsWater(world, gx, gy, gz)) return 0.0f;
        if (gy + 1 < size && IsWater(world, gx, gy + 1, gz)) return 1.0f;
        return Std.Clamp((gy + 0.5f - y) / 0.35f, 0.0f, 1.0f);
    }

    /// <summary>A water cell's faces that border no water, one bit a BoxFace.</summary>
    public static byte WaterSurfaceFaces(World world, int x, int y, int z)
    {
        int size = world.BlocksPerAxis;
        int faces = 0;
        void Side(BoxFace face, int nx, int ny, int nz)
        {
            bool inside = nx >= 0 && ny >= 0 && nz >= 0 && nx < size && ny < size && nz < size;
            if (!inside || !IsWater(world, nx, ny, nz)) faces |= 1 << (int)face;
        }
        Side(BoxFace.PositiveZ, x, y, z + 1);
        Side(BoxFace.NegativeZ, x, y, z - 1);
        Side(BoxFace.PositiveX, x + 1, y, z);
        Side(BoxFace.NegativeX, x - 1, y, z);
        Side(BoxFace.PositiveY, x, y + 1, z);
        Side(BoxFace.NegativeY, x, y - 1, z);
        return (byte)faces;
    }

    private static bool IsWater(World world, int x, int y, int z) =>
        BlockDefinitionRegistry.Instance.Get(world.GetBlock(x, y, z).Type).Water;
}
