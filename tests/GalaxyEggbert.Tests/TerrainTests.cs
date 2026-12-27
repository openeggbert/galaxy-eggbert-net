using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GalaxyEggbert.Engine;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;
using Microsoft.Xna.Framework;
using Xunit;
using static GalaxyEggbert.Game.BlockModels;
using static GalaxyEggbert.Game.TerrainChunkBuilder;
using static GalaxyEggbert.Game.TileSheets;
using static GalaxyEggbert.Tests.Reference;

namespace GalaxyEggbert.Tests;

/// <summary>The terrain's meshes, chunk by chunk, against tests/reference/terrain.txt.</summary>
public class TerrainTests
{
    private static void AddMesh(ref Fnv h, MeshData m)
    {
        foreach (var v in m.Positions) { h.Add(BitConverter.SingleToUInt32Bits(v.X)); h.Add(BitConverter.SingleToUInt32Bits(v.Y)); h.Add(BitConverter.SingleToUInt32Bits(v.Z)); }
        foreach (var v in m.Normals) { h.Add(BitConverter.SingleToUInt32Bits(v.X)); h.Add(BitConverter.SingleToUInt32Bits(v.Y)); h.Add(BitConverter.SingleToUInt32Bits(v.Z)); }
        foreach (var v in m.TexCoords0) { h.Add(BitConverter.SingleToUInt32Bits(v.X)); h.Add(BitConverter.SingleToUInt32Bits(v.Y)); }
        foreach (uint i in m.Indices) h.Add(i);
    }

    private static string Hash(MeshData m)
    {
        Fnv h = new();
        AddMesh(ref h, m);
        return $"{m.Positions.Count} {m.Indices.Count} {h}";
    }

    [Fact]
    public void TheTerrainIsTheOriginals()
    {
        var o = new StringBuilder();
        var reliefs = new TerrainReliefTable();
        o.Append($"reliefs {reliefs.Load(Path.Combine(Repository, "avatars3d/terrain"))}\n");
        var mixed = Enumerable.Range(0, 450)
            .Select(i => i % 11 == 5 ? TileCoverage.Translucent : i % 7 == 3 ? TileCoverage.Cutout : TileCoverage.Opaque).ToList();
        var opaque = Enumerable.Repeat(TileCoverage.Opaque, 450).ToList();
        var models = kStillModelIcons.Concat(kSignModelIcons).ToList();
        var gi = new TerrainGiSettings
        {
            Albedo = Enumerable.Range(0, 441).Select(i => new Vector3(i % 10 / 10.0f, i % 7 / 7.0f, i % 3 / 3.0f)).ToArray(),
            SunDirection = new Vector3(0.264f, -0.88f, -0.396f),
        };
        TileAtlas sheet = new(), padded = new(TileAtlas.Layout.Padded, 2);
        string[] files = Directory.GetFiles(Path.Combine(Repository, "worlds3d"), "*.vwr").OrderBy(f => f, StringComparer.Ordinal).ToArray();
        var parts = new string[files.Length];
        Parallel.For(0, files.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 },
            number => parts[number] = World(files[number], number, reliefs, sheet, padded, mixed, opaque, models, gi));
        foreach (string part in parts) o.Append(part);
        for (int frame = 0; frame < 5; ++frame)
            for (int sides = 0; sides < 32; ++sides)
            {
                var mesh = TexturedMesh.MakeLitTexturedMeshBuilder();
                LavaSurface.AppendLavaCell(mesh, new Vector3(3.0f, 2.0f, -7.0f), frame, padded.GetTileUv(68 + frame),
                    new LavaSurface.LavaNeighbours((sides & 1) != 0, (sides & 2) != 0, (sides & 4) != 0, (sides & 8) != 0, (sides & 16) != 0));
                o.Append($"lava {frame} {sides} {Hash(mesh.Mesh)}\n");
            }
        for (int frame = 0; frame < 3; ++frame)
            for (int i = 0; i < 20; ++i)
            {
                var mesh = TexturedMesh.MakeLitTexturedMeshBuilder();
                float yaw = BoltMesh.BoltCellYaw(i * 7, i * 3, i * 5);
                BoltMesh.AppendBoltCell(mesh, new Vector3(i, 4.0f, -2.0f), frame, padded.GetTileUv(305 + frame), yaw);
                o.Append($"bolt {frame} {i} {B(yaw)} {Hash(mesh.Mesh)}\n");
            }
        Compare("terrain.txt", o);
    }

    private static string World(string file, int number, TerrainReliefTable reliefs, TileAtlas sheet, TileAtlas padded,
        List<TileCoverage> mixed, List<TileCoverage> opaque, List<ushort> models, TerrainGiSettings gi)
    {
        var o = new StringBuilder();
        var world = GalaxyEggbert.Worlds.World.LoadFromFile(file);
        int n = world.BlocksPerAxis, chunks = (n + kStaticChunkCells - 1) / kStaticChunkCells;
        var plates = RotatedPlates(world);
        var real = new ChunkBuildInputs(world, padded, opaque, false, models, reliefs, plates);
        var wild = new ChunkBuildInputs(world, sheet, mixed, true, models, number % 2 != 0 ? reliefs : null, plates);
        string name = Path.GetFileNameWithoutExtension(file);
        for (int cy = 0; cy < chunks; ++cy)
            for (int cz = 0; cz < chunks; ++cz)
                for (int cx = 0; cx < chunks; ++cx)
                {
                    bool light = number % 8 == 0 && (cx + cy + cz) % 2 == 0;
                    o.Append($"chunk {name} {cx} {cy} {cz} {ChunkFingerprint(real, cx, cy, cz, null):x16} " +
                             $"{ChunkFingerprint(wild, cx, cy, cz, light ? gi : null):x16}");
                    if (number % 8 == 0)
                    {
                        var build = BuildChunk(real, cx, cy, cz);
                        Fnv all = new();
                        for (int r = 0; r < build.Reliefs.Count; r += 5)
                        {
                            var (lit, cut) = BuildReliefMesh(reliefs, padded, r % 2 != 0, build.Reliefs[r].Cells);
                            foreach (char c in Hash(lit) + Hash(cut)) all.Add(c);
                        }
                        o.Append($" {all}");
                    }
                    o.Append('\n');
                }
        var random = new Mt19937((uint)(number + 1));
        Fnv reach = new();
        for (int i = 0; i < 200; ++i)
        {
            uint x = random.Next() % (uint)n, y = random.Next() % (uint)n, z = random.Next() % (uint)n;
            var one = new BlockChanges(true, [new BlockChange((ushort)x, (ushort)y, (ushort)z, 0, 0)]);
            foreach (var (cx, cy, cz) in ChunksReachedBy(real, one, i % 10 == 0))
            {
                reach.Add(cx);
                reach.Add(cy);
                reach.Add(cz);
            }
        }
        o.Append($"reach {name} {reach}\n");
        return o.ToString();
    }
}
