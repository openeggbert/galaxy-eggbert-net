# What the package makers have in common; they source it from the repository's folder.
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1 DOTNET_PROCESSOR_COUNT="${JOBS:-4}"
version="$(tr -d '[:space:]' < VERSION.txt)"
# Every package of a release shows its commit's time, not the time of its own build, and its files carry it too.
export SOURCE_DATE_EPOCH="${SOURCE_DATE_EPOCH:-$(git show -s --format=%ct HEAD)}"
export BUILD_TIME="${BUILD_TIME:-$(date -u -d "@$SOURCE_DATE_EPOCH" +%Y-%m-%dT%H:%M:%SZ)}"

# new_stage <name>: a new empty folder to put a package together in. It stays there afterwards.
new_stage() {
    mkdir -p "$PWD/build-probe/release"
    mktemp -d "$PWD/build-probe/release/$1.XXXXXX"
}

# not_yet <file>: a finished package is not written over.
not_yet() {
    if [[ -e "$1" ]]; then echo "$1 is there already" >&2; exit 1; fi
}

# add_papers <folder> <fna|monogame|kni> [readme]: the licences and the texts for the player.
add_papers() {
    local folder="$1" engine="$2" library
    mkdir -p "$folder/licenses"
    cp LICENSE LICENSE-EXCEPTION.md CHANGELOG.md packaging/THIRD_PARTY.txt "$folder/"
    cp LICENSES/{cna-engine,dotnet,dotnet-third-party}.txt "$folder/licenses/"
    if [[ -n "${3:-}" ]]; then cp "$3" "$folder/README.md"; fi
    case "$engine" in
        fna)
            local fna="${FNA_HOME:-$HOME/deps/FNA}"
            cp "$fna/licenses/LICENSE" "$folder/licenses/FNA.txt"
            for library in FNA3D FAudio SDL3-CS; do cp "$fna/lib/$library/LICENSE" "$folder/licenses/$library.txt"; done
            cp "${SDL_SOURCE:-$HOME/deps/SDL3-release}/LICENSE.txt" "$folder/licenses/SDL3.txt" ;;
        *) cp LICENSES/{"$engine",sdl2,openal-soft}.txt "$folder/licenses/" ;;
    esac
}
