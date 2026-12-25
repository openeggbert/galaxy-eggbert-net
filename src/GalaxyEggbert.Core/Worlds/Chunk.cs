using System;
using System.Collections.Generic;
using System.IO;

namespace GalaxyEggbert.Worlds;

/// <summary>One sparse metadata record of a chunk: a block (its index in the chunk), a type, raw bytes.</summary>
public readonly record struct ChunkBlockMetadataRecord(uint LocalBlockIndex, ushort MetadataType, byte[] Payload);

/// <summary>10 x 10 x 10 blocks as a palette and packed indices, with sparse extra metadata. The palette
/// keeps the order blocks were first set in, so a saved world has the same bytes as the original's.</summary>
public sealed class Chunk
{
    public const int Size = VoxelConfig.ChunkSize;
    public const int Volume = VoxelConfig.ChunkVolume;

    private const byte FormatVersionV1 = 1;
    private const byte FormatVersionV2 = 2;
    private const ushort BlockMetadataVersionV1 = 1;
    private const byte FlagHasExtraMetadata = 0x01;

    private readonly List<Block> palette_ = new() { Block.Air };
    private readonly List<ChunkBlockMetadataRecord> extraMetadata_ = new();
    private ulong[] packedIndices_ = new ulong[BitPacking.PackedWordCount(Volume, 1)];
    private byte bitsPerBlock_ = 1;

    public bool IsEmpty => palette_.Count == 1 && palette_[0].IsAir && extraMetadata_.Count == 0;
    public bool IsUniform => palette_.Count == 1;
    public bool IsDirty { get; private set; }
    public void ClearDirty() => IsDirty = false;
    public IReadOnlyList<Block> Palette => palette_;
    public byte BitsPerBlock => bitsPerBlock_;
    public IReadOnlyList<ChunkBlockMetadataRecord> ExtraMetadata => extraMetadata_;

    public static int LinearIndex(int localX, int localY, int localZ) => localX + localY * Size + localZ * Size * Size;

    public Block GetBlock(int localX, int localY, int localZ)
    {
        ValidateLocalPosition(localX, localY, localZ);
        return At(LinearIndex(localX, localY, localZ));
    }

    // The simulation reads millions of blocks: no checks here, the caller has made them.
    internal Block At(int index)
    {
        if (palette_.Count == 1) return palette_[0];
        int bitOffset = index * bitsPerBlock_;
        int word = bitOffset >> 6, shift = bitOffset & 63;
        ulong value = packedIndices_[word] >> shift;
        if (64 - shift < bitsPerBlock_) value |= packedIndices_[word + 1] << (64 - shift);
        return palette_[(int)(value & ((1ul << bitsPerBlock_) - 1))];
    }

    public void SetBlock(int localX, int localY, int localZ, Block block)
    {
        ValidateLocalPosition(localX, localY, localZ);
        ushort paletteIndex = FindOrAddToPalette(block);
        BitPacking.Set(packedIndices_, LinearIndex(localX, localY, localZ), bitsPerBlock_, paletteIndex);
        IsDirty = true;
    }

    public void SetExtraMetadata(uint localBlockIndex, ushort metadataType, byte[] payload)
    {
        ValidateLocalBlockIndex(localBlockIndex);
        if (payload.Length > ushort.MaxValue)
            throw new InvalidDataException("Chunk extra metadata payload exceeds uint16_t limit");
        int existing = extraMetadata_.FindIndex(r => r.LocalBlockIndex == localBlockIndex && r.MetadataType == metadataType);
        if (existing < 0)
        {
            extraMetadata_.Add(new ChunkBlockMetadataRecord(localBlockIndex, metadataType, payload));
            IsDirty = true;
        }
        else if (!extraMetadata_[existing].Payload.AsSpan().SequenceEqual(payload))
        {
            extraMetadata_[existing] = new ChunkBlockMetadataRecord(localBlockIndex, metadataType, payload);
            IsDirty = true;
        }
    }

    public bool RemoveExtraMetadata(uint localBlockIndex, ushort metadataType)
    {
        bool removed = extraMetadata_.RemoveAll(r => r.LocalBlockIndex == localBlockIndex && r.MetadataType == metadataType) != 0;
        IsDirty |= removed;
        return removed;
    }

    public void ClearExtraMetadata()
    {
        if (extraMetadata_.Count == 0) return;
        extraMetadata_.Clear();
        IsDirty = true;
    }

    public void Write(BinaryWriter output)
    {
        uint extraSize = 0;
        if (extraMetadata_.Count != 0)
        {
            extraSize = 12; // section header: magic + version + reserved + recordCount
            foreach (var record in extraMetadata_)
                extraSize += 8 + (uint)record.Payload.Length;
        }

        output.Write("VCH1"u8);
        output.Write(FormatVersionV2);
        output.Write((byte)Size);
        output.Write(bitsPerBlock_);
        output.Write(extraMetadata_.Count == 0 ? (byte)0 : FlagHasExtraMetadata);
        output.Write((ushort)palette_.Count);
        output.Write((ushort)0); // reserved
        output.Write((uint)Volume);
        output.Write((uint)(packedIndices_.Length * sizeof(ulong)));
        output.Write(extraSize);
        foreach (var block in palette_)
            output.Write(block.RawValue);
        foreach (ulong word in packedIndices_)
            output.Write(word);

        if (extraMetadata_.Count == 0) return;
        output.Write("BMD1"u8);
        output.Write(BlockMetadataVersionV1);
        output.Write((ushort)0); // reserved
        output.Write((uint)extraMetadata_.Count);
        foreach (var record in extraMetadata_)
        {
            output.Write(record.LocalBlockIndex);
            output.Write(record.MetadataType);
            output.Write((ushort)record.Payload.Length);
            output.Write(record.Payload);
        }
    }

    public static Chunk Read(ReadOnlySpan<byte> data)
    {
        var reader = new ByteReader(data);
        Require(reader.Bytes(4).SequenceEqual("VCH1"u8), "Invalid chunk magic, expected VCH1");
        byte version = reader.U8();
        byte chunkSize = reader.U8();
        byte bitsPerBlock = reader.U8();
        byte flags = reader.U8();
        ushort paletteCount = reader.U16();
        ushort reserved = reader.U16();
        uint blockCount = reader.U32();
        uint dataSizeBytes = reader.U32();
        Require(version is FormatVersionV1 or FormatVersionV2, "Unsupported chunk format version");
        uint extraSize = version == FormatVersionV2 ? reader.U32() : 0;
        Require(chunkSize == Size, "Unsupported chunk size in chunk file");
        Require(reserved == 0, "Chunk reserved header field must be zero");
        Require((flags & ~FlagHasExtraMetadata) == 0, "Unsupported chunk flags");
        Require(version != FormatVersionV1 || flags == 0, "Chunk v1 does not support flags");
        Require(paletteCount is not 0 and <= VoxelConfig.MaxPaletteEntries, "Invalid chunk palette count");
        Require(bitsPerBlock == BitPacking.BitsNeededForPalette(paletteCount), "Chunk bitsPerBlock does not match palette size");
        Require(blockCount == Volume, "Invalid block count in chunk file");
        Require(dataSizeBytes % sizeof(ulong) == 0, "Chunk packed data size must be multiple of 8 bytes");
        Require(version == FormatVersionV1 || (flags != 0) == (extraSize > 0),
                "Chunk extra metadata flag does not match extra metadata size");

        var chunk = new Chunk();
        chunk.palette_.Clear();
        for (int i = 0; i < paletteCount; ++i)
            chunk.palette_.Add(new Block(reader.U16()));

        int wordCount = BitPacking.PackedWordCount(Volume, bitsPerBlock);
        Require(dataSizeBytes / sizeof(ulong) == wordCount,
                "Chunk packed word count does not match block count and bitsPerBlock");
        chunk.packedIndices_ = new ulong[wordCount];
        for (int i = 0; i < wordCount; ++i)
            chunk.packedIndices_[i] = reader.U64();
        // Checked now, so a broken chunk is refused while loading, not in the middle of play.
        for (int i = 0; i < Volume; ++i)
            Require(BitPacking.Get(chunk.packedIndices_, i, bitsPerBlock) < paletteCount,
                    "Chunk contains palette index outside of palette");

        if (extraSize > 0)
        {
            var section = new ByteReader(reader.Bytes(extraSize));
            Require(section.Bytes(4).SequenceEqual("BMD1"u8), "Invalid chunk extra metadata magic, expected BMD1");
            Require(section.U16() == BlockMetadataVersionV1, "Unsupported chunk extra metadata version");
            Require(section.U16() == 0, "Chunk extra metadata reserved header field must be zero");
            uint recordCount = section.U32();
            for (uint i = 0; i < recordCount; ++i)
            {
                uint localBlockIndex = section.U32();
                ushort metadataType = section.U16();
                ushort payloadSize = section.U16();
                Require(localBlockIndex < Volume, "Chunk extra metadata localBlockIndex is outside chunk volume");
                chunk.extraMetadata_.Add(new ChunkBlockMetadataRecord(localBlockIndex, metadataType,
                                                                      section.Bytes(payloadSize).ToArray()));
            }
            Require(section.Remaining == 0, "Chunk extra metadata section contains trailing bytes");
        }
        chunk.bitsPerBlock_ = bitsPerBlock;
        return chunk;
    }

    private ushort FindOrAddToPalette(Block block)
    {
        int found = palette_.IndexOf(block);
        if (found >= 0) return (ushort)found;
        if (palette_.Count >= VoxelConfig.MaxPaletteEntries)
            throw new InvalidOperationException("Chunk palette is full; at most 256 entries per chunk");

        byte newBits = BitPacking.BitsNeededForPalette(palette_.Count + 1);
        if (newBits != bitsPerBlock_)
        {
            // The first palette entry equal to each block, as the original's repacking looks it up.
            var indices = new ushort[Volume];
            for (int i = 0; i < Volume; ++i)
                indices[i] = (ushort)palette_.IndexOf(palette_[BitPacking.Get(packedIndices_, i, bitsPerBlock_)]);
            bitsPerBlock_ = newBits;
            packedIndices_ = BitPacking.Pack(indices, newBits);
        }
        palette_.Add(block);
        return (ushort)(palette_.Count - 1);
    }

    private static void ValidateLocalBlockIndex(uint localBlockIndex)
    {
        if (localBlockIndex >= Volume)
            throw new ArgumentOutOfRangeException(nameof(localBlockIndex), "Local block index is outside of chunk volume");
    }

    private static void ValidateLocalPosition(int x, int y, int z)
    {
        if ((uint)x >= Size || (uint)y >= Size || (uint)z >= Size)
            throw new ArgumentOutOfRangeException(nameof(x), "Local chunk position is outside of 10 x 10 x 10 chunk");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
