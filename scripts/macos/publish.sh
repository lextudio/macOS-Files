#!/usr/bin/env bash
# Publish Files for macOS (Uno Skia desktop, AppKit backend) into artifacts/osx-<rid>/ and
# assemble an unsigned LinuxFiles.app bundle. No codesigning or notarization is done; the
# apphost only carries the ad-hoc signature the arm64 linker adds automatically.
# Usage: scripts/macos/publish.sh [--rid osx-arm64|osx-x64] [--zip]
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
rid="osx-arm64"
zip="false"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --rid) rid="$2"; shift 2 ;;
    --zip) zip="true"; shift ;;
    -h|--help) sed -n '2,4p' "$0"; exit 0 ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done

case "$rid" in
  osx-arm64|osx-x64) ;;
  *) echo "Unsupported RID: $rid" >&2; exit 2 ;;
esac

out="$root/artifacts/$rid"
rm -rf "$out"

# Trimming and AOT are disabled exactly as on Linux (Uno's Skia font/asset resolution is not
# trim-safe); ReadyToRun matches scripts/linux/publish.sh. FilesDesktopOS is forced so the
# macOS head is selected regardless of the host OS.
MSBUILDDISABLENODEREUSE=1 nice -n 19 dotnet publish "$root/src/Files.App/Files.App.csproj" \
  -f net10.0-desktop -c Release -r "$rid" \
  --self-contained \
  -p:FilesDesktopOS=macOS \
  -p:UseUnoWayland=false \
  -p:PublishTrimmed=false -p:PublishAot=false -p:PublishReadyToRun=true \
  -nodeReuse:false -m:2 -o "$out"

# Minimal .app bundle: the whole publish output (apphost + managed DLLs + native libraries)
# goes into Contents/MacOS; the Uno AppKit host resolves everything relative to the
# executable, exactly like running the publish folder directly.
version="$(git -C "$root" describe --tags --always --dirty 2>/dev/null || echo "0.0.0-dev")"
app="$root/artifacts/LinuxFiles.app"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$out/." "$app/Contents/MacOS/"
chmod +x "$app/Contents/MacOS/Files"
sed -e "s/@VERSION@/$version/" "$root/packaging/macos/Info.plist" > "$app/Contents/Info.plist"
test -x "$app/Contents/MacOS/Files"

echo "Bundle: $app ($(du -sh "$app" | cut -f1)); unsigned, not notarized"

if [[ "$zip" == "true" ]]; then
  rm -f "$root/artifacts/files-$rid.zip"
  (cd "$root/artifacts" && ditto -c -k --keepParent --sequesterRsrc LinuxFiles.app "files-$rid.zip")
  echo "Zip: $root/artifacts/files-$rid.zip"
fi
