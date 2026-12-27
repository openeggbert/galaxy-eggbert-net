#!/bin/bash
# Builds the native libraries that FNA calls (SDL3, FNA3D, FAudio): tools/native/build.sh linux-x64|win-x64 [out-dir]
# They go to <out-dir>/<platform> ($FNA_NATIVE_HOME, else ~/deps/fna-native), where the build looks for them. win-x64 is
# cross-compiled with MinGW-w64. For a release the Linux ones are built on an old distribution (Ubuntu 22.04: glibc 2.35).
# FNA with its submodules is taken from $FNA_HOME (else ~/deps/FNA), SDL from $SDL_SOURCE (else ~/deps/SDL3-release, cloned at need).
set -euo pipefail
cd "$(dirname "$0")/../.."
. tools/native/versions.sh
platform="${1:?linux-x64 or win-x64}"
out="$(realpath -m "${2:-${FNA_NATIVE_HOME:-$HOME/deps/fna-native}}")/$platform"
fna="$(realpath "${FNA_HOME:-$HOME/deps/FNA}")"
sdl="$(realpath -m "${SDL_SOURCE:-$HOME/deps/SDL3-release}")"
jobs="${JOBS:-4}"
[[ -d "$sdl" ]] || git clone -q --depth 1 -b "$SDL_VERSION" https://github.com/libsdl-org/SDL "$sdl"
[[ "$(git -C "$fna" describe --tags)" == "$FNA_VERSION" ]] || { echo "$fna is not FNA $FNA_VERSION" >&2; exit 1; }

work="$PWD/build-probe/native-$platform"
common=(-G Ninja -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=ON)
if command -v ccache > /dev/null; then common+=(-DCMAKE_C_COMPILER_LAUNCHER=ccache -DCMAKE_CXX_COMPILER_LAUNCHER=ccache); fi
case "$platform" in
    linux-x64) ;;
    win-x64)
        common+=(-DCMAKE_SYSTEM_NAME=Windows -DCMAKE_SYSTEM_PROCESSOR=x86_64 -DCMAKE_C_COMPILER=x86_64-w64-mingw32-gcc
            -DCMAKE_CXX_COMPILER=x86_64-w64-mingw32-g++ -DCMAKE_RC_COMPILER=x86_64-w64-mingw32-windres
            "-DCMAKE_SHARED_LINKER_FLAGS=-static-libgcc") ;;
    *) echo "unknown platform $platform" >&2; exit 1 ;;
esac

cmake -S "$sdl" -B "$work/sdl" "${common[@]}" -DSDL_SHARED=ON -DSDL_STATIC=OFF -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF \
    -DSDL_INSTALL=ON -DCMAKE_INSTALL_PREFIX="$work/prefix" > /dev/null
cmake --build "$work/sdl" --parallel "$jobs" | tail -1
cmake --install "$work/sdl" > /dev/null
for library in FNA3D FAudio; do
    cmake -S "$fna/lib/$library" -B "$work/$library" "${common[@]}" -DBUILD_SDL3=ON -DSDL3_DIR="$work/prefix/lib/cmake/SDL3" \
        -DCMAKE_PREFIX_PATH="$work/prefix" > /dev/null
    cmake --build "$work/$library" --parallel "$jobs" | tail -1
done

mkdir -p "$out"
if [[ "$platform" == win-x64 ]]; then
    cp "$work/prefix/bin/SDL3.dll" "$work"/FNA3D/*FNA3D.dll "$work"/FAudio/*FAudio.dll "$out/"
    (cd "$out"; for f in lib*.dll; do if [[ -f "$f" ]]; then mv "$f" "${f#lib}"; fi; done)
    x86_64-w64-mingw32-strip --strip-unneeded "$out"/*.dll
else
    cp -L "$work/prefix/lib/libSDL3.so.0" "$work/FNA3D/libFNA3D.so.0" "$work/FAudio/libFAudio.so.0" "$out/"
    strip --strip-unneeded "$out"/*.so.0
fi
printf 'SDL %s\nFNA %s\n' "$SDL_VERSION" "$FNA_VERSION" > "$out/VERSIONS.txt"
ls -la "$out"
