#!/usr/bin/env bash
# Prepares the Lightsail instance for the API container, once. Docker and Caddy are there already for the codex
# (Fellowship_Data_Extractor/deploy/server/setup.sh). Run it from the repository root:
#
#     scp deploy/caddy/api.caddy deploy/server/setup.sh deploy/server/api-deploy.sh ubuntu@foundry.seriousnes.com:/tmp/
#     ssh ubuntu@foundry.seriousnes.com bash /tmp/setup.sh /tmp/api.caddy
#
# The deploy workflow signs in as api-deploy, and its key runs api-deploy.sh alone. The public key goes in
# /home/api-deploy/.ssh/authorized_keys after these options:
#
#     restrict,command="sudo /usr/local/sbin/api-deploy $SSH_ORIGINAL_COMMAND" ssh-ed25519 ...
set -euo pipefail

site="$1"
script_dir="$(cd "$(dirname "$0")" && pwd)"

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

id api-deploy > /dev/null 2>&1 || sudo useradd --create-home --shell /bin/sh api-deploy
sudo install -d -m 0755 -o root -g root /home/api-deploy/.ssh
sudo install -m 0755 -o root -g root "${script_dir}/api-deploy.sh" /usr/local/sbin/api-deploy
echo 'api-deploy ALL=(root) NOPASSWD: /usr/local/sbin/api-deploy' | sudo tee /etc/sudoers.d/api-deploy > /dev/null
sudo chmod 0440 /etc/sudoers.d/api-deploy
sudo visudo -cf /etc/sudoers.d/api-deploy
