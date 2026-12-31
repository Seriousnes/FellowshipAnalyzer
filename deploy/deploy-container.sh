#!/usr/bin/env bash
# Deploys one image tag through TrustedDeploy and prints the deployment's output. It fails unless the new container
# becomes ready.
#
#     deploy-container.sh <app> <tag> < environment.json
#
# stdin is a JSON object of secret settings for the container. DEPLOY_URL is the server's URL, and REGISTRY_TOKEN can
# pull the image. The job needs the id-token: write permission.
set -euo pipefail

server="${DEPLOY_URL:?The repository variable DEPLOY_URL is empty}"
server="${server%/}"
[[ "$server" == https://* ]] || { echo "DEPLOY_URL must begin with https://." >&2; exit 1; }
: "${REGISTRY_TOKEN:?REGISTRY_TOKEN is empty}"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
jq -c --arg app "${1:?No app}" --arg tag "${2:?No tag}" \
  '{action: $app, parameters: {$tag}, registryToken: env.REGISTRY_TOKEN, environment: .}' > "$work/request.json"

# The token's audience has the hash of the request's exact bytes.
hash="$(sha256sum < "$work/request.json" | cut -d' ' -f1)"
printf 'Authorization: Bearer %s' "$ACTIONS_ID_TOKEN_REQUEST_TOKEN" > "$work/github-header"
curl -sSf --retry 3 --max-time 30 -H "@$work/github-header" "$ACTIONS_ID_TOKEN_REQUEST_URL&audience=$server/$hash" |
  jq -j '"Authorization: Bearer " + (.value // error("GitHub returned no token"))' > "$work/server-header"

curl -sSfN --connect-timeout 15 -H "@$work/server-header" --data-binary "@$work/request.json" "$server/run" |
  tee "$work/output"
[ "$(tail -n 1 "$work/output")" = "TrustedDeploy: exit 0" ] || { echo "The deployment failed." >&2; exit 1; }
