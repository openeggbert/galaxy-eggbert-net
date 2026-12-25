using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using GalaxyEggbert.Def;
using GalaxyEggbert.Worlds;

namespace GalaxyEggbert;

/// <summary>One MoveObject placement (pickup, enemy, lift, crate...) in a `.vwr` world. Positions are in
/// the world's raw grid, not the centred render space; Y is the centre of the occupied cell. The patrol:
/// wait at the start, advance to the end, wait there, recede; ticks at the original's 20 Hz.</summary>
public record struct MoveObjectRecord
{
    public MoveObjectRecord() { }

    public ObjectType Type = ObjectType.ObjectType0;
    /// <summary>An object-m.png tile instead of the type's own; 0 none.</summary>
    public ushort VisualIcon = 0;
    public float PosStartX = 0.0f, PosStartY = 0.0f, PosStartZ = 0.0f;
    public float PosEndX = 0.0f, PosEndY = 0.0f, PosEndZ = 0.0f;
    public float Speed = 1.5f;
    public float StepAdvanceTicks = 60.0f;
    public float StepRecedeTicks = 60.0f;
    public float TimeStopStartTicks = 40.0f;
    public float TimeStopEndTicks = 40.0f;
}

public static class MoveObjects
{
    public const ushort MetadataType = 1;

    // [type u8][start 3 x f32][end 3 x f32][speed f32][4 x f32 timing] = 45 bytes; the present payload
    // appends [visualIcon u16]. Both are read.
    private const int LegacyPayloadSize = 1 + 3 * 4 + 3 * 4 + 4 + 4 * 4;
    private const int PayloadSize = LegacyPayloadSize + 2;

    /// <summary>Anchors the record at the floor of its start; one record a cell, a second replaces it.</summary>
    public static void Place(World world, in MoveObjectRecord record) =>
        world.SetBlockExtraMetadata((int)MathF.Floor(record.PosStartX), (int)MathF.Floor(record.PosStartY),
                                    (int)MathF.Floor(record.PosStartZ), MetadataType, Encode(record));

    public static List<MoveObjectRecord> Collect(World world)
    {
        var records = new List<MoveObjectRecord>();
        foreach (var resolved in world.CollectExtraMetadata(MetadataType))
            records.Add(Decode(resolved.Payload));
        return records;
    }

    public static bool Remove(World world, int x, int y, int z) => world.RemoveBlockExtraMetadata(x, y, z, MetadataType);

    private static byte[] Encode(in MoveObjectRecord r)
    {
        var payload = new byte[PayloadSize];
        payload[0] = (byte)r.Type;
        ReadOnlySpan<float> values =
        [
            r.PosStartX, r.PosStartY, r.PosStartZ, r.PosEndX, r.PosEndY, r.PosEndZ, r.Speed,
            r.StepAdvanceTicks, r.StepRecedeTicks, r.TimeStopStartTicks, r.TimeStopEndTicks,
        ];
        for (int i = 0; i < values.Length; ++i)
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(1 + 4 * i), values[i]);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(LegacyPayloadSize), r.VisualIcon);
        return payload;
    }

    private static MoveObjectRecord Decode(byte[] payload)
    {
        if (payload.Length is not (LegacyPayloadSize or PayloadSize))
            throw new InvalidDataException("MoveObjectRecord payload has an unexpected size");
        float F(int index) => BinaryPrimitives.ReadSingleLittleEndian(payload.AsSpan(1 + 4 * index));
        return new MoveObjectRecord
        {
            Type = (ObjectType)payload[0],
            PosStartX = F(0), PosStartY = F(1), PosStartZ = F(2),
            PosEndX = F(3), PosEndY = F(4), PosEndZ = F(5),
            Speed = F(6),
            StepAdvanceTicks = F(7), StepRecedeTicks = F(8), TimeStopStartTicks = F(9), TimeStopEndTicks = F(10),
            VisualIcon = payload.Length == PayloadSize
                ? BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(LegacyPayloadSize)) : (ushort)0,
        };
    }
}
