#!/bin/bash
# Is everything ready for a release? tools/release/check_metadata.sh [vX.Y.Z]
# With a tag, the working copy must be the tag's: the tag is annotated and named after VERSION.txt, CHANGELOG.md gives the version its
# date, and Android's ApplicationVersion is higher than in the release before. Without one (a dry run) only the version's form and its
# part of CHANGELOG.md are looked at. It prints version= and prerelease=, for GitHub's jobs too.
set -euo pipefail
cd "$(dirname "$0")/../.."
tag="${1:-}"
fail() { echo "release: $*" >&2; exit 1; }
android=src/GalaxyEggbert.Android/GalaxyEggbert.Android.csproj
code() { sed -nE 's:.*<ApplicationVersion>([0-9]+)</ApplicationVersion>.*:\1:p'; }

version="$(tr -d '\r\n' < VERSION.txt)"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]] || fail "VERSION.txt is not a version: $version"
heading="$(grep -F "## [$version] — " CHANGELOG.md)" || fail "CHANGELOG.md has no part for $version"
[[ "$(code < "$android")" =~ ^[0-9]+$ ]] || fail "no ApplicationVersion in $android"
if [[ -n "$tag" ]]; then
    [[ "$tag" == "v$version" ]] || fail "the tag $tag is not v$version (VERSION.txt)"
    [[ "$(git cat-file -t "refs/tags/$tag")" == tag ]] || fail "$tag must be an annotated tag: git tag -a $tag"
    [[ "$(git rev-parse "refs/tags/$tag^{commit}")" == "$(git rev-parse HEAD)" ]] || fail "the working copy is not at $tag"
    [[ "$heading" =~ —\ [0-9]{4}-[0-9]{2}-[0-9]{2}$ ]] || fail "CHANGELOG.md gives $version no date: $heading"
    before="$(git describe --tags --abbrev=0 --match 'v*' HEAD^ 2> /dev/null || true)"
    if [[ -n "$before" ]]; then
        old="$(git show "$before:$android" | code)"
        (( $(code < "$android") > old )) || fail "Android's ApplicationVersion must be higher than $old of $before"
    fi
fi
prerelease=false
if [[ "$version" == *-* ]]; then prerelease=true; fi
printf 'version=%s\nprerelease=%s\n' "$version" "$prerelease" | tee -a "${GITHUB_OUTPUT:-/dev/null}"
