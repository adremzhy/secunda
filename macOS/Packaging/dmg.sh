#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/../.."
export DEVELOPER_DIR="${DEVELOPER_DIR:-/Applications/Xcode.app/Contents/Developer}"
mkdir -p .build dist
if [[ "${1:-}" != "--skip-build" ]]; then
    xcodebuild -project macOS/CodeTime.xcodeproj -scheme CodeTime -configuration Release \
        -derivedDataPath .build/Derived10 'ARCHS=arm64 x86_64' ONLY_ACTIVE_ARCH=NO \
        'EXCLUDED_ARCHS=' CODE_SIGN_INJECT_BASE_ENTITLEMENTS=NO \
        GCC_GENERATE_DEBUGGING_SYMBOLS=NO SWIFT_SERIALIZE_DEBUGGING_OPTIONS=NO REGISTER_EXECUTION_POLICY_EXCEPTION=NO build
fi
app="$PWD/.build/Derived10/Build/Products/Release/CodeTime.app"
version=$(plutil -extract CFBundleShortVersionString raw "$app/Contents/Info.plist")
image="$PWD/dist/CodeTime-$version-Universal.dmg"
if [[ -e "$image" ]]; then
    echo "Output already exists: $image" >&2
    exit 1
fi
work=$(mktemp -d "$PWD/.build/pack.XXXXXXXX")
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/CodeTime"
ditto --noextattr --norsrc "$app" "$work/CodeTime/CodeTime.app"
cp macOS/Packaging/Install.txt "$work/CodeTime/Install.txt"
ln -s /Applications "$work/CodeTime/Applications"
check_bundle() {
    local bundle="$1"
    codesign --verify --deep --strict --all-architectures "$bundle"
    local binary arches
    for binary in "$bundle/Contents/MacOS/CodeTime" "$bundle/Contents/PlugIns/CodeTimeWidget.appex/Contents/MacOS/CodeTimeWidget"; do
        arches=" $(lipo -archs "$binary") "
        echo "$arches"
        [[ "$arches" == *" arm64 "* && "$arches" == *" x86_64 "* ]] || exit 1
    done
    if find "$bundle" \( -name '*.sqlite*' -o -name '*.csv' -o -name 'display.json' -o -name '*.db' -o -name '*.log' \) | grep -q .; then
        echo 'Unexpected user data' >&2
        exit 1
    fi
    if LC_ALL=C grep -raFl "$HOME/" "$bundle"; then
        echo 'Local paths detected' >&2
        exit 1
    fi
}
check_bundle "$work/CodeTime/CodeTime.app"
hdiutil create -quiet -volname CodeTime -srcfolder "$work/CodeTime" -format UDZO \
    -fs HFS+ -imagekey zlib-level=9 "$work/CodeTime.dmg"
hdiutil verify "$work/CodeTime.dmg"
mv "$work/CodeTime.dmg" "$image"
shasum -a 256 "$image"
