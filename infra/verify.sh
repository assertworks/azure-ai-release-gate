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
require_tools az gh jq terraform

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

# I4: exactly the two deployments, each on a stated version that cannot upgrade itself.
# That the versions are the configured ones is I10: a difference shows up as a pending change.
title="exactly gate-answer and gate-judge exist, pinned"
deployments=""
[ -n "$account_name" ] && deployments="$(azq cognitiveservices account deployment list -g "$GROUP" -n "$account_name")"
if ! present "$deployments"; then
  fail I4 "$title" "no deployments could be read"
else
  names="$(jq -c '[.[].name] | sort' <<<"$deployments")"
  unversioned="$(jq -c '[.[] | select((.properties.model.version // "") == "") | .name]' <<<"$deployments")"
  upgrades="$(jq -c '[.[].properties.versionUpgradeOption] | unique' <<<"$deployments")"
  if [ "$names" = '["gate-answer","gate-judge"]' ] && [ "$unversioned" = "[]" ] && [ "$upgrades" = '["NoAutoUpgrade"]' ]; then
    pass I4 "$title"
  else
    fail I4 "$title" "found $names, without a version $unversioned, upgrade policy $upgrades"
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

# I6: the identity trusts this repository's release-gate environment, and nothing else.
title="the pipeline identity trusts only $REPO"
credentials=""
[ -n "$identity_name" ] && credentials="$(azq identity federated-credential list -g "$GROUP" --identity-name "$identity_name")"
if ! present "$credentials"; then
  fail I6 "$title" "no federated credentials could be read"
else
  # GitHub states the prefix of the subject it issues. For a repository created since
  # 2026-07-15 it carries the owner's and the repository's numeric ids.
  answer="$(ghq api "repos/$REPO/actions/oidc/customization/sub")"
  prefix="$(jq -r '.sub_claim_prefix // empty' <<<"${answer:-null}" 2>/dev/null)"
  expected="$(jq -cn --arg p "$prefix" '["\($p):environment:release-gate"]')"
  if [ -z "$prefix" ]; then
    fail I6 "$title" "GitHub's subject prefix for $REPO could not be read"
  elif ! jq -e '.use_default == true' <<<"$answer" >/dev/null; then
    fail I6 "$title" "the repository's subject template is customized, so the subject is not prefix then environment"
  elif ! jq -en --arg p "$prefix" --arg r "$REPO" '
        ($r | ascii_downcase | split("/") | map(gsub("\\."; "\\."))) as [$owner, $name]
        | $p | ascii_downcase | test("^repo:" + $owner + "(@[0-9]+)?/" + $name + "(@[0-9]+)?$")' >/dev/null; then
    # GitHub answers for the repository the name resolves to; after a rename that can be another one.
    fail I6 "$title" "the prefix GitHub reports, $prefix, does not name $REPO"
  elif jq -e --argjson expected "$expected" '([.[].subject] | sort) == $expected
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

# I11: no run reaches Azure without the approver.
title="the release-gate environment requires an approval that administrators cannot skip"
environment="$(gh api "repos/$REPO/environments/release-gate" 2>/dev/null)"
if jq -e '.can_admins_bypass == false
      and any(.protection_rules[]?; .type == "required_reviewers" and (.reviewers | length) > 0)' <<<"$environment" >/dev/null 2>&1; then
  pass I11 "$title"
else
  fail I11 "$title" "the environment could not be read, has no required reviewer, or lets administrators bypass it"
fi

# I12: the approval in I11 exists only on a public repository.
title="the repository is public, so its environment can require an approval"
visibility="$(gh api "repos/$REPO" --jq '.visibility' 2>/dev/null)"
if [ "$visibility" = "public" ]; then
  pass I12 "$title"
else
  fail I12 "$title" "visibility is '${visibility:-unreadable}'"
fi

# I10: the live environment is exactly what the configuration describes.
title="applying the configuration again would change nothing"
if ! present "$account"; then
  fail I10 "$title" "nothing is provisioned"
else
  # A plan reads and compares; it writes nothing. Exit 0: no change. Exit 2: changes pending.
  terraform -chdir="$INFRA_DIR" plan -detailed-exitcode -input=false -lock=false -no-color \
    -var "repository=$REPO" -var "resource_group_name=$GROUP" >/dev/null 2>&1
  case $? in
    0) pass I10 "$title" ;;
    2) fail I10 "$title" "the plan reports pending changes: run 'terraform -chdir=infra plan' to see them" ;;
    *) fail I10 "$title" "the plan could not be made" ;;
  esac
fi

echo
if [ "$failures" -eq 0 ]; then echo "infrastructure: all checks passed"; else echo "infrastructure: $failures check(s) failed"; fi
[ "$failures" -eq 0 ]
