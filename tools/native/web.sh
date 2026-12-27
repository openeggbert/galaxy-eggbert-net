#!/bin/bash
# Builds the libraries that FNA calls (SDL3, FNA3D, FAudio) for the web page: tools/native/web.sh [out-dir]
# They go to <out-dir>/browser-wasm ($FNA_NATIVE_HOME, else ~/deps/fna-native) as .a files, which .NET links into the page's program.
# The compiler is the Emscripten of the .NET SDK's wasm-tools workload (DOTNET10_HOME, else ~/deps/dotnet10): another one's libraries do
# not fit to .NET's. How it is done is from https://github.com/r58Playz/FNA-WASM-Build; nothing of it is copied.
set -euo pipefail
cd "$(dirname "$0")/../.."
. tools/native/versions.sh
out="$(realpath -m "${1:-${FNA_NATIVE_HOME:-$HOME/deps/fna-native}}")/browser-wasm"
fna="$(realpath "${FNA_HOME:-$HOME/deps/FNA}")"
sdl="$(realpath -m "${SDL_SOURCE:-$HOME/deps/SDL3-release}")"
jobs="${JOBS:-4}"
[[ -d "$sdl" ]] || git clone -q --depth 1 -b "$SDL_VERSION" https://github.com/libsdl-org/SDL "$sdl"
[[ "$(git -C "$fna" describe --tags)" == "$FNA_VERSION" ]] || { echo "$fna is not FNA $FNA_VERSION" >&2; exit 1; }

pack() {
    local found
    found=("${DOTNET10_HOME:-$HOME/deps/dotnet10}"/packs/Microsoft.NET.Runtime.Emscripten.*."$1".linux-x64/*/tools)
    [[ -d "${found[-1]}" ]] || { echo "no Emscripten: dotnet workload install wasm-tools" >&2; exit 1; }
    echo "${found[-1]}"
}
tools="$(pack Sdk)"
work="$PWD/build-probe/native-web"
mkdir -p "$work"
# The packs are not to be written into: Emscripten builds what it lacks into its cache.
if [[ ! -d "$work/cache" ]]; then cp -r "$(pack Cache)/emscripten/cache" "$work/cache"; fi
export EM_CACHE="$work/cache" EM_FROZEN_CACHE= EM_CONFIG="$work/emscripten.config"
cat > "$EM_CONFIG" <<CONFIG
LLVM_ROOT = '$tools/bin'
BINARYEN_ROOT = '$tools'
NODE_JS = '$(command -v node)'
CONFIG
common=(-G Ninja -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF "-DCMAKE_TOOLCHAIN_FILE=$tools/emscripten/cmake/Modules/Platform/Emscripten.cmake")
if command -v ccache > /dev/null; then common+=(-DCMAKE_C_COMPILER_LAUNCHER=ccache); fi

cmake -S "$sdl" -B "$work/sdl" "${common[@]}" -DSDL_SHARED=OFF -DSDL_STATIC=ON -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF -DSDL_PTHREADS=OFF \
    -DSDL_INSTALL=ON -DCMAKE_INSTALL_PREFIX="$work/prefix" > /dev/null
cmake --build "$work/sdl" --parallel "$jobs" | tail -1
cmake --install "$work/sdl" > /dev/null
for library in FNA3D FAudio; do
    cmake -S "$fna/lib/$library" -B "$work/$library" "${common[@]}" -DBUILD_SDL3=ON "-DSDL3_INCLUDE_DIRS=$work/prefix/include" \
        "-DSDL3_LIBRARIES=$work/prefix/lib/libSDL3.a" > /dev/null
    cmake --build "$work/$library" --parallel "$jobs" | tail -1
done
mkdir -p "$out"
# .NET finds a library by the file's name: DllImport("FNA3D") is FNA3D.a.
cp "$work/prefix/lib/libSDL3.a" "$out/SDL3.a"
cp "$work/FNA3D/libFNA3D.a" "$out/FNA3D.a"
cp "$work/FNA3D/libmojoshader.a" "$out/mojoshader.a"
cp "$work/FAudio/libFAudio.a" "$out/FAudio.a"
printf 'SDL %s\nFNA %s\n' "$SDL_VERSION" "$FNA_VERSION" > "$out/VERSIONS.txt"
ls -la "$out"
