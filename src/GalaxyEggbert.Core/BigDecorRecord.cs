using System;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert;

/// <summary>One explo.png picture standing at a cell (Eggbert 2 draws BigDecor through CHEXPLO).</summary>
public readonly record struct BigDecorRecord(ushort Icon, ushort X, ushort Y, ushort Z);

public static class BigDecors
{
    public const ushort MetadataType = 3;

    public static void Place(World world, in BigDecorRecord record)
    {
        if (record.Icon == 0) throw new ArgumentException("BigDecor icon must be non-zero");
        world.SetBlockExtraMetadata(record.X, record.Y, record.Z, MetadataType,
                                    [(byte)(record.Icon & 0xFF), (byte)(record.Icon >> 8)]);
    }

    public static List<BigDecorRecord> Collect(World world)
    {
        var records = new List<BigDecorRecord>();
        foreach (var r in world.CollectExtraMetadata(MetadataType))
        {
            if (r.Payload.Length != 2) throw new InvalidDataException("BigDecor payload has an unexpected size");
            var icon = (ushort)(r.Payload[0] | (r.Payload[1] << 8));
            if (icon == 0) throw new InvalidDataException("BigDecor payload contains the Air icon");
            records.Add(new BigDecorRecord(icon, r.X, r.Y, r.Z));
        }
        return records;
    }

    public static bool Remove(World world, int x, int y, int z) => world.RemoveBlockExtraMetadata(x, y, z, MetadataType);
}
