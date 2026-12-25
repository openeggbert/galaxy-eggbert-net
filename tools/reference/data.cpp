// The worlds and the block definitions as the original reads them, as text: reference-data <worlds3d>.
// GalaxyEggbert.Tests writes the same lines (WorldDump.cs) and compares.
#include "dump.hpp"

#include <GalaxyEggbert/BigDecorRecord.hpp>
#include <GalaxyEggbert/BlockDefinitionRegistry.hpp>
#include <GalaxyEggbert/BlockTypes.hpp>
#include <GalaxyEggbert/HintZoneRecord.hpp>
#include <GalaxyEggbert/HubDoors.hpp>
#include <GalaxyEggbert/MoveObjectRecord.hpp>
#include <GalaxyEggbert/PlayerStart.hpp>
#include <GalaxyEggbert/Worlds/World.hpp>

#include <algorithm>
#include <filesystem>
#include <sstream>
#include <vector>

using namespace GalaxyEggbert;

static void Definitions()
{
    const auto& registry = BlockDefinitionRegistry::Instance();
    for (int i = 0; i <= 442; ++i)
    {
        const auto& d = registry.Get(static_cast<std::uint16_t>(i));
        Fnv frames;
        for (int t = 0; t < 400; ++t)
        {
            frames.add(static_cast<std::uint32_t>(registry.ResolveAnimationIcon(i, t)));
            for (int c = 0; c < 5; ++c)
            {
                frames.add(static_cast<std::uint32_t>(registry.ResolveAnimationIconAt(i, t, 7 * c + t % 3 - 9, 3 * c, 50 - 11 * c, true)));
                frames.add(static_cast<std::uint32_t>(registry.ResolveAnimationIconAt(i, t, c, 5 * c, 2 * c, false)));
            }
        }
        float u, v, us, vs;
        BlockTypes::tileUV(i, u, v, us, vs);
        std::printf("block %d %d %d %d %04x %d%d%d%d%d%d%d%d%d%d%d%d %d %d %d %d %d %d %d %d %016llx %08x %08x %08x %08x\n", i,
            int(d.textureSource), d.textureIcon, int(d.renderMode), d.collisionMask, d.alphaBlend, d.doubleSidedCutout,
            d.mobileTransparent, d.water, d.spring, d.temporary, d.bridge, d.switchBlock, d.grassTop, d.teleporterTip, d.decor,
            d.secretPassage, int(d.hazard), int(d.fanDirection), d.doorKeyType, d.teleporterIndex, d.worldSelectIndex,
            d.animation.baseIcon, d.animation.frameCount, IsSolidBigDecorIcon(i), (unsigned long long)frames.h, B(u), B(v), B(us), B(vs));
    }
}

static void OneWorld(const std::filesystem::path& path)
{
    std::printf("world %s\n", path.filename().c_str());
    const auto w = Worlds::World::loadFromFile(path);
    Fnv blocks;
    const int n = w.blocksPerAxis();
    for (int z = 0; z < n; ++z)
        for (int y = 0; y < n; ++y)
            for (int x = 0; x < n; ++x)
                blocks.add(w.getBlock(x, y, z).rawValue());
    std::ostringstream saved;
    w.saveToStream(saved);
    Fnv bytes;
    for (const unsigned char c : saved.str()) bytes.add(c);
    std::printf(" %d sky %u music %u mission %u legacy %d spawn %d %d %d %d blocks %016llx saved %zu %016llx\n", n, w.skyRegion(),
        w.musicTrack(), w.missionNumber(), w.hasLegacySawFloors(), w.hasSpawnPoint(), w.spawnX(), w.spawnY(), w.spawnZ(),
        (unsigned long long)blocks.h, saved.str().size(), (unsigned long long)bytes.h);
    for (const auto& o : CollectMoveObjects(w))
        std::printf(" object %d %d %08x %08x %08x %08x %08x %08x %08x %08x %08x %08x %08x\n", int(o.type), o.visualIcon, B(o.posStartX),
            B(o.posStartY), B(o.posStartZ), B(o.posEndX), B(o.posEndY), B(o.posEndZ), B(o.speed), B(o.stepAdvanceTicks),
            B(o.stepRecedeTicks), B(o.timeStopStartTicks), B(o.timeStopEndTicks));
    for (const auto& d : CollectBigDecor(w)) std::printf(" decor %d %d %d %d\n", d.icon, d.x, d.y, d.z);
    for (const auto& h : CollectHintZones(w))
        std::printf(" hint %d %d %d %d %d %d %d\n", h.recordIndex, h.x, h.y, h.z, h.sizeX, h.sizeY, h.sizeZ);
    for (const auto& s : CollectPlayerStarts(w))
        std::printf(" start %d %d %d %d %08x\n", int(s.color), s.x, s.y, s.z, B(PlayerStartYaw(s)));
    const int mission = int(w.missionNumber());
    const auto hub = AdaptHubDoors(w, mission, [](int i) { return i % 3 != 0; }, false);
    for (const auto& c : hub.goldDoors) std::printf(" gold %d %d %d\n", c.x, c.y, c.z);
    for (const auto& c : hub.completedSigns) std::printf(" done %d %d %d\n", c.x, c.y, c.z);
    for (const auto& d : hub.missionDoors)
    {
        const auto a = ArrivalPastDoor(w, d.door, d.sign);
        std::printf(" door %d %d %d sign %d %d %d past %d %d %d %08x\n", d.door.x, d.door.y, d.door.z, d.sign.x, d.sign.y, d.sign.z,
            a ? a->cell.x : -1, a ? a->cell.y : -1, a ? a->cell.z : -1, a ? B(a->yaw) : 0);
    }
    for (int i = 1; i <= 14; ++i)
        for (const auto& s : FindWorldSigns(w, i))
        {
            const auto a = ArrivalBesideSign(w, s);
            std::printf(" sign %d %d %d %d beside %d %d %d %08x\n", i, s.x, s.y, s.z, a ? a->cell.x : -1, a ? a->cell.y : -1,
                a ? a->cell.z : -1, a ? B(a->yaw) : 0);
        }
}

int main(int argc, char** argv)
{
    Definitions();
    std::vector<std::filesystem::path> paths;
    for (const auto& e : std::filesystem::recursive_directory_iterator(argc > 1 ? argv[1] : "worlds3d"))
        if (e.path().extension() == ".vwr") paths.push_back(e.path());
    std::sort(paths.begin(), paths.end());
    for (const auto& p : paths) OneWorld(p);
}
