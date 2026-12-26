#!/usr/bin/env bash
# Two to four machines' network game on this one: one instance of the built game per script, each on
# its own private display and silent; they find each other on the local network, join, get ready and
# start (the GALAXY_NET_TEST hooks), then play their --autoplay scripts in real time. The first script
# is the host's (Ann, yellow), the others join in order (Ben orange, Cid blue, Dan green). Passes when
# every script passes, each saw every other, each line of the NET_EXPECT file is found, and the world
# hashes, when the scripts write them, are the same.
#
#   tools/net_players.sh <host-script> <join-script>...     one game (scripts: the original's tools/autoplay/net/)
#   tools/net_players.sh all [name...]                      the original's scenarios, or those named
#
# NET_OUT=<dir> the logs and traces (run/net by default); NET_EXPECT=<file> lines "Name: extended regex".
# NET_LIVES, NET_WORLD, NET_SECONDS (a time limit), NET_CUSTOM=<file.vwr> (a world of the host's editor),
# NET_LOSS=<0-1> and NET_LATENCY=<ms> (a bad network), NET_TIMEOUT=<s> (240), NET_REJOIN="<seconds> <script>"
# (the last player starts again that long after): as the original's tools/net_players.sh.
set -u
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
assets="$(cd "${GALAXY_ASSETS:-$root/../galaxy-eggbert}" && pwd)"
scripts_dir="$assets/tools/autoplay/net"
game="$root/src/GalaxyEggbert.Game/bin/Release/net8.0/GalaxyEggbert.dll"

if [[ "${1:-}" == all ]]; then
    shift
    wanted=("$@")
    [[ ${#wanted[@]} -gt 0 ]] || wanted=(bomb laid shot vehicle cloud rematch three four time watch custom rejoin)
    failed=()
    for name in "${wanted[@]}"; do
        (
            export NET_OUT="$root/run/net/$name"
            [[ -f "$scripts_dir/$name.expect" ]] && export NET_EXPECT="$scripts_dir/$name.expect"
            players=(host join)
            case $name in
                bomb) export NET_LIVES=1 ;;
                cloud) export NET_WORLD=205 ;;
                rematch) export NET_WORLD=205 NET_LIVES=0 ;;
                three | watch) export NET_LIVES=0; players=(ann ben cid) ;;
                four) export NET_LIVES=0; players=(ann ben cid dan) ;;
                time) export NET_SECONDS=40; players=(ann ben cid) ;;
                custom) export NET_CUSTOM="$assets/worlds3d/world011.vwr" ;;
                rejoin) export NET_TIMEOUT=360 NET_REJOIN="70 $scripts_dir/rejoin_cid2.txt"; players=(ann ben cid) ;;
                soak) export NET_TIMEOUT=780; players=(ann ben cid dan) ;;
            esac
            files=()
            for p in "${players[@]}"; do files+=("$scripts_dir/${name}_$p.txt"); done
            "${BASH_SOURCE[0]}" "${files[@]}"
        ) > "$root/run/net-$name.txt" 2>&1 && echo "$name: PASS" || { echo "$name: FAIL"; grep FAIL "$root/run/net-$name.txt"; failed+=("$name"); }
    done
    [[ ${#failed[@]} == 0 ]]
    exit
fi
if [[ $# -lt 2 || $# -gt 4 ]]; then
    sed -n '2,18p' "$0" >&2
    exit 2
fi
names=(Ann Ben Cid Dan)
scripts=()
for s in "$@"; do scripts+=("$(realpath "$s")"); done
count=${#scripts[@]}
out="${NET_OUT:-$root/run/net/game}"
mkdir -p "$out"
rm -f "$out"/*.rc "$out"/*.log "$out"/*.trace

run() { # <name> <mode> <script> [log name]
    local dir="$root/run/net/player-$1" log="${4:-$1}"
    mkdir -p "$dir"
    for d in Content avatars3d textures3d worlds3d; do ln -sfn "$assets/$d" "$dir/$d"; done
    (
        cd "$dir"
        env GALAXY_USER_DIR="$dir" GALAXY_NET_TEST="$2" GALAXY_NET_NAME="$1" GALAXY_NET_PLAYERS="$count" \
            ${NET_LIVES:+GALAXY_NET_LIVES=$NET_LIVES} ${NET_WORLD:+GALAXY_NET_WORLD=$NET_WORLD} \
            ${NET_LOSS:+GALAXY_NET_LOSS=$NET_LOSS} ${NET_LATENCY:+GALAXY_NET_LATENCY=$NET_LATENCY} \
            ${NET_SECONDS:+GALAXY_NET_SECONDS=$NET_SECONDS} ${NET_CUSTOM:+GALAXY_NET_CUSTOM=$NET_CUSTOM} \
            AUTOPLAY_REALTIME=1 SDL_AUDIODRIVER=dummy SDL_VIDEODRIVER=x11 FNA3D_FORCE_DRIVER=OpenGL LP_NUM_THREADS=2 \
            timeout "${NET_TIMEOUT:-240}" xvfb-run -a -s "-screen 0 800x600x24" dotnet "$game" --autoplay "$3" \
            > "$out/$log.log" 2>&1
        echo $? > "$out/$log.rc"
        cp -f autoplay_trace.txt "$out/$log.trace" 2>/dev/null
    )
}

for ((i = 0; i < count; ++i)); do
    run "${names[$i]}" "$([[ $i == 0 ]] && echo host || echo join)" "${scripts[$i]}" &
    # The lobby's places in this order: the next starts once this one hosts or has said hello.
    sign=$([[ $i == 0 ]] && echo "${names[0]} (0) joined" || echo "hello sent to the host")
    for ((t = 0; t < 600; ++t)); do
        grep -aq "multiplayer: $sign" "$out/${names[$i]}.log" 2>/dev/null && break
        sleep 0.1
    done
    sleep 1
done
logs=("${names[@]:0:$count}")
if [[ -n "${NET_REJOIN:-}" ]]; then
    read -r delay again <<< "$NET_REJOIN"
    last=${names[$((count - 1))]}
    ( sleep "$delay"; run "$last" join "$(realpath "$again")" "${last}2" ) &
    logs+=("${last}2")
fi
wait

status=0
fail() { echo "FAIL: $*"; status=1; }
hashes=()
for who in "${logs[@]}"; do
    rc=$(cat "$out/$who.rc" 2>/dev/null || echo 1)
    [[ "$rc" == 0 ]] || fail "$who's script (exit $rc), $out/$who.log"
    for ((j = 0; j < count; ++j)); do
        other=${names[$j]}
        [[ $other == "${who%2}" ]] && continue
        grep -aq "multiplayer: $other seen at" "$out/$who.log" || fail "$who never saw $other"
    done
    grep -a "multiplayer: " "$out/$who.log" | sed "s/^GalaxyEggbertCNA: multiplayer: /$who: /"
    h=$(grep -a "multiplayer: world hash" "$out/$who.log" | tail -1 | sed 's/.*world hash \([0-9a-f]*\).*/\1/')
    [[ -n "$h" ]] && hashes+=("$who=$h")
done
if [[ ${#hashes[@]} -gt 0 ]]; then
    if [[ $(printf '%s\n' "${hashes[@]}" | sed 's/.*=//' | sort -u | wc -l) != 1 ]]; then fail "the worlds differ: ${hashes[*]}"
    elif [[ ${#hashes[@]} -lt 2 ]]; then fail "one world hash only (${hashes[*]}): nothing to compare"
    else echo "the worlds agree: ${hashes[*]}"
    fi
fi
if [[ -n "${NET_EXPECT:-}" ]]; then
    while IFS= read -r line; do
        [[ -z "$line" || "$line" == \#* ]] && continue
        grep -aEq "${line#*: }" "$out/${line%%: *}.log" 2>/dev/null || fail "not in ${line%%: *}'s log: ${line#*: }"
    done < "$NET_EXPECT"
fi
[[ $status == 0 ]] && echo "PASS: the network game of $count"
exit $status
