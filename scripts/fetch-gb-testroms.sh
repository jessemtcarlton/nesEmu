#!/usr/bin/env bash
# Downloads the public Game Boy test ROMs that `NesTest gbtest` runs into <testroms dir>/gb (default ./testroms/gb).
# Sources and licences: testroms/gb/README.md. Nothing here is committed; the ROMs are run as data inside GbCore only.
# Needs curl, unzip and tar.
#   scripts/fetch-gb-testroms.sh [testroms dir]
set -euo pipefail
T="${1:-testroms}/gb"
mkdir -p "$T"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
get() { curl -fsSL --retry 3 --retry-all-errors --max-time 180 -o "$2" "$1"; }

# blargg's Game Boy tests (archived blargg.8bitalley.com; no explicit licence, not redistributed)
AR="https://web.archive.org/web/2014id_/http://blargg.8bitalley.com/parodius/gb-tests"
for n in cpu_instrs instr_timing mem_timing mem_timing-2 dmg_sound cgb_sound oam_bug; do
  if get "$AR/$n.zip" "$tmp/$n.zip"; then
    rm -rf "$T/blargg/$n"; mkdir -p "$T/blargg/$n"; unzip -qo "$tmp/$n.zip" -d "$T/blargg/$n"
  else
    echo "skipped $n (not in the archive)"
  fi
done
# halt_bug.gb was only published as a single ROM; the retrio/gb-test-roms collection keeps a copy of it
mkdir -p "$T/blargg/halt_bug"
get https://raw.githubusercontent.com/retrio/gb-test-roms/c240dd7d700e5c0b00a7bbba52b53e4ee67b5f15/halt_bug.gb "$T/blargg/halt_bug/halt_bug.gb"

# Mooneye Test Suite (Joonas Javanainen, MIT), prebuilt release
MTS=mts-20260714-0944-31510e1
get "https://gekkio.fi/files/mooneye-test-suite/$MTS/$MTS.zip" "$tmp/mts.zip"
rm -rf "$T/mooneye"; unzip -qo "$tmp/mts.zip" -d "$tmp/mts"; mv "$tmp/mts/$MTS" "$T/mooneye"

# dmg-acid2 / cgb-acid2 (Matt Currie, MIT): ROM from the release, reference picture from the repository (pinned commits)
DA=8a98ce731f96dde032ffb22ec36dc985d78fdb18
CA=04c6ca40cf75b6a93513fe596de4ab797efaff97
mkdir -p "$T/acid2"
get https://github.com/mattcurrie/dmg-acid2/releases/download/v1.0/dmg-acid2.gb "$T/acid2/dmg-acid2.gb"
get https://raw.githubusercontent.com/mattcurrie/dmg-acid2/$DA/img/reference-dmg.png "$T/acid2/dmg-acid2-reference-dmg.png"
get https://raw.githubusercontent.com/mattcurrie/dmg-acid2/$DA/img/reference-cgb.png "$T/acid2/dmg-acid2-reference-cgb.png"
get https://raw.githubusercontent.com/mattcurrie/dmg-acid2/$DA/LICENSE "$T/acid2/LICENSE-dmg-acid2"
get https://github.com/mattcurrie/cgb-acid2/releases/download/v1.1/cgb-acid2.gbc "$T/acid2/cgb-acid2.gbc"
get https://raw.githubusercontent.com/mattcurrie/cgb-acid2/$CA/img/reference.png "$T/acid2/cgb-acid2-reference.png"
get https://raw.githubusercontent.com/mattcurrie/cgb-acid2/$CA/LICENSE "$T/acid2/LICENSE-cgb-acid2"

# Mealybug Tearoom Tests (Matt Currie, MIT): the built ROMs (mealybug-tearoom-tests.zip) and expected pictures, from the repository
# at a pinned commit (the last one, 2020-12-19)
MB=70e88fb90b59d19dfbb9c3ac36c64105202bb1f4
get "https://codeload.github.com/mattcurrie/mealybug-tearoom-tests/tar.gz/$MB" "$tmp/mealybug-src.tar.gz"
tar -xzf "$tmp/mealybug-src.tar.gz" -C "$tmp"
rm -rf "$T/mealybug"; mkdir -p "$T/mealybug"
unzip -qo "$tmp/mealybug-tearoom-tests-$MB/mealybug-tearoom-tests.zip" -d "$T/mealybug/roms"
cp -r "$tmp/mealybug-tearoom-tests-$MB/expected" "$T/mealybug/expected"
cp "$tmp/mealybug-tearoom-tests-$MB/LICENSE" "$T/mealybug/LICENSE"
echo "done: $T"
