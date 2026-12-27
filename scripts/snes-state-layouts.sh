#!/bin/bash
# snes-state-layouts.sh <scratch dir> [<repo>]: rebuilds src/SnesCore/Resources/state-layouts.txt.gz, the save-state field layouts
# of every main build that wrote version 1 (raw) Super NES states, and the fixtures of tools/NesTest/fixtures/States/snes/v1.
#
# The builds: every first-parent commit of main from d6013bf (the first Super NES states) to e96937b (the last build that wrote
# version 1) that changed src/SnesCore or src/NesCore. Each is checked out in a scratch worktree, SnesCore is built there, and
# NesTest statelayouts dumps its layouts with that build's own StateLayout.Of. scripts/snes-state-layouts-pack.py keeps one
# B line per distinct layout (named by the newest commit that has it) and writes src/SnesCore/Resources/state-layouts.md, the
# commits each B line covers. For each B line the build also writes a statecompat fixture (its state of rom.sfc at frame 600).
# Needs NesTest built (tools/NesTest/bin/Release/net11.0). Builds run one at a time, three MSBuild nodes.
set -e
S=$(cd "$1" && pwd); R=${2:-$(git rev-parse --show-toplevel)}
NT=${NESTEST:-$R/tools/NesTest/bin/Release/net11.0/NesTest.exe} # NESTEST: another copy, so NesTest can be rebuilt meanwhile
mkdir -p "$S/layouts" "$S/builds"
git -C "$R" log --format=%h --reverse --first-parent d6013bf^..e96937b -- src/SnesCore src/NesCore > "$S/commits.txt"
[ -d "$S/hist" ] || git -C "$R" worktree add --detach "$S/hist" d6013bf -q
for c in $(cat "$S/commits.txt"); do
  [ -s "$S/layouts/$c.txt" ] && continue
  git -C "$S/hist" checkout -q --detach "$c"
  rm -rf "$S/builds/$c"
  timeout 900 dotnet build "$S/hist/src/SnesCore" -c Release -m:3 -nodeReuse:false -p:UseSharedCompilation=false -p:RunAnalyzers=false \
    -p:TreatWarningsAsErrors=false -p:OutDir="$S/builds/$c/" > "$S/build.log" 2>&1 || { echo "build $c failed"; tail -3 "$S/build.log"; exit 1; }
  "$NT" statelayouts "$S/builds/$c" > "$S/layouts/$c.txt"
  echo "$c $(grep -c '^T ' "$S/layouts/$c.txt") types"
done
python "$R/scripts/snes-state-layouts-pack.py" "$S/commits.txt" "$S/layouts" "$R/src/SnesCore/Resources/state-layouts.txt.gz" \
  "$R/src/SnesCore/Resources/state-layouts.md" > "$S/distinct.txt"
mkdir -p "$R/tools/NesTest/fixtures/States/snes/v1"
for c in $(cut -d' ' -f1 "$S/distinct.txt"); do
  "$NT" statelayouts "$S/builds/$c" --state "$R/tools/NesTest/fixtures/States/snes/rom.sfc" "$R/tools/NesTest/fixtures/States/snes/v1/$c"
done
git -C "$R" worktree remove --force "$S/hist"
echo "$(wc -l < "$S/distinct.txt") distinct layouts"
