#!/bin/sh
# Compiles the effects (src/GalaxyEggbert.Game/Shaders/*.fx) with the DirectX SDK's fxc in Wine: tools/shaders/build.sh [names...]
# The .fxb files are kept in the repository, so that only a change of a shader needs this. FXC is the compiler, WINEPREFIX a prefix with
# d3dcompiler_43/d3dx9. /Op: no preshaders, which FNA's MojoShader does not always work out right.
FXC=${FXC:-/rv/tmp/samples/_tools/directx-sdk-june-2010/extract/DXSDK/Utilities/bin/x86/fxc.exe}
export WINEPREFIX=${WINEPREFIX:-$HOME/.wine-cna-xna40} WINEDEBUG=-all WINEDLLOVERRIDES="d3dcompiler_43=n;d3d9=b" DISPLAY=
cd "$(dirname "$0")/../../src/GalaxyEggbert.Game/Shaders" || exit 1
failed=0
[ $# -gt 0 ] || set -- $(ls *.fx | sed 's/\.fx$//')
for name in "$@"; do
    if said=$(taskset -c 0-2 wine "$FXC" /nologo /T fx_2_0 /Op /O3 /Fo "$name.fxb" "$name.fx" 2>&1); then
        echo "$name: $(stat -c %s "$name.fxb") bytes$(echo "$said" | grep -c warning | sed 's/^0$//;s/\(.\+\)/, \1 warnings/')"
    else
        failed=1
        echo "$name: FAILED"
        echo "$said" | grep -a "error" | head -8
    fi
done
exit $failed
