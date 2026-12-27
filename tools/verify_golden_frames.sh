#!/usr/bin/env bash
# The golden pictures: --golden-capture draws world 001's start with a fixed clock and saves the frames
# 60, 120 and 180. They are compared byte for byte with the approved ones in tests/golden/ (the classic
# look, "3D effects" off) and tests/golden/effects-<level>/ (medium, high, ultra). The capture is
# deterministic on one machine; the approved pictures were drawn by Mesa's software renderer
# (llvmpipe), and another driver or Mesa version may round some pixels differently: then
# tools/compare_frames.py's line tells how far apart the two are.
#
# Usage: tools/verify_golden_frames.sh [level...]       (all by default: 0 medium high ultra)
#   GALAXY_ENGINE=MonoGame|Kni  draws them with that engine: its shaders are another compiler's, so its pictures may differ from
#                    FNA's by GOLDEN_RMS (0.015 of the full brightness there, most of it Ultra's film grain; 0 with FNA)
#   GOLDEN_UPDATE=1  writes the approved pictures from this build, after a deliberate change
set -u
. "$(dirname "${BASH_SOURCE[0]}")/game.sh"
levels=("$@")
[[ $# -gt 0 ]] || levels=(0 medium high ultra)
failed=0
allowed="${GOLDEN_RMS:-$([[ "$engine" == Game ]] && echo 0 || echo 0.015)}"

check_level() {
    local level="$1" reference="$repo/tests/golden" run="$repo/build-probe/golden-run-$engine-$1" frame apart
    [[ "$level" == 0 ]] || reference="$reference/effects-$level"
    game_folder "$run"
    cd "$run" || return 1
    rm -f golden_frame_*.png savedata.txt resume.txt
    GALAXY_EFFECTS="$level" timeout -k 5 600 "$BASH" -c '. "$0"; play_hidden 1280x720 --golden-capture' \
        "$repo/tools/game.sh" > frames.log 2>&1
    local bad=0
    for frame in golden_frame_0060.png golden_frame_0120.png golden_frame_0180.png; do
        if [[ ! -f "$frame" ]]; then
            echo "FAIL: effects $level, $frame was not drawn; see $run/frames.log"
            bad=1
        elif [[ "${GOLDEN_UPDATE:-}" == 1 ]]; then
            mkdir -p "$reference"
            cp "$frame" "$reference/$frame"
            echo "UPDATED: effects $level, $frame"
        elif [[ ! -f "$reference/$frame" ]]; then
            echo "FAIL: effects $level, $frame has no approved picture in $reference"
            bad=1
        elif cmp -s "$frame" "$reference/$frame"; then
            echo "PASS: effects $level, $frame"
        elif apart="$(python3 "$repo/tools/compare_frames.py" "$frame" "$reference/$frame")" &&
            awk -v allowed="$allowed" '{ for (i = 1; i < NF; ++i) if ($i ~ /^rms/) exit !($(i + 1) + 0 <= allowed + 0 && allowed > 0); exit 1 }' <<< "$apart"; then
            echo "PASS: effects $level, $frame is near enough: $apart"
        else
            echo "FAIL: effects $level, $frame differs from the approved picture: $apart"
            bad=1
        fi
    done
    return $bad
}

workers=()
for level in "${levels[@]}"; do
    check_level "$level" &
    workers+=($!)
done
for worker in "${workers[@]}"; do wait "$worker" || failed=1; done
exit $failed
