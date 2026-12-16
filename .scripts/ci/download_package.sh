#!/usr/bin/env bash
# Downloads a file from this project's package registry (a generic package), or else from the fallback URL, and verifies its checksum.
# Before changing a version, upload the new file to the registry. Until then, every job uses the fallback URL.
# Usage: download_package.sh <package> <version> <file> <sha256> <fallback URL> <destination>
set -eu

package=$1 version=$2 file=$3 sha256=$4 fallback_url=$5 destination=$6

download() {
  wget -nv --tries=2 --timeout=30 -O "$destination" "$@" && echo "$sha256  $destination" | sha256sum -c -
}

# No redirects here: wget would send the token to the new address too.
if ! download --max-redirect=0 --header="JOB-TOKEN: $CI_JOB_TOKEN" "$CI_API_V4_URL/projects/$CI_PROJECT_ID/packages/generic/$package/$version/$file"; then
  echo "Couldn't download $file from the package registry, trying $fallback_url" >&2
  download "$fallback_url"
fi
