using System;

namespace GalaxyEggbert.Worlds;

/// <summary>The normal is the face the ray came through (zero when it started inside the cell).</summary>
public struct GridRaycastHit
{
    public bool Hit;
    public ushort X, Y, Z;
    public sbyte NormalX, NormalY, NormalZ;
    public float Distance;
}

public static class GridRaycast
{
    // The distance along the ray to this axis's next cell border.
    private static float InitialTMax(float shiftedOrigin, int cell, int step, float direction)
    {
        if (step == 0) return float.PositiveInfinity;
        float boundary = step > 0 ? (float)(cell + 1) : (float)cell;
        return (boundary - shiftedOrigin) / direction;
    }

    /// <summary>The first blocked cell along the ray; block N spans [N - 0.5, N + 0.5).</summary>
    public static GridRaycastHit RaycastGrid(int blocksPerAxis, float originX, float originY, float originZ, float dirX,
                                             float dirY, float dirZ, float maxDistance, Func<int, int, int, bool> isBlocked)
    {
        var result = new GridRaycastHit();
        float length = MathF.Sqrt(dirX * dirX + dirY * dirY + dirZ * dirZ);
        if (length < 1e-6f) return result;
        dirX /= length;
        dirY /= length;
        dirZ /= length;

        float shiftedX = originX + 0.5f, shiftedY = originY + 0.5f, shiftedZ = originZ + 0.5f;
        int cellX = (int)MathF.Floor(shiftedX), cellY = (int)MathF.Floor(shiftedY), cellZ = (int)MathF.Floor(shiftedZ);
        int stepX = dirX > 0.0f ? 1 : dirX < 0.0f ? -1 : 0;
        int stepY = dirY > 0.0f ? 1 : dirY < 0.0f ? -1 : 0;
        int stepZ = dirZ > 0.0f ? 1 : dirZ < 0.0f ? -1 : 0;
        float tDeltaX = stepX != 0 ? MathF.Abs(1.0f / dirX) : float.PositiveInfinity;
        float tDeltaY = stepY != 0 ? MathF.Abs(1.0f / dirY) : float.PositiveInfinity;
        float tDeltaZ = stepZ != 0 ? MathF.Abs(1.0f / dirZ) : float.PositiveInfinity;
        float tMaxX = InitialTMax(shiftedX, cellX, stepX, dirX);
        float tMaxY = InitialTMax(shiftedY, cellY, stepY, dirY);
        float tMaxZ = InitialTMax(shiftedZ, cellZ, stepZ, dirZ);

        float t = 0.0f;
        int lastAxis = -1; // the origin's own cell; 0 X, 1 Y, 2 Z
        while (t <= maxDistance)
        {
            if (cellX >= 0 && cellX < blocksPerAxis && cellY >= 0 && cellY < blocksPerAxis && cellZ >= 0 &&
                cellZ < blocksPerAxis && isBlocked(cellX, cellY, cellZ))
            {
                result.Hit = true;
                result.X = (ushort)cellX;
                result.Y = (ushort)cellY;
                result.Z = (ushort)cellZ;
                result.Distance = t;
                if (lastAxis == 0) result.NormalX = (sbyte)-stepX;
                else if (lastAxis == 1) result.NormalY = (sbyte)-stepY;
                else if (lastAxis == 2) result.NormalZ = (sbyte)-stepZ;
                return result;
            }
            if (tMaxX <= tMaxY && tMaxX <= tMaxZ)
            {
                if (stepX == 0) break;
                cellX += stepX;
                t = tMaxX;
                tMaxX += tDeltaX;
                lastAxis = 0;
            }
            else if (tMaxY <= tMaxZ)
            {
                if (stepY == 0) break;
                cellY += stepY;
                t = tMaxY;
                tMaxY += tDeltaY;
                lastAxis = 1;
            }
            else
            {
                if (stepZ == 0) break;
                cellZ += stepZ;
                t = tMaxZ;
                tMaxZ += tDeltaZ;
                lastAxis = 2;
            }
        }
        return result;
    }
}
