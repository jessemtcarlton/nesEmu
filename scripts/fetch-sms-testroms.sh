#!/usr/bin/env bash
# Downloads the public Z80 / Master System / Game Gear test data that `NesTest z80test` and `NesTest smstest` run into
# <testroms dir>/sms (default ./testroms/sms). Sources and licences: testroms/sms/README.md. Nothing here is committed; the
# ROMs and CP/M programs only run inside the emulated Z80, and the JSON tests are read by the test runner.
# Needs curl, unzip and gzip.
#   scripts/fetch-sms-testroms.sh [testroms dir] [--no-singlestep]
#   (--no-singlestep skips the Z80 single-step tests, about 1 GB to download and 0.1 GB stored gzipped)
set -euo pipefail
T="${1:-testroms}/sms"
skipss=0
for a in "$@"; do [ "$a" = "--no-singlestep" ] && skipss=1; done
mkdir -p "$T"; T="$(cd "$T" && pwd)"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
get() { curl -fsSL --retry 3 --retry-all-errors --max-time 600 -o "$2" "$1"; }

# ZEXDOC / ZEXALL (Frank D. Cringle, GPL-2.0; agn453's CP/M build of the original programs): run under a CP/M shim
mkdir -p "$T/zex"
for f in zexdoc.com zexall.com LICENSE README.md; do get "https://raw.githubusercontent.com/agn453/ZEXALL/main/$f" "$T/zex/$f"; done

# SMS VDP Test 1.31 (FluBBa; no licence stated, fetched from SMS Power and never redistributed)
get https://www.smspower.org/uploads/Homebrew/SMSVDPTest-SMS-1.31.zip "$tmp/vdp.zip"
rm -rf "$T/vdptest"; mkdir -p "$T/vdptest"; unzip -qo "$tmp/vdp.zip" -d "$T/vdptest"

# SingleStepTests Z80 (MIT): one JSON file of 1000 single-instruction tests per opcode, stored gzipped
if [ "$skipss" = 0 ]; then
  mkdir -p "$T/singlestep/z80"
  get https://raw.githubusercontent.com/SingleStepTests/z80/main/LICENSE "$T/singlestep/z80/LICENSE"
  get "https://api.github.com/repos/SingleStepTests/z80/git/trees/main?recursive=1" "$tmp/tree.json"
  grep -o '"path": "v1/[^"]*\.json"' "$tmp/tree.json" | sed 's/"path": "v1\/\(.*\)"/\1/' > "$tmp/names.txt"
  while IFS= read -r n; do
    out="$T/singlestep/z80/${n// /_}.gz"
    [ -s "$out" ] && continue
    get "https://raw.githubusercontent.com/SingleStepTests/z80/main/v1/${n// /%20}" "$tmp/s.json" && gzip -c "$tmp/s.json" > "$out"
  done < "$tmp/names.txt"
fi
echo "done: $T"
