using System;
using System.Collections.Generic;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert.Game;

/// <summary>The quarter turns of a placed tile and of an object, as sparse one-byte metadata of its cell.</summary>
public static class PlateRotationMetadata
{
    // 0 or absent = the icon's own way; a plate, fan or wind tile reads only the odd bit (X and Z swapped),
    // a model with a front all four quarter turns (OR-0071).
    public const ushort kPlateRotationMetadataType = 2;
    // An object's or a BigDecor's turns at the cell it stands in: a type of its own, so that turning a
    // treasure in a wind cell does not turn the wind.
    public const ushort kObjectTurnMetadataType = 5;

    public static void SetPlateRotated(World world, int x, int y, int z, bool rotated)
    {
        world.SetBlockExtraMetadata(x, y, z, kPlateRotationMetadataType, [(byte)(rotated ? 1 : 0)]);
    }

    public static bool IsPlateRotated(World world, int x, int y, int z)
    {
        var payload = world.FindBlockExtraMetadata(x, y, z, kPlateRotationMetadataType);
        return payload != null && payload.Length != 0 && (payload[0] & 1) != 0;
    }

    public static int QuarterTurns(World world, int x, int y, int z)
    {
        var payload = world.FindBlockExtraMetadata(x, y, z, kPlateRotationMetadataType);
        return payload != null && payload.Length != 0 ? (payload[0] & 3) : 0;
    }

    public static int ObjectQuarterTurns(World world, int x, int y, int z)
    {
        var payload = world.FindBlockExtraMetadata(x, y, z, kObjectTurnMetadataType);
        return payload != null && payload.Length != 0 ? (payload[0] & 3) : 0;
    }

    public static void SetObjectQuarterTurns(World world, int x, int y, int z, int turns)
    {
        world.SetBlockExtraMetadata(x, y, z, kObjectTurnMetadataType, [(byte)(((turns % 4) + 4) % 4)]);
    }

    public static void SetQuarterTurns(World world, int x, int y, int z, int turns)
    {
        world.SetBlockExtraMetadata(x, y, z, kPlateRotationMetadataType, [(byte)(((turns % 4) + 4) % 4)]);
    }

    public static List<(ushort X, ushort Y, ushort Z)> CollectRotatedPlatePositions(World world)
    {
        List<(ushort X, ushort Y, ushort Z)> result = new();
        foreach (var record in world.CollectExtraMetadata(kPlateRotationMetadataType))
        {
            if (record.Payload.Length != 0 && (record.Payload[0] & 1) != 0)
            {
                result.Add((record.X, record.Y, record.Z));
            }
        }
        return result;
    }
}
