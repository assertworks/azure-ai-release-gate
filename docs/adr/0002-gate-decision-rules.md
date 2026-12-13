# 2. How the gate decides

Date: 2026-12-12
Status: Accepted

## Context

A release gate that flips on a rerun cannot be enforced. A model-graded score varies from run to run, so the gate should use a judge only where nothing more certain exists.

## Decision

1. **Labels before judges.** Each golden case says whether the corpus can answer it. When the assistant replies with the exact refusal sentence, the label settles the case without a judge: refusing an unanswerable question passes, refusing an answerable one fails.
2. **Judge every claim.** Any other answer makes claims. A judge model scores how far the retrieved excerpts support them (1 to 5), using `GroundednessEvaluator`. The case passes at or above the policy's pass score.
3. **Fail closed.** A run that cannot be scored exits 2 and writes no report. Exit 1 is a block with a report. Only exit 0 releases.
4. **Only a live run releases.** The shipped policy requires mode `live`. Tests use a scripted model and a scripted judge; their reports say `scripted` and the shipped policy blocks them.
5. **The criterion is versioned.** The pass score and minimum pass rate live in `gate/policy.json`. The values there now are placeholders until a live baseline and its run-to-run spread are measured.

## Consequences

- A prompt that makes the assistant refuse everything is blocked, and so is one that makes it invent answers.
- An honest answer to an unanswerable question that is not the exact refusal sentence goes to the judge, so that path depends on the judge's stability. The repeat-run check measures it.
- A dishonest answer to an unanswerable question takes the same path, so blocking it depends on the judge's strictness. Observed on 2026-12-12: a 12B local judge gave 5 of 5, three runs of three, to an answer that said the excerpts were silent and then supplied a figure from general knowledge. The deployed judge has not been measured on this; the live regression test does that.
- The report is this repository's own JSON, because it must carry the policy, the content hashes and the decision. Moving case results to the Microsoft.Extensions.AI.Evaluation reporting store is a later option.
