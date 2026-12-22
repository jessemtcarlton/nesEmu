#!/usr/bin/env bash
# Downloads the public SingleStepTests 80386 real-mode suite that `NesTest x86test` runs, into <testroms dir>/x86/80386
# (default ./testroms): the MOO files of v1_ex_real_mode, 80386.csv (undefined-flag masks) and revocation_list.txt.
# Source: github.com/SingleStepTests/80386 (test data public domain, the repository's software MIT; recorded on an Intel 386EX by Daniel Balsom; fetched, never redistributed;
# about 600 MB, so a junction to a large drive is a good idea). Only the data is used (docs/cleanroom/FMTOWNS.md).
#   scripts/fetch-x86-testroms.sh [testroms dir]
set -euo pipefail
T="${1:-testroms}/x86/80386"
mkdir -p "$T/v1_ex_real_mode"; T="$(cd "$T" && pwd)"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
get() { curl -fsSL --retry 3 --retry-all-errors --max-time 600 -o "$2" "$1"; }
base="https://raw.githubusercontent.com/SingleStepTests/80386/main"
get "$base/80386.csv" "$T/80386.csv"
get "$base/revocation_list.txt" "$T/revocation_list.txt"
get "https://api.github.com/repos/SingleStepTests/80386/contents/v1_ex_real_mode" "$tmp/list.json"
grep -o '"name": "[^"]*\.MOO\.gz"' "$tmp/list.json" | sed 's/"name": "\(.*\)"/\1/' > "$tmp/names.txt"
while IFS= read -r n; do
  out="$T/v1_ex_real_mode/$n"
  [ -s "$out" ] && continue
  get "$base/v1_ex_real_mode/$n" "$out.part" && mv "$out.part" "$out"
done < "$tmp/names.txt"
echo "done: $T ($(wc -l < "$tmp/names.txt") files)"
