#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
app=kaze-language
rid="${1:-$(dotnet --info | awk '/ RID:/ {print $2; exit}')}"
case "$rid" in linux-x64|linux-arm64|osx-x64|osx-arm64) ;; *) echo "Pass a Linux or macOS RID" >&2; exit 2;; esac
dest="dist/$app-$rid"
dotnet publish Kaze.csproj -c Release -r "$rid" --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o "$dest"
chmod 755 "$dest/$app"
cp LICENSE README.md SPEC.md "$dest"
cp -R examples "$dest/"
if [[ -f src/ThirdParty.txt ]]; then cp src/ThirdParty.txt "$dest"; fi
pack="$(find "${NUGET_PACKAGES:-$HOME/.nuget/packages}/microsoft.netcore.app.runtime.$rid" -name LICENSE.TXT | sort | tail -1)"
cp "$pack" "$dest/DOTNET-LICENSE.txt"
cp "$(dirname "$pack")/THIRD-PARTY-NOTICES.TXT" "$dest/DOTNET-NOTICES.txt"
if [[ "$(uname -s)" == Darwin && "$rid" == osx-* ]]; then codesign -s - --force "$dest/$app"; fi
tar -czf "$dest.tar.gz" -C dist "$app-$rid"

