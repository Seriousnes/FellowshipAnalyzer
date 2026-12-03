#!/usr/bin/env bash
# Prepares the Lightsail instance for the API container, once. Docker and Caddy are there already for the codex
# (Fellowship_Data_Extractor/deploy/server/setup.sh). Run it from the repository root:
#
#     scp deploy/caddy/api.caddy deploy/server/setup.sh ubuntu@foundry.seriousnes.com:/tmp/
#     ssh ubuntu@foundry.seriousnes.com bash /tmp/setup.sh /tmp/api.caddy
set -euo pipefail

site="$1"

sudo install -d -o ubuntu -g ubuntu /opt/fellowshipanalyzer

sudo install -m 0644 "$site" /etc/caddy/sites/fellowshipanalyzer-api.caddy
if [ ! -e /var/log/caddy/fellowshipanalyzer-api.log ]; then
  sudo install -m 0600 -o caddy -g caddy /dev/null /var/log/caddy/fellowshipanalyzer-api.log
fi

if ! sudo caddy validate --adapter caddyfile --config /etc/caddy/Caddyfile; then
  sudo rm -f /etc/caddy/sites/fellowshipanalyzer-api.caddy
  exit 1
fi

sudo systemctl reload caddy
