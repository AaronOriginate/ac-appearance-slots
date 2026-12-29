#!/bin/bash
# Usage: ./build.sh <folder with ACE.Server.dll> [game files folder]
# STRESS=true ./build.sh ... adds /appearancestress, a test to run in game on a test server.
# Runs the tests, then puts the finished mod in dist/AppearanceSlots.
# Builds in a temp folder because MSBuild cannot copy files under a path with an apostrophe in it.
set -euo pipefail
cd "$(dirname "$0")"
[ -f "${1:-}/ACE.Server.dll" ] || { sed -n 2,4p "$0"; exit 1; }
ACE="$(cd "$1" && pwd)"; DATS="${2:+$(cd "$2" && pwd)}"
T="$(mktemp -d)"; trap 'rm -rf "$T"' EXIT
mkdir "$T/work" && cp -R server tests stress "$T/work/" && rm -rf "$T"/work/*/bin "$T"/work/*/obj
dotnet build "$T/work/tests" -c Release -o "$T/tests" -p:AceDir="$ACE" -v q --nologo
dotnet "$T/tests/Tests.dll" ${DATS:+"$DATS"}
dotnet build "$T/work/server" -c Release -o "$T/mod" -p:AceDir="$ACE" -p:StressTest="${STRESS:-false}" -v q --nologo
mkdir -p dist/AppearanceSlots
cp "$T"/mod/AppearanceSlots.dll server/Meta.json server/Settings.json dist/AppearanceSlots/
echo "built dist/AppearanceSlots"
