#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/../.."
export DEVELOPER_DIR="${DEVELOPER_DIR:-/Applications/Xcode.app/Contents/Developer}"
mkdir -p .build dist
if [[ "${1:-}" != "--skip-build" ]]; then
    xcodebuild -project macOS/Secunda.xcodeproj -scheme Secunda -configuration Release \
        -derivedDataPath .build/Derived 'ARCHS=arm64 x86_64' ONLY_ACTIVE_ARCH=NO \
        'EXCLUDED_ARCHS=' CODE_SIGN_INJECT_BASE_ENTITLEMENTS=NO \
        GCC_GENERATE_DEBUGGING_SYMBOLS=NO SWIFT_SERIALIZE_DEBUGGING_OPTIONS=NO REGISTER_EXECUTION_POLICY_EXCEPTION=NO build
fi
app="$PWD/.build/Derived/Build/Products/Release/Secunda.app"
version=$(plutil -extract CFBundleShortVersionString raw "$app/Contents/Info.plist")
image="$PWD/dist/Secunda-$version-Universal.dmg"
if [[ -e "$image" ]]; then
    echo "Output already exists: $image" >&2
    exit 1
fi
work=$(mktemp -d "$PWD/.build/pack.XXXXXXXX")
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/Secunda"
ditto --noextattr --norsrc "$app" "$work/Secunda/Secunda.app"
cp macOS/Packaging/Install.txt "$work/Secunda/Install.txt"
ln -s /Applications "$work/Secunda/Applications"
check_bundle() {
    local bundle="$1"
    codesign --verify --deep --strict --all-architectures "$bundle"
    local binary arches
    for binary in "$bundle/Contents/MacOS/Secunda" "$bundle/Contents/PlugIns/SecundaWidget.appex/Contents/MacOS/SecundaWidget"; do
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
check_bundle "$work/Secunda/Secunda.app"
hdiutil create -quiet -volname Secunda -srcfolder "$work/Secunda" -format UDZO \
    -fs HFS+ -imagekey zlib-level=9 "$work/Secunda.dmg"
hdiutil verify "$work/Secunda.dmg"
mv "$work/Secunda.dmg" "$image"
shasum -a 256 "$image"
