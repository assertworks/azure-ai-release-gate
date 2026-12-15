# Demo: one command, three decisions

```bash
az login
AZURE_OPENAI_ENDPOINT=https://<resource>.openai.azure.com/openai/v1/ ./demo.sh
```

It needs the .NET 11 SDK and the Azure resources in `infra/`. A run on 2026-12-14 took 3 minutes 25 seconds, nearly all of it the two live runs. It exits 0 only if every step ends as expected, and it writes each report and log under `artifacts/demo/`.

## What each step shows

| Step | What runs | Expected | What it shows |
|---|---|---|---|
| `retrieval` | The retrieval check. No model, no credentials | Released, exit 0 | For every answerable golden case, the passage that holds the answer is among the three the assistant is given. A change that breaks retrieval is caught here in seconds, before any model is paid for |
| `shipped-prompt` | The gate against Azure OpenAI with the prompt as shipped | Released, exit 0 | 18 golden cases are answered by one model. Each answer to an answerable question is checked against the facts in its golden reference and scored for groundedness by a second model. Questions the documents cannot answer must be refused in one exact sentence |
| `regressed-prompt` | The same run with one line of the prompt replaced, shown as a diff | Blocked, exit 1 | A one-line change to a prompt is a release-blocking event. The report names each failing case, the answer given and the reason |

The decision is the exit code: 0 releases, 1 blocks, 2 means the run could not be scored. Anything but 0 blocks. Each report carries the commit, the hashes of the dataset and prompt it used, the policy applied and every case's answer and score.

## What it does not show

- **A pipeline.** This runs from a developer machine. The workflow that makes the same decision on a pull request has run, and no run recorded so far has reached a model: the one approved attempt was refused at the Azure sign-in ([pipeline runs](evidence/2026-12-15-pipeline/README.md)).
- **An invented answer being caught.** With the prompt as it now ships, the regressed prompt still declines the four unanswerable questions, in its own words. The gate blocks it because a refusal must use the exact sentence, which is a deliberate rule: wording a downstream system can rely on. In five measured runs the judge model scored those reworded refusals at or above the pass score 16 times out of 20, so the golden labels, not the judge, are what block them.
- **A stable judge.** The judge has scored identical text differently from run to run. The gate's decision has been the same in five runs out of five for each prompt; the judge's individual scores have not.

The measurements behind those three statements are in [`docs/evidence`](evidence/README.md), and the full list of known limits is in the [README](../README.md#known-limits).

## The automated form of the same thing

```bash
GATE_LIVE_TESTS=1 AZURE_OPENAI_ENDPOINT=https://<resource>.openai.azure.com/openai/v1/ dotnet test AiReleaseGate.slnx --filter "Category=Live"
```

Six tests: a made-up key is refused, a call with no credential is refused, the signed-in identity gets a reply from each deployment, the prompt as shipped is released, the one-line regression is blocked, and (with `GATE_LIVE_REPEAT=1` as well) one prompt gets the same decision five times out of five. Without the first switch they are skipped, so the ordinary test run needs no credentials.
