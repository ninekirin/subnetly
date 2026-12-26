#!/usr/bin/env sh
set -eu
cd "$(dirname "$0")/.."
dotnet build -c Release
dotnet test -c Release --no-build
