#!/usr/bin/env bash
# Adds the API's Caddy site to the Lightsail instance, once. Docker, Caddy and TrustedDeploy are there already
# (Fellowship_Data_Extractor/README.md, "Deploy"). Run it from the repository root:
#
#     scp deploy/caddy/api.caddy deploy/server/setup.sh ubuntu@foundry.seriousnes.com:/tmp/
#     ssh ubuntu@foundry.seriousnes.com bash /tmp/setup.sh /tmp/api.caddy
#
# TrustedDeploy's web UI has the container's settings:
#
#     Name            fellowshipanalyzer-api
#     Image           ghcr.io/seriousnes/fellowshipanalyzer-api
#     Host port       5281
#     Container port  8080
#     Health path     /health
#     Memory          384
#     Settings        DOTNET_gcServer=0
#                     DOTNET_GCHeapHardLimit=0x10000000
#                     ASPNETCORE_URLS=http://+:8080
#
# Its trusted publisher is this repository, deploy-aws.yml and refs/heads/master. The repository variable DEPLOY_URL is
# TrustedDeploy's URL.
set -euo pipefail

site="$1"

sudo install -m 0644 "$site" /etc/caddy/sites/fellowshipanalyzer-api.caddy
if [ ! -e /var/log/caddy/fellowshipanalyzer-api.log ]; then
  sudo install -m 0600 -o caddy -g caddy /dev/null /var/log/caddy/fellowshipanalyzer-api.log
fi

if ! sudo caddy validate --adapter caddyfile --config /etc/caddy/Caddyfile; then
  sudo rm -f /etc/caddy/sites/fellowshipanalyzer-api.caddy
  exit 1
fi

sudo systemctl reload caddy
