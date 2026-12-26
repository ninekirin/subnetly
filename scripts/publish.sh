#!/usr/bin/env sh
set -eu
cd "$(dirname "$0")/.."
if [ "$#" -eq 0 ]; then set -- osx-arm64 osx-x64 win-arm64 win-x64 linux-arm64 linux-x64; fi
for rid do
    case "$rid" in
        osx-arm64|osx-x64|win-arm64|win-x64|linux-arm64|linux-x64) ;;
        *) exit 2 ;;
    esac
    out="artifacts/0.1.0/$rid"
    case "$rid" in
        osx-*)
            mkdir -p "$out/Subnetly.app/Contents/Resources"
            cp scripts/Info.plist "$out/Subnetly.app/Contents/"
            cp src/Subnetly/Assets/Subnetly.icns "$out/Subnetly.app/Contents/Resources/"
            out="$out/Subnetly.app/Contents/MacOS";;
    esac
    dotnet publish src/Subnetly -c Release -r "$rid" --self-contained true -p:DebugType=None -o "$out"
    case "$rid" in
        win-*) ;;
        *) chmod +x "$out/Subnetly";;
    esac
    if [ "$(uname)" = Darwin ]; then
        case "$rid" in osx-*) codesign --force --deep --sign - "artifacts/0.1.0/$rid/Subnetly.app";; esac
    fi
done
