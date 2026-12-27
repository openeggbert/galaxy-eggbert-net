#!/bin/bash
# Does an unpacked Linux package play? tools/release/try_linux.sh <package.tar.gz>
# It draws the first world's start on a display of its own, silently, without the .NET of this computer and from folders that it cannot
# write to (the pictures go to the program's own), and the pictures must be near the approved ones (another Mesa rounds some pixels differently: GOLDEN_RMS, 0.02).
set -euo pipefail
cd "$(dirname "$0")/../.."
. tools/release/common.sh
package="$(realpath "${1:?the package}")"
stage="$(new_stage try)"
mkdir "$stage/user"
tar -xzf "$package" -C "$stage"
game="$(echo "$stage"/GalaxyEggbert-*)"
chmod -R a-w "$game"
chmod u+w "$game"
[[ -z "$(find "$game" -name '*.pdb')" ]] || { echo "the package has debugging files" >&2; exit 1; }
status=0
(cd "$stage/user" && env -u DOTNET_ROOT SDL_VIDEODRIVER=x11 SDL_AUDIODRIVER=dummy ALSOFT_DRIVERS=null,pulse LIBGL_ALWAYS_SOFTWARE=1 GALAXY_EFFECTS=0 \
    timeout 120 xvfb-run -a -s "-screen 0 1280x720x24" setpriv --pdeathsig KILL "$game/GalaxyEggbert" --user "$stage/user" --golden-capture) \
    > "$stage/game.log" 2>&1 || status=$?
chmod -R u+w "$game"
for frame in 0060 0120 0180; do
    picture="$(find "$stage/user" "$game" -maxdepth 1 -name "golden_frame_$frame.png" | head -1)"
    if [[ -z "$picture" ]] || ! python3 tools/compare_frames.py "$picture" "tests/golden/golden_frame_$frame.png" "${GOLDEN_RMS:-0.02}"; then
        echo "FAIL: picture $frame (the game's exit code was $status)" >&2
        tail -n 30 "$stage/game.log" >&2
        exit 1
    fi
done
echo "PASS: $(basename "$package")"
