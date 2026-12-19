#!/usr/bin/env bash
# Downloads the public Super NES test data that `NesTest snestest` runs into <testroms dir>/snes (default ./testroms/snes).
# Sources and licences: testroms/snes/README.md. Nothing here is committed; ROMs are run as data inside SnesCore only, and the
# JSON tests are read by the test runner. Needs curl, unzip and gzip.
#   scripts/fetch-snes-testroms.sh [testroms dir] [--no-65816]
#   (--no-65816 skips the 65816 single-step tests, about 2.7 GB to download and 0.5 GB stored gzipped)
set -euo pipefail
T="${1:-testroms}/snes"
skip816=0
for a in "$@"; do [ "$a" = "--no-65816" ] && skip816=1; done
mkdir -p "$T"; T="$(cd "$T" && pwd)"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
get() { curl -fsSL --retry 3 --retry-all-errors --max-time 600 -o "$2" "$1"; }

# gilyon/snes-tests (MIT): 65C816 and SPC700 instruction test ROMs, release build
get https://github.com/gilyon/snes-tests/releases/download/v1.4/snes-tests.zip "$tmp/gilyon.zip"
rm -rf "$T/gilyon"; mkdir -p "$T/gilyon"; unzip -qo "$tmp/gilyon.zip" -d "$T/gilyon"

# undisbeliever/snes-test-roms (zlib licence): PPU/DMA/HDMA behaviour test ROMs, release build
get https://github.com/undisbeliever/snes-test-roms/releases/download/v20210217/snes-test-roms-20210217.zip "$tmp/ud.zip"
rm -rf "$T/undisbeliever"; mkdir -p "$T/undisbeliever"; unzip -qo "$tmp/ud.zip" -d "$tmp/ud"; mv "$tmp"/ud/snes-test-roms/* "$T/undisbeliever/"

# PeterLemon/SNES (krom; no licence file, not redistributed): CPU, SPC700, PPU and DMA demo/test ROMs, built ROMs from the repository
get https://codeload.github.com/PeterLemon/SNES/tar.gz/refs/heads/master "$tmp/krom.tar.gz"
rm -rf "$T/peterlemon"; mkdir -p "$T/peterlemon"
tar -xzf "$tmp/krom.tar.gz" -C "$tmp"
(cd "$tmp/SNES-master" && find . -name '*.sfc' -print0 | while IFS= read -r -d '' f; do mkdir -p "$T/peterlemon/$(dirname "$f")"; cp "$f" "$T/peterlemon/$f"; done) || true

# SingleStepTests (Thomas Harte, MIT): SPC700 and 65816 single-instruction JSON tests, stored gzipped
mkdir -p "$T/singlestep/spc700" "$T/singlestep/65816"
get https://raw.githubusercontent.com/SingleStepTests/spc700/main/LICENSE "$T/singlestep/spc700/LICENSE"
for i in $(seq 0 255); do
  h=$(printf '%02x' "$i")
  [ -s "$T/singlestep/spc700/$h.json.gz" ] && continue
  get "https://raw.githubusercontent.com/SingleStepTests/spc700/main/v1/$h.json" "$tmp/s.json" && gzip -c "$tmp/s.json" > "$T/singlestep/spc700/$h.json.gz"
done
if [ "$skip816" = 0 ]; then
  get https://raw.githubusercontent.com/SingleStepTests/65816/main/LICENCE "$T/singlestep/65816/LICENCE"
  for i in $(seq 0 255); do
    h=$(printf '%02x' "$i")
    for m in e n; do
      [ -s "$T/singlestep/65816/$h.$m.json.gz" ] && continue
      get "https://raw.githubusercontent.com/SingleStepTests/65816/main/v1/$h.$m.json" "$tmp/c.json" && gzip -c "$tmp/c.json" > "$T/singlestep/65816/$h.$m.json.gz"
    done
  done
fi
echo "done: $T"
