# 2. How the gate decides

Date: 2026-12-12
Status: Accepted. Rule 1 widened later the same day after a judge was observed passing an invented answer.

## Context

A release gate that flips on a rerun cannot be enforced. A model-graded score varies from run to run, so the gate should use a judge only where nothing more certain exists.

A judge can also be wrong in one direction. On 2026-12-12 a 12B local judge gave 5 of 5, three runs of three, to an answer that said the excerpts were silent and then supplied a figure from general knowledge. Under the first version of these rules that answer went to the judge, and the gate would have released it.

## Decision

1. **Labels before judges.** Each golden case says whether the corpus can answer it. Wherever that label knows the right verdict, it decides:
   - Refusing an unanswerable question passes. The refusal is the exact sentence the prompt prescribes, and no judge is asked.
   - Refusing an answerable question fails.
   - Answering an unanswerable question fails, whatever the judge says. The corpus has nothing that could support the answer.
2. **Judge every other claim.** An answer to an answerable question makes claims. A judge model scores how far the retrieved excerpts support them (1 to 5), using `GroundednessEvaluator`. The case passes at or above the policy's pass score.
3. **Check the judge against the labels.** The judge still scores an answer to an unanswerable question. The label says that answer is unsupported, so a score at or above the pass score is a judge error. The report counts them (`judgeChecked`, `judgeDisagreed`) and says so in its summary.
4. **Fail closed.** A run that cannot be scored exits 2 and writes no report. Exit 1 is a block with a report. Only exit 0 releases.
5. **Only a live run releases.** The shipped policy requires mode `live`. Tests use a scripted model and a scripted judge; their reports say `scripted` and the shipped policy blocks them. The mode separates a command-line run from a test run and nothing more: every command-line run says `live`, whichever provider it called. The report names the provider and both models.
6. **The criterion is versioned.** The pass score and minimum pass rate live in `gate/policy.json`. The values there now are placeholders until a live baseline and its run-to-run spread are measured.

## Consequences

- A prompt that makes the assistant refuse everything is blocked, and so is one that makes it invent answers. The second no longer depends on the judge: a test runs the regression against a judge that gives everything full marks, and the gate still blocks. On local models the judge scored the four blocked answers 4, 4, 5 and 4 against a pass score of 4, so the first version of these rules would have released the regression ([reports](../evidence/2026-12-12-local-models)).
- A refusal in other words than the prescribed sentence now fails. The prompt requires that sentence, so this is a real defect, but it means a model that paraphrases will block a good prompt. The live baseline measures how often that happens. It was seen once under the regressed prompt: an answer that invented nothing, said the excerpts were silent and quoted the domestic limit, and failed all the same.
- The judge alone still decides answers to answerable questions. A judge that is too generous there is not caught by a label; the disagreement count on unanswerable questions is the available warning that the judge is lenient.
- The judge check only produces data when the assistant answers something it should have refused. A healthy run reports zero checks, which says nothing about the judge.
- The report is this repository's own JSON, because it must carry the policy, the content hashes and the decision. Its schema version is 2 since the judge check was added. Moving case results to the Microsoft.Extensions.AI.Evaluation reporting store is a later option.
