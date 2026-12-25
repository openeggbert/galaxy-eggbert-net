using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using static GalaxyEggbert.Game.TerrainChunkBuilder;
using static GalaxyEggbert.Game.TerrainShapes;

namespace GalaxyEggbert.Game;

/// <summary>The effects the levels above Off draw the terrain with; null is the plain one.</summary>
public sealed class TerrainShading
{
    public Effect? Occluded, Lit, Cutout, Lava, Water;
    public Action<Texture2D?, Vector3>? ReliefGi;
}

/// <summary>The world's cells on the graphics card: chunks that stay, sculpted faces near the camera, and what moves.</summary>
public sealed class TerrainRenderer : IDisposable
{
    public const float kReliefRelease = 4.0f;
    public const int kReliefBuildsInFlight = 2;
    private const int kWorldCenterX = WorldRuntime.kWorldCenterX;
    private const int kWorldCenterZ = WorldRuntime.kWorldCenterZ;

    private sealed class StaticChunk
    {
        public long Uploaded;
        public GpuMesh? Opaque, Transparent, Cutout, Grass;
        public int Blocks, Ragged;
        public double SumX, SumY, SumZ;

        public void Dispose()
        {
            Opaque?.Dispose();
            Transparent?.Dispose();
            Cutout?.Dispose();
            Grass?.Dispose();
        }
    }

    private sealed class ReliefMeshes
    {
        public GpuMesh? Lit, Cut;
        public int PrimitiveCount => (Lit?.PrimitiveCount ?? 0) + (Cut?.PrimitiveCount ?? 0);

        public void Dispose()
        {
            Lit?.Dispose();
            Cut?.Dispose();
        }
    }

    private sealed class ReliefChunk
    {
        public Vector3 BoxMin, BoxMax;
        public List<ReliefCell> Cells = [];
        public GpuMesh? Cubes, GrassTops, Cutouts;
        public Texture2D? Gi;
        public ReliefMeshes? Relief;
        public Task<(MeshData Lit, MeshData Cut)>? Pending;
        public ulong Signature;
        public bool Near;

        public void DropFar()
        {
            GpuMesh.Replace(ref Cubes, null);
            GpuMesh.Replace(ref GrassTops, null);
            GpuMesh.Replace(ref Cutouts, null);
            Gi?.Dispose();
            Gi = null;
        }

        public void DropRelief()
        {
            Relief?.Dispose();
            Relief = null;
        }
    }

    private StaticChunk[] m_staticChunks = [];
    private readonly int m_blocksPerAxis;
    private readonly int m_chunksPerAxis;
    private readonly Dictionary<uint, int> m_reliefChunkIndex = [];
    private readonly List<ReliefChunk> m_reliefChunks = [];
    private readonly bool m_drawSecret;
    private readonly TerrainGiSettings? m_giSettings;
    private readonly TerrainReliefTable? m_reliefs;
    private bool m_reliefOverhangs;
    private AlphaTestEffect? m_cutoutEffect;
    private GpuMesh? m_animRenderer, m_waterRenderer;
    private readonly List<AnimBlock> m_animBlocks = [], m_waterBlocks = [], m_lavaBlocks = [], m_blitzBlocks = [], m_windBlocks = [];
    private bool m_windChanged, m_waterChanged, m_lavaChanged, m_blitzChanged, m_animChanged;
    private readonly Dictionary<int, GpuMesh?> m_lavaFrames = [], m_blitzFrames = [];
    private readonly GpuMesh?[] m_windFrames = new GpuMesh?[4];
    private int m_lavaIcon = -1, m_blitzStrike = -1, m_windFrame = -1;
    private readonly HashSet<uint> m_rotatedPlatePositions;
    private readonly TileAtlas m_tileAtlas;
    private int m_lastAnimPhase = -1;
    private bool m_blupiFocused = true;
    private List<ushort> m_modelBases = [], m_sawModelBases = [];
    private readonly List<TerrainModelCell> m_staticModelCells = [];
    private readonly List<ushort> m_stillModelIcons;
    private double m_nonModelSumX, m_nonModelSumY, m_nonModelSumZ;

    public bool AmbientOcclusion { get; }
    public bool GlobalIllumination => m_giSettings != null;
    public int BlockCount { get; private set; }
    public int RaggedBrickCount { get; private set; }
    public float CentroidX { get; private set; }
    public float CentroidY { get; private set; }
    public float CentroidZ { get; private set; }
    public int AnimatedBlockCount => m_animBlocks.Count + m_lavaBlocks.Count + m_blitzBlocks.Count + m_windBlocks.Count;
    public int WaterBlockCount => m_waterBlocks.Count;
    public int ReliefChunkCount => m_reliefChunks.Count;
    public int ReliefChunksShown => m_reliefChunks.Count(c => c.Near && c.Relief != null);
    public int ReliefPrimitiveCount => m_reliefChunks.Sum(c => c.Near && c.Relief != null ? c.Relief.PrimitiveCount : 0);
    public int StaticChunkCount => m_staticChunks.Count(c => (c.Opaque ?? c.Transparent ?? c.Cutout ?? c.Grass) != null);
    public bool BlitzShown => m_blitzStrike >= 0 && m_blitzFrames.GetValueOrDefault(m_blitzStrike) != null;

    public TerrainRenderer(GraphicsDevice device, World world, TileAtlas tileAtlas, List<TileCoverage> tileCoverage, bool drawSecret,
        List<ushort> modelDrawnIcons, TerrainReliefTable? reliefs, bool ambientOcclusion = false, TerrainGiSettings? globalIllumination = null)
    {
        m_reliefs = reliefs is { Empty: false } ? reliefs : null;
        m_tileAtlas = tileAtlas;
        AmbientOcclusion = ambientOcclusion;
        m_giSettings = ambientOcclusion ? globalIllumination : null;
        m_drawSecret = drawSecret;
        m_stillModelIcons = [.. modelDrawnIcons];
        m_rotatedPlatePositions = RotatedPlates(world);
        m_blocksPerAxis = world.BlocksPerAxis;
        m_chunksPerAxis = (m_blocksPerAxis + kStaticChunkCells - 1) / kStaticChunkCells;
        m_staticChunks = new StaticChunk[m_chunksPerAxis * m_chunksPerAxis * m_chunksPerAxis];
        for (int i = 0; i < m_staticChunks.Length; ++i) m_staticChunks[i] = new StaticChunk();
        var inputs = Inputs(world, tileCoverage);
        for (int cy = 0; cy < m_chunksPerAxis; ++cy)
            for (int cz = 0; cz < m_chunksPerAxis; ++cz)
                for (int cx = 0; cx < m_chunksPerAxis; ++cx)
                    UploadChunk(device, world, tileCoverage, ChunkIndex(cx, cy, cz), BuildChunk(inputs, cx, cy, cz), false);
        FinishChunks(device);
        Update(device, 0);
    }

    private ChunkBuildInputs Inputs(World world, List<TileCoverage> coverage) =>
        new(world, m_tileAtlas, coverage, m_drawSecret, m_stillModelIcons, m_reliefs, m_rotatedPlatePositions);

    private int ChunkIndex(int cx, int cy, int cz) => (cy * m_chunksPerAxis + cz) * m_chunksPerAxis + cx;

    public void Dispose()
    {
        foreach (var chunk in m_staticChunks) chunk.Dispose();
        foreach (var chunk in m_reliefChunks)
        {
            chunk.DropFar();
            chunk.DropRelief();
        }
        m_animRenderer?.Dispose();
        m_waterRenderer?.Dispose();
        foreach (var mesh in m_lavaFrames.Values) mesh?.Dispose();
        foreach (var mesh in m_blitzFrames.Values) mesh?.Dispose();
        foreach (var mesh in m_windFrames) mesh?.Dispose();
        m_cutoutEffect?.Dispose();
    }

    public void SetReliefOverhangs(bool keep) => m_reliefOverhangs = keep;

    public void SetModelDrawnBases(List<ushort> bases)
    {
        m_modelBases = bases;
        m_lastAnimPhase = -1;
    }

    public void SetSawModelBases(List<ushort> bases)
    {
        m_sawModelBases = bases;
        m_lastAnimPhase = -1;
    }

    /// <summary>The cells drawn as models, the animated ones last.</summary>
    public List<TerrainModelCell> ModelCells()
    {
        var cells = new List<TerrainModelCell>(m_staticModelCells);
        foreach (var block in m_animBlocks)
            if (m_modelBases.Contains(block.Base) || m_sawModelBases.Contains(block.Base))
                cells.Add(new TerrainModelCell(block.X, block.Y, block.Z, block.Base, 0, (byte)(block.Rotated ? 0 : 2)));
        return cells;
    }

    public List<Vector3> LavaCells() => m_lavaBlocks.ConvertAll(b => new Vector3(b.X, b.Y, b.Z));
    public List<Vector3> BlitzCells() => m_blitzBlocks.ConvertAll(b => new Vector3(b.X, b.Y, b.Z));

    /// <summary>A change that only swaps models for air (or saws): no mesh is made again.</summary>
    public bool PatchModelCells(World world, BlockChanges changes, List<ushort> icons, bool drawSecret, List<TileCoverage> coverage)
    {
        var sawSwaps = new List<(int Index, ushort Base)>();
        if (!icons.SequenceEqual(m_stillModelIcons) || !FindSawAnimSwaps(changes, m_animBlocks, sawSwaps) ||
            !PatchTerrainModelCells(world, changes, icons, drawSecret, coverage, icon => m_reliefs?.Find(icon) != null, m_staticModelCells))
            return false;
        foreach (var (index, icon) in sawSwaps) m_animBlocks[index] = m_animBlocks[index] with { Base = icon };
        if (sawSwaps.Count != 0) m_lastAnimPhase = -1;
        foreach (var c in changes.Cells)
        {
            var chunk = m_staticChunks[ChunkIndex(c.X / kStaticChunkCells, c.Y / kStaticChunkCells, c.Z / kStaticChunkCells)];
            if (new Block(c.OldRaw).IsAir)
            {
                ++BlockCount;
                ++chunk.Blocks;
            }
            if (new Block(c.NewRaw).IsAir)
            {
                --BlockCount;
                --chunk.Blocks;
            }
        }
        SetCentroid();
        return true;
    }

    private void SetCentroid()
    {
        CentroidX = BlockCount > 0 ? (float)(m_nonModelSumX / BlockCount) : 0.0f;
        CentroidY = BlockCount > 0 ? (float)(m_nonModelSumY / BlockCount) : 0.0f;
        CentroidZ = BlockCount > 0 ? (float)(m_nonModelSumZ / BlockCount) : 0.0f;
    }

    /// <summary>Makes only the chunks again that the changes reach; false when the whole terrain has to be.</summary>
    public bool RebuildChangedChunks(GraphicsDevice device, World world, BlockChanges changes, List<ushort> icons, bool drawSecret,
        List<TileCoverage> coverage)
    {
        if (!changes.Known || drawSecret != m_drawSecret || !icons.SequenceEqual(m_stillModelIcons) || world.BlocksPerAxis != m_blocksPerAxis)
            return false;
        var inputs = Inputs(world, coverage);
        foreach (var (cx, cy, cz) in ChunksReachedBy(inputs, changes, GlobalIllumination))
            UploadChunk(device, world, coverage, ChunkIndex(cx, cy, cz), BuildChunk(inputs, cx, cy, cz), true);
        int shownPhase = m_lastAnimPhase;
        FinishChunks(device);
        if (shownPhase >= 0) Update(device, shownPhase, m_blupiFocused);
        return true;
    }

    private void UploadChunk(GraphicsDevice device, World world, List<TileCoverage> tileCoverage, int chunkIndex, ChunkBuild build, bool rebuilt)
    {
        void Bake(MeshData mesh)
        {
            if (m_giSettings != null) BakeGlobalIllumination(mesh, world, tileCoverage, kWorldCenterX, kWorldCenterZ, m_giSettings);
            else BakeAmbientOcclusion(mesh, world, tileCoverage, kWorldCenterX, kWorldCenterZ);
        }
        GpuMesh? Solid(MeshBuilder builder, out MeshData? baked)
        {
            baked = null;
            if (builder.Mesh.Empty) return null;
            if (!AmbientOcclusion) return UploadLitTexturedMesh(device, builder.Mesh);
            baked = builder.Take();
            Bake(baked);
            return UploadLitColoredTexturedMesh(device, baked);
        }
        GpuMesh? CutOut(MeshBuilder builder)
        {
            if (builder.Mesh.Empty) return null;
            var mesh = builder.Take();
            if (AmbientOcclusion) BakeAmbientOcclusion(mesh, world, tileCoverage, kWorldCenterX, kWorldCenterZ);
            return UploadBakedLitTexturedMesh(device, mesh);
        }
        GpuMesh? Plain(MeshBuilder builder) => builder.Mesh.Empty ? null : UploadLitTexturedMesh(device, builder.Mesh);

        m_staticChunks[chunkIndex].Dispose();
        m_staticChunks[chunkIndex] = new StaticChunk
        {
            Uploaded = Stopwatch.GetTimestamp(),
            Blocks = build.Blocks,
            Ragged = build.Ragged,
            SumX = build.SumX,
            SumY = build.SumY,
            SumZ = build.SumZ,
            Opaque = Solid(build.Opaque, out _),
            Cutout = CutOut(build.Cutout),
            Transparent = Plain(build.Transparent),
            Grass = Plain(build.Grass),
        };

        const int k = kStaticChunkCells;
        int cx = chunkIndex % m_chunksPerAxis;
        int cz = chunkIndex / m_chunksPerAxis % m_chunksPerAxis;
        int cy = chunkIndex / (m_chunksPerAxis * m_chunksPerAxis);
        // The relief chunks that were in this chunk: one that got no cells now is emptied.
        var before = new List<int>();
        if (rebuilt)
        {
            foreach (var (key, index) in m_reliefChunkIndex)
            {
                int rx = (int)(key >> 20) * kReliefChunkCells;
                int ry = (int)((key >> 10) & 0x3ff) * kReliefChunkCells;
                int rz = (int)(key & 0x3ff) * kReliefChunkCells;
                if (rx / k == cx && ry / k == cy && rz / k == cz) before.Add(index);
            }
        }
        var refilled = new HashSet<int>();
        foreach (var relief in build.Reliefs)
        {
            if (!m_reliefChunkIndex.TryGetValue(relief.Key, out int index))
            {
                index = m_reliefChunks.Count;
                m_reliefChunkIndex[relief.Key] = index;
                m_reliefChunks.Add(new ReliefChunk());
            }
            var target = m_reliefChunks[index];
            refilled.Add(index);
            ulong signature = ReliefSignature(relief.Cells);
            if (target.Signature != signature || !rebuilt)
            {
                target.DropRelief();
                target.Pending = null;
            }
            target.BoxMin = relief.BoxMin;
            target.BoxMax = relief.BoxMax;
            target.Cells = relief.Cells;
            target.Signature = signature;
            target.DropFar();
            target.Cubes = Solid(relief.Cubes, out var baked);
            if (baked != null && m_giSettings != null)
            {
                const int kr = kReliefChunkCells;
                target.Gi = new Texture2D(device, kr * kr, kr * kReliefGiFaces);
                target.Gi.SetData(ReliefChunkGi(baked, target.BoxMin, kr));
            }
            target.GrassTops = Plain(relief.Grass);
            target.Cutouts = CutOut(relief.Cutouts);
        }
        foreach (int index in before)
        {
            if (refilled.Contains(index)) continue;
            var emptied = m_reliefChunks[index];
            emptied.Cells = [];
            emptied.DropFar();
            emptied.DropRelief();
            emptied.Pending = null;
            emptied.Signature = ReliefSignature(emptied.Cells);
        }

        bool InChunk(float wx, float wy, float wz) =>
            (Std.Lround(wx) + kWorldCenterX) / k == cx && Std.Lround(wy) / k == cy && (Std.Lround(wz) + kWorldCenterZ) / k == cz;
        bool ReplaceBlocks(List<AnimBlock> list, List<AnimBlock> added)
        {
            int removed = rebuilt ? list.RemoveAll(b => InChunk(b.X, b.Y, b.Z)) : 0;
            list.AddRange(added);
            return removed != 0 || added.Count != 0;
        }
        m_windChanged |= ReplaceBlocks(m_windBlocks, build.Wind);
        m_waterChanged |= ReplaceBlocks(m_waterBlocks, build.Water);
        m_lavaChanged |= ReplaceBlocks(m_lavaBlocks, build.Lava);
        m_blitzChanged |= ReplaceBlocks(m_blitzBlocks, build.Blitz);
        m_animChanged |= ReplaceBlocks(m_animBlocks, build.Anim);
        if (rebuilt) m_staticModelCells.RemoveAll(c => InChunk(c.X, c.Y, c.Z));
        m_staticModelCells.AddRange(build.ModelCells);
    }

    private static void ClearFrames(Dictionary<int, GpuMesh?> frames)
    {
        foreach (var mesh in frames.Values) mesh?.Dispose();
        frames.Clear();
    }

    private void FinishChunks(GraphicsDevice device)
    {
        // No two blocks share a cell, so the order is whole.
        foreach (var list in (List<AnimBlock>[])[m_windBlocks, m_waterBlocks, m_lavaBlocks, m_blitzBlocks, m_animBlocks])
            list.Sort((a, b) => (a.Y, a.Z, a.X).CompareTo((b.Y, b.Z, b.X)));
        m_staticModelCells.Sort((a, b) => (a.Y, a.Z, a.X).CompareTo((b.Y, b.Z, b.X)));
        if (m_lavaChanged)
        {
            ClearFrames(m_lavaFrames);
            m_lavaIcon = -1;
        }
        if (m_blitzChanged)
        {
            ClearFrames(m_blitzFrames);
            m_blitzStrike = -1;
        }
        if (m_windChanged)
        {
            for (int i = 0; i < m_windFrames.Length; ++i) GpuMesh.Replace(ref m_windFrames[i], null);
            m_windFrame = -1;
        }
        if (m_animChanged && m_animBlocks.Count == 0) GpuMesh.Replace(ref m_animRenderer, null);
        if (m_waterChanged && m_waterBlocks.Count == 0) GpuMesh.Replace(ref m_waterRenderer, null);
        if (m_lavaChanged || m_blitzChanged || m_windChanged || m_animChanged || m_waterChanged) m_lastAnimPhase = -1;
        m_lavaChanged = m_blitzChanged = m_windChanged = m_animChanged = m_waterChanged = false;
        BlockCount = 0;
        RaggedBrickCount = 0;
        m_nonModelSumX = m_nonModelSumY = m_nonModelSumZ = 0.0;
        bool cutouts = false;
        foreach (var chunk in m_staticChunks)
        {
            BlockCount += chunk.Blocks;
            RaggedBrickCount += chunk.Ragged;
            m_nonModelSumX += chunk.SumX;
            m_nonModelSumY += chunk.SumY;
            m_nonModelSumZ += chunk.SumZ;
            cutouts |= chunk.Cutout != null;
        }
        SetCentroid();
        cutouts |= m_reliefChunks.Exists(c => c.Cutouts != null);
        if (cutouts && m_cutoutEffect == null)
            m_cutoutEffect = new AlphaTestEffect(device)
            {
                VertexColorEnabled = true,
                AlphaFunction = CompareFunction.GreaterEqual,
                ReferenceAlpha = kCutoutReferenceAlpha,
            };
    }

    private GpuMesh? RebuildAnimatedRenderer(GraphicsDevice device, List<AnimBlock> blocks, int animPhase)
    {
        var mesh = MakeLitTexturedMeshBuilder();
        var cubes = MakeLitTexturedMeshBuilder();
        var icon107Uv = m_tileAtlas.GetTileUv(107);
        foreach (var block in blocks)
        {
            if (m_modelBases.Contains(block.Base)) continue;
            var definition = GetBlockDefinition(block.Base);
            int icon = BlockDefinitionRegistry.Instance.ResolveAnimationIconAt(block.Base, animPhase, Std.Lround(block.X), Std.Lround(block.Y), Std.Lround(block.Z),
                m_blupiFocused);
            if (icon < 0) continue;
            Vector3 center = new(block.X, block.Y, block.Z);
            var tileUv = m_tileAtlas.GetTileUv(icon);
            int rawX = Std.Lround(block.X) + kWorldCenterX;
            int rawY = Std.Lround(block.Y);
            int rawZ = Std.Lround(block.Z) + kWorldCenterZ;
            bool plateRotated = m_rotatedPlatePositions.Contains(PackPlatePositionKey(rawX, rawY, rawZ));
            if (definition.RenderMode == BlockRenderMode.SawBlade)
            {
                if (m_sawModelBases.Contains(block.Base)) continue;
                var upperUv = tileUv with { V1 = (tileUv.V0 + tileUv.V1) * 0.5f };
                const float height = 0.466f;
                mesh.AddPlate(new Vector3(block.X, block.Y - 0.5f + height * 0.5f, block.Z), kInnerFlatPlateWidth, height,
                    plateRotated ? PlateAxis.X : PlateAxis.Z, upperUv);
                continue;
            }
            if (AppendSpecialGeometry(definition, tileUv, icon107Uv, center, plateRotated, mesh)) continue;
            if (block.Base == BlockTypes.Blitz)
            {
                AppendBoltCell(mesh, center, icon - BlockTypes.Blitz, tileUv, BoltCellYaw(rawX, rawY, rawZ));
                continue;
            }
            if (block.Base == BlockTypes.Lava)
            {
                int sides = block.LavaSides;
                AppendLavaCell(mesh, center, icon - BlockTypes.Lava, tileUv,
                    new LavaNeighbours((sides & 1) != 0, (sides & 2) != 0, (sides & 4) != 0, (sides & 8) != 0, (sides & 16) != 0));
                continue;
            }
            BoxFaces faces = default;
            for (int face = 0; face < 6; ++face)
                faces[face] = new BoxFaceStyle(!definition.Water || (block.WaterFaces & (1 << face)) != 0, tileUv);
            AddCenteredBox(cubes, center, UnitCube, faces);
        }
        if (cubes.Mesh.Empty && mesh.Mesh.Empty) return null;
        var combined = mesh.Take();
        combined.Append(cubes.Mesh);
        return UploadLitTexturedMesh(device, combined);
    }

    private GpuMesh? BuildWindFrame(GraphicsDevice device, int frame)
    {
        var mesh = MakeLitTexturedMeshBuilder();
        const float h = 0.5f;
        foreach (var block in m_windBlocks)
        {
            var uv = m_tileAtlas.GetTileUv(block.Base + frame);
            Vector3 c = new(block.X, block.Y, block.Z);
            bool side = block.Base is 110 or 114;
            if (side && !block.Rotated)
            {
                mesh.AddPlate(c, 1.0f, 1.0f, PlateAxis.Z, uv);
                mesh.AddPlate(c, 1.0f, 1.0f, PlateAxis.Y, uv);
            }
            else if (side)
            {
                mesh.AddPlate(c, 1.0f, 1.0f, PlateAxis.X, uv);
                mesh.AddDoubleSidedQuad([new(c.X - h, c.Y, c.Z - h), new(c.X - h, c.Y, c.Z + h), new(c.X + h, c.Y, c.Z + h), new(c.X + h, c.Y, c.Z - h)],
                    [new(uv.U0, uv.V1), new(uv.U1, uv.V1), new(uv.U1, uv.V0), new(uv.U0, uv.V0)]);
            }
            else
            {
                mesh.AddPlate(c, 1.0f, 1.0f, PlateAxis.Z, uv);
                mesh.AddPlate(c, 1.0f, 1.0f, PlateAxis.X, uv);
            }
        }
        return mesh.Mesh.Empty ? null : UploadLitTexturedMesh(device, mesh.Mesh);
    }

    /// <summary>Brings what moves to a 20 Hz tick.</summary>
    public void Update(GraphicsDevice device, int animPhase, bool blupiFocused = true)
    {
        if (blupiFocused != m_blupiFocused)
        {
            m_blupiFocused = blupiFocused;
            m_lastAnimPhase = -1;
        }
        bool same = animPhase == m_lastAnimPhase;
        m_lastAnimPhase = animPhase;
        if (same) return;
        int tick = Std.Max(0, animPhase);
        if (m_animBlocks.Count != 0 || m_animRenderer != null)
            GpuMesh.Replace(ref m_animRenderer, RebuildAnimatedRenderer(device, m_animBlocks, animPhase));
        if (m_waterBlocks.Count != 0 || m_waterRenderer != null)
            GpuMesh.Replace(ref m_waterRenderer, RebuildAnimatedRenderer(device, m_waterBlocks, animPhase));
        if (m_lavaBlocks.Count != 0)
        {
            var animation = GetBlockDefinition(BlockTypes.Lava).Animation;
            m_lavaIcon = tick / Std.Max(1, animation.Divisor) % Std.Max(1, animation.Frames.Length);
            if (!m_lavaFrames.ContainsKey(m_lavaIcon)) m_lavaFrames[m_lavaIcon] = RebuildAnimatedRenderer(device, m_lavaBlocks, animPhase);
        }
        if (m_blitzBlocks.Count != 0)
        {
            var animation = GetBlockDefinition(BlockTypes.Blitz).Animation;
            m_blitzStrike = BlockDefinitionRegistry.Instance.ResolveAnimationIcon(BlockTypes.Blitz, animPhase) < 0 ? -1 : tick % animation.Frames.Length / 2;
            if (m_blitzStrike >= 0 && !m_blitzFrames.ContainsKey(m_blitzStrike))
                m_blitzFrames[m_blitzStrike] = RebuildAnimatedRenderer(device, m_blitzBlocks, animPhase);
        }
        if (m_windBlocks.Count != 0)
        {
            m_windFrame = tick % 4;
            m_windFrames[m_windFrame] ??= BuildWindFrame(device, m_windFrame);
        }
    }

    /// <summary>Takes over the sculpted faces of the terrain before, where its cells are the same.</summary>
    public void AdoptReliefs(TerrainRenderer previous)
    {
        if (m_reliefs == null || previous.m_reliefs != m_reliefs || previous.m_reliefOverhangs != m_reliefOverhangs) return;
        foreach (var chunk in m_reliefChunks)
        {
            var old = previous.m_reliefChunks.Find(c => c.BoxMin == chunk.BoxMin);
            if (old == null || old.Signature != chunk.Signature) continue;
            (chunk.Relief, old.Relief) = (old.Relief, null);
            (chunk.Pending, old.Pending) = (old.Pending, null);
        }
    }

    private static ReliefMeshes UploadRelief(GraphicsDevice device, (MeshData Lit, MeshData Cut) data) => new()
    {
        Lit = data.Lit.Empty ? null : UploadLitTexturedMesh(device, data.Lit),
        Cut = data.Cut.Empty ? null : UploadBakedLitTexturedMesh(device, data.Cut),
    };

    /// <summary>Makes the sculpted faces round a point: all at once for a budget below 0, else a few at a time beside the
    /// game.</summary>
    public void UpdateRelief(GraphicsDevice device, Vector3 focus, float radius, int maxBuilds = 2)
    {
        if (m_reliefs == null) return;
        var reliefs = m_reliefs;
        var atlas = m_tileAtlas;
        bool overhangs = m_reliefOverhangs;
        var wanted = new List<(float Distance, int Index)>();
        int inFlight = 0;
        for (int i = 0; i < m_reliefChunks.Count; ++i)
        {
            var chunk = m_reliefChunks[i];
            float dx = Std.Max(Std.Max(chunk.BoxMin.X - focus.X, 0.0f), focus.X - chunk.BoxMax.X);
            float dy = Std.Max(Std.Max(chunk.BoxMin.Y - focus.Y, 0.0f), focus.Y - chunk.BoxMax.Y);
            float dz = Std.Max(Std.Max(chunk.BoxMin.Z - focus.Z, 0.0f), focus.Z - chunk.BoxMax.Z);
            float distance = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            chunk.Near = distance <= radius;
            if (chunk.Pending != null)
            {
                if (!chunk.Pending.IsCompleted)
                {
                    ++inFlight;
                    continue;
                }
                var data = chunk.Pending.GetAwaiter().GetResult();
                chunk.Pending = null;
                if (distance <= radius + kReliefRelease)
                {
                    chunk.DropRelief();
                    chunk.Relief = UploadRelief(device, data);
                }
            }
            if (chunk.Near && chunk.Relief == null && chunk.Cells.Count != 0) wanted.Add((distance, i));
            else if (!chunk.Near && distance > radius + kReliefRelease) chunk.DropRelief();
        }
        wanted.Sort();
        if (maxBuilds < 0)
        {
            const int kLoadThreads = 4;
            foreach (var batch in wanted.Chunk(kLoadThreads))
            {
                var built = new (MeshData Lit, MeshData Cut)[batch.Length];
                Parallel.For(0, batch.Length, i => built[i] = BuildReliefMesh(reliefs, atlas, overhangs, m_reliefChunks[batch[i].Index].Cells));
                for (int i = 0; i < batch.Length; ++i) m_reliefChunks[batch[i].Index].Relief = UploadRelief(device, built[i]);
            }
            return;
        }
        foreach (var (_, index) in wanted)
        {
            if (inFlight >= kReliefBuildsInFlight) break;
            var chunk = m_reliefChunks[index];
            var cells = chunk.Cells; // never changed once a chunk has it
            chunk.Pending = Task.Run(() => BuildReliefMesh(reliefs, atlas, overhangs, cells));
            ++inFlight;
        }
    }

    private void DrawChunks(GraphicsDevice device, Func<StaticChunk, GpuMesh?> part, Effect effect)
    {
        foreach (var chunk in m_staticChunks) part(chunk)?.Draw(device, effect);
    }

    public void DrawOpaque(GraphicsDevice device, BasicEffect effect, TerrainShading? shading = null)
    {
        var cubesEffect = AmbientOcclusion && shading?.Occluded != null ? shading.Occluded : effect;
        var reliefEffect = shading?.Lit ?? effect;
        m_lavaFrames.GetValueOrDefault(m_lavaIcon)?.Draw(device, shading?.Lava ?? effect);
        DrawChunks(device, c => c.Opaque, cubesEffect);
        foreach (var chunk in m_reliefChunks)
        {
            if (chunk is { Near: true, Relief: not null })
            {
                if (chunk.Relief.Lit == null) continue;
                shading?.ReliefGi?.Invoke(chunk.Gi, chunk.BoxMin);
                chunk.Relief.Lit.Draw(device, reliefEffect);
            }
            else chunk.Cubes?.Draw(device, cubesEffect);
        }
        shading?.ReliefGi?.Invoke(null, Vector3.Zero);
        if (m_cutoutEffect == null) return;
        var cutout = shading?.Cutout;
        if (cutout == null)
        {
            m_cutoutEffect.World = effect.World;
            m_cutoutEffect.View = effect.View;
            m_cutoutEffect.Projection = effect.Projection;
            m_cutoutEffect.Texture = effect.Texture;
            m_cutoutEffect.FogEnabled = effect.FogEnabled;
            if (effect.FogEnabled)
            {
                m_cutoutEffect.FogColor = effect.FogColor;
                m_cutoutEffect.FogStart = effect.FogStart;
                m_cutoutEffect.FogEnd = effect.FogEnd;
            }
            cutout = m_cutoutEffect;
        }
        DrawChunks(device, c => c.Cutout, cutout);
        foreach (var chunk in m_reliefChunks)
            (chunk is { Near: true, Relief: not null } ? chunk.Relief.Cut : chunk.Cutouts)?.Draw(device, cutout);
    }

    public void DrawTransparent(GraphicsDevice device, BasicEffect effect, TerrainShading? shading = null)
    {
        var blitz = m_blitzFrames.GetValueOrDefault(m_blitzStrike);
        var wind = m_windFrame >= 0 ? m_windFrames[m_windFrame] : null;
        if ((m_animRenderer ?? m_waterRenderer ?? blitz ?? wind) == null && !Array.Exists(m_staticChunks, c => c.Transparent != null)) return;
        device.BlendState = BlendState.NonPremultiplied;
        device.DepthStencilState = DepthStencilState.DepthRead;
        DrawChunks(device, c => c.Transparent, effect);
        m_animRenderer?.Draw(device, effect);
        blitz?.Draw(device, effect);
        wind?.Draw(device, effect);
        m_waterRenderer?.Draw(device, shading?.Water ?? effect);
        device.DepthStencilState = DepthStencilState.Default;
        device.BlendState = BlendState.Opaque;
    }

    /// <summary>The solid terrain with other effects: the shadow maps and the geometry pass.</summary>
    public void DrawGeometryPass(GraphicsDevice device, Effect colored, Effect plain, Effect cutout)
    {
        var baked = AmbientOcclusion ? colored : plain;
        m_lavaFrames.GetValueOrDefault(m_lavaIcon)?.Draw(device, plain);
        DrawChunks(device, c => c.Opaque, baked);
        foreach (var chunk in m_reliefChunks)
        {
            if (chunk is { Near: true, Relief: not null })
            {
                chunk.Relief.Lit?.Draw(device, plain);
                chunk.Relief.Cut?.Draw(device, cutout);
            }
            else
            {
                chunk.Cubes?.Draw(device, baked);
                chunk.Cutouts?.Draw(device, cutout);
            }
        }
        DrawChunks(device, c => c.Cutout, cutout);
    }

    public void DrawShadowCasters(GraphicsDevice device, Effect solid, Effect cutout) => DrawGeometryPass(device, solid, solid, cutout);

    public void DrawWater(GraphicsDevice device, Effect effect) => m_waterRenderer?.Draw(device, effect);

    public void DrawGrass(GraphicsDevice device, Effect grassEffect)
    {
        DrawChunks(device, c => c.Grass, grassEffect);
        foreach (var chunk in m_reliefChunks)
            if (!(chunk.Near && chunk.Relief != null)) chunk.GrassTops?.Draw(device, grassEffect);
    }

    /// <summary>The chunks' boxes for the display aids, the ones made within a second in another colour.</summary>
    public List<SceneAidBox> DiagnosticChunks()
    {
        var boxes = new List<SceneAidBox>();
        for (int cy = 0; cy < m_chunksPerAxis; ++cy)
            for (int cz = 0; cz < m_chunksPerAxis; ++cz)
                for (int cx = 0; cx < m_chunksPerAxis; ++cx)
                {
                    const int k = kStaticChunkCells;
                    Vector3 low = new((float)(cx * k) - kWorldCenterX - 0.5f, cy * k - 0.5f, (float)(cz * k) - kWorldCenterZ - 0.5f);
                    Vector3 size = new(Std.Min(k, m_blocksPerAxis - cx * k), Std.Min(k, m_blocksPerAxis - cy * k), Std.Min(k, m_blocksPerAxis - cz * k));
                    bool fresh = Stopwatch.GetElapsedTime(m_staticChunks[ChunkIndex(cx, cy, cz)].Uploaded) < TimeSpan.FromSeconds(1);
                    boxes.Add(new SceneAidBox(low + size * 0.5f, size, fresh ? new Color(255, 180, 40) : new Color(80, 180, 255, 120)));
                }
        return boxes;
    }
}
