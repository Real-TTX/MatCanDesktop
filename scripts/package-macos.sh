#!/bin/sh
# Packs a published MatCan into MatCan.app, a disk image and a ZIP.
#   scripts/package-macos.sh <publish folder> <osx-arm64|osx-x64> <version> <build number> <output folder>
set -eu
publish="$1"; rid="$2"; version="$3"; build="$4"; out="$5"
root="$(cd "$(dirname "$0")/.." && pwd)"
id="info.schmoldt.matcan.desktop"
number="$(sed -n 's:.*<MatCanMajor>\(.*\)</MatCanMajor>.*:\1:p' "$root/Directory.Build.props").$(sed -n 's:.*<MatCanMinor>\(.*\)</MatCanMinor>.*:\1:p' "$root/Directory.Build.props").$build"
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
app="$work/image/MatCan.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$work/MatCan.iconset" "$out"
cp -R "$publish/." "$app/Contents/MacOS/"
# The assembly keeps its name, because the server is called MatCan as well; what people see is MatCan.
mv "$app/Contents/MacOS/MatCanDesktop" "$app/Contents/MacOS/MatCan"
chmod +x "$app/Contents/MacOS/MatCan"

for size in 16 32 128 256 512; do
  sips -z $size $size "$root/branding/matcan-mac-1024.png" --out "$work/MatCan.iconset/icon_${size}x${size}.png" > /dev/null
  sips -z $((size * 2)) $((size * 2)) "$root/branding/matcan-mac-1024.png" --out "$work/MatCan.iconset/icon_${size}x${size}@2x.png" > /dev/null
done
iconutil -c icns "$work/MatCan.iconset" -o "$app/Contents/Resources/MatCan.icns"

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>$id</string>
  <key>CFBundleName</key><string>MatCan</string>
  <key>CFBundleDisplayName</key><string>MatCan</string>
  <key>CFBundleExecutable</key><string>MatCan</string>
  <key>CFBundleIconFile</key><string>MatCan</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$number</string>
  <key>CFBundleVersion</key><string>$build</string>
  <key>CFBundleGetInfoString</key><string>MatCan $version</string>
  <key>NSHumanReadableCopyright</key><string>© Matthias Schmoldt</string>
  <key>LSMinimumSystemVersion</key><string>13.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.graphics-design</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>CFBundleDevelopmentRegion</key><string>de</string>
  <key>NSDocumentsFolderUsageDescription</key><string>MatCan legt deine Designs in „Dokumente“ ab.</string>
  <key>NSRemovableVolumesUsageDescription</key><string>MatCan legt deine Designs auf diesem Laufwerk ab.</string>
  <key>NSNetworkVolumesUsageDescription</key><string>MatCan legt deine Designs auf diesem Netzlaufwerk ab.</string>
  <key>NSLocalNetworkUsageDescription</key><string>MatCan verbindet sich mit deinem MatCan-Server im Netzwerk.</string>
  <key>NSAppTransportSecurity</key><dict><key>NSAllowsLocalNetworking</key><true/></dict>
</dict>
</plist>
PLIST

# Every .NET program has the same UUID, and macOS remembers its question about the local network by it.
perl "$root/scripts/macho-uuid.pl" "$app/Contents/MacOS/MatCan" "$id/$rid"
# Without a certificate of Apple: the first start needs a right click and "Open".
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"
ln -s /Applications "$work/image/Programme"
# Filled by hand: "hdiutil create -srcfolder" asks nicely when it unmounts, and while a simulator shuts down (or Spotlight looks) macOS says no
# ("Resource busy"). A hybrid image is no way out: it drops the signatures of the .dll files, which are extended attributes.
hdiutil create -quiet -size $(($(du -sm "$work/image" | cut -f1) + 60))m -fs HFS+ -volname MatCan -type UDIF "$work/raw.dmg"
device="$(hdiutil attach -nobrowse -noverify -mountpoint "$work/mount" "$work/raw.dmg" | sed -n 's:^\(/dev/disk[0-9]*\).*:\1:p' | head -1)"
ditto "$work/image" "$work/mount"
sync
hdiutil detach -quiet -force "$device"
hdiutil convert -quiet "$work/raw.dmg" -format UDZO -ov -o "$out/MatCan-macOS-${rid#osx-}.dmg"
cp -R "$app" "$out/"
# For the updates in the app and for MatLauncher.
ditto -c -k --keepParent "$app" "$out/MatCan-macOS-${rid#osx-}.zip"
ls -l "$out"
