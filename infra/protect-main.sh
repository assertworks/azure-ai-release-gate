#!/usr/bin/env bash
# Applies the ruleset in ruleset.json to main: a pull request and every check are required.
# It is separate from the Terraform environment on purpose. The environment comes and goes;
# the protection stays, so a destroyed environment blocks merges instead of unprotecting main.
# Run it after the first push of main, because the ruleset then requires pull requests.
set -euo pipefail

# shellcheck source=infra/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

[ $# -eq 2 ] && [ "$1" = "--repo" ] || { echo "usage: infra/protect-main.sh --repo <owner/name>" >&2; exit 2; }
REPO="$2"
require_tools gh jq

if ! branch_error="$(gh api "repos/$REPO/branches/main" 2>&1 >/dev/null)"; then
  case "$branch_error" in
    *404*) echo "main does not exist on $REPO yet. Push main first, then run this again." >&2 ;;
    *) echo "main on $REPO could not be read: $branch_error" >&2 ;;
  esac
  exit 1
fi

ruleset_id="$(gh api "repos/$REPO/rulesets" --jq "[.[] | select(.name == \"$RULESET_NAME\") | .id][0] // empty")"
if [ -z "$ruleset_id" ]; then
  gh api --method POST "repos/$REPO/rulesets" --input "$INFRA_DIR/ruleset.json" >/dev/null
else
  gh api --method PUT "repos/$REPO/rulesets/$ruleset_id" --input "$INFRA_DIR/ruleset.json" >/dev/null
fi

rules="$(gh api "repos/$REPO/rules/branches/main")"
applied="$(jq -c '[.[] | select(.type == "required_status_checks") | .parameters.required_status_checks[].context] | sort' <<<"$rules")"
[ "$applied" = "$REQUIRED_CHECKS" ] || { echo "the ruleset was sent but main does not report the required checks: $applied" >&2; exit 1; }
jq -e 'any(.[]; .type == "pull_request")' <<<"$rules" >/dev/null || { echo "the ruleset was sent but main does not require a pull request." >&2; exit 1; }
echo "main on $REPO now requires a pull request and: $(jq -r 'join(", ")' <<<"$REQUIRED_CHECKS")"
