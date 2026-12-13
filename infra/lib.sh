#!/usr/bin/env bash
# Shared by provision.sh, verify.sh and teardown.sh. Source it; do not run it.
# shellcheck disable=SC2034  # the variables below are read by the scripts that source this file

INFRA_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PARAMS="$INFRA_DIR/parameters.json"
DEPLOYMENT_NAME="ai-release-gate"
RULESET_NAME="release gate"
REQUIRED_CHECKS='["build and test","release gate","secret scan"]'
REPO_VARIABLES='["AZURE_CLIENT_ID","AZURE_OPENAI_ENDPOINT","AZURE_SUBSCRIPTION_ID","AZURE_TENANT_ID"]'

require_tools() {
  local tool
  for tool in az gh jq; do
    command -v "$tool" >/dev/null 2>&1 || { echo "infra: '$tool' is required and was not found." >&2; exit 2; }
  done
}

require_parameters() {
  jq -e '.location != "" and .answerModel.name != "" and .answerModel.version != ""
         and .judgeModel.name != "" and .judgeModel.version != ""' "$PARAMS" >/dev/null || {
    echo "infra/parameters.json: set location and both models before provisioning." >&2
    exit 2
  }
}

# Fills TEMPLATE_ARGS with the arguments every deployment command takes, so that
# provisioning, the preview and the no-change check all describe the same thing.
template_args() {
  local repo="$1" group="$2" maintainer
  maintainer="$(az ad signed-in-user show --query id -o tsv --only-show-errors 2>/dev/null || true)"
  TEMPLATE_ARGS=(
    --name "$DEPLOYMENT_NAME"
    --location "$(jq -r .location "$PARAMS")"
    --template-file "$INFRA_DIR/main.bicep"
    --parameters
    "resourceGroupName=$group"
    "repository=$repo"
    "answerModel=$(jq -c .answerModel "$PARAMS")"
    "judgeModel=$(jq -c .judgeModel "$PARAMS")"
    "deploymentSku=$(jq -r .deploymentSku "$PARAMS")"
    "capacity=$(jq -r .capacity "$PARAMS")"
    "maintainerObjectId=$maintainer"
  )
}
