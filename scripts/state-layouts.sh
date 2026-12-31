#!/bin/bash
# state-layouts.sh <scratch dir> <first> <last> <core>... : rebuilds src/<core>/Resources/state-layouts.txt.gz for each <core>
# (PceCore, Ps1Core, CommodoreCore), the save-state field layouts of every main build from <first> to <last> that wrote raw
# (version 1) states of that core, so that the core loads those states by field name (NesCore's StateFormat.cs).
#
# The builds: every first-parent commit of main from <first> to <last> that changed the core, src/NesCore or src/Mos6502Core (the
# 6502 family the Commodore machines use). Each is checked out in a scratch worktree, the core is built there, and NesTest
# statelayouts --core dumps its layouts with that build's own StateLayout.Of. scripts/state-layouts-pack.py keeps one B line per
# distinct layout (named by the newest commit that has it) and writes src/<core>/Resources/state-layouts.md, the commits each B
# line covers. A commit whose core does not build is left out and named. Needs NesTest built (NESTEST: another copy, so NesTest
# can be rebuilt meanwhile). Builds run one at a time, three MSBuild nodes.
set -e
S=$(mkdir -p "$1" && cd "$1" && pwd); FIRST=$2; LAST=$3; shift 3; CORES="$*"
R=$(git rev-parse --show-toplevel)
NT=${NESTEST:-$R/tools/NesTest/bin/Release/net11.0/NesTest.exe}
mkdir -p "$S/builds"
[ -d "$S/hist" ] || git -C "$R" worktree add --detach "$S/hist" "$FIRST" -q
# every commit any of the cores needs, built once (the cores of a commit share its NesCore), oldest first
for core in $CORES; do
  git -C "$R" log --format=%h --reverse --first-parent "$FIRST^..$LAST" -- "src/$core" src/NesCore src/Mos6502Core > "$S/commits-$core.txt"
  mkdir -p "$S/layouts/$core"; : > "$S/have-$core.txt"
done
for c in $(git -C "$R" log --format=%h --reverse --first-parent "$FIRST^..$LAST" -- $(for core in $CORES; do echo "src/$core"; done) src/NesCore src/Mos6502Core); do
  git -C "$S/hist" checkout -q --detach "$c"
  for core in $CORES; do
    grep -qx "$c" "$S/commits-$core.txt" || continue
    [ -d "$S/hist/src/$core" ] || continue # before the core began
    if [ ! -s "$S/layouts/$core/$c.txt" ]; then
      if ! timeout 900 dotnet build "$S/hist/src/$core" -c Release -m:3 -nodeReuse:false -p:UseSharedCompilation=false -p:RunAnalyzers=false \
        -p:TreatWarningsAsErrors=false -p:GenerateDocumentationFile=false -p:OutDir="$S/builds/$c/" > "$S/build.log" 2>&1; then
        cp "$S/build.log" "$S/failed-$core-$c.log"; echo "$core $c: does not build, left out"; continue
      fi
      "$NT" statelayouts "$S/builds/$c" --core "$core" > "$S/layouts/$core/$c.txt"
      echo "$core $c $(grep -c '^T ' "$S/layouts/$core/$c.txt") types"
    fi
    echo "$c" >> "$S/have-$core.txt"
  done
  rm -rf "$S/builds/$c"
done
for core in $CORES; do
  python "$R/scripts/state-layouts-pack.py" "$S/have-$core.txt" "$S/layouts/$core" "$R/src/$core/Resources/state-layouts.txt.gz" \
    "$R/src/$core/Resources/state-layouts.md" "$core" > "$S/distinct-$core.txt"
  echo "$core: $(wc -l < "$S/have-$core.txt") builds, $(wc -l < "$S/distinct-$core.txt") distinct layouts"
done
git -C "$R" worktree remove --force "$S/hist"
