#!/usr/bin/env bash
# Installs xsltproc without apt-get, whose package index (about 50 MB) is the part that stalls when the Ubuntu archive is slow.
# The Unity images (Ubuntu 22.04) already have libxml2 and jq. Launchpad keeps every published version, so these URLs don't expire.
# Sources in order: Launchpad, the Ubuntu archive pool (has the version while it's current), then apt-get with a time limit.
set -eu

VERSION="1.1.34-4ubuntu0.22.04.5"
PACKAGES=(
  "libxslt1.1 5e50bc83e9365942cf63272d8a45ce71170aaf4a1a4e3c4b30f591f6194d77ef"
  "xsltproc 1828919c1d180dcfe0eb1af16dd213f605e8eb559689d3ba7cd808f9636a0f79"
)
SOURCES=(
  "https://launchpad.net/ubuntu/+archive/primary/+files"
  "http://archive.ubuntu.com/ubuntu/pool/main/libx/libxslt"
)

DEB_DIR=$(mktemp -d)
trap 'rm -rf "$DEB_DIR"' EXIT

download_packages() {
  local source=$1 entry name sha256 file
  for entry in "${PACKAGES[@]}"; do
    read -r name sha256 <<< "$entry"
    file="${name}_${VERSION}_amd64.deb"
    wget -nv --tries=2 --timeout=30 -O "$DEB_DIR/$file" "$source/$file" || return 1
    echo "$sha256  $DEB_DIR/$file" | sha256sum -c --quiet - || return 1
  done
}

for source in "${SOURCES[@]}"; do
  if download_packages "$source"; then
    dpkg -i "$DEB_DIR"/*.deb
    exit 0
  fi
  echo "Couldn't download xsltproc from $source" >&2
  rm -f "$DEB_DIR"/*.deb
done

echo "Falling back to apt-get" >&2
timeout 600 apt-get -o Acquire::Retries=1 -o Acquire::http::Timeout=30 update
timeout 300 apt-get install -y --no-install-recommends xsltproc
