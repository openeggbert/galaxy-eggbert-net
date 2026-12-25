namespace GalaxyEggbert.Worlds;

/// <summary>Compile-time limits and default dimensions of the voxel world format (World Format.md in
/// the original): 10 x 10 x 10 blocks a chunk, 10 chunks an axis.</summary>
public static class VoxelConfig
{
    /// <summary>The `.vwr` header's version; v1 files are refused.</summary>
    public const byte FormatVersion = 2;
    public const byte ChunkSize = 10;
    public const int ChunkVolume = ChunkSize * ChunkSize * ChunkSize;
    public const byte WorldChunksPerAxis = 10;
    /// <summary>A file that claims more is refused before anything is allocated.</summary>
    public const byte MaxWorldChunksPerAxis = WorldChunksPerAxis;
    public const ushort WorldBlocksPerAxis = ChunkSize * WorldChunksPerAxis;
    public const ushort MaxBlockType = 4095; // 12 bits
    public const byte MaxBlockMetadata = 15; // 4 bits
    public const ushort MaxPaletteEntries = 256; // indices are stored in up to 8 bits
}
