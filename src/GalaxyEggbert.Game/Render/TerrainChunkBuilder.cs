using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;
using static GalaxyEggbert.Game.TerrainShapes;

namespace GalaxyEggbert.Game;

/// <summary>What a chunk of terrain is made from.</summary>
public sealed record ChunkBuildInputs(World World, TileAtlas TileAtlas, List<TileCoverage> TileCoverage, bool DrawSecret,
    List<ushort> ModelDrawnIcons, TerrainReliefTable? Reliefs, HashSet<uint> RotatedPlates);

/// <summary>A cell drawn with sculpted faces near the camera and as a plain cube further away.</summary>
public struct ReliefCell
{
    [InlineArray(6)]
    public struct FaceBytes
    {
        private byte _first;
    }

    [InlineArray(6)]
    public struct FaceUvs
    {
        private UvRect _first;
    }

    public Vector3 Center;
    public ushort Icon;
    public byte Faces;
    public FaceBytes Air;
    public bool Grass;
    public bool Plate;
    public bool Cutout;
    public byte FlatFaces;
    public FaceUvs FlatUv;
}

/// <summary>The meshes and lists of one chunk of 32 x 32 x 32 cells, made without the graphics device.</summary>
public sealed class ChunkBuild
{
    public sealed class Relief
    {
        public uint Key;
        public Vector3 BoxMin;
        public Vector3 BoxMax;
        public readonly List<ReliefCell> Cells = [];
        public readonly MeshBuilder Cubes = MakeLitTexturedMeshBuilder();
        public readonly MeshBuilder Grass = MakeLitTexturedMeshBuilder();
        public readonly MeshBuilder Cutouts = MakeLitTexturedMeshBuilder();
    }

    public readonly MeshBuilder Opaque = MakeLitTexturedMeshBuilder();
    public readonly MeshBuilder Transparent = MakeLitTexturedMeshBuilder();
    public readonly MeshBuilder Cutout = MakeLitTexturedMeshBuilder();
    public readonly MeshBuilder Grass = MakeLitTexturedMeshBuilder();
    public readonly List<Relief> Reliefs = [];
    public readonly List<AnimBlock> Wind = [], Water = [], Lava = [], Blitz = [], Anim = [];
    public readonly List<TerrainModelCell> ModelCells = [];
    public int Blocks;
    public int Ragged;
    public double SumX, SumY, SumZ;
}

public static class TerrainChunkBuilder
{
    public const int kStaticChunkCells = 32;
    public const int kReliefChunkCells = 8;
    private const int kWorldCenterX = WorldRuntime.kWorldCenterX;
    private const int kWorldCenterZ = WorldRuntime.kWorldCenterZ;

    public static uint PackPlatePositionKey(int x, int y, int z) => (uint)x << 20 | (uint)y << 10 | (uint)z;

    private static uint ReliefChunkKey(int x, int y, int z) =>
        (uint)(x / kReliefChunkCells << 20 | y / kReliefChunkCells << 10 | z / kReliefChunkCells);

    public static HashSet<uint> RotatedPlates(World world)
    {
        var plates = new HashSet<uint>();
        foreach (var (x, y, z) in CollectRotatedPlatePositions(world)) plates.Add(PackPlatePositionKey(x, y, z));
        return plates;
    }

    public static ChunkBuild BuildChunk(ChunkBuildInputs inputs, int chunkX, int chunkY, int chunkZ)
    {
        var (world, tileAtlas, tileCoverage, drawSecret, modelDrawnIcons, reliefs, rotatedPlates) = inputs;
        int blocksPerAxis = world.BlocksPerAxis;
        var build = new ChunkBuild();
        var icon107Uv = tileAtlas.GetTileUv(107);
        var modelIcons = new HashSet<ushort>(modelDrawnIcons);

        var reliefChunkOf = new Dictionary<uint, ChunkBuild.Relief>();
        ChunkBuild.Relief ReliefChunkFor(int x, int y, int z)
        {
            const int k = kReliefChunkCells;
            uint key = ReliefChunkKey(x, y, z);
            if (reliefChunkOf.TryGetValue(key, out var chunk)) return chunk;
            Vector3 low = new(x / k * k - kWorldCenterX - 0.5f, y / k * k - 0.5f, z / k * k - kWorldCenterZ - 0.5f);
            chunk = new ChunkBuild.Relief { Key = key, BoxMin = low, BoxMax = low + new Vector3(k) };
            build.Reliefs.Add(chunk);
            return reliefChunkOf[key] = chunk;
        }

        bool Inside(int x, int y, int z) => x >= 0 && y >= 0 && z >= 0 && x < blocksPerAxis && y < blocksPerAxis && z < blocksPerAxis;

        bool ReliefSolid(int cx, int cy, int cz) =>
            IsOccluderBlock(world, blocksPerAxis, cx, cy, cz, tileCoverage) && !modelIcons.Contains(world.GetBlock(cx, cy, cz).Type);

        byte AirSides(int face, int x, int y, int z) => ReliefAirSides(face, (dx, dy, dz) => ReliefSolid(x + dx, y + dy, z + dz));

        // The faces beside a relief: its lumps leave gaps a hidden face would show through.
        int ReliefNeighbourFaces(int cx, int cy, int cz)
        {
            if (reliefs == null) return 0;
            int mask = 0;
            for (int face = 0; face < 6; ++face)
            {
                var (dx, dy, dz) = kFaceOffsets[face];
                if (!Inside(cx + dx, cy + dy, cz + dz)) continue;
                var other = world.GetBlock(cx + dx, cy + dy, cz + dz);
                if (!other.IsAir && reliefs.Find(other.Type) != null) mask |= 1 << face;
            }
            return mask;
        }

        BrickEdges.Shape BrickShapeAt(int cx, int cy, int cz)
        {
            if (!Inside(cx, cy, cz)) return default;
            int icon = world.GetBlock(cx, cy, cz).Type;
            if (!BrickEdges.IsBrickEdgeIcon(icon)) return default;
            return BrickEdges.ShapeFor(icon, s =>
            {
                int nx = cx + BrickEdges.kSideDx[s], nz = cz + BrickEdges.kSideDz[s];
                if (nx < 0 || nz < 0 || nx >= blocksPerAxis || nz >= blocksPerAxis) return BrickEdges.Neighbour.Outside;
                return world.GetBlock(nx, cy, nz).IsAir ? BrickEdges.Neighbour.Air : BrickEdges.Neighbour.Solid;
            });
        }

        int x0 = chunkX * kStaticChunkCells, x1 = Std.Min(blocksPerAxis, x0 + kStaticChunkCells);
        int y0 = chunkY * kStaticChunkCells, y1 = Std.Min(blocksPerAxis, y0 + kStaticChunkCells);
        int z0 = chunkZ * kStaticChunkCells, z1 = Std.Min(blocksPerAxis, z0 + kStaticChunkCells);
        Span<int> room = stackalloc int[4];
        for (int y = y0; y < y1; ++y)
        {
            for (int z = z0; z < z1; ++z)
            {
                for (int x = x0; x < x1; ++x)
                {
                    var block = world.GetBlock(x, y, z);
                    if (block.IsAir) continue;
                    if (!drawSecret && block.Type == BlockTypes.FlightBarrier) continue;
                    float worldX = x - kWorldCenterX;
                    float worldY = y;
                    float worldZ = z - kWorldCenterZ;
                    ++build.Blocks;
                    if (modelIcons.Contains(block.Type))
                    {
                        build.ModelCells.Add(ComputeTerrainModelCell(world, x, y, z, modelDrawnIcons, drawSecret)!.Value);
                        continue;
                    }
                    build.SumX += worldX;
                    build.SumY += worldY;
                    build.SumZ += worldZ;
                    var definition = GetBlockDefinition(block.Type);
                    ushort animBase = definition.Animation.BaseIcon;
                    bool plateRotated = rotatedPlates.Contains(PackPlatePositionKey(x, y, z));
                    if (BlockTypes.IsWind(block.Type))
                    {
                        build.Wind.Add(new AnimBlock(worldX, worldY, worldZ, (ushort)(110 + (block.Type - 110) / 4 * 4), Rotated: plateRotated));
                        continue;
                    }
                    var animDefinition = GetBlockDefinition(animBase);
                    if (animDefinition.Water)
                    {
                        build.Water.Add(new AnimBlock(worldX, worldY, worldZ, animBase, WaterFaces: WaterSurfaceFaces(world, x, y, z)));
                        continue;
                    }
                    if (animDefinition.Animation.IsAnimated)
                    {
                        int lavaSides = 0;
                        if (animBase == BlockTypes.Lava)
                        {
                            bool SideIs(int dx, int dy, int dz, bool lavaOnly)
                            {
                                if (!Inside(x + dx, y + dy, z + dz)) return false;
                                var other = world.GetBlock(x + dx, y + dy, z + dz);
                                return !other.IsAir && (!lavaOnly || GetBlockDefinition(other.Type).Animation.BaseIcon == BlockTypes.Lava);
                            }
                            lavaSides = (SideIs(1, 0, 0, true) ? 1 : 0) | (SideIs(-1, 0, 0, true) ? 2 : 0) | (SideIs(0, 0, 1, true) ? 4 : 0) |
                                        (SideIs(0, 0, -1, true) ? 8 : 0) | (SideIs(0, -1, 0, false) ? 16 : 0);
                        }
                        var animBlock = new AnimBlock(worldX, worldY, worldZ, animBase, (byte)lavaSides, plateRotated);
                        (animBase == BlockTypes.Lava ? build.Lava : animBase == BlockTypes.Blitz ? build.Blitz : build.Anim).Add(animBlock);
                        continue;
                    }
                    Vector3 center = new(worldX, worldY, worldZ);
                    int icon = block.Type;
                    var tileUv = tileAtlas.GetTileUv(icon);
                    if (definition.AlphaBlend)
                    {
                        AppendSpecialGeometry(definition, tileUv, icon107Uv, center, plateRotated, build.Transparent);
                        continue;
                    }
                    bool hasRelief = reliefs != null && reliefs.Find(block.Type) != null;
                    var coverage = CoverageOf(tileCoverage, icon);
                    if (definition.GrassTop && hasRelief && coverage == TileCoverage.Opaque)
                    {
                        var chunk = ReliefChunkFor(x, y, z);
                        AddGrass(chunk.Grass, worldX, worldY, worldZ);
                        int hidden = HiddenFaceMask(world, blocksPerAxis, x, y, z, tileCoverage);
                        AppendSpecialGeometry(definition, tileUv, icon107Uv, center, plateRotated, chunk.Cubes, hidden);
                        var cell = new ReliefCell { Center = center, Icon = block.Type, Grass = true };
                        bool topOpen = (hidden & (1 << 4)) == 0;
                        for (int face = 0; face < 6; ++face)
                        {
                            bool open = (hidden & (1 << face)) == 0;
                            bool strip = face <= 1 && topOpen;
                            if (face == 4 || !(open || strip)) continue;
                            cell.Faces |= (byte)(1 << face);
                            cell.Air[face] = (byte)(AirSides(face, x, y, z) & kGrassAirMask);
                        }
                        if (cell.Faces != 0) chunk.Cells.Add(cell);
                        continue;
                    }
                    if (definition.GrassTop) AddGrass(build.Grass, worldX, worldY, worldZ);
                    var mesh = coverage switch
                    {
                        TileCoverage.Cutout => build.Cutout,
                        TileCoverage.Translucent => build.Transparent,
                        _ => build.Opaque,
                    };
                    if (definition.DoubleSidedCutout) mesh = build.Cutout;
                    bool cutout = mesh == build.Cutout;
                    bool directional = definition.RenderMode == BlockRenderMode.DirectionalCube;
                    int occludedFaces = directional ? HiddenFaceMask(world, blocksPerAxis, x, y, z, tileCoverage) : 0;
                    int hiddenFaces = occludedFaces & ~ReliefNeighbourFaces(x, y, z);
                    int texturedSide = -1;
                    if (directional)
                    {
                        // The one side with the picture is the one with the most room before it.
                        const int kRoomRun = 8;
                        room.Clear();
                        if (SingleTexturedSide(icon, 0, room) >= 0)
                        {
                            for (int side = 0; side < 4; ++side)
                            {
                                while (room[side] < kRoomRun && !IsOccluderBlock(world, blocksPerAxis, x + BrickEdges.kSideDx[side] * (room[side] + 1),
                                           y, z + BrickEdges.kSideDz[side] * (room[side] + 1), tileCoverage)) ++room[side];
                            }
                            texturedSide = SingleTexturedSide(icon, (byte)occludedFaces, room);
                            texturedSide = TurnTexturedSide(texturedSide, ObjectQuarterTurns(world, x, y, z));
                        }
                    }
                    bool solidMesh = mesh != build.Transparent;
                    if (hasRelief && solidMesh && directional && !IsTeleporterTipIcon(icon))
                    {
                        BoxFaces cubeFaces = new();
                        ConfigureDirectionalCubeFaces(icon, tileUv, icon107Uv, ref cubeFaces, texturedSide);
                        var chunk = ReliefChunkFor(x, y, z);
                        var cell = new ReliefCell { Center = center, Icon = block.Type, Cutout = cutout };
                        for (int face = 0; face < 6; ++face)
                        {
                            ref var style = ref cubeFaces[face];
                            if ((occludedFaces & (1 << face)) != 0) style.Visible = false;
                            if (!style.Visible) continue;
                            if (style.Uv == tileUv)
                            {
                                cell.Faces |= (byte)(1 << face);
                                cell.Air[face] = AirSides(face, x, y, z);
                            }
                            else
                            {
                                cell.FlatFaces |= (byte)(1 << face);
                                cell.FlatUv[face] = style.Uv;
                            }
                        }
                        AddCenteredBox(cutout ? chunk.Cutouts : chunk.Cubes, center, UnitCube, cubeFaces);
                        if ((cell.Faces | cell.FlatFaces) != 0) chunk.Cells.Add(cell);
                        continue;
                    }
                    if (hasRelief && solidMesh && definition.RenderMode == BlockRenderMode.InnerFlatPlate)
                    {
                        var chunk = ReliefChunkFor(x, y, z);
                        AppendSpecialGeometry(definition, tileUv, icon107Uv, center, plateRotated, cutout ? chunk.Cutouts : chunk.Cubes, hiddenFaces,
                            texturedSide);
                        var axis = GetInnerFlatPlateAxis(icon, plateRotated);
                        chunk.Cells.Add(new ReliefCell
                        {
                            Center = center,
                            Icon = block.Type,
                            Plate = true,
                            Cutout = cutout,
                            Faces = (byte)(axis == PlateAxis.X ? 4 | 8 : axis == PlateAxis.Y ? 16 | 32 : 1 | 2),
                        });
                        continue;
                    }
                    if (mesh == build.Opaque && BrickEdges.IsBrickEdgeIcon(icon))
                    {
                        var shape = BrickShapeAt(x, y, z);
                        if (shape.Ragged)
                        {
                            int beside = ReliefNeighbourFaces(x, y, z);
                            var across = new BrickNeighbour[6];
                            for (int f = 0; f < 6; ++f)
                            {
                                var (dx, dy, dz) = kFaceOffsets[f];
                                int nx = x + dx, ny = y + dy, nz = z + dz;
                                if ((beside & (1 << f)) != 0 || !IsOccluderBlock(world, blocksPerAxis, nx, ny, nz, tileCoverage))
                                    across[f] = BrickNeighbour.Open;
                                else
                                    across[f] = BrickShapeAt(nx, ny, nz).Ragged ? BrickNeighbour.Ragged : BrickNeighbour.Whole;
                            }
                            var wholeUv = tileAtlas.GetTileUv(BlockTypes.BrickWall);
                            var cubeFaces = BoxFaces.All(wholeUv);
                            if (directional) ConfigureDirectionalCubeFaces(icon, tileUv, icon107Uv, ref cubeFaces);
                            AppendRaggedBrick(build.Opaque, center, shape, tileUv, wholeUv, cubeFaces[(int)BoxFace.PositiveY].Uv,
                                cubeFaces[(int)BoxFace.NegativeY].Uv, across, BrickShapeAt(x, y + 1, z), BrickShapeAt(x, y - 1, z));
                            ++build.Ragged;
                            continue;
                        }
                    }
                    if (AppendSpecialGeometry(definition, tileUv, icon107Uv, center, plateRotated, mesh, hiddenFaces, texturedSide)) continue;

                    bool reliefTile = hasRelief && solidMesh;
                    int besideRelief = reliefTile ? 0 : ReliefNeighbourFaces(x, y, z);
                    BoxFaces faces = default;
                    for (int face = 0; face < 6; ++face)
                    {
                        var (dx, dy, dz) = kFaceOffsets[face];
                        bool visible = !IsOccluderBlock(world, blocksPerAxis, x + dx, y + dy, z + dz, tileCoverage, face ^ 1) ||
                                       (besideRelief & (1 << face)) != 0;
                        faces[face] = new BoxFaceStyle(visible, tileUv);
                    }
                    if (!reliefTile)
                    {
                        AddCenteredBox(mesh, center, UnitCube, faces);
                        continue;
                    }
                    {
                        bool ballCube = IsBallCubeIcon((ushort)icon);
                        var chunk = ReliefChunkFor(x, y, z);
                        AddCenteredBox(cutout ? chunk.Cutouts : chunk.Cubes, center, UnitCube, faces);
                        var cell = new ReliefCell { Center = center, Icon = block.Type, Cutout = cutout };
                        for (int face = 0; face < 6; ++face)
                        {
                            if (!faces[face].Visible) continue;
                            if (ballCube && face >= (int)BoxFace.PositiveY)
                            {
                                cell.FlatFaces |= (byte)(1 << face);
                                cell.FlatUv[face] = faces[face].Uv;
                                continue;
                            }
                            cell.Faces |= (byte)(1 << face);
                            cell.Air[face] = AirSides(face, x, y, z);
                        }
                        if ((cell.Faces | cell.FlatFaces) != 0) chunk.Cells.Add(cell);
                    }
                }
            }
        }
        return build;
    }

    private static void AddGrass(MeshBuilder mesh, float worldX, float worldY, float worldZ) =>
        mesh.AddPlate(new Vector3(worldX, worldY + 0.5f, worldZ), 1.0f, 1.0f, PlateAxis.Y, UvRect.Full);

    /// <summary>The chunks a set of changed cells reaches: their neighbours, the sides that look for room and the models that look
    /// for the open.</summary>
    public static SortedSet<(int X, int Y, int Z)> ChunksReachedBy(ChunkBuildInputs inputs, BlockChanges changes, bool globalIllumination)
    {
        var world = inputs.World;
        int n = world.BlocksPerAxis;
        const int k = kStaticChunkCells;
        var reached = new SortedSet<(int, int, int)>();
        int ChunkOf(int cell) => Std.Clamp(cell, 0, n - 1) / k;
        void Box(int x, int y, int z, int r)
        {
            for (int cy = ChunkOf(y - r); cy <= ChunkOf(y + r); ++cy)
                for (int cz = ChunkOf(z - r); cz <= ChunkOf(z + r); ++cz)
                    for (int cx = ChunkOf(x - r); cx <= ChunkOf(x + r); ++cx)
                        reached.Add((cx, cy, cz));
        }
        bool IsModel(ushort type) => inputs.ModelDrawnIcons.Contains(type);
        bool OneSided(ushort type) =>
            GetBlockDefinition(type).RenderMode == BlockRenderMode.DirectionalCube && SingleTexturedSide(type, 0, [0, 0, 0, 0]) >= 0;
        const int kRoomRun = 8;
        int run = Std.Max(kRoomRun, kFrontModelOpenRun);
        ReadOnlySpan<(int X, int Z)> lines = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        foreach (var c in changes.Cells)
        {
            if (globalIllumination)
            {
                Box(c.X, c.Y, c.Z, TerrainGiSettings.kReach + 1);
                continue;
            }
            Box(c.X, c.Y, c.Z, 2);
            for (int y = c.Y - 1; y <= c.Y + kFrontModelFloorDepth; ++y)
                if (y >= 0 && y < n && IsModel(world.GetBlock(c.X, y, c.Z).Type)) Box(c.X, y, c.Z, 0);
            foreach (var (lineX, lineZ) in lines)
            {
                for (int d = 1; d <= run; ++d)
                {
                    int x = c.X + lineX * d, z = c.Z + lineZ * d;
                    if (x < 0 || z < 0 || x >= n || z >= n) break;
                    for (int y = c.Y; y <= c.Y + kFrontModelFloorDepth && y < n; ++y)
                    {
                        ushort type = world.GetBlock(x, y, z).Type;
                        if ((y == c.Y && d <= kRoomRun && OneSided(type)) || (d <= kFrontModelOpenRun && IsModel(type))) Box(x, y, z, 0);
                    }
                }
            }
        }
        return reached;
    }

    /// <summary>The sculpted faces of a relief chunk's cells, the opaque and the cut-out ones.</summary>
    public static (MeshData Lit, MeshData Cut) BuildReliefMesh(TerrainReliefTable reliefs, TileAtlas atlas, bool overhangs, List<ReliefCell> cells)
    {
        var litMesh = MakeLitTexturedMeshBuilder();
        var cutMesh = MakeLitTexturedMeshBuilder();
        foreach (var cell in cells)
        {
            var mesh = cell.Cutout ? cutMesh : litMesh;
            var relief = reliefs.Find(cell.Icon);
            if (relief == null) continue;
            var tile = atlas.GetTileUv(reliefs.TextureIcon(cell.Icon));
            if (cell.FlatFaces != 0)
            {
                BoxFaces flat = default;
                for (int face = 0; face < 6; ++face) flat[face] = new BoxFaceStyle((cell.FlatFaces & (1 << face)) != 0, cell.FlatUv[face]);
                AddCenteredBox(mesh, cell.Center, UnitCube, flat);
            }
            for (int face = 0; face < 6; ++face)
            {
                if ((cell.Faces & (1 << face)) == 0) continue;
                if (cell.Grass && face == 5)
                {
                    float u = tile.U0 + 0.5f * (tile.U1 - tile.U0);
                    float v = tile.V0 + 0.92f * (tile.V1 - tile.V0);
                    BoxFaces bottom = default;
                    bottom[5] = new BoxFaceStyle(true, new UvRect(u, v, u, v));
                    AddCenteredBox(mesh, cell.Center, UnitCube, bottom);
                    continue;
                }
                if (cell.Plate)
                {
                    var (nx, ny, nz) = kReliefFaceFrames[face].N;
                    AppendReliefFace(mesh, relief, cell.Center - new Vector3(nx, ny, nz) * 0.5f, face, tile, 0, false);
                    continue;
                }
                AppendReliefFace(mesh, relief, cell.Center, face, tile, overhangs ? (byte)0 : cell.Air[face], !cell.Grass && !cell.Cutout);
            }
        }
        return (litMesh.Take(), cutMesh.Take());
    }

    /// <summary>FNV-1a over plain values.</summary>
    private struct Hash()
    {
        public ulong Value = 1469598103934665603ul;

        public void Add<T>(T value) where T : unmanaged
        {
            unchecked
            {
                foreach (byte b in MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value))) Value = (Value ^ b) * 1099511628211ul;
            }
        }
    }

    public static ulong ReliefSignature(List<ReliefCell> cells)
    {
        var hash = new Hash();
        foreach (var cell in cells)
        {
            hash.Add(cell.Center.X);
            hash.Add(cell.Center.Y);
            hash.Add(cell.Center.Z);
            hash.Add(cell.Icon);
            hash.Add(cell.Faces);
            for (int face = 0; face < 6; ++face) hash.Add(cell.Air[face]);
            hash.Add((byte)((cell.Grass ? 1 : 0) | (cell.Plate ? 2 : 0) | (cell.Cutout ? 4 : 0)));
            hash.Add(cell.FlatFaces);
            for (int face = 0; face < 6; ++face) hash.Add(cell.FlatUv[face]);
        }
        return hash.Value;
    }

    /// <summary>One number for all that a chunk draws; the same as the original's for the same world.</summary>
    public static ulong ChunkFingerprint(ChunkBuildInputs inputs, int chunkX, int chunkY, int chunkZ, TerrainGiSettings? globalIllumination)
    {
        var hash = new Hash();
        void Mesh(MeshData data, bool baked)
        {
            if (baked)
            {
                if (globalIllumination != null)
                    BakeGlobalIllumination(data, inputs.World, inputs.TileCoverage, kWorldCenterX, kWorldCenterZ, globalIllumination);
                else
                    BakeAmbientOcclusion(data, inputs.World, inputs.TileCoverage, kWorldCenterX, kWorldCenterZ);
            }
            hash.Add((ulong)data.Positions.Count);
            foreach (var v in data.Positions) hash.Add(v);
            foreach (var v in data.Normals) hash.Add(v);
            foreach (var v in data.TexCoords0) hash.Add(v);
            foreach (var c in data.Colors) hash.Add(c.PackedValue);
            hash.Add((ulong)data.Indices.Count);
            foreach (uint i in data.Indices) hash.Add(i);
        }
        var build = BuildChunk(inputs, chunkX, chunkY, chunkZ);
        Mesh(build.Opaque.Take(), true);
        Mesh(build.Cutout.Take(), true);
        Mesh(build.Transparent.Take(), false);
        Mesh(build.Grass.Take(), false);
        foreach (var relief in build.Reliefs)
        {
            hash.Add(relief.Key);
            hash.Add(ReliefSignature(relief.Cells));
            Mesh(relief.Cubes.Take(), true);
            Mesh(relief.Grass.Take(), false);
            Mesh(relief.Cutouts.Take(), true);
        }
        foreach (var list in (List<AnimBlock>[])[build.Wind, build.Water, build.Lava, build.Blitz, build.Anim])
        {
            hash.Add((ulong)list.Count);
            foreach (var b in list)
            {
                hash.Add(b.X);
                hash.Add(b.Y);
                hash.Add(b.Z);
                hash.Add(b.Base);
                hash.Add(b.LavaSides);
                hash.Add(b.Rotated);
                hash.Add(b.WaterFaces);
            }
        }
        hash.Add((ulong)build.ModelCells.Count);
        foreach (var c in build.ModelCells)
        {
            hash.Add(c.X);
            hash.Add(c.Y);
            hash.Add(c.Z);
            hash.Add(c.Base);
            hash.Add(c.SameSides);
            hash.Add(c.OpenSide);
        }
        hash.Add(build.Blocks);
        hash.Add(build.Ragged);
        hash.Add(build.SumX);
        hash.Add(build.SumY);
        hash.Add(build.SumZ);
        return hash.Value;
    }
}
