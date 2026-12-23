#!/bin/sh
# Builds the AppImage and the .deb into this folder. Needs only Docker.
set -eu
root=$(cd "$(dirname "$0")/.." && pwd)
docker build -q -t secunda-build "$root/Linux/Packaging" >/dev/null
exec docker run --rm -v "$root:/src" -v secunda-packages:/root/.nuget/packages -w /src secunda-build Linux/Packaging/package.sh
