#!/usr/bin/env bash
# Downloads the test ROMs listed under "Added" in testroms/SOURCES.md into <testroms dir> (default ./testroms), next to the
# christopherpow/nes-test-roms checkout. Needs curl, unzip and 7z (Holy Mapperel ships as .7z).
#   scripts/fetch-extra-testroms.sh [testroms dir]
set -euo pipefail
T="${1:-testroms}"
mkdir -p "$T"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
get() { curl -fsSL --max-time 120 -o "$2" "$1"; }
SEVENZ="$(command -v 7z || command -v 7za || echo "/c/Program Files/7-Zip/7z.exe")"
AR="https://web.archive.org/web/20140314184537id_/http://blargg.8bitalley.com/parodius/nes-tests"

# AccuracyCoin, pinned to df7b38b (2026-12-17), the last MIT-licensed commit. Later commits use the
# "MIT + NO CLAUDE" licence, which withholds all rights (including running it as a test) from Anthropic and Claude: never fetch main.
mkdir -p "$T/accuracycoin"
for f in AccuracyCoin.nes AccuracyCoin.asm README.md LICENSE; do get "https://raw.githubusercontent.com/100thCoin/AccuracyCoin/df7b38b3cdd68c6af34c898960e18c58094d6a39/$f" "$T/accuracycoin/$f"; done

# Holy Mapperel v0.02 (zlib)
get https://github.com/pinobatch/holy-mapperel/releases/download/v0.02/holy-mapperel-bin-0.02.7z "$tmp/hm.7z"
"$SEVENZ" x -y -o"$tmp/hm" "$tmp/hm.7z" > /dev/null
mkdir -p "$T/holy_mapperel"
cp "$tmp/hm/README.md" "$tmp/hm/CHANGES.txt" "$tmp"/hm/testroms/*.nes "$T/holy_mapperel/"

# allpads v0.09 (zlib)
mkdir -p "$T/allpads"
get https://github.com/pinobatch/allpads-nes/releases/download/v0.09/allpads.nes "$T/allpads/allpads.nes"

# HeeminTV/Famicom-Tests (DBAD 1.1)
for f in LICENSE.md saxtest/README.md saxtest/saxtest.nes n163_rammirroringtest/README.md n163_rammirroringtest/n163_rammirroringtest.nes; do
  mkdir -p "$T/heemin_famicom_tests/$(dirname "$f")"
  get "https://raw.githubusercontent.com/HeeminTV/Famicom-Tests/main/$f" "$T/heemin_famicom_tests/$f"
done

# bisqwit: cpu_flag_concurrency
get http://bisqwit.iki.fi/kala/test1.zip "$tmp/test1.zip"
unzip -qo "$tmp/test1.zip" -d "$tmp/bisq"
mkdir -p "$T/cpu_flag_concurrency" && cp -r "$tmp"/bisq/cpu_flag_concurrency/* "$T/cpu_flag_concurrency/"

# blargg (archived blargg.8bitalley.com)
for n in ppu_sprite_hit ppu_sprite_overflow time_nes_latency; do
  get "$AR/$n.zip" "$tmp/$n.zip"; unzip -qo "$tmp/$n.zip" -d "$tmp/$n"; mkdir -p "$T/$n"; cp -r "$tmp/$n/$n/"* "$T/$n/"
done
mkdir -p "$T/blargg_apu_older"
for n in square_timer_div2 test_apu_env test_apu_sweep test_apu_timers test_tri_lin_ctr; do
  get "$AR/older/$n.zip" "$tmp/$n.zip"; unzip -qo "$tmp/$n.zip" -d "$tmp/$n"; cp "$tmp/$n/$n/"* "$T/blargg_apu_older/"
done
echo "done: $T"
