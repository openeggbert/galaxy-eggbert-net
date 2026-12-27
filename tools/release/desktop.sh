#!/bin/bash
# Makes the packages for a computer: tools/release/desktop.sh <linux-x64|win-x64> <fna|monogame|kni> <out-folder>
#   linux-x64: GalaxyEggbert-<version>-linux-x86_64.tar.gz and, with FNA, galaxy-eggbert_<version>_amd64.deb
#   win-x64:   GalaxyEggbert-<version>-windows-x86_64.zip and, with FNA, ...-setup.exe (NSIS's makensis: MAKENSIS, NSISDIR)
# The other engines' packages have the engine in their names. .NET is inside, nothing needs installing. FNA's native libraries
# are those that tools/native/build.sh made. The folder it works in stays in build-probe/release/ (200 MB).
set -euo pipefail
cd "$(dirname "$0")/../.."
. tools/release/common.sh
platform="${1:?linux-x64 or win-x64}"
engine="${2:?fna, monogame or kni}"
mkdir -p "${3:?the folder for the packages}"
out="$(realpath "$3")"
case "$engine" in
    fna) project=GalaxyEggbert.Game suffix="" ;;
    monogame) project=GalaxyEggbert.MonoGame suffix=-monogame ;;
    kni) project=GalaxyEggbert.Kni suffix=-kni ;;
    *) echo "unknown engine $engine" >&2; exit 1 ;;
esac
case "$platform" in
    linux-x64) name="GalaxyEggbert-$version-linux-x86_64$suffix" file="$out/$name.tar.gz" readme=packaging/README-linux.md ;;
    win-x64) name="GalaxyEggbert-$version-windows-x86_64$suffix" file="$out/$name.zip" readme=packaging/README-windows.md ;;
    *) echo "unknown platform $platform" >&2; exit 1 ;;
esac
setup="$out/$name-setup.exe"
deb="$out/galaxy-eggbert_${version}_amd64.deb"
not_yet "$file"
if [[ "$engine" == fna ]]; then if [[ "$platform" == win-x64 ]]; then not_yet "$setup"; else not_yet "$deb"; fi; fi

stage="$(new_stage "$platform-$engine")"
game="$stage/$name"
dotnet publish "src/$project" -c Release -r "$platform" --self-contained --nologo -v:quiet -o "$game" \
    -p:DebugType=none -p:DebugSymbols=false "-p:BuildTime=$BUILD_TIME" ${FNA_HOME:+"-p:FnaHome=$FNA_HOME"} ${FNA_NATIVE_HOME:+"-p:FnaNativeHome=$FNA_NATIVE_HOME"}
python3 tools/release/data_files.py copy "$game"
add_papers "$game" "$engine" "$readme"
find "$game" -type d -exec chmod 755 {} +
find "$game" -type f -exec chmod 644 {} +
if [[ "$platform" == linux-x64 ]]; then chmod 755 "$game/GalaxyEggbert"; fi
find "$stage" -exec touch -h -d "@$SOURCE_DATE_EPOCH" {} +

if [[ "$platform" == win-x64 ]]; then
    (cd "$stage" && find "$name" -type f | LC_ALL=C sort | zip -X -q -6 "$file" -@)
    if [[ "$engine" == fna ]]; then python3 tools/release/windows_setup.py "$game" "$setup"; fi
else
    tar -C "$stage" --sort=name --owner=0 --group=0 --numeric-owner -cf - "$name" | gzip -n -6 > "$file"
    if [[ "$engine" == fna ]]; then
        root="$stage/deb"
        mkdir -p "$root/opt" "$root/usr/bin" "$root/usr/share/applications" "$root/usr/share/icons/hicolor/192x192/apps" \
            "$root/usr/share/doc/galaxy-eggbert" "$root/DEBIAN"
        mv "$game" "$root/opt/galaxy-eggbert"
        ln -s /opt/galaxy-eggbert/GalaxyEggbert "$root/usr/bin/galaxy-eggbert"
        cp packaging/galaxy-eggbert.desktop "$root/usr/share/applications/"
        cp packaging/icon.png "$root/usr/share/icons/hicolor/192x192/apps/galaxy-eggbert.png"
        cp packaging/THIRD_PARTY.txt "$root/usr/share/doc/galaxy-eggbert/copyright"
        # Debian's versions put a pre-release before the release with a tilde: 1.0.0~rc.1.
        cat > "$root/DEBIAN/control" <<CONTROL
Package: galaxy-eggbert
Version: ${version/-/\~}
Architecture: amd64
Maintainer: The openeggbert project <noreply@github.com>
Installed-Size: $(du -sk --apparent-size "$root" | cut -f1)
Depends: libc6 (>= 2.35), libgcc-s1, libstdc++6, libgl1
Recommends: libx11-6, libxext6, libxcursor1, libxi6, libxrandr2, libxkbcommon0, libasound2 | libasound2t64 | libpulse0
Section: games
Priority: optional
Homepage: https://galaxyeggbert.com
Description: 3D remake of the platform game Speedy Blupi
 The whole campaign, a world editor, demos and a network game for two to four
 players on a local network. .NET is inside the package.
CONTROL
        find "$root/usr" "$root/DEBIAN" -type f -exec chmod 644 {} +
        find "$root" -type d -exec chmod 755 {} +
        dpkg-deb --root-owner-group -Zxz -z6 --build "$root" "$deb" > /dev/null
    fi
fi
ls -la "$out" | grep -F "$version"
