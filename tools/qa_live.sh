#!/usr/bin/env bash
# Scripted live run of the game under its own Xvfb display, for visual checks.
#
# Usage: tools/qa_live.sh <out-dir> <steps-file> [game arguments...]
#   e.g. tools/qa_live.sh build-probe/qa-shots/pause steps.txt --mission 999
#
# The game runs from build-probe/qa-run/, whose asset directories are symlinks to the
# repository's Content/, avatars3d/, textures3d/ and worlds3d/: savedata.txt and customworlds/
# are written there, never beside the program.
#
# QA_LIVE_AVATARS=<dir> uses that directory as avatars3d/ (to look at re-exported models before
# they replace the committed ones). QA_LIVE_RUN=<dir> runs from that directory instead of
# build-probe/qa-run/ (its own savedata.txt), so two sessions can run checks at once.
# QA_SOUND=1 lets the game play sound (default: silent, SDL_AUDIODRIVER=dummy).
# QA_LIVE_WORLDS=<dir> uses that directory as worlds3d/ (probe worlds beside symlinks to the
# shipped ones).
#
# Steps, one per line ("#" comments allowed):
#   sleep <seconds>          wait
#   shot <name>              save <out-dir>/<name>.png, cropped to the game window
#   key <keysym...>          press and release (xdotool names: Escape, Up, F3, ...)
#   keydown <keysym> / keyup <keysym>
#   click <x> <y>            left click at window coordinates
#   mousedown <x> <y> / mouseup   hold the left button at window coordinates / let it go
#   move <x> <y>             move the mouse to window coordinates
#   focus                    give the game window the keyboard focus again
#   type <word>              type the word's letters (xdotool type: a typed cheat)
#   resize <w> <h>           resize the game window (QA_LIVE_SCREEN=<w>x<h> enlarges the display,
#                            default 1280x720)
set -u

if [[ $# -lt 2 ]]; then
    sed -n '2,25p' "$0" >&2
    exit 2
fi
. "$(dirname "${BASH_SOURCE[0]}")/game.sh"
out="$(mkdir -p "$1" && cd "$1" && pwd)"
steps="$(realpath "$2")"
shift 2

if [[ -z "${QA_LIVE_INNER:-}" ]]; then
    QA_LIVE_INNER=1 exec xvfb-run -a -s "-screen 0 ${QA_LIVE_SCREEN:-1280x720}x24" "$0" "$out" "$steps" "$@"
fi

run="${QA_LIVE_RUN:-$repo/build-probe/qa-run}"
game_folder "$run"
if [[ -n "${QA_LIVE_AVATARS:-}" ]]; then
    ln -sfn "$(cd "$QA_LIVE_AVATARS" && pwd)" "$run/avatars3d"
fi
if [[ -n "${QA_LIVE_WORLDS:-}" ]]; then
    ln -sfn "$(cd "$QA_LIVE_WORLDS" && pwd)" "$run/worlds3d"
fi

cd "$run"
play "$@" > "$out/game.log" 2>&1 &
shell=$!
# The game itself, not the shell that waits for it: the window and the end of the run are its.
pid=""
for _ in $(seq 50); do
    pid=$(pgrep -P "$shell" dotnet) && break
    sleep 0.1
done
wid=""
for _ in $(seq 100); do
    wid=$(xdotool search --pid "$pid" 2>/dev/null | tail -1)
    [[ -n "$wid" ]] && break
    sleep 0.1
done
[[ -n "$wid" ]] && xdotool windowfocus "$wid" 2>/dev/null
geometry() { xdotool getwindowgeometry --shell "$wid" 2>/dev/null; }

while read -r cmd a b; do
    case "$cmd" in
        sleep) sleep "$a" ;;
        shot)
            eval "$(geometry)"
            import -window root -crop "${WIDTH}x${HEIGHT}+${X}+${Y}" +repage "$out/$a.png" ;;
        key) xdotool key --delay 80 $a ;;
        keydown) xdotool keydown "$a" ;;
        keyup) xdotool keyup "$a" ;;
        click)
            eval "$(geometry)"
            xdotool mousemove $((X + a)) $((Y + b)); sleep 0.2
            xdotool mousedown 1; sleep 0.15; xdotool mouseup 1 ;;
        move)
            eval "$(geometry)"
            xdotool mousemove $((X + a)) $((Y + b)) ;;
        mousedown)
            eval "$(geometry)"
            xdotool mousemove $((X + a)) $((Y + b)); sleep 0.2
            xdotool mousedown 1 ;;
        mouseup) xdotool mouseup 1 ;;
        focus) xdotool windowfocus "$wid" 2>/dev/null ;;
        resize) xdotool windowsize "$wid" "$a" "$b" 2>/dev/null ;;
        type) xdotool type --delay 150 "$a" ;;
        "#"*|"") ;;
        *) echo "qa_live.sh: unknown step '$cmd'" >&2 ;;
    esac
done < "$steps"

kill "$pid" 2>/dev/null
sleep 1
kill -9 "$pid" 2>/dev/null
grep -E "ERROR|exception|Abort" "$out/game.log" && exit 1
exit 0
