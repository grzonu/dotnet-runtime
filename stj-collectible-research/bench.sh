#!/bin/bash
# usage: bench.sh <build name> <run number>  -- runs every benchmark in-process against builds/<build name>, results in results/
set -e
W=$(cd "$(dirname "$0")" && pwd)
build=${1:?build}; run=${2:?run}
out="$W/out/bench-$build"
if [ ! -f "$out/.built" ] || [ "$W/builds/$build/System.Text.Json.dll" -nt "$out/.built" ]; then
  mkdir -p "$out"
  (cd "$W/bench" && dotnet build -c Release -v q -p:StjDir="$W/builds/$build" -p:BaseIntermediateOutputPath="$W/out/obj-bench-$build/" -o "$out" 2>&1 | grep -E " error |rror\(s\)" | grep -v " 0 Error" | head -5) || true
  [ -f "$out/System.Text.Json.dll" ] && touch "$out/.built"
fi
cmp -s "$W/builds/$build/System.Text.Json.dll" "$out/System.Text.Json.dll" || { echo "wrong System.Text.Json.dll in $out"; exit 1; }
tmp="$W/out/benchtmp-$build-$run"; rm -rf "$tmp"
(cd "$out" && dotnet StjBench.dll --inProcess --filter '*' --exporters github --artifacts "$tmp" > "$tmp.log" 2>&1) || { tail -20 "$tmp.log"; exit 1; }
mkdir -p "$W/results"
for f in "$tmp"/results/*-report-github.md; do c=$(basename "$f" | sed 's/-report-github.md//; s/.*\.//'); cp "$f" "$W/results/$build-run$run-$c-report-github.md"; done
ls "$W/results" | grep "^$build-run$run-"
