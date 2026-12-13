#!/usr/bin/env bash
# Creates, or brings up to date, everything the live gate needs: the Azure resources in
# main.bicep, the four repository variables, and the ruleset on main. Safe to run again.
# With --what-if it only prints what Azure would change and touches nothing.
set -euo pipefail

# shellcheck source=infra/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

usage() { echo "usage: infra/provision.sh --repo <owner/name> [--resource-group <name>] [--what-if]" >&2; exit 2; }

GROUP="rg-ai-release-gate"
REPO=""
PREVIEW=0
while [ $# -gt 0 ]; do
  case "$1" in
    --repo) REPO="${2:-}"; shift 2 ;;
    --resource-group) GROUP="${2:-}"; shift 2 ;;
    --what-if) PREVIEW=1; shift ;;
    *) usage ;;
  esac
done
[ -n "$REPO" ] || usage
require_tools
require_parameters
template_args "$REPO" "$GROUP"

if [ "$PREVIEW" -eq 1 ]; then
  az deployment sub what-if "${TEMPLATE_ARGS[@]}"
  echo "preview only: nothing was created or changed."
  exit 0
fi

echo "azure: deploying $DEPLOYMENT_NAME into $GROUP"
az deployment sub create "${TEMPLATE_ARGS[@]}" --only-show-errors --output none
outputs="$(az deployment sub show --name "$DEPLOYMENT_NAME" --query properties.outputs --output json)"

# Identifiers and an address, not credentials: nothing here can sign in on its own.
set_variable() { gh variable set "$1" --repo "$REPO" --body "$(jq -r ".$2.value" <<<"$outputs")"; }
set_variable AZURE_CLIENT_ID clientId
set_variable AZURE_TENANT_ID tenantId
set_variable AZURE_SUBSCRIPTION_ID subscriptionId
set_variable AZURE_OPENAI_ENDPOINT endpoint
echo "github: four repository variables set on $REPO"

# The ruleset requires a pull request, so it can only follow the first push of main.
if gh api "repos/$REPO/branches/main" >/dev/null 2>&1; then
  ruleset_id="$(gh api "repos/$REPO/rulesets" --jq "[.[] | select(.name == \"$RULESET_NAME\") | .id][0] // empty")"
  if [ -z "$ruleset_id" ]; then
    gh api --method POST "repos/$REPO/rulesets" --input "$INFRA_DIR/ruleset.json" >/dev/null
  else
    gh api --method PUT "repos/$REPO/rulesets/$ruleset_id" --input "$INFRA_DIR/ruleset.json" >/dev/null
  fi
  echo "github: ruleset '$RULESET_NAME' applied to main"
else
  echo "github: ruleset NOT applied: main does not exist on $REPO yet. Push main, then run this again."
fi

echo "done. Check the result with: infra/verify.sh --repo $REPO --resource-group $GROUP"
