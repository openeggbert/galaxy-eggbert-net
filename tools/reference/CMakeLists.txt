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
