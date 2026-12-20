#!/usr/bin/env bash
# Downloads the public SH-4 single-step test data that `NesTest sh2test` runs on the instructions the SH-2 shares with the
# SH-4, into <testroms dir>/sh2/sh4 (default ./testroms). Source: github.com/SingleStepTests/sh4 (no licence stated; fetched,
# never redistributed; about 90 MB). Only the data is used (docs/cleanroom/32X.md).
#   scripts/fetch-sh2-tests.sh [testroms dir]
set -euo pipefail
T="${1:-testroms}/sh2/sh4"
mkdir -p "$T"; T="$(cd "$T" && pwd)"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
get() { curl -fsSL --retry 3 --retry-all-errors --max-time 600 -o "$2" "$1"; }
get "https://api.github.com/repos/SingleStepTests/sh4/git/trees/main?recursive=1" "$tmp/tree.json"
# every encoding with SZ = PR = 0, except the floating-point ones (1111...: the SH-2 has no FPU)
grep -o '"path": "[01mnid]*_sz0_pr0\.json\.bin"' "$tmp/tree.json" | sed 's/"path": "\(.*\)"/\1/' | grep -v '^1111' > "$tmp/names.txt"
while IFS= read -r n; do
  out="$T/$n"
  [ -s "$out" ] && continue
  get "https://raw.githubusercontent.com/SingleStepTests/sh4/main/$n" "$out.part" && mv "$out.part" "$out"
done < "$tmp/names.txt"
echo "done: $T ($(wc -l < "$tmp/names.txt") files)"
