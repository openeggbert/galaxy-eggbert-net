using System;
using System.Collections.Generic;
using System.Linq;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert;

public readonly record struct HubCell(int X, int Y, int Z);

/// <summary>Where Blupi starts in a hub: a free cell with a floor, facing Yaw (he moves along
/// (sin yaw, -cos yaw)).</summary>
public readonly record struct HubArrival(HubCell Cell, float Yaw);

/// <summary>A door of a world hub and the mission sign it belongs to.</summary>
public readonly record struct MissionDoor(HubCell Door, HubCell Sign);

/// <summary>What Decor::AdaptDoors() opens in a hub.</summary>
public sealed class HubAdaptation
{
    public List<HubCell> GoldDoors { get; } = new();
    public List<HubCell> CompletedSigns { get; } = new();
    public List<MissionDoor> MissionDoors { get; } = new();
}

/// <summary>The hubs' doors and signs as Mobile Eggbert finds them (Decor::SearchDoor(), SearchGold(),
/// SearchWorld(), AdaptDoors()), looking along X and Z at one height.</summary>
public static class HubDoors
{
    private static readonly (int X, int Z)[] Axes = [(-1, 0), (1, 0), (0, -1), (0, 1)];

    private static int IconAt(World world, int x, int y, int z)
    {
        int n = world.BlocksPerAxis;
        return (uint)x >= n || (uint)y >= n || (uint)z >= n ? 0 : world.GetBlock(x, y, z).Type;
    }

    private static List<HubCell> FindCells(World world, Func<int, bool> matches)
    {
        var cells = new List<HubCell>();
        int n = world.BlocksPerAxis;
        for (int y = 0; y < n; ++y)
            for (int z = 0; z < n; ++z)
                for (int x = 0; x < n; ++x)
                    if (matches(IconAt(world, x, y, z)))
                        cells.Add(new HubCell(x, y, z));
        return cells;
    }

    // Tables::world_terminal: a world's sign and its completed icon.
    private static bool WorldSignIcons(int worldIndex, out int sign, out int done)
    {
        (sign, done) = worldIndex switch
        {
            >= 1 and <= 8 => (BlockTypes.WorldSelect1 + worldIndex - 1, BlockTypes.WorldDone1 + worldIndex - 1),
            9 => (BlockTypes.WorldSelect9, BlockTypes.WorldDone9),
            >= 10 and <= 14 => (BlockTypes.WorldSelect10 + worldIndex - 10, BlockTypes.WorldDone10 + worldIndex - 10),
            _ => (0, 0),
        };
        return sign != 0;
    }

    private static bool FreeAndFloored(World world, HubCell cell) =>
        cell.Y > 0 && IconAt(world, cell.X, cell.Y, cell.Z) == 0 && IconAt(world, cell.X, cell.Y - 1, cell.Z) != 0;

    private static float YawFacing(int dx, int dz) => MathF.Atan2(dx, -dz);

    /// <summary>The doors of mission sign 1-8: every HubDoor one or two cells from the sign.</summary>
    public static List<MissionDoor> FindMissionDoors(World world, int sign)
    {
        var doors = new List<MissionDoor>();
        if (sign is < 1 or > 8) return doors;
        int signIcon = BlockTypes.MissionSign1 + sign - 1;
        foreach (var cell in FindCells(world, icon => icon == signIcon))
            foreach (var axis in Axes)
                for (int distance = 1; distance <= 2; ++distance)
                {
                    var door = new HubCell(cell.X + axis.X * distance, cell.Y, cell.Z + axis.Z * distance);
                    if (IconAt(world, door.X, door.Y, door.Z) == BlockTypes.HubDoor && doors.All(d => d.Door != door))
                        doors.Add(new MissionDoor(door, cell));
                }
        return doors;
    }

    /// <summary>The gold bars in the order they open: the lowest first, then from +X, then from +Z.</summary>
    public static List<HubCell> FindGoldDoors(World world) =>
        FindCells(world, icon => icon == BlockTypes.GoldDoor)
            .OrderBy(c => c.Y).ThenByDescending(c => c.X).ThenByDescending(c => c.Z).ToList();

    public static List<HubCell> FindWorldSigns(World world, int worldIndex) =>
        WorldSignIcons(worldIndex, out int sign, out int done)
            ? FindCells(world, icon => icon == sign || icon == done) : new List<HubCell>();

    /// <summary>The icon a world sign shows once its world is completed, or the icon itself.</summary>
    public static int CompletedWorldSignIcon(int icon)
    {
        for (int worldIndex = 1; worldIndex <= 14; ++worldIndex)
            if (WorldSignIcons(worldIndex, out int sign, out int done) && icon == sign)
                return done;
        return icon;
    }

    /// <summary>unlocked reads m_doors[index]: 180 + world in the main hub (mission 1), mission + sign in
    /// a world hub; cheatDoors opens them all.</summary>
    public static HubAdaptation Adapt(World world, int mission, Func<int, bool>? unlocked, bool cheatDoors)
    {
        var result = new HubAdaptation();
        bool Open(int index) => cheatDoors || (unlocked is not null && unlocked(index));
        if (mission == 1)
        {
            int completedWorlds = Enumerable.Range(180, 20).Count(Open);
            result.GoldDoors.AddRange(FindGoldDoors(world).Take(completedWorlds));
            for (int worldIndex = 1; worldIndex <= 14; ++worldIndex)
            {
                if (!Open(180 + worldIndex)) continue;
                foreach (var sign in FindWorldSigns(world, worldIndex))
                {
                    int icon = IconAt(world, sign.X, sign.Y, sign.Z);
                    if (CompletedWorldSignIcon(icon) != icon)
                        result.CompletedSigns.Add(sign);
                }
            }
        }
        else if (mission > 0 && mission % 10 == 0)
        {
            for (int sign = 1; sign <= 8; ++sign)
                if (Open(mission + sign))
                    result.MissionDoors.AddRange(FindMissionDoors(world, sign));
        }
        return result;
    }

    /// <summary>Beside a world sign (SearchWorld()): the first free, floored neighbour, facing the sign.</summary>
    public static HubArrival? ArrivalBesideSign(World world, HubCell sign)
    {
        foreach (var axis in Axes)
        {
            var cell = new HubCell(sign.X + axis.X, sign.Y, sign.Z + axis.Z);
            if (FreeAndFloored(world, cell))
                return new HubArrival(cell, YawFacing(-axis.X, -axis.Z));
        }
        return null;
    }

    /// <summary>Past an opened door (SearchDoor()): the cell beyond it, away from the sign, facing the door.</summary>
    public static HubArrival? ArrivalPastDoor(World world, HubCell door, HubCell sign)
    {
        int dx = Math.Sign(door.X - sign.X);
        int dz = Math.Sign(door.Z - sign.Z);
        if (dx == 0 == (dz == 0)) return null; // not beside the sign along one axis
        var cell = new HubCell(door.X + dx, door.Y, door.Z + dz);
        return FreeAndFloored(world, cell) ? new HubArrival(cell, YawFacing(-dx, -dz)) : null;
    }
}
