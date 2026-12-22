#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/../.."
export DEVELOPER_DIR="${DEVELOPER_DIR:-/Applications/Xcode.app/Contents/Developer}"
export CLANG_MODULE_CACHE_PATH="$PWD/.build/modules"
mkdir -p .build
xcrun swiftc -swift-version 6 macOS/Core/{Batch,Time,Store,Report}.swift \
    macOS/App/{Preferences,Backups,Model,DashboardLayout}.swift macOS/Tests/Check.swift -o .build/Check
.build/Check "$@"
