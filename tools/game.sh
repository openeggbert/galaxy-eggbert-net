# Sourced by the scripts that start the built game (not run by itself):
#   . "$(dirname "${BASH_SOURCE[0]}")/game.sh"
# gives $repo, the repository; $game, the program (GALAXY_GAME=<GalaxyEggbert.dll> for another build);
# game_folder <dir>, a folder to run it from; and play, which starts it there.
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
game="$(realpath -m "${GALAXY_GAME:-$repo/src/GalaxyEggbert.Game/bin/Release/net8.0/GalaxyEggbert.dll}")"
if [[ ! -f "$game" ]]; then
    echo "$game is not built: tools/dotnet3.sh build src/GalaxyEggbert.Game -c Release" >&2
    exit 2
fi

# Makes <dir> a folder the game can run from: links to the repository's pictures, models, sounds and
# worlds. What the game writes (savedata.txt, resume.txt, customworlds/) stays in it: GALAXY_USER_DIR is
# the folder, not the player's own one.
game_folder() {
    mkdir -p "$1"
    local d
    for d in Content avatars3d textures3d worlds3d; do ln -sfn "$repo/$d" "$1/$d"; done
    GALAXY_USER_DIR="$(cd "$1" && pwd)"
    export GALAXY_USER_DIR
}

# Starts a program silently unless QA_SOUND=1 (a scripted run would otherwise play through the speakers).
_quiet() {
    local audio=dummy
    [[ "${QA_SOUND:-}" == 1 ]] && audio="${SDL_AUDIODRIVER:-}"
    SDL_AUDIODRIVER="$audio" SDL_VIDEODRIVER=x11 FNA3D_FORCE_DRIVER="${FNA3D_FORCE_DRIVER:-OpenGL}" \
        LP_NUM_THREADS="${LP_NUM_THREADS:-2}" "$@"
}

# The game on the present display: play [the game's options].
play() { _quiet dotnet "$game" "$@"; }

# The game on a display of its own of the given size: play_hidden 1280x720 [the game's options].
play_hidden() {
    local size="$1"
    shift
    _quiet xvfb-run -a -s "-screen 0 ${size}x24" dotnet "$game" "$@"
}
