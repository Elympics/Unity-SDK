#!/usr/bin/env bash
# Installs xsltproc without apt-get, whose package index (about 50 MB) is the part that stalls when the Ubuntu archive is slow.
# The Unity images (Ubuntu 22.04) already have libxml2 and jq.
# The files come from this project's package registry, or else from Launchpad, which keeps every published version.
# When changing VERSION, upload both files to the registry (generic package "xsltproc") and update the checksums.
set -eu

VERSION="1.1.34-4ubuntu0.22.04.5"
PACKAGES=(
  "libxslt1.1 5e50bc83e9365942cf63272d8a45ce71170aaf4a1a4e3c4b30f591f6194d77ef"
  "xsltproc 1828919c1d180dcfe0eb1af16dd213f605e8eb559689d3ba7cd808f9636a0f79"
)
REGISTRY_URL="$CI_API_V4_URL/projects/$CI_PROJECT_ID/packages/generic/xsltproc/$VERSION"
LAUNCHPAD_URL="https://launchpad.net/ubuntu/+archive/primary/+files"

DEB_DIR=$(mktemp -d)
trap 'rm -rf "$DEB_DIR"' EXIT

# Usage: download_packages <base URL> [wget options]
download_packages() {
  local source=$1 entry name sha256 file
  shift
  for entry in "${PACKAGES[@]}"; do
    read -r name sha256 <<< "$entry"
    file="${name}_${VERSION}_amd64.deb"
    wget -nv --tries=2 --timeout=30 "$@" -O "$DEB_DIR/$file" "$source/$file" || return 1
    echo "$sha256  $DEB_DIR/$file" | sha256sum -c --quiet - || return 1
  done
}

# wget would send the token to a redirect's target too.
if ! download_packages "$REGISTRY_URL" --max-redirect=0 --header="JOB-TOKEN: $CI_JOB_TOKEN"; then
  echo "Couldn't download xsltproc from the package registry, trying Launchpad" >&2
  download_packages "$LAUNCHPAD_URL"
fi
dpkg -i "$DEB_DIR"/*.deb
