#!/usr/bin/env bash
# Installs apt packages: apt_install.sh <package>... A stalled or unreachable Ubuntu archive fails the attempt within
# minutes instead of at the job timeout, and a failed attempt is repeated once.
set -u

APT_OPTIONS=(-o Acquire::Retries=3 -o Acquire::http::Timeout=30 -o Acquire::https::Timeout=30)
export DEBIAN_FRONTEND=noninteractive

for attempt in 1 2; do
  # Acquire timeouts don't catch a connection that still trickles data, so the whole command has a limit too.
  if timeout 180 apt-get "${APT_OPTIONS[@]}" update &&
    timeout 300 apt-get "${APT_OPTIONS[@]}" install -y --no-install-recommends "$@"; then
    exit 0
  fi
  [ "$attempt" -lt 2 ] && echo "apt-get failed; retrying in 30 s" >&2 && sleep 30
done
echo "apt-get failed twice" >&2
exit 1
