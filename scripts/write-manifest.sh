#!/bin/sh
# Writes matcan-update.json for the packages in a folder: MatCan itself and MatLauncher find new versions by it.
#   scripts/write-manifest.sh <folder> <version> <channel> <build number>
set -eu
cd "$1"
sum() { sha256sum "$1" | cut -d' ' -f1; }
for file in MatCanSetup.exe MatCan-macOS-arm64.zip MatCan-macOS-x64.zip MatCan-macOS-arm64.dmg MatCan-macOS-x64.dmg MatCan-linux-x64.tar.gz; do [ -s "$file" ] || { echo "$file is missing" >&2; exit 1; }; done
cat > matcan-update.json <<JSON
{
  "version": "$2",
  "channel": "$3",
  "buildNumber": $4,
  "setup": "MatCanSetup.exe",
  "sha256": "$(sum MatCanSetup.exe)",
  "publishedAt": "$(date -u +%Y-%m-%dT%H:%M:%SZ)",
  "packages": {
    "win-x64": { "file": "MatCanSetup.exe", "sha256": "$(sum MatCanSetup.exe)" },
    "osx-arm64": { "file": "MatCan-macOS-arm64.zip", "sha256": "$(sum MatCan-macOS-arm64.zip)" },
    "osx-x64": { "file": "MatCan-macOS-x64.zip", "sha256": "$(sum MatCan-macOS-x64.zip)" },
    "linux-x64": { "file": "MatCan-linux-x64.tar.gz", "sha256": "$(sum MatCan-linux-x64.tar.gz)" }
  }
}
JSON
jq -e . matcan-update.json
