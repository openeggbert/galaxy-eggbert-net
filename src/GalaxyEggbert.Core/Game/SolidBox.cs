using System.Collections.Generic;

namespace GalaxyEggbert.Game;

/// <summary>
/// An axis-aligned box solid for Blupi, raw grid coordinates (X and Z cell centres on integers, collision
/// Y: a cell gy owns [gy, gy + 1)). The large BigDecor stand in his way as boxes fitted to their models.
/// </summary>
public readonly record struct SolidBox(float MinX, float MaxX, float MinY, float MaxY, float MinZ, float MaxZ)
{
    public bool Contains(float x, float y, float z) =>
        x > MinX && x < MaxX && y >= MinY && y < MaxY && z > MinZ && z < MaxZ;

    /// <summary>Unit cells used by crate point collision (Y from its floor, before the render shift).</summary>
    public static SolidBox CollisionCellBox(float x, float y, float z) =>
        new(x - .5f, x + .5f, y, y + 1.0f, z - .5f, z + .5f);
}

/// <summary>
/// Each BigDecor model's shape as drawn, in boxes relative to its anchor cell: X and Z from the cell's
/// centre, Y from its floor, in blocks, before the cell's own quarter turns.
/// </summary>
public sealed class BigDecorShapes : Dictionary<ushort, List<SolidBox>>;
