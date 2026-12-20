#!/usr/bin/env bash
# Downloads the public 6502-family CPU test data that `NesTest mos6502test` runs into <testroms dir>/atari (default
# ./testroms/atari). Sources and licences: testroms/atari/README.md. Nothing here is committed; the JSON tests are read by the
# test runner and Klaus Dormann's programs only run inside the emulated 6502.
# Needs curl and gzip.
#   scripts/fetch-atari-testroms.sh [testroms dir] [--no-singlestep]
#   (--no-singlestep skips the SingleStepTests 65x02 sets, about 5 GB to download and 0.6 GB stored gzipped)
set -euo pipefail
T="${1:-testroms}/atari"
skipss=0
for a in "$@"; do [ "$a" = "--no-singlestep" ] && skipss=1; done
mkdir -p "$T"; T="$(cd "$T" && pwd)"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
get() { curl -fsSL --retry 3 --retry-all-errors --max-time 600 -o "$2" "$1"; }

# Klaus Dormann's 6502 / 65C02 functional tests (GPL-3.0; run as data, nothing linked)
K=https://raw.githubusercontent.com/Klaus2m5/6502_65C02_functional_tests/master
mkdir -p "$T/dormann"
for f in bin_files/6502_functional_test.bin bin_files/65C02_extended_opcodes_test.bin 6502_decimal_test.a65 license.txt readme.txt; do
  get "$K/$f" "$T/dormann/$(basename "$f")"
done

# SingleStepTests 65x02 (MIT): 10 000 single-instruction tests with every bus cycle, one JSON file per opcode, stored gzipped
if [ "$skipss" = 0 ]; then
  get https://raw.githubusercontent.com/SingleStepTests/65x02/main/LICENSE "$tmp/LICENSE"
  for set in 6502 synertek65c02 wdc65c02 rockwell65c02; do
    mkdir -p "$T/singlestep/$set"; cp "$tmp/LICENSE" "$T/singlestep/$set/LICENSE"
    for i in $(seq 0 255); do
      n=$(printf '%02x' "$i")
      out="$T/singlestep/$set/$n.json.gz"
      [ -s "$out" ] && continue
      if get "https://raw.githubusercontent.com/SingleStepTests/65x02/main/$set/v1/$n.json" "$tmp/s.json"; then gzip -c "$tmp/s.json" > "$out"; fi
    done
  done
fi
echo "done: $T"
