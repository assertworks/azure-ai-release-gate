#!/usr/bin/env bash
# Checks that the infrastructure is what docs/design/0001 says it is. Read-only.
# Prints one line per check and exits non-zero if any check fails.
# The data-plane checks (I2, I3, I7) are .NET tests: see tests/ReleaseGate.Tests/Live.
set -uo pipefail

# shellcheck source=infra/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

usage() { echo "usage: infra/verify.sh --repo <owner/name> [--resource-group <name>]" >&2; exit 2; }

GROUP="rg-ai-release-gate"
REPO=""
while [ $# -gt 0 ]; do
  case "$1" in
    --repo) REPO="${2:-}"; shift 2 ;;
    --resource-group) GROUP="${2:-}"; shift 2 ;;
    *) usage ;;
  esac
done
[ -n "$REPO" ] || usage
require_tools

failures=0
pass() { printf 'PASS  %-4s %s\n' "$1" "$2"; }
fail() { printf 'FAIL  %-4s %s: %s\n' "$1" "$2" "$3"; failures=$((failures + 1)); }

# Prints the command's JSON, or nothing when it cannot be read (signed out, or it does not exist).
azq() { az "$@" --only-show-errors -o json 2>/dev/null || true; }
ghq() { gh "$@" 2>/dev/null || true; }
present() { [ -n "$1" ] && [ "$1" != "null" ] && [ "$1" != "[]" ]; }

# I1: the resource exists, and a key cannot be used on it.
title="the AI resource exists with key access disabled"
account="$(azq cognitiveservices account list -g "$GROUP" --query '[0]')"
account_name=""; account_id=""
if ! present "$account"; then
  fail I1 "$title" "no AI resource could be read in $GROUP"
else
  account_name="$(jq -r .name <<<"$account")"
  account_id="$(jq -r .id <<<"$account")"
  if jq -e '.properties.disableLocalAuth == true and ((.properties.customSubDomainName // "") != "")' <<<"$account" >/dev/null; then
    pass I1 "$title"
  else
    fail I1 "$title" "disableLocalAuth=$(jq -r .properties.disableLocalAuth <<<"$account"), subdomain=$(jq -r '.properties.customSubDomainName // "none"' <<<"$account")"
  fi
fi

# I4: exactly the two deployments, pinned to the versions in parameters.json.
title="exactly gate-answer and gate-judge exist, pinned"
deployments=""
[ -n "$account_name" ] && deployments="$(azq cognitiveservices account deployment list -g "$GROUP" -n "$account_name")"
if ! present "$deployments"; then
  fail I4 "$title" "no deployments could be read"
else
  expected="$(jq -c '[{n:"gate-answer",m:.answerModel.name,v:.answerModel.version},{n:"gate-judge",m:.judgeModel.name,v:.judgeModel.version}]' "$PARAMS")"
  actual="$(jq -c '[.[] | {n:.name,m:.properties.model.name,v:.properties.model.version}] | sort_by(.n)' <<<"$deployments")"
  upgrades="$(jq -c '[.[].properties.versionUpgradeOption] | unique' <<<"$deployments")"
  if [ "$actual" = "$expected" ] && [ "$upgrades" = '["NoAutoUpgrade"]' ]; then
    pass I4 "$title"
  else
    fail I4 "$title" "found $actual with upgrade policy $upgrades, expected $expected"
  fi
fi

# I5: the pipeline identity holds one role, on the resource and nowhere else.
title="the pipeline identity holds one inference role, on the resource only"
identity="$(azq identity list -g "$GROUP" --query '[0]')"
identity_name=""
if ! present "$identity"; then
  fail I5 "$title" "no managed identity could be read in $GROUP"
else
  identity_name="$(jq -r .name <<<"$identity")"
  assignments="$(azq role assignment list --assignee "$(jq -r .principalId <<<"$identity")" --all)"
  if jq -e --arg scope "$account_id" 'length == 1
        and .[0].roleDefinitionName == "Cognitive Services OpenAI User"
        and ((.[0].scope | ascii_downcase) == ($scope | ascii_downcase))' <<<"${assignments:-[]}" >/dev/null; then
    pass I5 "$title"
  else
    fail I5 "$title" "found $(jq -c '[.[] | {role:.roleDefinitionName,scope}]' <<<"${assignments:-[]}")"
  fi
fi

# I6: the identity trusts this repository's pull requests and default branch, and nothing else.
title="the pipeline identity trusts only $REPO"
credentials=""
[ -n "$identity_name" ] && credentials="$(azq identity federated-credential list -g "$GROUP" --identity-name "$identity_name")"
if ! present "$credentials"; then
  fail I6 "$title" "no federated credentials could be read"
else
  expected="$(jq -cn --arg r "$REPO" '["repo:\($r):pull_request","repo:\($r):ref:refs/heads/main"]')"
  if jq -e --argjson expected "$expected" '([.[].subject] | sort) == $expected
        and ([.[].issuer] | unique) == ["https://token.actions.githubusercontent.com"]
        and ([.[].audiences[]] | unique) == ["api://AzureADTokenExchange"]' <<<"$credentials" >/dev/null; then
    pass I6 "$title"
  else
    fail I6 "$title" "found $(jq -c '[.[] | {subject,issuer}]' <<<"$credentials")"
  fi
fi

# I8: GitHub holds the four variables and no secret.
title="the repository holds the four variables and no secret"
variables="$(ghq variable list -R "$REPO" --json name --jq '[.[].name] | sort | tojson')"
secrets="$(ghq secret list -R "$REPO" --json name --jq 'length')"
if [ "$variables" = "$REPO_VARIABLES" ] && [ "$secrets" = "0" ]; then
  pass I8 "$title"
else
  fail I8 "$title" "variables=${variables:-unreadable}, secret count=${secrets:-unreadable}"
fi

# I9: main cannot be merged past a failed check.
title="main requires a pull request and every check"
rules="$(ghq api "repos/$REPO/rules/branches/main")"
if jq -e --argjson checks "$REQUIRED_CHECKS" 'any(.[]; .type == "pull_request")
      and ([.[] | select(.type == "required_status_checks") | .parameters.required_status_checks[].context] | sort) == ($checks | sort)' <<<"${rules:-[]}" >/dev/null 2>&1; then
  pass I9 "$title"
else
  fail I9 "$title" "the rules on main could not be read or do not require $REQUIRED_CHECKS"
fi

# I10: provisioning again would change nothing.
title="provisioning again would change nothing"
if ! present "$account"; then
  fail I10 "$title" "nothing is provisioned"
else
  template_args "$REPO" "$GROUP"
  changes="$(azq deployment sub what-if "${TEMPLATE_ARGS[@]}" --no-pretty-print | jq -c '[.changes[] | select(.changeType != "NoChange" and .changeType != "Ignore") | {type:.changeType, id:.resourceId}]' 2>/dev/null)"
  if [ "$changes" = "[]" ]; then
    pass I10 "$title"
  else
    fail I10 "$title" "the preview reports ${changes:-an unreadable result}"
  fi
fi

echo
if [ "$failures" -eq 0 ]; then echo "infrastructure: all checks passed"; else echo "infrastructure: $failures check(s) failed"; fi
[ "$failures" -eq 0 ]
