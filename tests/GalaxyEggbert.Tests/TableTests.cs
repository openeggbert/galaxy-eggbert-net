using System;
using System.IO;
using System.Linq;
using System.Text;
using GalaxyEggbert.Def;
using GalaxyEggbert.Game;
using GalaxyEggbert.Worlds;
using Xunit;
using static GalaxyEggbert.Game.BarRows;
using static GalaxyEggbert.Game.BlockModels;
using static GalaxyEggbert.Game.CratePush;
using static GalaxyEggbert.Game.FanGeometry;
using static GalaxyEggbert.Game.LavaHeight;
using static GalaxyEggbert.Game.ObjectDefinitionRegistry;
using static GalaxyEggbert.Game.ObjectiveCompass;
using static GalaxyEggbert.Game.ObjectIcons;
using static GalaxyEggbert.Game.TankShot;
using static GalaxyEggbert.Tests.Reference;

namespace GalaxyEggbert.Tests;

/// <summary>The icon, model and shape tables against tests/reference/tables.txt.</summary>
public class TableTests
{
    private static string Bits(params bool[] flags) => string.Concat(flags.Select(f => f ? '1' : '0'));

    [Fact]
    public void TheTablesAreTheOriginals()
    {
        var o = new StringBuilder();
        for (int raw = 0; raw <= 204; ++raw)
        {
            var type = (ObjectType)raw;
            var d = GetObjectDefinition(type);
            Fnv icons = new(), looks = new();
            for (int phase = 0; phase < 700; ++phase)
            {
                icons.Add(GetObjIcon(type, phase));
                var look = ResolveObjectVisual(type, phase, (ushort)(phase % 5 == 0 ? 77 : 0));
                looks.Add(look.Icon);
                looks.Add((int)look.TextureSource + 16 * (int)look.RenderMode + (look.Visible ? 256 : 0) +
                          (IsBlupiPngSourcedAtPhase(type, phase) ? 512 : 0));
            }
            o.Append($"object {raw} {Bits(IsSupportedObjectType(type))} {(int)d.RenderMode} {(int)d.TextureSource} " +
                     $"{(int)d.PlacementKind} {(int)d.SemanticKind} " +
                     $"{Bits(d.MobileWorldSupported, d.PatrolMotion, d.DynamiteDestructible, d.GenericContactHazard)} " +
                     $"{(int)d.GenericContactHazardFeedback} " +
                     Bits(d.GenericContactHazardCrouchImmune, d.BalloonPoppableHazard, d.StandardPickupTouch, d.SmallEnemy,
                          d.LethalDecorContactHazard, d.LevelExit) +
                     $" {d.PatrolTicksPerCell} {d.PatrolRestTicks} " +
                     Bits(IsUniformCubeObject(type), IsObjectMPngSourced(type), IsExploPngSourced(type), IsBlupiPngSourced(type),
                          UsesBlupi1Texture(type)) + $" {icons} {looks}\n");
        }
        for (int left = 0; left < 2; ++left)
            for (int step = 0; step <= 5; ++step)
            {
                Fnv h = new();
                bool l = left != 0;
                for (int t = 0; t < 300; ++t)
                    foreach (int icon in new[]
                             {
                                 GetBulldozerIcon(l, step, t), GetFishIcon(l, step, t), GetBirdIcon(l, step, t),
                                 GetWaspIcon(l, step, t), GetCreatureIcon(step, t), GetBlupihIcon(l, step, t),
                                 GetBlupitIcon(l, step, t),
                             })
                        h.Add(icon);
                o.Append($"patrol {left} {step} {h}\n");
            }
        for (int icon = 0; icon < 460; ++icon)
        {
            var drip = DripShrink(icon);
            ushort u = (ushort)icon;
            Fnv uv = new();
            foreach (var r in new[] { GetElementIconUv(icon), GetExploIconUv(icon), GetBlupiIconUv(icon) })
                foreach (float v in new[] { r.U0, r.V0, r.U1, r.V1 })
                    uv.Add(BitConverter.SingleToUInt32Bits(v));
            o.Append($"icon {icon} {drip.ModelIcon} {B(drip.Scale)} " +
                     Bits(IsElectrodeIcon(icon), ModelMirroredInDepth(icon), IsClayBridgeIcon(icon), IsSignModelIcon(u),
                          IsTeleporterIcon(icon), IsBarIcon(u)) +
                     $" {B(ModelDepthScale(icon))} {ShownBarIcon(u)} {ModelRowFamily(u)} {B(FanModelRoll(u))} " +
                     $"{B(HangingModelShift(icon))} {uv}\n");
        }
        Fnv springs = new(), lava = new(), fans = new(), push = new();
        for (int phase = 0; phase < 400; ++phase)
            for (int x = 0; x < 12; ++x)
                for (int z = 0; z < 12; ++z) springs.Add(SpringFrameIcon(phase, x, z));
        for (int frame = 0; frame < 12; ++frame)
            for (int u = -4; u <= 68; ++u)
                for (int w = -4; w <= 68; ++w)
                    lava.Add(BitConverter.SingleToUInt32Bits(LavaSurfaceHeight(frame, u / 64.0f, w / 64.0f)));
        for (int icon = 126; icon < 138; ++icon)
            for (int turned = 0; turned < 2; ++turned)
                for (int x = -10; x <= 10; ++x)
                    for (int y = -10; y <= 10; ++y)
                        for (int z = -10; z <= 10; ++z)
                        {
                            float fx = x * 0.09f, fy = y * 0.09f, fz = z * 0.09f;
                            fans.Add((FanBodySolid((ushort)icon, turned != 0, fx, fy, fz) ? 1 : 0) +
                                     (FanRotorTouchesBody((ushort)icon, turned != 0, fx, fy, fz, 0.3f, 0.77f) ? 2 : 0));
                        }
        foreach (int max in new[] { kPushMaxPixels, kPullMaxPixels })
            for (int linked = 1; linked < 8; ++linked)
                for (int tick = 0; tick < 40; ++tick)
                    for (int power = 0; power < 2; ++power)
                        push.Add(BitConverter.SingleToUInt32Bits(CellsPerSecond(max, linked, power != 0, tick * 0.037f)));
        o.Append($"springs {springs} lava {lava} fans {fans} push {push}\n");
        Fnv arrows = new();
        for (int x = -5; x <= 5; ++x)
            for (int y = -2; y <= 2; ++y)
                for (int z = -5; z <= 5; ++z)
                    for (int k = -9; k <= 9; ++k)
                    {
                        var a = ObjectiveCompassArrows(new ObjectiveHint(0.0f, x * 0.7f, y * 0.1f, z * 0.7f), k * 0.77f);
                        arrows.Add(a.Turn * 256 + a.Height);
                    }
        o.Append($"arrows {arrows}\n");
        var world = World.LoadFromFile(Path.Combine(Repository, "worlds3d/world021.vwr"));
        Fnv shots = new();
        for (int x = 1; x < 99; x += 7)
            for (int y = 0; y < 14; ++y)
                for (int z = 1; z < 99; z += 7)
                    for (int k = 0; k < 9; ++k)
                    {
                        var aim = AimTankShot(world, x + 0.2f, y, z, k * 0.71f);
                        shots.Add(BitConverter.SingleToUInt32Bits(aim.Dx));
                        shots.Add(BitConverter.SingleToUInt32Bits(aim.Dz));
                        shots.Add(BitConverter.SingleToUInt32Bits(aim.Distance));
                    }
        o.Append($"shots {shots}\n");
        Compare("tables.txt", o);
    }
}
