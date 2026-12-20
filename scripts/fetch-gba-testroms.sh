#!/usr/bin/env bash
# Downloads the public Game Boy Advance test data that `NesTest gbatest` runs into <testroms dir>/gba (default ./testroms/gba).
# Sources and licences: testroms/gba/README.md. Nothing here is committed; ROMs are run as data inside GbaCore only, and the
# single-step test files are read by the test runner. Nothing downloaded is executed on the host. Needs curl and gzip.
#   scripts/fetch-gba-testroms.sh [testroms dir] [--no-singlestep]
#   (--no-singlestep skips the ARM7TDMI single-step tests, about 0.9 GB to download, stored gzipped)
set -euo pipefail
T="${1:-testroms}/gba"
skipss=0
for a in "$@"; do [ "$a" = "--no-singlestep" ] && skipss=1; done
mkdir -p "$T"; T="$(cd "$T" && pwd)"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
get() { curl -fsSL --retry 3 --retry-all-errors --max-time 900 -o "$2" "$1"; }

# jsmolka/gba-tests (MIT): ARM, THUMB, memory, save type, PPU and BIOS test ROMs (built ROMs of the repository)
mkdir -p "$T/jsmolka"
get https://raw.githubusercontent.com/jsmolka/gba-tests/master/LICENSE "$T/jsmolka/LICENSE"
for f in arm/arm.gba bios/bios.gba memory/memory.gba nes/nes.gba ppu/hello.gba ppu/shades.gba ppu/stripes.gba \
         save/flash128.gba save/flash64.gba save/none.gba save/sram.gba thumb/thumb.gba unsafe/unsafe.gba; do
  mkdir -p "$T/jsmolka/$(dirname "$f")"
  get "https://raw.githubusercontent.com/jsmolka/gba-tests/master/$f" "$T/jsmolka/$f"
done

# DenSinH/FuzzARM (GPL-3.0; the ROMs are test data, not linked into anything): generated ARM/THUMB instruction tests
mkdir -p "$T/fuzzarm"
get https://raw.githubusercontent.com/DenSinH/FuzzARM/master/LICENSE "$T/fuzzarm/LICENSE"
for f in ARM_Any ARM_DataProcessing THUMB_Any THUMB_DataProcessing FuzzARM; do
  get "https://raw.githubusercontent.com/DenSinH/FuzzARM/master/$f.gba" "$T/fuzzarm/$f.gba"
done

# ARMWrestler (by Mic; the "fixed" build by destoer, no licence stated: not redistributed): ARM/THUMB instruction tests on screen
mkdir -p "$T/armwrestler"
get https://raw.githubusercontent.com/destoer/armwrestler-gba-fixed/master/armwrestler-gba-fixed.gba "$T/armwrestler/armwrestler-gba-fixed.gba"

# SingleStepTests ARM7TDMI (MIT): single-instruction tests per encoding class, binary format, stored gzipped
if [ "$skipss" = 0 ]; then
  mkdir -p "$T/singlestep/arm7tdmi"
  get https://raw.githubusercontent.com/SingleStepTests/ARM7TDMI/main/LICENSE "$T/singlestep/arm7tdmi/LICENSE"
  names=$(curl -fsSL https://api.github.com/repos/SingleStepTests/ARM7TDMI/contents/v1 | grep -o '"name": *"[^"]*\.json\.bin"' | sed 's/.*"\([^"]*\)"$/\1/')
  for n in $names; do
    [ -s "$T/singlestep/arm7tdmi/$n.gz" ] && continue
    get "https://raw.githubusercontent.com/SingleStepTests/ARM7TDMI/main/v1/$n" "$tmp/t.bin" && gzip -c "$tmp/t.bin" > "$T/singlestep/arm7tdmi/$n.gz"
  done
fi
echo "done: $T"
