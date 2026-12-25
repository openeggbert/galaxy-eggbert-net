// The original's icon, model and shape tables, one line a value or a hash of a family of them.
#include "dump.hpp"
#include "BarRows.hpp"
#include "BlockModels.hpp"
#include "CratePush.hpp"
#include "FanGeometry.hpp"
#include "LavaHeight.hpp"
#include "ObjectDefinitionRegistry.hpp"
#include "ObjectIcons.hpp"
#include "ObjectiveHint.hpp"
#include "TankShot.hpp"
#include <GalaxyEggbert/Worlds/World.hpp>
#include <GalaxyEggbert/BlockTypes.hpp>

using namespace GalaxyEggbert;
using namespace GalaxyEggbert::Game;
using namespace GalaxyEggbert::Def;
using namespace GalaxyEggbert::Game::CratePush;

int main(int argc, char** argv)
{
    for (int raw = 0; raw <= 204; ++raw)
    {
        const auto type = (ObjectType)raw;
        const auto& d = GetObjectDefinition(type);
        Fnv icons, looks;
        for (int phase = 0; phase < 700; ++phase)
        {
            icons.add((std::uint32_t)GetObjIcon(type, phase));
            const auto look = ResolveObjectVisual(type, phase, phase % 5 == 0 ? 77 : 0);
            looks.add((std::uint32_t)look.icon);
            looks.add((std::uint32_t)look.textureSource + 16u * (std::uint32_t)look.renderMode + (look.visible ? 256u : 0u) +
                      (IsBlupiPngSourcedAtPhase(type, phase) ? 512u : 0u));
        }
        std::printf("object %d %d %d %d %d %d %d%d%d%d %d %d%d%d%d%d%d %d %d %d%d%d%d%d %016llx %016llx\n", raw, (int)IsSupportedObjectType(type),
            (int)d.renderMode, (int)d.textureSource, (int)d.placementKind, (int)d.semanticKind, (int)d.mobileWorldSupported,
            (int)d.patrolMotion, (int)d.dynamiteDestructible, (int)d.genericContactHazard, (int)d.genericContactHazardFeedback,
            (int)d.genericContactHazardCrouchImmune, (int)d.balloonPoppableHazard, (int)d.standardPickupTouch, (int)d.smallEnemy,
            (int)d.lethalDecorContactHazard, (int)d.levelExit, d.patrolTicksPerCell, d.patrolRestTicks,
            (int)IsUniformCubeObject(type), (int)IsObjectMPngSourced(type), (int)IsExploPngSourced(type), (int)IsBlupiPngSourced(type),
            (int)UsesBlupi1Texture(type), (unsigned long long)icons.h, (unsigned long long)looks.h);
    }
    for (int left = 0; left < 2; ++left)
        for (int step = 0; step <= 5; ++step)
        {
            Fnv h;
            for (int t = 0; t < 300; ++t)
                for (const int icon : {GetBulldozerIcon(left, step, t), GetFishIcon(left, step, t), GetBirdIcon(left, step, t),
                                       GetWaspIcon(left, step, t), GetCreatureIcon(step, t), GetBlupihIcon(left, step, t),
                                       GetBlupitIcon(left, step, t)})
                    h.add((std::uint32_t)icon);
            std::printf("patrol %d %d %016llx\n", left, step, (unsigned long long)h.h);
        }
    for (int icon = 0; icon < 460; ++icon)
    {
        const auto drip = DripShrink(icon);
        const auto a = GetElementIconUv(icon), b = GetExploIconUv(icon), c = GetBlupiIconUv(icon);
        Fnv uv;
        for (const float v : {a.U0, a.V0, a.U1, a.V1, b.U0, b.V0, b.U1, b.V1, c.U0, c.V0, c.U1, c.V1}) uv.add(B(v));
        std::printf("icon %d %d %08x %d%d%d%d%d%d %08x %d %d %08x %08x %016llx\n", icon, drip.modelIcon, B(drip.scale), (int)IsElectrodeIcon(icon),
            (int)ModelMirroredInDepth(icon), (int)IsClayBridgeIcon(icon), (int)IsSignModelIcon((std::uint16_t)icon), (int)IsTeleporterIcon(icon),
            (int)IsBarIcon((std::uint16_t)icon), B(ModelDepthScale(icon)), ShownBarIcon((std::uint16_t)icon),
            ModelRowFamily((std::uint16_t)icon), B(FanModelRoll((std::uint16_t)icon)), B(HangingModelShift(icon)), (unsigned long long)uv.h);
    }
    Fnv springs, lava, fans, push;
    for (int phase = 0; phase < 400; ++phase)
        for (int x = 0; x < 12; ++x)
            for (int z = 0; z < 12; ++z) springs.add(SpringFrameIcon(phase, x, z));
    for (int frame = 0; frame < 12; ++frame)
        for (int u = -4; u <= 68; ++u)
            for (int w = -4; w <= 68; ++w) lava.add(B(LavaSurfaceHeight(frame, (float)u / 64.0f, (float)w / 64.0f)));
    for (int icon = 126; icon < 138; ++icon)
        for (int turned = 0; turned < 2; ++turned)
            for (int x = -10; x <= 10; ++x)
                for (int y = -10; y <= 10; ++y)
                    for (int z = -10; z <= 10; ++z)
                    {
                        const auto base = (std::uint16_t)icon;
                        const float fx = (float)x * 0.09f, fy = (float)y * 0.09f, fz = (float)z * 0.09f;
                        fans.add((FanBodySolid(base, turned, fx, fy, fz) ? 1u : 0u) +
                                 (FanRotorTouchesBody(base, turned, fx, fy, fz, 0.3f, 0.77f) ? 2u : 0u));
                    }
    for (const int max : {kPushMaxPixels, kPullMaxPixels})
        for (int linked = 1; linked < 8; ++linked)
            for (int tick = 0; tick < 40; ++tick)
                for (int power = 0; power < 2; ++power) push.add(B(CellsPerSecond(max, linked, power, (float)tick * 0.037f)));
    std::printf("springs %016llx lava %016llx fans %016llx push %016llx\n", (unsigned long long)springs.h, (unsigned long long)lava.h,
        (unsigned long long)fans.h, (unsigned long long)push.h);
    Fnv arrows;
    for (int x = -5; x <= 5; ++x)
        for (int y = -2; y <= 2; ++y)
            for (int z = -5; z <= 5; ++z)
                for (int k = -9; k <= 9; ++k)
                {
                    const auto a = ObjectiveCompassArrows({0.0f, (float)x * 0.7f, (float)y * 0.1f, (float)z * 0.7f}, (float)k * 0.77f);
                    arrows.add((std::uint32_t)a.turn * 256u + (std::uint32_t)a.height);
                }
    std::printf("arrows %016llx\n", (unsigned long long)arrows.h);
    const auto world = Worlds::World::loadFromFile(std::string(argc > 1 ? argv[1] : "worlds3d") + "/world021.vwr");
    Fnv shots;
    for (int x = 1; x < 99; x += 7)
        for (int y = 0; y < 14; ++y)
            for (int z = 1; z < 99; z += 7)
                for (int k = 0; k < 9; ++k)
                {
                    const auto aim = AimTankShot(world, (float)x + 0.2f, (float)y, (float)z, (float)k * 0.71f);
                    shots.add(B(aim.dx)); shots.add(B(aim.dz)); shots.add(B(aim.distance));
                }
    std::printf("shots %016llx\n", (unsigned long long)shots.h);
}
