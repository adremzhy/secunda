#!/bin/sh
# Tests, publishes and packs Secunda for x86_64. Runs in the container or on any Linux
# with the .NET 10 SDK, curl, mksquashfs and dpkg-deb.
set -eu
cd "$(dirname "$0")/../.."
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Shared/Directory.Build.props)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
export ArtifactsPath="$work/out" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

echo "== Tests"
dotnet run --project Shared/Tests/Tests.csproj -v q | tail -n 1

echo "== Secunda $version for x86_64"
dotnet publish Linux/Secunda.csproj -c Release -r linux-x64 --self-contained -v q -o "$work/app" \
    -p:PublishSingleFile=true -p:PublishTrimmed=true -p:TrimMode=partial -p:DebugType=none

# Both packages hold the same tree.
tree=$work/tree
install -d "$tree/usr/lib/secunda" "$tree/usr/bin" "$tree/usr/share/applications" "$tree/usr/share/metainfo" "$tree/usr/share/doc/secunda"
cp "$work/app/"* "$tree/usr/lib/secunda/"
chmod 644 "$tree/usr/lib/secunda/"*
chmod 755 "$tree/usr/lib/secunda/secunda"
ln -s ../lib/secunda/secunda "$tree/usr/bin/secunda"
install -m 644 Linux/Packaging/secunda.desktop "$tree/usr/share/applications/"
sed "s/@VERSION@/$version/" Linux/Packaging/secunda.metainfo.xml > "$tree/usr/share/metainfo/secunda.metainfo.xml"
cat LICENSE Linux/Packaging/NOTICES.txt > "$tree/usr/share/doc/secunda/copyright"
for size in 48 128 256; do install -D -m 644 "Linux/Packaging/icons/$size.png" "$tree/usr/share/icons/hicolor/${size}x$size/apps/secunda.png"; done

echo "== .deb"
deb=$work/deb
cp -a "$tree" "$deb"
install -d "$deb/DEBIAN"
sed -e "s/@VERSION@/$version/" -e "s/@SIZE@/$(du -sk "$deb/usr" | cut -f1)/" Linux/Packaging/control > "$deb/DEBIAN/control"
dpkg-deb --root-owner-group -Zxz --build "$deb" "$work/secunda.deb" >/dev/null

echo "== AppImage"
cp -a "$tree" "$work/image"
cp Linux/Packaging/secunda.desktop Linux/Packaging/icons/256.png "$work/image/"
mv "$work/image/256.png" "$work/image/secunda.png"
ln -s secunda.png "$work/image/.DirIcon"
ln -s usr/lib/secunda/secunda "$work/image/AppRun"
# The official launcher, pinned: a changed file fails the build.
release=https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
curl -fsSL --retry 3 -o "$work/runtime" "$release"
echo "2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d  $work/runtime" | sha256sum -c --quiet
mksquashfs "$work/image" "$work/squashfs" -root-owned -noappend -comp zstd -Xcompression-level 19 -quiet -no-progress
cat "$work/runtime" "$work/squashfs" > "$work/secunda.AppImage"
chmod 755 "$work/secunda.AppImage"

rm -f Linux/*.AppImage Linux/*.deb
cp "$work/secunda.AppImage" "Linux/Secunda-$version-x86_64.AppImage"
cp "$work/secunda.deb" "Linux/secunda_${version}_amd64.deb"
ls -lh Linux/*.AppImage Linux/*.deb | awk '{print $5, $9}'
