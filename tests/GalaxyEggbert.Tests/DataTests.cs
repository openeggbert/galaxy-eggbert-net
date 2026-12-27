using System;
using System.IO;
using System.Linq;
using System.Text;
using GalaxyEggbert.Worlds;
using Xunit;
using static GalaxyEggbert.Tests.Reference;

namespace GalaxyEggbert.Tests;

public class DataTests
{
    /// <summary>The block definitions and every shipped world, bit for bit, re-saved bytes too.</summary>
    [Fact]
    public void DefinitionsAndWorldsMatchTheReference()
    {
        var o = new StringBuilder();
        Definitions(o);
        foreach (string path in Directory.EnumerateFiles(Path.Combine(Repository, "worlds3d"), "*.vwr", SearchOption.AllDirectories)
                     .OrderBy(p => p, StringComparer.Ordinal))
            OneWorld(o, path);
        Compare("data.txt", o);
    }

    /// <summary>tools/data/blocks.csv, what the Python world tools know of the blocks, is the registry's.</summary>
    [Fact]
    public void TheToolsKnowTheBlocks()
    {
        static int N(bool b) => b ? 1 : 0;
        var o = new StringBuilder("icon,render,collision_mask,solid,water,teleporter,fan,spring,bridge,door_key,hazard," +
                                  "world_select,hub_door,animated\n");
        for (int icon = 0; icon <= BlockDefinitionRegistry.MaxObjectMIcon; ++icon)
        {
            var d = BlockDefinitionRegistry.GetBlockDefinition(icon);
            bool teleporter = BlockTypes.IsTeleporter(icon), fan = BlockTypes.IsFan(icon);
            // What one can stand on, without the parts of a cell.
            bool solid = icon != 0 && !teleporter && !fan && !BlockTypes.IsWater(icon) && !d.Decor;
            int hubDoor = icon == BlockTypes.HubDoor ? 1 : icon == BlockTypes.GoldDoor ? 2 : 0;
            o.Append($"{icon},{(int)d.RenderMode},{d.CollisionMask},{N(solid)},{N(d.Water)},{N(teleporter)},{N(fan)},{N(d.Spring)}," +
                     $"{N(d.Bridge)},{d.DoorKeyType},{(int)d.Hazard},{d.WorldSelectIndex},{hubDoor},{N(d.Animation.IsAnimated)}\n");
        }
        CompareFile("tools/data/blocks.csv", o);
    }

    private static void Definitions(StringBuilder o)
    {
        var registry = BlockDefinitionRegistry.Instance;
        for (int i = 0; i <= 442; ++i)
        {
            var d = registry.Get(i);
            var frames = new Fnv();
            for (int t = 0; t < 400; ++t)
            {
                frames.Add(registry.ResolveAnimationIcon(i, t));
                for (int c = 0; c < 5; ++c)
                {
                    frames.Add(registry.ResolveAnimationIconAt(i, t, 7 * c + t % 3 - 9, 3 * c, 50 - 11 * c, true));
                    frames.Add(registry.ResolveAnimationIconAt(i, t, c, 5 * c, 2 * c, false));
                }
            }
            BlockTypes.TileUV(i, out float u, out float v, out float us, out float vs);
            string flags = string.Concat(new[]
            {
                d.AlphaBlend, d.DoubleSidedCutout, d.MobileTransparent, d.Water, d.Spring, d.Temporary, d.Bridge, d.SwitchBlock,
                d.GrassTop, d.TeleporterTip, d.Decor, d.SecretPassage,
            }.Select(f => f ? '1' : '0'));
            o.Append($"block {i} {(int)d.TextureSource} {d.TextureIcon} {(int)d.RenderMode} {d.CollisionMask:x4} {flags} " +
                     $"{(int)d.Hazard} {(int)d.FanDirection} {d.DoorKeyType} {d.TeleporterIndex} {d.WorldSelectIndex} " +
                     $"{d.Animation.BaseIcon} {d.Animation.Frames.Length} {(BlockDefinitionRegistry.IsSolidBigDecorIcon(i) ? 1 : 0)} " +
                     $"{frames} {B(u)} {B(v)} {B(us)} {B(vs)}\n");
        }
    }

    private static void OneWorld(StringBuilder o, string path)
    {
        o.Append($"world {Path.GetFileName(path)}\n");
        var w = World.LoadFromFile(path);
        var blocks = new Fnv();
        int n = w.BlocksPerAxis;
        for (int z = 0; z < n; ++z)
            for (int y = 0; y < n; ++y)
                for (int x = 0; x < n; ++x)
                    blocks.Add(w.GetBlock(x, y, z).RawValue);
        byte[] saved = w.ToBytes();
        var bytes = new Fnv();
        foreach (byte b in saved) bytes.Add(b);
        o.Append($" {n} sky {w.SkyRegion} music {w.MusicTrack} mission {w.MissionNumber} legacy {(w.HasLegacySawFloors ? 1 : 0)} " +
                 $"spawn {(w.HasSpawnPoint ? 1 : 0)} {w.SpawnX} {w.SpawnY} {w.SpawnZ} blocks {blocks} saved {saved.Length} {bytes}\n");
        foreach (var r in MoveObjects.Collect(w))
            o.Append($" object {(int)r.Type} {r.VisualIcon} {B(r.PosStartX)} {B(r.PosStartY)} {B(r.PosStartZ)} {B(r.PosEndX)} " +
                     $"{B(r.PosEndY)} {B(r.PosEndZ)} {B(r.Speed)} {B(r.StepAdvanceTicks)} {B(r.StepRecedeTicks)} " +
                     $"{B(r.TimeStopStartTicks)} {B(r.TimeStopEndTicks)}\n");
        foreach (var d in BigDecors.Collect(w)) o.Append($" decor {d.Icon} {d.X} {d.Y} {d.Z}\n");
        foreach (var h in HintZones.Collect(w))
            o.Append($" hint {h.RecordIndex} {h.X} {h.Y} {h.Z} {h.SizeX} {h.SizeY} {h.SizeZ}\n");
        foreach (var s in PlayerStarts.Collect(w)) o.Append($" start {(int)s.Color} {s.X} {s.Y} {s.Z} {B(s.Yaw)}\n");
        var hub = HubDoors.Adapt(w, (int)w.MissionNumber, i => i % 3 != 0, false);
        foreach (var c in hub.GoldDoors) o.Append($" gold {c.X} {c.Y} {c.Z}\n");
        foreach (var c in hub.CompletedSigns) o.Append($" done {c.X} {c.Y} {c.Z}\n");
        foreach (var d in hub.MissionDoors)
            o.Append($" door {d.Door.X} {d.Door.Y} {d.Door.Z} sign {d.Sign.X} {d.Sign.Y} {d.Sign.Z} " +
                     $"past {Arrival(HubDoors.ArrivalPastDoor(w, d.Door, d.Sign))}\n");
        for (int i = 1; i <= 14; ++i)
            foreach (var s in HubDoors.FindWorldSigns(w, i))
                o.Append($" sign {i} {s.X} {s.Y} {s.Z} beside {Arrival(HubDoors.ArrivalBesideSign(w, s))}\n");
    }

    private static string Arrival(HubArrival? a) =>
        a is { } v ? $"{v.Cell.X} {v.Cell.Y} {v.Cell.Z} {B(v.Yaw)}" : "-1 -1 -1 00000000";
}
