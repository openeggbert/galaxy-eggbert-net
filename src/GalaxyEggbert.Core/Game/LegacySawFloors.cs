using System;
using System.Collections.Generic;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Game;

/// <summary>Old files' saw cells were floors too: the saw moves one cell up and its floor becomes a block.
/// New saw cells never make terrain.</summary>
public static class LegacySawFloors
{
    /// <summary>A migrated switch keeps its link to the row its saws were in.</summary>
    public const ushort kLegacySwitchSawRowMetadataType = 6;

    private readonly record struct Saw(int X, int Y, int Z, int Icon, int Floor, bool Rotated);

    public static void UpgradeLegacySawFloors(World world)
    {
        if (!world.HasLegacySawFloors) return;
        var saws = new List<Saw>();
        var switches = new List<(int X, int Y, int Z)>();
        int n = world.BlocksPerAxis;
        for (int y = 0; y < n; ++y)
            for (int z = 0; z < n; ++z)
                for (int x = 0; x < n; ++x)
                {
                    int icon = world.GetBlock(x, y, z).Type;
                    if (icon is BlockTypes.Switch or BlockTypes.SwitchOff) switches.Add((x, y, z));
                    if (icon is < BlockTypes.Saw or > 383 || y + 1 >= n || !world.GetBlock(x, y + 1, z).IsAir) continue;
                    // Every choice before any change, so that adjacent saws keep the same material.
                    saws.Add(new Saw(x, y, z, icon, FloorMaterial(world, x, y, z), IsPlateRotated(world, (ushort)x, (ushort)y, (ushort)z)));
                }
        foreach (var s in saws)
        {
            world.SetBlock(s.X, s.Y, s.Z, Block.Make(s.Floor));
            world.SetBlock(s.X, s.Y + 1, s.Z, Block.Make(s.Icon));
            world.RemoveBlockExtraMetadata(s.X, s.Y, s.Z, kPlateRotationMetadataType);
            SetPlateRotated(world, (ushort)s.X, (ushort)(s.Y + 1), (ushort)s.Z, s.Rotated);
        }
        foreach (var (x, y, z) in switches)
            if (saws.Exists(s => s.Y == y && s.Z == z && Math.Abs(s.X - x) <= 20))
                world.SetBlockExtraMetadata(x, y, z, kLegacySwitchSawRowMetadataType, [1]);
        // A saw with an occupied cell above stays where it is, independent of any floor.
        world.HasLegacySawFloors = false;
    }

    // The commonest whole, still, harmless block within 3 cells at the saw's height, else one below.
    private static int FloorMaterial(World world, int x, int y, int z)
    {
        int n = world.BlocksPerAxis;
        int floor = BlockTypes.RockPile;
        Span<(int Type, int Count)> seen = stackalloc (int, int)[8];
        for (int dy = 0; dy >= -1; --dy)
        {
            seen.Clear();
            for (int dz = -3; dz <= 3; ++dz)
                for (int dx = -3; dx <= 3; ++dx)
                {
                    int nx = x + dx, ny = y + dy, nz = z + dz;
                    if ((dx == 0 && dy == 0 && dz == 0) || nx < 0 || ny < 0 || nz < 0 || nx >= n || nz >= n) continue;
                    int other = world.GetBlock(nx, ny, nz).Type;
                    var d = BlockDefinitionRegistry.Instance.Get(other);
                    if (other == 0 || d.CollisionMask != 0xFFFF || d.Animation.IsAnimated || d.Hazard != BlockHazardKind.None) continue;
                    foreach (ref var entry in seen)
                        if (entry.Count == 0 || entry.Type == other)
                        {
                            entry = (other, entry.Count + 1);
                            break;
                        }
                }
            int best = 0;
            foreach (var entry in seen)
                if (entry.Count > best)
                    (floor, best) = (entry.Type, entry.Count);
            if (best != 0) break;
        }
        return floor;
    }
}
