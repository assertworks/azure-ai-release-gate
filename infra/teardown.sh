#!/usr/bin/env bash
# Removes everything provision.sh created in Azure, and the repository variables.
# The ruleset on main is left in place: it protects the branch whether or not the gate can run.
set -euo pipefail

# shellcheck source=infra/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

usage() { echo "usage: infra/teardown.sh --repo <owner/name> --yes [--resource-group <name>]" >&2; exit 2; }

GROUP="rg-ai-release-gate"
REPO=""
CONFIRMED=0
while [ $# -gt 0 ]; do
  case "$1" in
    --repo) REPO="${2:-}"; shift 2 ;;
    --resource-group) GROUP="${2:-}"; shift 2 ;;
    --yes) CONFIRMED=1; shift ;;
    *) usage ;;
  esac
done
[ -n "$REPO" ] && [ "$CONFIRMED" -eq 1 ] || usage
require_tools

# A deleted AI resource is kept for recovery and blocks its name until purged, so note it first.
account="$(az cognitiveservices account list --resource-group "$GROUP" --query '[0].{name:name,location:location}' --output json --only-show-errors 2>/dev/null || echo null)"

echo "azure: deleting resource group $GROUP"
az group delete --name "$GROUP" --yes --only-show-errors

if [ "$account" != "null" ] && [ -n "$account" ]; then
  az cognitiveservices account purge --resource-group "$GROUP" \
    --name "$(jq -r .name <<<"$account")" --location "$(jq -r .location <<<"$account")" --only-show-errors
  echo "azure: purged the deleted AI resource so its name can be used again"
fi
az deployment sub delete --name "$DEPLOYMENT_NAME" --only-show-errors 2>/dev/null || true

for variable in $(jq -r '.[]' <<<"$REPO_VARIABLES"); do
  gh variable delete "$variable" --repo "$REPO" 2>/dev/null || true
done
echo "github: repository variables removed from $REPO"
