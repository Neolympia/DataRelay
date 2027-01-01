#!/usr/bin/env bash
# The container image, built and started as docs/container.md says, until the
# page answers over HTTPS. A base image that is gone, or a program that does
# not start on it, fails here. For a Linux computer used once, as CI's are: it
# writes the key file in this folder and leaves the container running.
#
# Usage: scripts/check-image.sh

set -euo pipefail
cd "$(dirname "$0")/.."

# Docker's own statement of origin would make the image a list of two; a
# release signs one of its own, for the image alone.
export BUILDX_NO_DEFAULT_ATTESTATIONS=1
docker compose build

# Only the key file's owner may read it: the container's account, 1654.
(umask 077 && head -c 32 /dev/urandom >datarelay-key-protector)
sudo chown 1654 datarelay-key-protector

trap 'docker compose logs' ERR
docker compose up -d
scripts/check-page.sh https://localhost:5443
