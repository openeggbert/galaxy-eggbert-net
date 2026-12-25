using System;
using System.Collections.Generic;
using System.IO;

namespace GalaxyEggbert.Worlds;

public readonly record struct BlockChange(ushort X, ushort Y, ushort Z, ushort OldRaw, ushort NewRaw);

/// <summary>Known is false after an overflow of the journal or an extra-metadata edit.</summary>
public readonly record struct BlockChanges(bool Known, IReadOnlyList<BlockChange> Cells);

/// <summary>One sparse metadata record resolved to world coordinates.</summary>
public readonly record struct BlockExtraMetadataRecord(ushort X, ushort Y, ushort Z, ushort MetadataType, byte[] Payload);

/// <summary>A fixed-size voxel world of 10 x 10 x 10 chunks and its `.vwr` file.</summary>
public sealed class World
{
    /// <summary>The background music: 0 none, 1-10 the tracks music000-009.</summary>
    public const uint MusicTrackCount = 10;
    public const int BlockChangeCapacity = 256;

    private const byte FlagIndependentSawCells = 1;
    private const ushort ChunkTableFlagEmpty = 0x0001;
    private const uint HeaderSize = 40;
    private const uint ChunkTableEntrySize = 20;

    private readonly Chunk[] chunks_;
    private readonly Queue<BlockChange> blockChanges_ = new();
    private uint musicTrack_;

    public World(byte chunksPerAxis = VoxelConfig.WorldChunksPerAxis)
    {
        if (chunksPerAxis is 0 or > VoxelConfig.MaxWorldChunksPerAxis)
            throw new ArgumentOutOfRangeException(nameof(chunksPerAxis), "World size outside 1..MaxWorldChunksPerAxis chunks per axis");
        ChunksPerAxis = chunksPerAxis;
        BlocksPerAxis = (ushort)(chunksPerAxis * VoxelConfig.ChunkSize);
        chunks_ = new Chunk[chunksPerAxis * chunksPerAxis * chunksPerAxis];
        for (int i = 0; i < chunks_.Length; ++i)
            chunks_[i] = new Chunk();
    }

    public byte ChunksPerAxis { get; }
    public ushort BlocksPerAxis { get; }
    public int ChunkCount => chunks_.Length;

    /// <summary>mobile-eggbert's `region=` (0-31): Content/backgrounds/decorNNN.png.</summary>
    public uint SkyRegion { get; set; }

    public uint MusicTrack
    {
        get => musicTrack_;
        set => musicTrack_ = value <= MusicTrackCount ? value : 0;
    }

    /// <summary>mobile-eggbert's m_mission; 0 none.</summary>
    public uint MissionNumber { get; set; }

    /// <summary>Old files used saw cells as floors too; gameplay upgrades them once, in memory.</summary>
    public bool HasLegacySawFloors { get; set; }

    public bool HasSpawnPoint { get; private set; }
    public ushort SpawnX { get; private set; }
    public ushort SpawnY { get; private set; }
    public ushort SpawnZ { get; private set; }

    public void SetSpawnPoint(int x, int y, int z)
    {
        ValidateBlockPosition(x, y, z);
        HasSpawnPoint = true;
        SpawnX = (ushort)x;
        SpawnY = (ushort)y;
        SpawnZ = (ushort)z;
    }

    public void ClearSpawnPoint() => HasSpawnPoint = false;

    /// <summary>Counts the changes of blocks, so that a renderer can tell it is behind.</summary>
    public uint BlockRevision { get; private set; }

    public Block GetBlock(int x, int y, int z)
    {
        ValidateBlockPosition(x, y, z);
        const int s = VoxelConfig.ChunkSize;
        uint ux = (uint)x, uy = (uint)y, uz = (uint)z;
        return chunks_[ChunkLinearIndex((int)(ux / s), (int)(uy / s), (int)(uz / s))]
            .At(Worlds.Chunk.LinearIndex((int)(ux % s), (int)(uy % s), (int)(uz % s)));
    }

    public void SetBlock(int x, int y, int z, Block block)
    {
        ValidateBlockPosition(x, y, z);
        const int s = VoxelConfig.ChunkSize;
        var target = chunks_[ChunkLinearIndex(x / s, y / s, z / s)];
        ushort oldRaw = target.GetBlock(x % s, y % s, z % s).RawValue;
        target.SetBlock(x % s, y % s, z % s, block);
        if (oldRaw == block.RawValue) return;
        if (blockChanges_.Count == BlockChangeCapacity) blockChanges_.Dequeue();
        blockChanges_.Enqueue(new BlockChange((ushort)x, (ushort)y, (ushort)z, oldRaw, block.RawValue));
        ++BlockRevision;
    }

    public BlockChanges BlockChangesSince(uint revision)
    {
        uint count = unchecked(BlockRevision - revision);
        if (count > blockChanges_.Count) return new BlockChanges(false, Array.Empty<BlockChange>());
        return new BlockChanges(true, blockChanges_.ToArray()[(blockChanges_.Count - (int)count)..]);
    }

    public Chunk Chunk(int chunkX, int chunkY, int chunkZ)
    {
        if ((uint)chunkX >= ChunksPerAxis || (uint)chunkY >= ChunksPerAxis || (uint)chunkZ >= ChunksPerAxis)
            throw new ArgumentOutOfRangeException(nameof(chunkX), "Chunk position is outside of world bounds");
        return chunks_[ChunkLinearIndex(chunkX, chunkY, chunkZ)];
    }

    public void SetBlockExtraMetadata(int x, int y, int z, ushort metadataType, byte[] payload)
    {
        var (owner, index) = Locate(x, y, z);
        owner.SetExtraMetadata(index, metadataType, payload);
        blockChanges_.Clear(); // metadata cannot be represented by a raw-block change
        ++BlockRevision;
    }

    public bool RemoveBlockExtraMetadata(int x, int y, int z, ushort metadataType)
    {
        var (owner, index) = Locate(x, y, z);
        if (!owner.RemoveExtraMetadata(index, metadataType)) return false;
        blockChanges_.Clear();
        ++BlockRevision;
        return true;
    }

    public byte[]? FindBlockExtraMetadata(int x, int y, int z, ushort metadataType)
    {
        var (owner, index) = Locate(x, y, z);
        var records = owner.ExtraMetadata;
        for (int i = 0; i < records.Count; ++i)
            if (records[i].LocalBlockIndex == index && records[i].MetadataType == metadataType)
                return records[i].Payload;
        return null;
    }

    public List<BlockExtraMetadataRecord> CollectExtraMetadata(ushort metadataType)
    {
        var found = new List<BlockExtraMetadataRecord>();
        const int s = VoxelConfig.ChunkSize;
        for (int cz = 0; cz < ChunksPerAxis; ++cz)
            for (int cy = 0; cy < ChunksPerAxis; ++cy)
                for (int cx = 0; cx < ChunksPerAxis; ++cx)
                    foreach (var record in chunks_[ChunkLinearIndex(cx, cy, cz)].ExtraMetadata)
                    {
                        if (record.MetadataType != metadataType) continue;
                        int local = (int)record.LocalBlockIndex;
                        found.Add(new BlockExtraMetadataRecord((ushort)(cx * s + local % s), (ushort)(cy * s + local / s % s),
                                                               (ushort)(cz * s + local / (s * s)), metadataType, record.Payload));
                    }
        return found;
    }

    /// <summary>Written beside the file and renamed over it only when complete.</summary>
    public void SaveToFile(string path)
    {
        string temporary = path + ".tmp";
        try
        {
            using (var file = File.Create(temporary))
                SaveToStream(file);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    public byte[] ToBytes()
    {
        using var memory = new MemoryStream();
        SaveToStream(memory);
        return memory.ToArray();
    }

    public void SaveToStream(Stream stream)
    {
        using var output = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        uint dataOffset = HeaderSize + (uint)chunks_.Length * ChunkTableEntrySize;
        output.Write("VWR1"u8);
        output.Write(VoxelConfig.FormatVersion);
        output.Write(VoxelConfig.ChunkSize);
        output.Write(ChunksPerAxis);
        output.Write(HasLegacySawFloors ? (byte)0 : FlagIndependentSawCells);
        output.Write((uint)chunks_.Length);
        output.Write(HeaderSize);
        output.Write(dataOffset);
        // The sky region (0-31) in the low byte, the music track (0-10) in the next one.
        output.Write((SkyRegion & 0xFFu) | ((musicTrack_ & 0xFFu) << 8));
        output.Write(MissionNumber);
        output.Write(HasSpawnPoint ? SpawnX + 1u : 0u);
        output.Write(HasSpawnPoint ? SpawnY + 1u : 0u);
        output.Write(HasSpawnPoint ? SpawnZ + 1u : 0u);

        using var data = new MemoryStream();
        using var chunkWriter = new BinaryWriter(data);
        for (int z = 0; z < ChunksPerAxis; ++z)
            for (int y = 0; y < ChunksPerAxis; ++y)
                for (int x = 0; x < ChunksPerAxis; ++x)
                {
                    var chunk = chunks_[ChunkLinearIndex(x, y, z)];
                    long start = data.Position;
                    if (!chunk.IsEmpty) chunk.Write(chunkWriter);
                    long size = data.Position - start;
                    output.Write(chunk.IsEmpty ? 0ul : (ulong)(dataOffset + start));
                    output.Write((uint)size);
                    output.Write((ushort)x);
                    output.Write((ushort)y);
                    output.Write((ushort)z);
                    output.Write(chunk.IsEmpty ? ChunkTableFlagEmpty : (ushort)0);
                }
        output.Write(data.GetBuffer(), 0, (int)data.Length);
    }

    public static World LoadFromFile(string path) => LoadFromBytes(File.ReadAllBytes(path));

    /// <summary>Every size the file states is checked against the bytes it really has.</summary>
    /// <exception cref="InvalidDataException">The bytes are no world this version reads.</exception>
    public static World LoadFromBytes(ReadOnlySpan<byte> bytes)
    {
        var reader = new ByteReader(bytes);
        Require(reader.Bytes(4).SequenceEqual("VWR1"u8), "Invalid world magic, expected VWR1");
        byte version = reader.U8();
        byte chunkSize = reader.U8();
        byte chunksPerAxis = reader.U8();
        byte flags = reader.U8();
        uint chunkCount = reader.U32();
        uint tableOffset = reader.U32();
        reader.U32(); // dataOffset, informational
        uint skyRegion = reader.U32();
        uint missionNumber = reader.U32();
        uint spawnX = reader.U32(), spawnY = reader.U32(), spawnZ = reader.U32();

        Require(version == VoxelConfig.FormatVersion, "Unsupported world format version");
        Require(chunkSize == VoxelConfig.ChunkSize, "Unsupported chunk size in world file");
        Require((flags & ~FlagIndependentSawCells) == 0, "Unsupported world flags");
        Require(chunksPerAxis is not 0 and <= VoxelConfig.MaxWorldChunksPerAxis,
                "World size outside 1..MaxWorldChunksPerAxis chunks per axis");
        Require(chunkCount == (uint)(chunksPerAxis * chunksPerAxis * chunksPerAxis),
                "World chunk count does not match chunksPerAxis^3");

        var world = new World(chunksPerAxis)
        {
            HasLegacySawFloors = (flags & FlagIndependentSawCells) == 0,
            SkyRegion = skyRegion & 0xFFu,
            MusicTrack = (skyRegion >> 8) & 0xFFu,
            MissionNumber = missionNumber,
        };
        bool noSpawn = spawnX == 0 && spawnY == 0 && spawnZ == 0;
        bool completeSpawn = spawnX > 0 && spawnY > 0 && spawnZ > 0;
        Require(noSpawn || completeSpawn, "World spawn point header is incomplete");
        if (completeSpawn)
        {
            uint axis = world.BlocksPerAxis;
            Require(spawnX <= axis && spawnY <= axis && spawnZ <= axis, "World spawn point is outside world bounds");
            world.SetSpawnPoint((int)spawnX - 1, (int)spawnY - 1, (int)spawnZ - 1);
        }

        Require(tableOffset >= HeaderSize && tableOffset <= bytes.Length
                && chunkCount <= (bytes.Length - tableOffset) / ChunkTableEntrySize,
                "Chunk table runs past the end of the world file");
        reader.Seek(tableOffset);
        var listed = new bool[chunkCount];
        for (uint i = 0; i < chunkCount; ++i)
        {
            ulong offset = reader.U64();
            uint size = reader.U32();
            ushort x = reader.U16(), y = reader.U16(), z = reader.U16();
            ushort entryFlags = reader.U16();
            Require(x < chunksPerAxis && y < chunksPerAxis && z < chunksPerAxis,
                    "Chunk table contains out-of-range chunk position");
            int index = world.ChunkLinearIndex(x, y, z);
            Require(!listed[index], "Chunk table lists the same chunk twice");
            listed[index] = true;
            if ((entryFlags & ChunkTableFlagEmpty) != 0) continue;
            Require(size != 0, "Non-empty chunk table entry has zero size");
            Require(offset <= (ulong)bytes.Length && size <= (ulong)bytes.Length - offset,
                    "Chunk data runs past the end of the world file");
            world.chunks_[index] = Worlds.Chunk.Read(bytes.Slice((int)offset, (int)size));
        }
        return world;
    }

    private (Chunk Owner, uint Index) Locate(int x, int y, int z)
    {
        ValidateBlockPosition(x, y, z);
        const int s = VoxelConfig.ChunkSize;
        return (chunks_[ChunkLinearIndex(x / s, y / s, z / s)], (uint)Worlds.Chunk.LinearIndex(x % s, y % s, z % s));
    }

    private int ChunkLinearIndex(int x, int y, int z) => x + y * ChunksPerAxis + z * ChunksPerAxis * ChunksPerAxis;

    private void ValidateBlockPosition(int x, int y, int z)
    {
        if ((uint)x >= BlocksPerAxis || (uint)y >= BlocksPerAxis || (uint)z >= BlocksPerAxis)
            throw new ArgumentOutOfRangeException(nameof(x), "World block position is outside of world bounds");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
