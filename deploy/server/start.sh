#!/usr/bin/env bash
set -euo pipefail

tag="$1"
dir=/opt/fellowshipanalyzer

printf 'API_TAG=%s\n' "$tag" > "${dir}/.env"
cd "$dir"
docker compose up -d --remove-orphans
