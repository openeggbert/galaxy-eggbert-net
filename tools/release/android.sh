#!/bin/bash
# Builds the Android package: tools/release/android.sh <out.apk> [arm64|x64|all]
# It needs the .NET 10 SDK with the android workload (DOTNET10, else ~/deps/dotnet10/dotnet, else dotnet), the Android SDK
# (ANDROID_HOME) and a JDK 21 (JAVA_HOME). Signed with ANDROID_KEYSTORE, ANDROID_KEY_ALIAS, ANDROID_KEYSTORE_PASSWORD and
# ANDROID_KEY_PASSWORD; without them with the computer's debug key, which is for trying it out only.
set -euo pipefail
cd "$(dirname "$0")/../.."
apk="$(realpath -m "${1:?the file to write}")"
case "${2:-arm64}" in
    arm64) platforms=android-arm64 ;;
    x64) platforms=android-x64 ;;
    all) platforms="android-arm64;android-x64" ;;
    *) echo "unknown processor $2" >&2; exit 1 ;;
esac
dotnet="${DOTNET10:-$HOME/deps/dotnet10/dotnet}"
[[ -x "$dotnet" ]] || dotnet=dotnet
. tools/release/common.sh
export ANDROID_HOME="${ANDROID_HOME:-$HOME/Android/Sdk}"
data="$PWD/build-probe/data/game.zip"
python3 tools/release/data_files.py zip "$data"
papers="$(new_stage android)"
add_papers "$papers" monogame
sign=()
if [[ -n "${ANDROID_KEYSTORE:-}" ]]; then
    # env: keeps the passwords out of the command line and of the log.
    sign=(-p:AndroidKeyStore=true "-p:AndroidSigningKeyStore=$ANDROID_KEYSTORE" "-p:AndroidSigningKeyAlias=$ANDROID_KEY_ALIAS"
        -p:AndroidSigningStorePass=env:ANDROID_KEYSTORE_PASSWORD -p:AndroidSigningKeyPass=env:ANDROID_KEY_PASSWORD)
fi
"$dotnet" publish src/GalaxyEggbert.Android -c Release --nologo -v:minimal "-p:GameDataZip=$data" "-p:GamePapers=$papers" "-p:GalaxyAndroidPlatforms=\"$platforms\"" \
    "-p:AndroidSdkDirectory=$ANDROID_HOME" ${JAVA_HOME:+"-p:JavaSdkDirectory=$JAVA_HOME"} ${BUILD_TIME:+"-p:BuildTime=$BUILD_TIME"} "${sign[@]}"
mkdir -p "$(dirname "$apk")"
cp src/GalaxyEggbert.Android/bin/Release/net10.0-android36.1/publish/*-Signed.apk "$apk"
ls -la "$apk"
