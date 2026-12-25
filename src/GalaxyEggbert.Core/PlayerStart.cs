using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert;

/// <summary>Eggbert 2's four coloured player starts; single-player uses yellow.</summary>
public enum PlayerStartColor : byte { Yellow, Orange, Blue, Green }

public readonly record struct PlayerStart(PlayerStartColor Color, ushort X, ushort Y, ushort Z, byte QuarterTurns = 0)
{
    /// <summary>The editor's positive model quarter turns in the controller's yaw convention.</summary>
    public float Yaw => -(float)QuarterTurns * 1.57079632679f;
}

public static class PlayerStarts
{
    /// <summary>One byte, bits 1/2/3 = orange/blue/green; yellow is the world header's spawn point.</summary>
    public const ushort MetadataType = 7;
    /// <summary>Two bits of heading for each colour at its start cell (0 = -Z).</summary>
    public const ushort HeadingMetadataType = 8;

    public static byte Heading(World world, PlayerStartColor color, int x, int y, int z)
    {
        var bytes = world.FindBlockExtraMetadata(x, y, z, HeadingMetadataType);
        if (bytes is null) return 0;
        if (bytes.Length != 1) throw new InvalidDataException("Invalid player start heading metadata");
        return (byte)((bytes[0] >> (2 * (int)color)) & 3);
    }

    public static void SetHeading(World world, PlayerStartColor color, int x, int y, int z, byte turns)
    {
        var bytes = world.FindBlockExtraMetadata(x, y, z, HeadingMetadataType);
        if (bytes is { Length: not 1 }) throw new InvalidDataException("Invalid player start heading metadata");
        int shift = 2 * (int)color;
        var packed = (byte)(((bytes?[0] ?? 0) & ~(3 << shift)) | (turns << shift));
        if (packed != 0) world.SetBlockExtraMetadata(x, y, z, HeadingMetadataType, [packed]);
        else world.RemoveBlockExtraMetadata(x, y, z, HeadingMetadataType);
    }

    public static List<PlayerStart> Collect(World world)
    {
        var starts = new List<PlayerStart>();
        if (world.HasSpawnPoint)
            starts.Add(new PlayerStart(PlayerStartColor.Yellow, world.SpawnX, world.SpawnY, world.SpawnZ,
                                       Heading(world, PlayerStartColor.Yellow, world.SpawnX, world.SpawnY, world.SpawnZ)));
        var seen = new bool[4];
        foreach (var r in world.CollectExtraMetadata(MetadataType))
        {
            if (r.Payload.Length != 1 || r.Payload[0] == 0 || (r.Payload[0] & ~0x0e) != 0)
                throw new InvalidDataException("Invalid coloured player start metadata");
            for (int c = 1; c < 4; ++c)
            {
                if ((r.Payload[0] & (1 << c)) == 0) continue;
                if (seen[c]) throw new InvalidDataException("Duplicate coloured player start");
                seen[c] = true;
                var color = (PlayerStartColor)c;
                starts.Add(new PlayerStart(color, r.X, r.Y, r.Z, Heading(world, color, r.X, r.Y, r.Z)));
            }
        }
        return starts;
    }

    public static PlayerStart? Find(World world, PlayerStartColor color)
    {
        foreach (var start in Collect(world))
            if (start.Color == color) return start;
        return null;
    }

    public static void Clear(World world, PlayerStartColor color)
    {
        int c = (int)color;
        if (c > 3) throw new ArgumentException("Invalid player start colour");
        if (Find(world, color) is not { } old) return;
        SetHeading(world, color, old.X, old.Y, old.Z, 0);
        if (c == 0)
        {
            world.ClearSpawnPoint();
            return;
        }
        var mask = (byte)(world.FindBlockExtraMetadata(old.X, old.Y, old.Z, MetadataType)![0] & ~(1 << c));
        if (mask != 0) world.SetBlockExtraMetadata(old.X, old.Y, old.Z, MetadataType, [mask]);
        else world.RemoveBlockExtraMetadata(old.X, old.Y, old.Z, MetadataType);
    }

    public static void Set(World world, in PlayerStart start)
    {
        // Validated before the previous start goes, so a failed edit destroys nothing.
        world.GetBlock(start.X, start.Y, start.Z);
        int c = (int)start.Color;
        if (c > 3) throw new ArgumentException("Invalid player start colour");
        if (start.QuarterTurns > 3) throw new ArgumentException("Invalid player start heading");
        Heading(world, start.Color, start.X, start.Y, start.Z);
        Clear(world, start.Color);
        if (c == 0)
        {
            world.SetSpawnPoint(start.X, start.Y, start.Z);
        }
        else
        {
            var bytes = world.FindBlockExtraMetadata(start.X, start.Y, start.Z, MetadataType);
            world.SetBlockExtraMetadata(start.X, start.Y, start.Z, MetadataType, [(byte)((bytes?[0] ?? 0) | (1 << c))]);
        }
        SetHeading(world, start.Color, start.X, start.Y, start.Z, start.QuarterTurns);
    }
}
