#!/bin/sh
# Tests, publishes and packs CodeTime for x86_64. Runs in the container or on any Linux
# with the .NET 10 SDK, curl, mksquashfs and dpkg-deb.
set -eu
cd "$(dirname "$0")/../.."
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Shared/Directory.Build.props)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
export ArtifactsPath="$work/out" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

echo "== Tests"
dotnet run --project Shared/Tests/Tests.csproj -v q | tail -n 1

echo "== CodeTime $version for x86_64"
dotnet publish Linux/CodeTime.csproj -c Release -r linux-x64 --self-contained -v q -o "$work/app" \
    -p:PublishSingleFile=true -p:PublishTrimmed=true -p:TrimMode=partial -p:DebugType=none

# Both packages hold the same tree.
tree=$work/tree
install -d "$tree/usr/lib/codetime" "$tree/usr/bin" "$tree/usr/share/applications" "$tree/usr/share/metainfo" "$tree/usr/share/doc/codetime"
cp "$work/app/"* "$tree/usr/lib/codetime/"
chmod 644 "$tree/usr/lib/codetime/"*
chmod 755 "$tree/usr/lib/codetime/codetime"
ln -s ../lib/codetime/codetime "$tree/usr/bin/codetime"
install -m 644 Linux/Packaging/codetime.desktop "$tree/usr/share/applications/"
sed "s/@VERSION@/$version/" Linux/Packaging/codetime.metainfo.xml > "$tree/usr/share/metainfo/codetime.metainfo.xml"
cat LICENSE Linux/Packaging/NOTICES.txt > "$tree/usr/share/doc/codetime/copyright"
for size in 48 128 256; do install -D -m 644 "Linux/Packaging/icons/$size.png" "$tree/usr/share/icons/hicolor/${size}x$size/apps/codetime.png"; done

echo "== .deb"
deb=$work/deb
cp -a "$tree" "$deb"
install -d "$deb/DEBIAN"
sed -e "s/@VERSION@/$version/" -e "s/@SIZE@/$(du -sk "$deb/usr" | cut -f1)/" Linux/Packaging/control > "$deb/DEBIAN/control"
dpkg-deb --root-owner-group -Zxz --build "$deb" "$work/codetime.deb" >/dev/null

echo "== AppImage"
cp -a "$tree" "$work/image"
cp Linux/Packaging/codetime.desktop Linux/Packaging/icons/256.png "$work/image/"
mv "$work/image/256.png" "$work/image/codetime.png"
ln -s codetime.png "$work/image/.DirIcon"
ln -s usr/lib/codetime/codetime "$work/image/AppRun"
# The official launcher, pinned: a changed file fails the build.
release=https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
curl -fsSL --retry 3 -o "$work/runtime" "$release"
echo "2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d  $work/runtime" | sha256sum -c --quiet
mksquashfs "$work/image" "$work/squashfs" -root-owned -noappend -comp zstd -Xcompression-level 19 -quiet -no-progress
cat "$work/runtime" "$work/squashfs" > "$work/codetime.AppImage"
chmod 755 "$work/codetime.AppImage"

rm -f Linux/*.AppImage Linux/*.deb
cp "$work/codetime.AppImage" "Linux/CodeTime-$version-x86_64.AppImage"
cp "$work/codetime.deb" "Linux/codetime_${version}_amd64.deb"
ls -lh Linux/*.AppImage Linux/*.deb | awk '{print $5, $9}'
