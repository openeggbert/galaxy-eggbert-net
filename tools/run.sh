#!/bin/sh
# Builds the game and runs it from run/, where links stand for the original's pictures, models, sounds and worlds (../galaxy-eggbert):
# tools/run.sh [the game's options]. What the game writes beside itself stays in run/.
set -e
root=$(cd "$(dirname "$0")/.." && pwd)
assets=${GALAXY_ASSETS:-$root/../galaxy-eggbert}
mkdir -p "$root/run"
for folder in Content textures3d avatars3d; do
    [ -e "$root/run/$folder" ] || ln -s "$(cd "$assets" && pwd)/$folder" "$root/run/$folder"
done
# A copy: the game's cheat for editing a mission writes into the worlds.
[ -e "$root/run/worlds3d" ] || cp -r "$assets/worlds3d" "$root/run/worlds3d"
[ -n "$NOBUILD" ] || "$root/tools/dotnet3.sh" build "$root/src/GalaxyEggbert.Game" -c Release -m:3 -v q --nologo -clp:NoSummary
cd "$root/run"
exec "$root/tools/dotnet3.sh" "$root/src/GalaxyEggbert.Game/bin/Release/net8.0/GalaxyEggbert.dll" "$@"
