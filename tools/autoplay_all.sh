#!/usr/bin/env bash
# Replays every playthrough in tools/autoplay/ (worldNNN.txt plays mission NNN) and prints one
# line per mission; the exit code is 1 if any failed. A script whose first line says BLOCKED is
# listed and skipped. Run after an engine or world change that could touch gameplay.
#
# Usage: tools/autoplay_all.sh [worldNNN ...]
#   e.g. tools/autoplay_all.sh world011 world121
#   AUTOPLAY_JOBS=N  played at once (default 3)
#
# Each run goes through tools/autoplay.sh, with its own Xvfb display and a fresh save, in a folder of its
# job: AUTOPLAY_RUN-N, build-probe/autoplay-run-N by default.
set -u

. "$(dirname "${BASH_SOURCE[0]}")/game.sh"
names=("$@")
if [[ $# -eq 0 ]]; then
    for s in "$repo"/tools/autoplay/world[0-9][0-9][0-9].txt; do names+=("$(basename "$s" .txt)"); done
fi
jobs="${AUTOPLAY_JOBS:-3}"
base="${AUTOPLAY_RUN:-$repo/build-probe/autoplay-run}"
taken="$(mktemp -d)" # a folder per mission somebody plays: mkdir hands each out once
trap 'rm -rf "$taken"' EXIT

play_one() { # <name> <run folder>
    local script="$repo/tools/autoplay/$1.txt" result
    if head -1 "$script" | grep -q BLOCKED; then
        printf '%-10s blocked (see its header)\n' "$1"
        return 0
    fi
    result="$(AUTOPLAY_RUN="$2" "$repo/tools/autoplay.sh" "$script" "$((10#${1#world}))" 2>&1 |
              grep -E 'autoplay (passed|FAILED)|FAIL ' | tail -2)"
    if grep -q 'autoplay passed' <<< "$result"; then
        printf '%-10s passed  %s\n' "$1" "$(grep -o 'after [0-9]* ticks' <<< "$result")"
    else
        printf '%-10s FAILED  %s\n' "$1" "$(head -1 <<< "$result")"
        return 1
    fi
}

workers=()
for ((job = 1; job <= jobs; ++job)); do
    (
        failed=0
        for name in "${names[@]}"; do
            mkdir "$taken/$name" 2>/dev/null || continue
            play_one "$name" "$base-$job" || failed=1
        done
        exit $failed
    ) &
    workers+=($!)
done
failed=0
for worker in "${workers[@]}"; do wait "$worker" || failed=1; done
exit $failed
