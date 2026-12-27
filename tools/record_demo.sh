#!/usr/bin/env bash
# Records a main-menu demo (src/GalaxyEggbert.Game/Demo/DemoReplay.cs) from a mission's start.
#
# Usage: tools/record_demo.sh <out.gdemo> <mission> [game arguments...]
#   scripted, from a QA autoplay script, cut after 45 s (2700 ticks), under its own Xvfb display:
#     tools/record_demo.sh Content/demos/demo001.gdemo 11 \
#         --autoplay tools/autoplay/world011.txt --demo-ticks 2700 --demo-title "World 1: lifts and mines"
#   by hand, on this display: play, then press Escape (or close the window) to end the recording:
#     tools/record_demo.sh Content/demos/demo002.gdemo 74 --demo-title "Skateboard"
#
# The recording ends at Escape, at the mission's end (exit, death that leaves Play), at the
# autoplay's end, after --demo-ticks, or when the window closes; F-keys and Tab are left out.
# Like tools/autoplay.sh the game runs from build-probe/demo-record/ (DEMO_RUN=<dir> for another),
# with a fresh savedata.txt each time, so the recorded hub doors and lives are the new game's.
# A demo plays only with the simulation revision and the world it was recorded with: after
# recording, check it with tools/verify_demos.sh; after a simulation change, bump
# kDemoSimulationRevision and record every demo again (handoff.md, "Main-menu demos").
set -u

if [[ $# -lt 2 ]]; then
    sed -n '2,20p' "$0" >&2
    exit 2
fi
. "$(dirname "${BASH_SOURCE[0]}")/game.sh"
out="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
mission="$2"
shift 2

args=()
scripted=0
while [[ $# -gt 0 ]]; do
    if [[ "$1" == --autoplay && $# -ge 2 ]]; then
        args+=(--autoplay "$(cd "$(dirname "$2")" && pwd)/$(basename "$2")")
        scripted=1
        shift 2
    else
        args+=("$1")
        shift
    fi
done

run="${DEMO_RUN:-$repo/build-probe/demo-record}"
game_folder "$run"
rm -f "$run/savedata.txt" "$run/resume.txt" "$run/autoplay_trace.txt"

cd "$run"
if [[ $scripted == 1 ]]; then
    play_hidden 1280x720 --mission "$mission" --record-demo "$out" "${args[@]}" > game.log 2>&1
else
    dotnet "$game" --mission "$mission" --record-demo "$out" "${args[@]}" > game.log 2>&1
fi
code=$?
grep -E "demo|autoplay|ERROR|exception|Abort" game.log
[[ -f "$out" ]] || { echo "record_demo.sh: no demo was written" >&2; exit 1; }
exit $code
