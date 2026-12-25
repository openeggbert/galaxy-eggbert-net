// What the original makes of each terrain chunk, without a graphics device: its own ChunkFingerprint, the
// sculpted faces near the camera, the chunks a change reaches, and the animated cells.
// Usage: reference-terrain <galaxy-eggbert>
#include <GalaxyEggbert/Worlds/World.hpp>
#include <algorithm>
#include <array>
#include <chrono>
#include <filesystem>
#include <fstream>
#include <functional>
#include <future>
#include <map>
#include <memory>
#include <optional>
#include <random>
#include <set>
#include <sstream>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <vector>
#include <GalaxyEggbert/Game/TerrainRenderer.hpp>
#include <GalaxyEggbert/Game/BlockModels.hpp>
#include <GalaxyEggbert/Game/BoltMesh.hpp>
#include <GalaxyEggbert/Game/LavaSurface.hpp>
#include "dump.hpp"

using namespace GalaxyEggbert;
using namespace GalaxyEggbert::Game;
using Microsoft::Xna::Framework::Vector3;

static std::string Hash(const CnaEngine::Graphics::MeshData& m)
{
    Fnv h;
    for (const auto& v : m.positions) { h.add(B(v.X)); h.add(B(v.Y)); h.add(B(v.Z)); }
    for (const auto& v : m.normals) { h.add(B(v.X)); h.add(B(v.Y)); h.add(B(v.Z)); }
    for (const auto& v : m.texCoords0) { h.add(B(v.X)); h.add(B(v.Y)); }
    for (const auto i : m.indices) h.add(i);
    char text[64];
    std::snprintf(text, sizeof(text), "%zu %zu %016llx", m.positions.size(), m.indices.size(), (unsigned long long)h.h);
    return text;
}

int main(int argc, char** argv)
{
    if (argc < 2) return 1;
    std::filesystem::current_path(argv[1]);
    TerrainReliefTable reliefs;
    std::printf("reliefs %d\n", reliefs.Load("avatars3d/terrain"));
    // Tiles down every pass, as the original's own verifier has them.
    std::vector<TileCoverage> mixed(450, TileCoverage::Opaque);
    for (std::size_t icon = 0; icon < mixed.size(); ++icon)
    {
        if (icon % 7 == 3) mixed[icon] = TileCoverage::Cutout;
        if (icon % 11 == 5) mixed[icon] = TileCoverage::Translucent;
    }
    const std::vector<TileCoverage> opaque(450, TileCoverage::Opaque);
    std::vector<std::uint16_t> models(kStillModelIcons.begin(), kStillModelIcons.end());
    models.insert(models.end(), kSignModelIcons.begin(), kSignModelIcons.end());
    TerrainGiSettings gi;
    for (int i = 0; i < 441; ++i) gi.albedo.push_back(Vector3((i % 10) / 10.0f, (i % 7) / 7.0f, (i % 3) / 3.0f));
    gi.sunDirection = Vector3(0.264f, -0.88f, -0.396f);
    const TileAtlas sheet, padded(TileAtlas::Layout::Padded, 2);

    std::vector<std::filesystem::path> files;
    for (const auto& e : std::filesystem::directory_iterator("worlds3d"))
        if (e.path().extension() == ".vwr") files.push_back(e.path());
    std::sort(files.begin(), files.end());
    int number = 0;
    for (const auto& file : files)
    {
        std::ifstream in(file, std::ios::binary);
        auto world = Worlds::World::loadFromStream(in);
        const int n = world.blocksPerAxis(), k = TerrainRenderer::kStaticChunkCells, chunks = (n + k - 1) / k;
        const auto plates = TerrainRenderer::RotatedPlates(world);
        const TerrainRenderer::ChunkBuildInputs real{&world, &padded, &opaque, false, &models, &reliefs, &plates};
        const TerrainRenderer::ChunkBuildInputs wild{&world, &sheet, &mixed, true, &models, number % 2 ? &reliefs : nullptr, &plates};
        const auto name = file.stem().string();
        for (int cy = 0; cy < chunks; ++cy)
            for (int cz = 0; cz < chunks; ++cz)
                for (int cx = 0; cx < chunks; ++cx)
                {
                    const bool light = number % 8 == 0 && (cx + cy + cz) % 2 == 0;
                    std::printf("chunk %s %d %d %d %016llx %016llx", name.c_str(), cx, cy, cz,
                        (unsigned long long)TerrainRenderer::ChunkFingerprint(real, cx, cy, cz, nullptr),
                        (unsigned long long)TerrainRenderer::ChunkFingerprint(wild, cx, cy, cz, light ? &gi : nullptr));
                    if (number % 8 == 0)
                    {
                        const auto build = TerrainRenderer::BuildChunk(real, cx, cy, cz);
                        Fnv all;
                        for (std::size_t r = 0; r < build.reliefs.size(); r += 5)
                        {
                            const auto mesh = TerrainRenderer::BuildReliefMesh(reliefs, padded, r % 2 != 0, build.reliefs[r].cells);
                            for (const char c : Hash(mesh.lit) + Hash(mesh.cut)) all.add((unsigned char)c);
                        }
                        std::printf(" %016llx", (unsigned long long)all.h);
                    }
                    std::printf("\n");
                }
        // The chunks a change reaches.
        std::mt19937 random(static_cast<unsigned>(number + 1));
        Fnv reach;
        for (int i = 0; i < 200; ++i)
        {
            Worlds::World::BlockChanges one;
            one.known = true;
            const auto x = random() % n, y = random() % n, z = random() % n;
            one.cells.push_back({(std::uint16_t)x, (std::uint16_t)y, (std::uint16_t)z, 0, 0});
            for (const auto& c : TerrainRenderer::ChunksReachedBy(real, one, i % 10 == 0))
                for (const int v : c) reach.add((std::uint32_t)v);
        }
        std::printf("reach %s %016llx\n", name.c_str(), (unsigned long long)reach.h);
        ++number;
    }
    for (int frame = 0; frame < 5; ++frame)
        for (int sides = 0; sides < 32; ++sides)
        {
            auto mesh = MakeLitTexturedMeshBuilder();
            LavaNeighbours beside;
            beside.posX = (sides & 1) != 0;
            beside.negX = (sides & 2) != 0;
            beside.posZ = (sides & 4) != 0;
            beside.negZ = (sides & 8) != 0;
            beside.below = (sides & 16) != 0;
            AppendLavaCell(mesh, Vector3(3.0f, 2.0f, -7.0f), frame, padded.GetTileUv(68 + frame), beside);
            std::printf("lava %d %d %s\n", frame, sides, Hash(mesh.Mesh()).c_str());
        }
    for (int frame = 0; frame < 3; ++frame)
        for (int i = 0; i < 20; ++i)
        {
            auto mesh = MakeLitTexturedMeshBuilder();
            const float yaw = BoltCellYaw(i * 7, i * 3, i * 5);
            AppendBoltCell(mesh, Vector3((float)i, 4.0f, -2.0f), frame, padded.GetTileUv(305 + frame), yaw);
            std::printf("bolt %d %d %08x %s\n", frame, i, B(yaw), Hash(mesh.Mesh()).c_str());
        }
}
