#!/usr/bin/env bash
# Downloads the public Mega Drive / 68000 test data that `NesTest m68ktest` (and the Mega Drive tests) run into
# <testroms dir>/md (default ./testroms/md). Sources and licences: testroms/md/README.md. Nothing here is committed; the
# JSON tests are read by the test runner.
# Needs curl and unzip.
#   scripts/fetch-md-testroms.sh [testroms dir] [--no-singlestep]
#   (--no-singlestep skips the 68000 single-step tests, about 0.3 GB, already gzipped upstream)
set -euo pipefail
T="${1:-testroms}/md"
[ "${1:-}" = "--no-singlestep" ] && T="testroms/md"
skipss=0
for a in "$@"; do [ "$a" = "--no-singlestep" ] && skipss=1; done
mkdir -p "$T"; T="$(cd "$T" && pwd)"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
get() { curl -fsSL --retry 3 --retry-all-errors --max-time 600 -o "$2" "$1"; }

# SingleStepTests 680x0, the 68000 set (no licence stated; fetched, never redistributed): one gzipped JSON file of about 8000 single-instruction tests per operation
if [ "$skipss" = 0 ]; then
  mkdir -p "$T/singlestep/68000"
  get "https://api.github.com/repos/SingleStepTests/680x0/git/trees/main?recursive=1" "$tmp/tree.json"
  grep -o '"path": "68000/v1/[^"]*\.json\.gz"' "$tmp/tree.json" | sed 's/"path": "68000\/v1\/\(.*\)"/\1/' > "$tmp/names.txt"
  while IFS= read -r n; do
    out="$T/singlestep/68000/$n"
    [ -s "$out" ] && continue
    get "https://raw.githubusercontent.com/SingleStepTests/680x0/main/68000/v1/$n" "$out.part" && mv "$out.part" "$out"
  done < "$tmp/names.txt"
fi

# 240p Test Suite 1.21 for the Mega Drive / Genesis (Artemio Urbina, GPL-2.0; the SourceForge release of the program as built
# by its author): run by mdtest, coretest and the desktop selftest
get "https://sourceforge.net/projects/testsuite240p/files/OldFiles/Sega_Genesis-MegaDrive-SegaCD_MegaCD/240pSuite-GenesisMD-1.21.zip/download" "$tmp/240p.zip"
rm -rf "$T/240p"; mkdir -p "$T/240p"; unzip -qo "$tmp/240p.zip" -d "$T/240p"

echo "done: $T"
