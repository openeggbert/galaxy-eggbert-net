# Building the packages and releasing

## The packages

The version is `VERSION.txt`; what changed is in `CHANGELOG.md`. Each script puts its package together in a new folder under
`build-probe/release/`, which stays there, and never writes over a finished package.

| Command | Makes |
|---|---|
| `tools/release/desktop.sh linux-x64 fna <out>` | `...-linux-x86_64.tar.gz`, `galaxy-eggbert_..._amd64.deb` |
| `tools/release/desktop.sh win-x64 fna <out>` | `...-windows-x86_64.zip`, `...-windows-x86_64-setup.exe` |
| `tools/release/desktop.sh <platform> monogame\|kni <out>` | the archive alone, with the engine in its name |
| `tools/release/android.sh <file.apk> [arm64\|x64\|all]` | the Android package (MonoGame) |
| `tools/release/web.sh fna <out>` | `...-web.zip`: the web page |
| `tools/release/web.sh kni <out>` | `...-web-kni.zip`: the same over KNI (`FAST=1`: without compiling ahead of time, to try things out) |

All can be made on Linux. They need:

- FNA's own libraries: `tools/native/build.sh linux-x64`, `tools/native/build.sh win-x64` (mingw-w64) and `tools/native/web.sh`. They
  go to `~/deps/fna-native`. The Linux ones run on systems with the glibc they were built on or a newer one, so a release's are built on
  Ubuntu 22.04.
- the Windows installer: NSIS (`makensis`, or `MAKENSIS` and `NSISDIR`);
- the web page: the .NET 10 SDK with the workload `wasm-tools` in `~/deps/dotnet10`;
- Android: the same SDK with the workload `android`, the Android SDK (platform 36.1) and a JDK 21.

To try them:

```bash
tools/release/try_linux.sh <package.tar.gz>             # plays the first world's start, compares the pictures
node tools/try_web.mjs <page's folder> --query mission=1  # plays the page in Chrome without a window
```

The Windows package also runs in Wine. An Android emulator needs the package for `x64`.

## Releasing

`.github/workflows/release.yml` makes everything on GitHub.

1. Try it: *Actions, Release, Run workflow*. It publishes nothing; the packages stay with the run for 14 days.
2. In one commit: the version in `VERSION.txt`, its date in `CHANGELOG.md` (`## [0.6.0] — 2027-01-15`), `ApplicationVersion` in
   `src/GalaxyEggbert.Android/GalaxyEggbert.Android.csproj` one higher than in the last release.
3. Push the commit, then `git tag -a v0.6.0 -m "Galaxy Eggbert 0.6.0"` and `git push origin v0.6.0`.

The tag starts the release: it is published when all packages are built, the unit tests pass, and the Linux packages and the web pages
play. A version with a hyphen (`0.7.0-rc.1`) is marked as a pre-release. `tools/release/check_metadata.sh v0.6.0` checks the tag here
before it is pushed.

### The Android key

A telephone installs an update only when it is signed with the key of the version before. The workflow takes it from the repository's
secrets, and a tag without them publishes nothing (a trial run signs with a debug key):

| Secret | |
|---|---|
| `ANDROID_KEYSTORE_BASE64` | the key store: `base64 -w0 file.keystore` |
| `ANDROID_KEYSTORE_PASSWORD` | its password |
| `ANDROID_KEY_ALIAS` | the key's name in it |
| `ANDROID_KEY_PASSWORD` | the key's password |
