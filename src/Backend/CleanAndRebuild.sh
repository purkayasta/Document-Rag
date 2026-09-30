#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

step() { printf '\n==> %s\n' "$1"; }

step "Stopping running Document-Rag.Api (if any)"
if pids=$(pgrep -f 'Document-Rag.Api' || true) && [ -n "$pids" ]; then
    kill -9 $pids
    echo "  stopped process(es): $pids"
    sleep 0.5
else
    echo "  none running"
fi

step "Removing bin/ and obj/ folders"
count=0
while IFS= read -r d; do
    echo "  deleting $d"
    rm -rf "$d"
    count=$((count + 1))
done < <(find "$root" -depth -type d \( -name bin -o -name obj \))
echo "  removed $count folder(s)"

solution="$root/Document-Rag.slnx"

step "dotnet clean"
dotnet clean "$solution"

step "dotnet build"
dotnet build "$solution"

echo -e "\nBUILD SUCCEEDED"
