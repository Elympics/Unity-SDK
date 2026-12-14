#!/usr/bin/env bash
# Installs xsltproc without apt-get, whose package index (about 50 MB) is the part that stalls when the Ubuntu archive is slow.
# The Unity images (Ubuntu 22.04) already have libxml2 and jq. Launchpad keeps every published version, so these URLs don't expire.
set -eu

VERSION="1.1.34-4ubuntu0.22.04.5"
PACKAGES=(
  "libxslt1.1 5e50bc83e9365942cf63272d8a45ce71170aaf4a1a4e3c4b30f591f6194d77ef"
  "xsltproc 1828919c1d180dcfe0eb1af16dd213f605e8eb559689d3ba7cd808f9636a0f79"
)

DEB_DIR=$(mktemp -d)
for entry in "${PACKAGES[@]}"; do
  read -r name sha256 <<< "$entry"
  file="${name}_${VERSION}_amd64.deb"
  wget -q --tries=3 --timeout=30 -O "$DEB_DIR/$file" "https://launchpad.net/ubuntu/+archive/primary/+files/$file"
  echo "$sha256  $DEB_DIR/$file" | sha256sum -c -
done
dpkg -i "$DEB_DIR"/*.deb
rm -rf "$DEB_DIR"
