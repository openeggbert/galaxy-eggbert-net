#!/usr/bin/env bash
# The golden pictures: --golden-capture draws world 001's start with a fixed clock and saves the frames
# 60, 120 and 180. They are compared byte for byte with the approved ones in tests/golden/ (the classic
# look, "3D effects" off) and tests/golden/effects-<level>/ (medium, high, ultra). The capture is
# deterministic on one machine; the approved pictures were drawn by Mesa's software renderer
# (llvmpipe), and another driver or Mesa version may round some pixels differently: then
# tools/compare_frames.py's line tells how far apart the two are.
#
# Usage: tools/verify_golden_frames.sh [level...]       (all by default: 0 medium high ultra)
#   GOLDEN_UPDATE=1  writes the approved pictures from this build, after a deliberate change
set -u
. "$(dirname "${BASH_SOURCE[0]}")/game.sh"
levels=("$@")
[[ $# -gt 0 ]] || levels=(0 medium high ultra)
failed=0

check_level() {
    local level="$1" reference="$repo/tests/golden" run="$repo/build-probe/golden-run-$1" frame
    [[ "$level" == 0 ]] || reference="$reference/effects-$level"
    game_folder "$run"
    cd "$run" || return 1
    rm -f golden_frame_*.png savedata.txt resume.txt
    GALAXY_EFFECTS="$level" timeout 600 "$BASH" -c '. "$0"; play_hidden 1280x720 --golden-capture' \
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
        else
            echo "FAIL: effects $level, $frame differs from the approved picture: $(python3 "$repo/tools/compare_frames.py" "$frame" "$reference/$frame")"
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
