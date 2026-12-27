#!/bin/bash
# Makes the web page: tools/release/web.sh <fna|kni> <out-folder>
#   GalaxyEggbert-<version>-web.zip: to be unpacked on any web server; index.html starts the game. The one over KNI is ...-web-kni.zip.
#   FNA's needs the libraries of tools/native/web.sh and works only compiled ahead of time.
# It needs the .NET 10 SDK with the wasm-tools workload (DOTNET10, else ~/deps/dotnet10/dotnet, else dotnet). FAST=1 leaves the
# compilation ahead of time out: quick to build, slow to play. The page itself stays in build-probe/release/.
set -euo pipefail
cd "$(dirname "$0")/../.."
. tools/release/common.sh
engine="${1:?fna or kni}"
mkdir -p "${2:?the folder for the package}"
out="$(realpath "$2")"
case "$engine" in
    kni) project=GalaxyEggbert.Web name="GalaxyEggbert-$version-web-kni" ;;
    fna) project=GalaxyEggbert.WebFna name="GalaxyEggbert-$version-web" ;;
    *) echo "unknown engine $engine" >&2; exit 1 ;;
esac
not_yet "$out/$name.zip"
dotnet="${DOTNET10:-$HOME/deps/dotnet10/dotnet}"
[[ -x "$dotnet" ]] || dotnet=dotnet
aot=true
if [[ "${FAST:-}" == 1 ]]; then aot=false; fi

stage="$(new_stage "web-$engine")"
"$dotnet" publish "src/$project" -c Release --nologo -v:minimal -o "$stage/publish" "-p:BuildTime=$BUILD_TIME" "-p:RunAOTCompilation=$aot" -p:DebugType=none \
    ${FNA_HOME:+"-p:FnaHome=$FNA_HOME"} ${FNA_NATIVE_HOME:+"-p:FnaNativeHome=$FNA_NATIVE_HOME"}
page="$stage/$name"
mv "$stage/publish/wwwroot" "$page"
if [[ "$engine" == fna ]]; then cp src/GalaxyEggbert.Web/wwwroot/{galaxy.js,page.css,icon.png} "$page/"; fi
python3 tools/release/data_files.py tar "$page/game.tar.gz"
# The music is not in it: the page takes a piece from the server when the game plays it.
mkdir -p "$page/Content/music"
git ls-files -z 'Content/music/*.ogg' | xargs -0 cp -t "$page/Content/music"
add_papers "$page" "$engine" packaging/README-web.md
find "$stage" -exec touch -h -d "@$SOURCE_DATE_EPOCH" {} +
(cd "$stage" && find "$name" -type f | LC_ALL=C sort | zip -X -q -6 -n .gz:.ogg:.png "$out/$name.zip" -@)
echo "The page is in $page"
ls -la "$out/$name.zip"
