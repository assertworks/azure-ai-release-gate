#!/usr/bin/env bash
# Shared by verify.sh and protect-main.sh. Source it; do not run it.
# shellcheck disable=SC2034  # the variables below are read by the scripts that source this file

INFRA_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
RULESET_NAME="release gate"
REQUIRED_CHECKS='["build and test","infrastructure tests","release gate","retrieval check","secret scan"]'
REPO_VARIABLES='["AZURE_CLIENT_ID","AZURE_OPENAI_ENDPOINT","AZURE_SUBSCRIPTION_ID","AZURE_TENANT_ID"]'

require_tools() {
  local tool
  for tool in "$@"; do
    command -v "$tool" >/dev/null 2>&1 || { echo "infra: '$tool' is required and was not found." >&2; exit 2; }
  done
}
