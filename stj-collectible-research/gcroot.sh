#!/bin/bash
# usage: gcroot.sh <build name> [count]  -- churn, keep the process alive, dump it, and print the root chain of one retained options instance
set -e
W=$(cd "$(dirname "$0")" && pwd)
build=${1:?build}; n=${2:-200}
D=$W/out/dumps; mkdir -p "$D"
"$W/run.sh" retention "$build" hold "$n" > "$D/hold-$build.log" 2>&1 &
for i in $(seq 1 120); do grep -q READY "$D/hold-$build.log" 2>/dev/null && break; sleep 1; done
cat "$D/hold-$build.log"
pid=$(grep -o 'pid=[0-9]*' "$D/hold-$build.log" | cut -d= -f2)
rm -f "$D/core-$build"
/root/tools/dotnet-dump collect -p "$pid" -o "$D/core-$build" --type Full >/dev/null
kill "$pid" || true
mt=$(/root/tools/dotnet-dump analyze "$D/core-$build" -c "dumpheap -stat -type System.Text.Json.JsonSerializerOptions" -c exit | awk '$NF=="System.Text.Json.JsonSerializerOptions" {print $1}')
A=( $(/root/tools/dotnet-dump analyze "$D/core-$build" -c "dumpheap -mt $mt -short" -c exit | grep -E '^[0-9a-f]{12,}' ) )
echo "JsonSerializerOptions instances on the heap: ${#A[@]}"
addr=${A[$(( ${#A[@]} / 2 ))]}
echo "gcroot of $addr:"
/root/tools/dotnet-dump analyze "$D/core-$build" -c "gcroot $addr" -c exit
rm -f "$D/core-$build"
