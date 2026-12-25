using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert;

/// <summary>Where hint RecordIndex of the mission's training table shows: the box of whole cells from
/// (X, Y, Z), Size cells each way.</summary>
public record struct HintZoneRecord
{
    public HintZoneRecord() { }

    public byte RecordIndex = 0;
    public ushort X = 0, Y = 0, Z = 0;
    public byte SizeX = 1, SizeY = 1, SizeZ = 1;

    public readonly bool Contains(int cellX, int cellY, int cellZ) =>
        cellX >= X && cellX < X + SizeX && cellY >= Y && cellY < Y + SizeY && cellZ >= Z && cellZ < Z + SizeZ;
}

public static class HintZones
{
    public const ushort MetadataType = 4;

    public static void Place(World world, in HintZoneRecord r)
    {
        if (r.SizeX == 0 || r.SizeY == 0 || r.SizeZ == 0)
            throw new ArgumentException("Hint zone sizes must be non-zero");
        int limit = world.BlocksPerAxis;
        if (r.X + r.SizeX > limit || r.Y + r.SizeY > limit || r.Z + r.SizeZ > limit)
            throw new ArgumentException("Hint zone leaves the world");
        world.SetBlockExtraMetadata(r.X, r.Y, r.Z, MetadataType, [r.RecordIndex, r.SizeX, r.SizeY, r.SizeZ]);
    }

    /// <summary>Every zone, by RecordIndex (the original tables' scan order).</summary>
    public static List<HintZoneRecord> Collect(World world)
    {
        var zones = new List<HintZoneRecord>();
        foreach (var r in world.CollectExtraMetadata(MetadataType))
        {
            if (r.Payload.Length != 4) throw new InvalidDataException("Hint zone payload has an unexpected size");
            if (r.Payload[1] == 0 || r.Payload[2] == 0 || r.Payload[3] == 0)
                throw new InvalidDataException("Hint zone payload has a zero size");
            zones.Add(new HintZoneRecord
            {
                RecordIndex = r.Payload[0], X = r.X, Y = r.Y, Z = r.Z,
                SizeX = r.Payload[1], SizeY = r.Payload[2], SizeZ = r.Payload[3],
            });
        }
        return zones.OrderBy(z => z.RecordIndex).ToList(); // stable, as the original's sort
    }
}
