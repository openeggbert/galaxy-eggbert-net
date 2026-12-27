#!/bin/bash
# Compiles the effects (src/GalaxyEggbert.Game/Shaders/*.fx) in Wine: tools/shaders/build.sh [fna|mgfx] [names...]
#   fna   .fxb for FNA, with the DirectX SDK's fxc. FXC is the compiler, FXC_PREFIX a prefix with d3dcompiler_43/d3dx9.
#         /Op: no preshaders, which FNA's MojoShader does not always work out right.
#   mgfx  .mgfx for MonoGame and KNI (also Android and the web), with MonoGame's own mgfxc. MGFXC_PREFIX is a prefix with
#         C:\dotnet (Microsoft's .NET 8 for Windows and d3dcompiler_47.dll) and C:\mgfxc (the package dotnet-mgfxc 3.8.4.1: KNI does not read what later ones write).
# Neither word: both. The results are kept in the repository, so that only a change of a shader needs this.
self="$(realpath "$0")"
cd "$(dirname "$0")/../../src/GalaxyEggbert.Game/Shaders" || exit 1
if [ "${1:-}" = --one ]; then one="$2 $3"; set -- "$3"; fi
kinds="fna mgfx"
case "${1:-}" in fna|mgfx) kinds="$1"; shift ;; esac
[ $# -gt 0 ] || set -- $(ls *.fx | sed 's/\.fx$//')
export FXC="${FXC:-/rv/tmp/samples/_tools/directx-sdk-june-2010/extract/DXSDK/Utilities/bin/x86/fxc.exe}"
export FXC_PREFIX="${FXC_PREFIX:-$HOME/.wine-cna-xna40}" MGFXC_PREFIX="${MGFXC_PREFIX:-$HOME/deps/wineprefix-mgfxc}" WINEDEBUG=-all

compile() { # kind name
    local said out
    if [ "$1" = fna ]; then
        out="$2.fxb"
        said=$(WINEPREFIX="$FXC_PREFIX" WINEDLLOVERRIDES="d3dcompiler_43=n;d3d9=b" DISPLAY= \
            wine "$FXC" /nologo /T fx_2_0 /Op /O3 /Fo "$out" "$2.fx" 2>&1)
    else
        out="$2.mgfx"
        said=$(WINEPREFIX="$MGFXC_PREFIX" WINEARCH=win64 WINEDLLOVERRIDES="d3dcompiler_47=n" \
            wine 'C:\dotnet\dotnet.exe' 'C:\mgfxc\tools\net8.0\any\mgfxc.dll' "$2.fx" "$out" /Profile:OpenGL 2>&1)
    fi
    if [ $? -eq 0 ]; then echo "$out: $(stat -c %s "$out") bytes"; return; fi
    echo "$out: FAILED"
    echo "$said" | tr -d '\r' | grep -a "error" | head -8
    return 1
}
if [ -n "${one:-}" ]; then compile $one; exit; fi
case "$kinds" in *mgfx*) python3 ../../../tools/shaders/samplers.py ;; esac
# (xvfb-run is a sh script: a function exported from here would not get through it.)
for kind in $kinds; do printf "$kind %s\n" "$@"; done |
    xvfb-run -a taskset -c 0-3 xargs -P 4 -L 1 "$self" --one || exit 1
case "$kinds" in *mgfx*) python3 ../../../tools/shaders/fit_mgfx.py && python3 ../../../tools/shaders/check_mgfx.py ;; esac
