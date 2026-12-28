#!/usr/bin/env bash
# Builds the portable Windows zip: artifacts/BeamRacer-portable-win-x64.zip
# (BeamRacer.exe, openxr_loader.dll, portable.txt, README.txt, LICENSE.txt, THIRD-PARTY-NOTICES.txt).
# Usage: scripts/package-desktop.sh [scratch dir]   (run from the repository root)
set -euo pipefail
out="${1:-${TMPDIR:-/tmp}/beamracer-publish}"
rm -rf "$out"
dotnet publish src/NesEmu -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true \
  -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none \
  -m:3 -nodeReuse:false -p:UseSharedCompilation=false -o "$out" >/dev/null
cp packaging/desktop/portable.txt packaging/desktop/README.txt "$out/"
cp LICENSE "$out/LICENSE.txt"
cp THIRD-PARTY-NOTICES.txt "$out/"
mkdir -p artifacts
rm -f artifacts/BeamRacer-portable-win-x64.zip
w=$(cygpath -w "$out" 2>/dev/null || echo "$out")
powershell -NoProfile -Command "Compress-Archive -Path '$w\\BeamRacer.exe','$w\\openxr_loader.dll','$w\\portable.txt','$w\\README.txt','$w\\LICENSE.txt','$w\\THIRD-PARTY-NOTICES.txt' -DestinationPath 'artifacts/BeamRacer-portable-win-x64.zip'"
powershell -NoProfile -Command "(Get-Item '$w\\BeamRacer.exe').VersionInfo.ProductVersion"
