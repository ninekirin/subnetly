#!/usr/bin/env sh
set -eu
cd "$(dirname "$0")/.."
if [ "$#" -eq 0 ]; then set -- osx-arm64 osx-x64 win-arm64 win-x64 linux-arm64 linux-x64; fi
for rid do
    case "$rid" in
        osx-arm64|osx-x64|win-arm64|win-x64|linux-arm64|linux-x64) ;;
        *) exit 2 ;;
    esac
done

version=$(dotnet msbuild src/Subnetly/Subnetly.csproj -getProperty:Version | tr -d '\r')
case "$version" in ''|.*|*[!0-9a-zA-Z.+-]*) exit 2 ;; esac
mkdir -p artifacts
stage=$(mktemp -d artifacts/.publish.XXXXXXXX)
trap 'if [ -d "$stage/previous" ] && [ ! -e "$dest" ]; then mv "$stage/previous" "$dest" || exit 1; fi; rm -rf "$stage"' EXIT
trap 'exit 1' HUP INT TERM

# Finish all requested builds before replacing any installed output.
for rid do
    out="$stage/$rid"
    case "$rid" in
        osx-*)
            mkdir -p "$out/Subnetly.app/Contents/Resources"
            cp scripts/Info.plist "$out/Subnetly.app/Contents/"
            cp src/Subnetly/Assets/Subnetly.icns "$out/Subnetly.app/Contents/Resources/"
            awk -F '|' '
                NR == 1 { for(i=2;i<=NF;i++) lang[i]=$i }
                $1 == "NetworkPermission" { for(i=2;i<=NF;i++) print lang[i] "|" $i }
            ' src/Subnetly/Resources/strings.txt | while IFS="|" read -r locale message; do
                loc="$out/Subnetly.app/Contents/Resources/$locale.lproj"
                mkdir -p "$loc"
                printf '"NSLocalNetworkUsageDescription" = "%s";\n' "$message" > "$loc/InfoPlist.strings"
            done
            out="$out/Subnetly.app/Contents/MacOS";;
    esac
    dotnet publish src/Subnetly -c Release -r "$rid" --self-contained true -p:DebugType=None -o "$out"
    test -s "$out/Subnetly.dll"
    case "$rid" in
        win-*) test -s "$out/Subnetly.exe";;
        linux-*)
            cp scripts/register-subnetly.sh "$out/"
            chmod +x "$out/Subnetly" "$out/register-subnetly.sh";;
        *) chmod +x "$out/Subnetly";;
    esac
    if [ "$(uname)" = Darwin ]; then
        case "$rid" in osx-*)
            scripts/sign-macos.sh "$stage/$rid/Subnetly.app";;
        esac
    fi
    touch "$stage/$rid/.release-subnetly"
done

target="artifacts/$version"
test ! -L "$target"
mkdir -p "$target"
for rid do
    dest="$target/$rid"
    if [ -e "$dest" ]; then
        test ! -L "$dest"
        test -z "$(find "$dest" -iname '*.subnetly*' -print -quit)"
        mv "$dest" "$stage/previous"
    fi
    if ! mv "$stage/$rid" "$dest"; then
        if [ -d "$stage/previous" ]; then mv "$stage/previous" "$dest"; fi
        exit 1
    fi
    rm -rf "$stage/previous"
    # Only prune this platform in older, script-managed releases.
    for old in artifacts/[0-9]*; do
        [ "$old" != "$target" ] && [ ! -L "$old" ] && [ ! -L "$old/$rid" ] || continue
        [ -f "$old/$rid/.release-subnetly" ] || continue
        [ -z "$(find "$old/$rid" -iname '*.subnetly*' -print -quit)" ] || continue
        # A running app may still need to load assemblies from its bundle.
        if ! { [ -d "$old/$rid/Subnetly.app" ] &&
            ps -Aww -o comm= | grep -Fxq "$PWD/$old/$rid/Subnetly.app/Contents/MacOS/Subnetly"; }; then
            rm -rf "$old/$rid"
        fi
        if [ -f "$old/.packaged-subnetly" ]; then
            rm -f "$old/Subnetly-${old##*/}-$rid.zip" "$old/SHA256SUMS"
            if ! ls "$old"/Subnetly-*.zip >/dev/null 2>&1; then rm -f "$old/.packaged-subnetly"; fi
        fi
        rm -f "$old/.DS_Store"
        rmdir "$old" 2>/dev/null || true
    done
done
