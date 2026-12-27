#!/bin/sh
# Builds the game and runs it: tools/run.sh [the game's options]. It runs from run/, with links to the repository's
# pictures, models and sounds; what the game writes beside itself stays there. GALAXY_ENGINE=MonoGame or Kni runs it over that engine.
set -e
project="GalaxyEggbert.${GALAXY_ENGINE:-Game}"
root=$(cd "$(dirname "$0")/.." && pwd)
mkdir -p "$root/run"
for folder in Content textures3d avatars3d; do ln -sfn "$root/$folder" "$root/run/$folder"; done
# A copy, brought up to date: the game's cheat for editing a mission writes into the worlds.
mkdir -p "$root/run/worlds3d"
cp -ru "$root/worlds3d/." "$root/run/worlds3d/"
[ -n "$NOBUILD" ] || "$root/tools/dotnet3.sh" build "$root/src/$project" -c Release -m:3 -v q --nologo -clp:NoSummary
cd "$root/run"
exec "$root/tools/dotnet3.sh" "$root/src/$project/bin/Release/net8.0/GalaxyEggbert.dll" "$@"
