#!/bin/bash
# usage: run.sh <matrix|churn|extended> <build name> [args...]
# Builds the harness against builds/<build name>/System.Text.Json.dll (net11.0, Release) and runs it on the installed .NET 11 runtime.
set -e
W=$(cd "$(dirname "$0")" && pwd)
proj=${1:?project}; build=${2:?build name}; shift 2
out="$W/out/$proj-$build"
if [ ! -f "$out/.built" ] || [ "$W/builds/$build/System.Text.Json.dll" -nt "$out/.built" ] || [ "$W/$proj/Program.cs" -nt "$out/.built" ]; then
  mkdir -p "$out"
  (cd "$W/$proj" && dotnet build -c Release -v q -p:StjDir="$W/builds/$build" -p:BaseIntermediateOutputPath="$W/out/obj-$proj-$build/" -o "$out" 2>&1 | grep -E " error |rror\(s\)" | grep -v " 0 Error" | head -5) || true
  [ -f "$out/System.Text.Json.dll" ] && touch "$out/.built"
fi
cmp -s "$W/builds/$build/System.Text.Json.dll" "$out/System.Text.Json.dll" || { echo "wrong System.Text.Json.dll in $out"; exit 1; }
exec dotnet "$out/$(ls "$out" | grep -E '^Stj[A-Za-z]+\.dll$' | head -1)" "$@"
