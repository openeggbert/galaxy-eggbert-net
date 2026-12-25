using System;

namespace GalaxyEggbert.Worlds;

/// <summary>One voxel: a 12-bit type and 4 bits of metadata, as stored.</summary>
public readonly struct Block : IEquatable<Block>
{
    public const ushort MetadataMask = 0x000F;
    public const ushort TypeMask = 0x0FFF;

    public Block(ushort rawValue) => RawValue = rawValue;

    public ushort RawValue { get; }
    public ushort Type => (ushort)((RawValue >> 4) & TypeMask);
    public byte Metadata => (byte)(RawValue & MetadataMask);
    public BlockMetadata BlockMetadata => new(Metadata);
    public bool IsAir => RawValue == 0;

    public static Block Air => default;

    public static Block Make(int type, int metadata = 0)
    {
        if (type is < 0 or > VoxelConfig.MaxBlockType)
            throw new ArgumentOutOfRangeException(nameof(type), "Block type must fit into 12 bits");
        if (metadata is < 0 or > VoxelConfig.MaxBlockMetadata)
            throw new ArgumentOutOfRangeException(nameof(metadata), "Block metadata must fit into 4 bits");
        return new Block((ushort)((type << 4) | metadata));
    }

    public static Block Make(int type, BlockMetadata metadata) => Make(type, metadata.RawValue);

    public bool Equals(Block other) => RawValue == other.RawValue;
    public override bool Equals(object? obj) => obj is Block other && Equals(other);
    public override int GetHashCode() => RawValue;
    public static bool operator ==(Block a, Block b) => a.RawValue == b.RawValue;
    public static bool operator !=(Block a, Block b) => a.RawValue != b.RawValue;
}

/// <summary>The four metadata bits of a block.</summary>
public readonly struct BlockMetadata : IEquatable<BlockMetadata>
{
    public const byte MetadataMask = 0x0F;

    public BlockMetadata(byte value)
    {
        if (value > VoxelConfig.MaxBlockMetadata)
            throw new ArgumentOutOfRangeException(nameof(value), "Block metadata must fit into 4 bits");
        RawValue = value;
    }

    public static BlockMetadata FromMasked(byte value) => new((byte)(value & MetadataMask));

    public byte RawValue { get; }

    public bool Bit(int index)
    {
        if (index is < 0 or > 3)
            throw new ArgumentOutOfRangeException(nameof(index), "Block metadata bit index must be in range 0..3");
        return (RawValue & (1 << index)) != 0;
    }

    public BlockMetadata WithBit(int index, bool enabled)
    {
        if (index is < 0 or > 3)
            throw new ArgumentOutOfRangeException(nameof(index), "Block metadata bit index must be in range 0..3");
        return new BlockMetadata((byte)(enabled ? RawValue | (1 << index) : RawValue & ~(1 << index)));
    }

    public bool Bit0 => Bit(0);
    public bool Bit1 => Bit(1);
    public bool Bit2 => Bit(2);
    public bool Bit3 => Bit(3);

    public bool Equals(BlockMetadata other) => RawValue == other.RawValue;
    public override bool Equals(object? obj) => obj is BlockMetadata other && Equals(other);
    public override int GetHashCode() => RawValue;
    public static bool operator ==(BlockMetadata a, BlockMetadata b) => a.RawValue == b.RawValue;
    public static bool operator !=(BlockMetadata a, BlockMetadata b) => a.RawValue != b.RawValue;
}
