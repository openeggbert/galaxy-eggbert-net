#!/usr/bin/env bash
# Plays a mission by an autoplay script (src/GalaxyEggbert.Game/Demo/Autoplay.cs) under its own Xvfb
# display and prints the trace; the exit code is the game's: 0 when the script passed.
#
# Usage: tools/autoplay.sh <script> <mission> [game arguments...]
#   e.g. tools/autoplay.sh tools/autoplay/world011.txt 11
#
# Like tools/qa_live.sh the game runs from build-probe/autoplay-run/ (AUTOPLAY_RUN=<dir> to use
# another), whose asset directories are symlinks to the repository's, so savedata.txt is written
# there and never beside the program. AUTOPLAY_WORLDS=<dir> uses that directory as worlds3d/.
# The trace is left in the run directory as autoplay_trace.txt, the game's output as game.log.
set -u

if [[ $# -lt 2 ]]; then
    sed -n '2,12p' "$0" >&2
    exit 2
fi
. "$(dirname "${BASH_SOURCE[0]}")/game.sh"
script="$(realpath "$1")"
mission="$2"
shift 2

run="${AUTOPLAY_RUN:-$repo/build-probe/autoplay-run}"
game_folder "$run"
if [[ -n "${AUTOPLAY_WORLDS:-}" ]]; then
    ln -sfn "$(cd "$AUTOPLAY_WORLDS" && pwd)" "$run/worlds3d"
fi
# A fresh save each run, so the hubs' doors and lives start the same way every time.
rm -f "$run/savedata.txt" "$run/autoplay_trace.txt"

cd "$run"
play_hidden 1280x720 --mission "$mission" --autoplay "$script" "$@" > game.log 2>&1
code=$?
cat autoplay_trace.txt 2>/dev/null
grep -E "autoplay|ERROR|exception|Abort" game.log
exit $code
