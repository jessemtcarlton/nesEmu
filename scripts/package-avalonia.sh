#!/usr/bin/env bash
# Builds the cross-platform (Avalonia) app's portable Windows zip: artifacts/BeamRacer-Avalonia-portable-win-x64.zip
# (BeamRacer.Avalonia.exe as one self-contained file, openxr_loader.dll for VR on Windows, portable.txt, README.txt, LICENSE.txt, THIRD-PARTY-NOTICES.txt),
# as scripts/package-desktop.sh does for BeamRacer.exe.
# Usage: scripts/package-avalonia.sh [scratch dir]   (run from the repository root)
set -euo pipefail
out="${1:-${TMPDIR:-/tmp}/beamracer-avalonia-publish}"
rm -rf "$out"
dotnet publish src/BeamRacer.Avalonia -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true \
  -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none \
  -m:2 -nodeReuse:false -p:UseSharedCompilation=false -o "$out" >/dev/null
cp packaging/avalonia/portable.txt "$out/"
cp packaging/avalonia/README.txt "$out/"
cp LICENSE "$out/LICENSE.txt"
cp THIRD-PARTY-NOTICES.txt "$out/"
rm -f "$out"/*.xml # the projects' XML documentation, not shipped
# a single file: nothing else may be left beside the exe but these
extra=$(cd "$out" && ls | grep -v -x -e BeamRacer.Avalonia.exe -e openxr_loader.dll -e portable.txt -e README.txt -e LICENSE.txt -e THIRD-PARTY-NOTICES.txt || true)
if [ -n "$extra" ]; then echo "package-avalonia: files left beside the exe: $extra" >&2; exit 1; fi
mkdir -p artifacts
rm -f artifacts/BeamRacer-Avalonia-portable-win-x64.zip
w=$(cygpath -w "$out" 2>/dev/null || echo "$out")
powershell -NoProfile -Command "Compress-Archive -Path '$w\\BeamRacer.Avalonia.exe','$w\\openxr_loader.dll','$w\\portable.txt','$w\\README.txt','$w\\LICENSE.txt','$w\\THIRD-PARTY-NOTICES.txt' -DestinationPath 'artifacts/BeamRacer-Avalonia-portable-win-x64.zip'"
powershell -NoProfile -Command "(Get-Item '$w\\BeamRacer.Avalonia.exe').VersionInfo.ProductVersion"
