#!/usr/bin/env bash
# Installs xsltproc without apt-get, whose package index (about 50 MB) is the part that stalls when the Ubuntu archive is slow.
# The Unity images (Ubuntu 22.04) already have libxml2 and jq. Launchpad keeps every published version, so the fallback URLs don't expire.
set -eu

# A new version also needs both files in the package registry, see download_package.sh.
VERSION="1.1.34-4ubuntu0.22.04.5"
DEB_DIR=$(mktemp -d)
trap 'rm -rf "$DEB_DIR"' EXIT

# Usage: download_deb <name> <sha256>
download_deb() {
  local file="${1}_${VERSION}_amd64.deb"
  ./.scripts/ci/download_package.sh xsltproc "$VERSION" "$file" "$2" "https://launchpad.net/ubuntu/+archive/primary/+files/$file" "$DEB_DIR/$file"
}

download_deb libxslt1.1 5e50bc83e9365942cf63272d8a45ce71170aaf4a1a4e3c4b30f591f6194d77ef
download_deb xsltproc 1828919c1d180dcfe0eb1af16dd213f605e8eb559689d3ba7cd808f9636a0f79
dpkg -i "$DEB_DIR"/*.deb
