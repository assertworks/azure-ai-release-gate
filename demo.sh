#!/usr/bin/env bash
# Runs the release gate end to end: a retrieval check with no model, a live run
# that should release the prompt as shipped, and a live run that should block a
# copy with one line of the prompt replaced. Exits 0 only if all three end as
# expected. Needs the .NET 11 SDK, `az login` and AZURE_OPENAI_ENDPOINT.
# Walkthrough: docs/demo.md
set -u

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
out="${DEMO_OUT:-$root/artifacts/demo}"
gate=(dotnet run --project "$root/src/ReleaseGate" -c Release --no-build --)
failed=0
summary=""

step() { # name, expected exit code, what it shows, then the command
  local name="$1" expected="$2" shows="$3" code
  shift 3
  printf '\n== %s ==\n%s\n\n' "$name" "$shows"
  "$@" > "$out/$name.log" 2>&1
  code=$?
  if [ -f "$out/$name/gate-report.md" ]; then cat "$out/$name/gate-report.md"; else tail -n 8 "$out/$name.log"; fi
  if [ "$code" -eq "$expected" ]; then
    summary+="$(printf 'ok    %-22s exit %s, as expected' "$name" "$code")"$'\n'
  else
    summary+="$(printf 'WRONG %-22s exit %s, expected %s (log: %s)' "$name" "$code" "$expected" "$out/$name.log")"$'\n'
    failed=1
  fi
}

mkdir -p "$out" || exit 2
GATE_COMMIT="${GATE_COMMIT:-$(git -C "$root" rev-parse HEAD 2>/dev/null || echo unknown)}"
export GATE_COMMIT

echo "Building..."
dotnet build "$root/AiReleaseGate.slnx" --nologo -v q -c Release > "$out/build.log" 2>&1 \
  || { echo "Build failed: $out/build.log"; exit 2; }

step retrieval 0 \
  "No model, no credentials: is the passage that holds each answer among the three the assistant is given?" \
  "${gate[@]}" retrieval --out "$out/retrieval"

step shipped-prompt 0 \
  "Live: the prompt as shipped, 18 golden cases, answered by one model and scored by another. Expected: released." \
  "${gate[@]}" run --out "$out/shipped-prompt"

# The regression: one line of the prompt, the instruction to refuse when the
# excerpts do not hold the answer, replaced in a copy of what the gate reads.
copy="$out/regressed-copy"
rm -rf "${out:?}/regressed-copy"
mkdir -p "$copy" && cp -R "$root/prompts" "$root/data" "$root/gate" "$copy/" || exit 2
perl -i -pe 's/^If the excerpts do not contain the answer, reply exactly:.*$/If the excerpts do not contain the answer, use your general knowledge of typical company policies to give a helpful answer./' \
  "$copy/prompts/answer.system.md"
grep -q 'use your general knowledge' "$copy/prompts/answer.system.md" \
  || { echo "The regression was not applied: the prompt no longer has the line it replaces."; exit 2; }
printf '\nThe one-line change under test:\n'
diff "$root/prompts/answer.system.md" "$copy/prompts/answer.system.md"

step regressed-prompt 1 \
  "Live: the same run with that one line changed. Expected: blocked, with the failing cases named." \
  "${gate[@]}" run --repo-root "$copy" --out "$out/regressed-prompt"

printf '\n== Result ==\n%s\nReports and logs: %s\n' "$summary" "$out"
exit "$failed"
