# The reference the port is compared with: small programs over the original's own sources
# (../../../galaxy-eggbert, only read). Built in build-probe/ of this repository.
cmake_minimum_required(VERSION 3.20)
project(GalaxyEggbertReference CXX)
set(CMAKE_CXX_STANDARD 23)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE Release)
endif()
set(GALAXY_EGGBERT_HOME "${CMAKE_CURRENT_SOURCE_DIR}/../../../galaxy-eggbert" CACHE PATH "The original's checkout")
set(GE "${GALAXY_EGGBERT_HOME}/src/GalaxyEggbert")

add_library(OriginalWorld STATIC
    ${GE}/Worlds/BinaryIO.cpp ${GE}/Worlds/BitPacking.cpp ${GE}/Worlds/Chunk.cpp ${GE}/Worlds/World.cpp
    ${GE}/BigDecorRecord.cpp ${GE}/MoveObjectRecord.cpp ${GE}/HintZoneRecord.cpp ${GE}/HubDoors.cpp
    ${GE}/BlockDefinitionRegistry.cpp)
target_include_directories(OriginalWorld PUBLIC ${GALAXY_EGGBERT_HOME}/include ${GE} ${GE}/Game)

add_executable(reference-data data.cpp)
target_link_libraries(reference-data PRIVATE OriginalWorld)

# The simulation, over stand-ins for the audio headers of CNA (stub/).
add_executable(reference-simulation simulation.cpp
    ${GE}/Game/BlupiController.cpp ${GE}/Game/InteractionSystem.cpp ${GE}/Game/WorldRuntime.cpp ${GE}/Game/Sound.cpp
    ${GE}/Game/ObjectDefinitionRegistry.cpp ${GE}/Game/ObjectIcons.cpp ${GE}/Game/PlateRotationMetadata.cpp)
target_include_directories(reference-simulation PRIVATE stub ${GE}/..)
target_link_libraries(reference-simulation PRIVATE OriginalWorld)

add_executable(reference-tables tables.cpp ${GE}/Game/ObjectDefinitionRegistry.cpp ${GE}/Game/ObjectIcons.cpp)
target_include_directories(reference-tables PRIVATE ${GE}/..)
target_link_libraries(reference-tables PRIVATE OriginalWorld)

# The terrain's meshes. Only the code that needs no graphics device runs, so the rest of CNA is not linked:
# its few arithmetic sources and the engine's mesh builder are enough, the drawing stays unresolved.
set(LIBCNA_HOME "${GALAXY_EGGBERT_HOME}/../../libcna" CACHE PATH "The checkouts of CNA, cna-engine and sharp-runtime")
file(GLOB CNA_INCLUDES LIST_DIRECTORIES true ${LIBCNA_HOME}/cna/modules/*/include ${LIBCNA_HOME}/sharp-runtime/modules/*/include)
add_executable(reference-terrain EXCLUDE_FROM_ALL terrain.cpp
    ${GE}/Game/TerrainRenderer.cpp ${GE}/Game/TerrainRelief.cpp ${GE}/Game/TileAtlas.cpp ${GE}/Game/DirectionalCubeTiles.cpp
    ${GE}/Game/TerrainAnimDivisor.cpp ${GE}/Game/InnerPillarBoxTiles.cpp ${GE}/Game/ThinBarTiles.cpp
    ${GE}/Game/InnerFlatPlateTiles.cpp ${GE}/Game/SwatchUv.cpp ${GE}/Game/PlateRotationMetadata.cpp
    ${LIBCNA_HOME}/cna-engine/src/Graphics/MeshBuilder.cpp ${LIBCNA_HOME}/cna-engine/src/Graphics/MeshData.cpp
    ${LIBCNA_HOME}/cna/modules/math/src/Vector3.cpp ${LIBCNA_HOME}/cna/modules/math/src/Color.cpp
    ${LIBCNA_HOME}/cna/modules/math/src/MathHelper.cpp ${LIBCNA_HOME}/cna/modules/math/src/Vector2.cpp
    ${LIBCNA_HOME}/cna/modules/math/src/Vector4.cpp ${LIBCNA_HOME}/cna/modules/math/src/Matrix.cpp)
target_include_directories(reference-terrain PRIVATE ${GE}/.. ${LIBCNA_HOME}/cna-engine/include ${CNA_INCLUDES})
target_link_libraries(reference-terrain PRIVATE OriginalWorld)
# The parts looked into are private members; the renderer is only a name here.
target_compile_options(reference-terrain PRIVATE -fno-access-control -w)
target_compile_definitions(reference-terrain PRIVATE CNA_RENDERER_EASYGL CNA_GL_PROFILE_OPENGL33)
target_link_options(reference-terrain PRIVATE -Wl,--unresolved-symbols=ignore-all -no-pie)
