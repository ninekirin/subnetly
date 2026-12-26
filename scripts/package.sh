#!/usr/bin/env sh
set -eu
cd "$(dirname "$0")/.."
version=$(dotnet msbuild src/Subnetly/Subnetly.csproj -getProperty:Version | tr -d '\r')
cd "artifacts/$version"
stage=$(mktemp -d .package.XXXXXXXX)
trap 'rm -rf "$stage"' EXIT
for rid in osx-arm64 osx-x64 win-arm64 win-x64 linux-arm64 linux-x64; do
    test -f "$rid/.release-subnetly"
    test -z "$(find "$rid" \( -type l -o -iname '*.subnetly*' -o -iname '*.xlsx' -o -iname '*.log' \) -print -quit)"
    name="Subnetly-$version-$rid.zip"
    case "$rid" in
        osx-*)
            ditto -c -k --sequesterRsrc --keepParent "$rid/Subnetly.app" "$stage/$name"
            ditto -x -k "$stage/$name" "$stage/$rid"
            codesign --verify --deep --strict "$stage/$rid/Subnetly.app";;
        *) (cd "$rid" && zip -q -5 -r "../$stage/$name" . -x '.release-subnetly' '*.DS_Store');;
    esac
    unzip -tq "$stage/$name"
done
(cd "$stage" && shasum -a 256 *.zip > SHA256SUMS)
mv "$stage"/*.zip "$stage/SHA256SUMS" .
touch .packaged-subnetly
