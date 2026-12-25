using System;
using System.Collections.Generic;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Game;

/// <summary>A cell drawn as a model: its middle in the world, its icon, the sides its row goes on (1 +X, 2 -X, 4 +Z, 8 -Z) and
/// the side it faces (0 +X, 1 -X, 2 +Z, 3 -Z).</summary>
public record struct TerrainModelCell(float X, float Y, float Z, ushort Base, byte SameSides = 0, byte OpenSide = 2);

/// <summary>A block drawn from its animation: 0x3f shows every water face.</summary>
public record struct AnimBlock(float X, float Y, float Z, ushort Base, byte LavaSides = 0, bool Rotated = false, byte WaterFaces = 0x3f);

public static class TerrainModelCells
{
    public static bool HasStillModel(List<ushort> icons, ushort icon) => icons.Contains(icon);

    /// <summary>The one rule for a cell, when the terrain is made and when a block changes.</summary>
    public static TerrainModelCell? ComputeTerrainModelCell(World world, int x, int y, int z, List<ushort> modelDrawnIcons, bool drawSecret)
    {
        int blocksPerAxis = world.BlocksPerAxis;
        if (x < 0 || y < 0 || z < 0 || x >= blocksPerAxis || y >= blocksPerAxis || z >= blocksPerAxis) return null;
        var block = world.GetBlock(x, y, z);
        if (block.IsAir || (!drawSecret && block.Type == BlockTypes.FlightBarrier) || !HasStillModel(modelDrawnIcons, block.Type)) return null;
        bool Same(int dx, int dz)
        {
            int nx = x + dx, nz = z + dz;
            return nx >= 0 && nz >= 0 && nx < blocksPerAxis && nz < blocksPerAxis &&
                   ModelRowFamily(world.GetBlock(nx, y, nz).Type) == ModelRowFamily(block.Type);
        }
        byte sides = (byte)((Same(1, 0) ? 1 : 0) | (Same(-1, 0) ? 2 : 0) | (Same(0, 1) ? 4 : 0) | (Same(0, -1) ? 8 : 0));
        // A bar shows its ceiling mounts only under a tile they hold to, when that model is loaded too.
        ushort shown = block.Type;
        if (IsBarIcon(shown))
        {
            ushort above = y + 1 < blocksPerAxis ? world.GetBlock(x, y + 1, z).Type : (ushort)0;
            ushort bar = ShownBarIcon(above);
            if (modelDrawnIcons.Contains(bar)) shown = bar;
        }
        bool Open(int cx, int cy, int cz)
        {
            if (cx < 0 || cy < 0 || cz < 0 || cx >= blocksPerAxis || cy >= blocksPerAxis || cz >= blocksPerAxis) return false;
            ushort type = world.GetBlock(cx, cy, cz).Type;
            return type == 0 || type == BlockTypes.HubDoor || GetBlockDefinition(type).CollisionMask == 0;
        }
        byte openSide = FrontModelOpenSide(x, y, z, sides, Open);
        return new TerrainModelCell(x - WorldRuntime.kWorldCenterX, y, z - WorldRuntime.kWorldCenterZ, shown, sides, openSide);
    }

    public static bool IsSawIcon(Block block) => !block.IsAir && block.Type is BlockTypes.Saw or BlockTypes.SawStopped;

    public static bool IsSawSwap(BlockChange c) => IsSawIcon(new Block(c.OldRaw)) && IsSawIcon(new Block(c.NewRaw));

    /// <summary>The animated blocks the saws' switches change, as (index, new base); false when a saw has no block.</summary>
    public static bool FindSawAnimSwaps(BlockChanges changes, List<AnimBlock> blocks, List<(int Index, ushort Base)> swaps)
    {
        swaps.Clear();
        foreach (var c in changes.Cells)
        {
            if (!IsSawSwap(c)) continue;
            float x = c.X - WorldRuntime.kWorldCenterX;
            float y = c.Y;
            float z = c.Z - WorldRuntime.kWorldCenterZ;
            int found = blocks.FindIndex(b => b.X == x && b.Y == y && b.Z == z);
            if (found < 0) return false;
            swaps.Add((found, GetBlockDefinition(new Block(c.NewRaw).Type).Animation.BaseIcon));
        }
        return true;
    }

    /// <summary>Whether the changes are only models and air, which leave every baked mesh as it is.</summary>
    public static bool CanPatchTerrainModels(World world, BlockChanges changes, List<ushort> icons, List<TileCoverage> coverage,
        Func<ushort, bool> hasRelief)
    {
        if (!changes.Known) return false;
        bool Safe(Block block)
        {
            if (block.IsAir) return true;
            var d = GetBlockDefinition(block.Type);
            return HasStillModel(icons, block.Type) && block.Type != BlockTypes.FlightBarrier && !IsTerrainOccluder(block, coverage) &&
                   !d.Water && !d.Animation.IsAnimated && !d.GrassTop && !hasRelief(block.Type);
        }
        int axis = world.BlocksPerAxis;
        foreach (var c in changes.Cells)
        {
            Block old = new(c.OldRaw), next = new(c.NewRaw);
            if (IsSawSwap(c))
            {
                if (hasRelief(old.Type) || hasRelief(next.Type)) return false;
                continue;
            }
            if (!Safe(old) || !Safe(next)) return false;
            // Lava remembers whether anything is below it.
            if (old.IsAir != next.IsAir && c.Y + 1 < axis)
            {
                var above = world.GetBlock(c.X, c.Y + 1, c.Z);
                if (!above.IsAir && GetBlockDefinition(above.Type).Animation.BaseIcon == BlockTypes.Lava) return false;
            }
        }
        return true;
    }

    public static bool TerrainModelDependsOn(int x, int y, int z, BlockChange c)
    {
        int dx = Math.Abs(x - c.X), dz = Math.Abs(z - c.Z);
        if (dx == 0 && dz == 0 && (y == c.Y || y + 1 == c.Y)) return true;
        return y >= c.Y && y <= c.Y + kFrontModelFloorDepth &&
               ((dx == 0 && dz <= kFrontModelOpenRun) || (dz == 0 && dx <= kFrontModelOpenRun));
    }

    public static bool PatchTerrainModelCells(World world, BlockChanges changes, List<ushort> icons, bool drawSecret,
        List<TileCoverage> coverage, Func<ushort, bool> hasRelief, List<TerrainModelCell> cells)
    {
        if (!CanPatchTerrainModels(world, changes, icons, coverage, hasRelief)) return false;
        var affected = new SortedSet<(int Y, int Z, int X)>();
        foreach (var c in changes.Cells) affected.Add((c.Y, c.Z, c.X));
        cells.RemoveAll(cell =>
        {
            int x = (int)cell.X + WorldRuntime.kWorldCenterX;
            int y = (int)cell.Y;
            int z = (int)cell.Z + WorldRuntime.kWorldCenterZ;
            foreach (var c in changes.Cells)
            {
                if (!TerrainModelDependsOn(x, y, z, c)) continue;
                affected.Add((y, z, x));
                return true;
            }
            return false;
        });
        foreach (var (y, z, x) in affected)
        {
            if (ComputeTerrainModelCell(world, x, y, z, icons, drawSecret) is not { } cell) continue;
            var key = (cell.Y, cell.Z, cell.X);
            int low = 0, high = cells.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                var at = cells[middle];
                if ((at.Y, at.Z, at.X).CompareTo(key) < 0) low = middle + 1;
                else high = middle;
            }
            cells.Insert(low, cell);
        }
        return true;
    }
}
