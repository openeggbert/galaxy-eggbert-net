#!/usr/bin/env bash
# The golden trace: --golden-capture-trace drives Blupi through a small fixed input script (a walk and
# a jump along world 001's start) and writes his place, speed and state tick by tick; the fresh
# golden_trace.txt must equal tests/golden/golden_trace.txt byte for byte. The reference was written by
# the C++ original, so it also shows that the movement is still the original's.
#
# Usage: tools/verify_golden_trace.sh        (its own Xvfb display, build-probe/golden-run/)
#   GOLDEN_UPDATE=1  writes the reference from this build, after a deliberate change of the movement
set -u
. "$(dirname "${BASH_SOURCE[0]}")/game.sh"
run="$repo/build-probe/golden-run"
game_folder "$run"
cd "$run"
rm -f golden_trace.txt savedata.txt resume.txt
GALAXY_EFFECTS=0 play_hidden 1280x720 --golden-capture-trace > trace.log 2>&1
reference="$repo/tests/golden/golden_trace.txt"
if [[ ! -f golden_trace.txt ]]; then
    echo "FAIL: no trace was written; see $run/trace.log"
    exit 1
fi
if [[ "${GOLDEN_UPDATE:-}" == 1 ]]; then
    cp golden_trace.txt "$reference"
    echo "UPDATED: $reference"
elif cmp -s golden_trace.txt "$reference"; then
    echo "PASS: the golden trace is equal"
else
    echo "FAIL: the golden trace differs"
    diff golden_trace.txt "$reference" | head -20
    exit 1
fi
