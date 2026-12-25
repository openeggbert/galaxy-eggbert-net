using System;
using System.Buffers.Binary;
using System.IO;

namespace GalaxyEggbert.Worlds;

/// <summary>Little-endian reads from bytes in memory (the original's BinaryIO); running past the end
/// throws <see cref="InvalidDataException"/>.</summary>
public ref struct ByteReader
{
    private readonly ReadOnlySpan<byte> data_;

    public ByteReader(ReadOnlySpan<byte> data) => data_ = data;

    public int Position { get; private set; }
    public readonly int Length => data_.Length;
    public readonly int Remaining => data_.Length - Position;

    public void Seek(long position)
    {
        if (position < 0 || position > data_.Length)
            throw new InvalidDataException("Seek outside of the data");
        Position = (int)position;
    }

    public ReadOnlySpan<byte> Bytes(long count)
    {
        if (count < 0 || count > Remaining)
            throw new InvalidDataException("Unexpected end of binary data");
        var span = data_.Slice(Position, (int)count);
        Position += (int)count;
        return span;
    }

    public byte U8() => Bytes(1)[0];
    public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));
    public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
    public ulong U64() => BinaryPrimitives.ReadUInt64LittleEndian(Bytes(8));
}
