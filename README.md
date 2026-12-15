# AI release gate

**In development.** The gate has run against Azure OpenAI from one developer machine. It first released the prompt as shipped in only 2 of 6 runs; after a one-line correction to the prompt it released it in 5 of 5 and blocked a regressed copy in 5 of 5. In the pipeline the build, the infrastructure tests, the secret scan and the retrieval check pass. The model gate has been approved there once and was refused at the Azure sign-in, so it has not yet released or blocked anything in a pipeline ([pipeline runs](docs/evidence/2026-12-15-pipeline/README.md)). [Status](#status) says what has been run and what has not.

A defective AI change should not reach production because nobody measured it. This repository shows one enforceable control: a pull request that changes an assistant's prompt is evaluated against a version-controlled golden dataset, and it is released only if the assistant refuses what the documents cannot answer and every other answer is supported by the documents it was given. [Known limits](#known-limits) says what this does not yet stop.

## What is here

| Path | Purpose |
|---|---|
| `src/PolicyAssistant` | The application under test: a small retrieval assistant over synthetic policy documents |
| `src/ReleaseGate` | The gate: runs the golden dataset, scores groundedness, applies the policy, writes the evidence report. Also the retrieval check, which calls no model |
| `data/golden/golden-v3.json` | 18 golden cases; 4 have no answer in the corpus, and the other 14 name the passage that answers them and the fact a correct answer states. Six of the 14 are phrased unlike their passages, so that retrieval has something to get wrong |
| `prompts/answer.system.md` | The prompt under test |
| `gate/policy.json` | The release criteria: one for the model gate, one for the retrieval check |
| `.github/workflows/gate.yml` | The pipeline: build and test, infrastructure tests, secret scan and the retrieval check, then the live gate |
| `infra` | The live gate's environment as Terraform, created and destroyed by command, with its tests and checks |
| `docs/design` | What is built, why, and the end-to-end tests that prove it |
| `docs/adr` | Decision records |

## Run it

```bash
dotnet test AiReleaseGate.slnx
```

Needs the .NET 11 SDK and no credentials. The tests drive the gate with a scripted model: they prove the gate's decisions, its evidence and its exit codes, not how a real model behaves.

```bash
dotnet run --project src/ReleaseGate -- retrieval
```

Runs the retrieval check: for each answerable golden case, is the passage that holds the answer among the three the assistant is given? No model, no credentials. It writes `artifacts/retrieval/retrieval-report.json` and `retrieval-report.md` and uses the exit codes below.

```bash
az login
AZURE_OPENAI_ENDPOINT=https://<resource>.openai.azure.com/openai/v1/ dotnet run --project src/ReleaseGate -- run
```

Runs the live gate and writes `artifacts/gate/gate-report.json` and `gate-report.md`. Exit code 0 releases, 1 blocks, 2 means the run could not be scored; anything but 0 blocks.

The gate signs in to Azure OpenAI as your identity; no key is stored. It expects two deployments on the resource, named `gate-answer` and `gate-judge`, and the role *Cognitive Services OpenAI User* on it. `docs/adr/0003-model-provider.md` explains the choice and how the pipeline signs in.

To see all of it in one command (the retrieval check, a live release and a live block of a one-line prompt change), run `./demo.sh`; [docs/demo.md](docs/demo.md) says what each step shows and what it does not.

## Status

| Claim | State |
|---|---|
| Gate logic, evidence report and exit codes | Verified by 84 automated tests |
| Retrieval check | The shipped retriever is released (14 of 14 expected passages in the top 3, exit 0) and a one-line retriever change is blocked (11 of 14, exit 1). Two runs on one commit gave identical reports apart from the timestamp. [Evidence](docs/evidence/2026-12-13-retrieval/README.md) |
| Retrieval check's sensitivity | 5 of 5 seeded retriever defects blocked, measured by a test that writes the table. It was 1 of 5 before six harder questions were added, and those six were chosen to expose these defects ([decision record 0005](docs/adr/0005-retrieval-check.md)) |
| Retrieval check in the pipeline | Written as its own job with no sign-in, ahead of the model gate, and named as a required check in the ruleset file, which has not been applied to anything. A test holds the whole workflow file to a reviewed copy, byte for byte, and the test job fails if its results file shows fewer than 84 passed tests or no passed test of that name. The job passed in the three pipeline runs that include it ([runs](docs/evidence/2026-12-15-pipeline/README.md)) |
| Infrastructure (Terraform) | 20 of 20 design tests pass against mocked providers. On 2026-12-14 the Azure model resources were applied to a subscription: the group, the Azure OpenAI resource with key access off, both deployments and one person's inference role. On 2026-12-15 the pipeline identity, its trust and the GitHub environment were applied as well, and the trust was corrected the same day after Azure refused the first sign-in ([runs](docs/evidence/2026-12-15-pipeline/README.md)). The checks that read Azure and GitHub directly pass, except the one for the rules on `main`: those are held until the gate has passed once in the pipeline |
| Live evaluation against a model | Run end to end on local open-weight models: the baseline prompt was released (12 of 12, exit 0) and the one-line regression was blocked (8 of 12, exit 1). The judge scored the blocked answers at or above the pass score, so the golden labels are what blocked them. Repeated on the current gate on 2026-12-13 with the same decisions; the fact check failed none of 24 real answers ([reports](docs/evidence/2026-12-13-local-models), [earlier run](docs/evidence/2026-12-12-local-models)). Repeated once more on the 18-case dataset: released 18 of 18, blocked 14 of 18 ([reports](docs/evidence/2026-12-13-retrieval/README.md)). **On Azure OpenAI, 2026-12-14: the regression was blocked in its one run (14 of 18, exit 1), by the exact-refusal rule. The prompt as shipped was released in 2 of 6 runs and blocked in 4 (17 of 18, exit 1).** Every block was one case, where the answer adds a detail no excerpt states ([reports](docs/evidence/2026-12-14-azure-openai/README.md)). **After one line was added to the prompt the same day: released in 5 of 5 runs (18 of 18), and the regressed prompt blocked in 5 of 5 (13 or 14 of 18).** Those five blocks rest on the exact-refusal rule: the regressed prompt refused in other words and invented nothing ([reports](docs/evidence/2026-12-14-azure-openai-corrected-prompt/README.md)). In the pipeline the gate job has been approved once and was refused at sign-in before any model was called ([runs](docs/evidence/2026-12-15-pipeline/README.md)) |
| Pipeline blocks a regressed prompt and releases the fix | Not yet run. No pipeline run recorded so far has reached a model ([runs](docs/evidence/2026-12-15-pipeline/README.md)) |
| Same commit, same decision, five runs out of five | **Met on Azure OpenAI on 2026-12-14 after the prompt was corrected:** five releases of the prompt as shipped and five blocks of the regressed one, at one commit ([tables](docs/evidence/2026-12-14-azure-openai-corrected-prompt/README.md)). Before the correction it was not met: five runs of one commit gave 3 blocks and 2 releases. 17 of 18 cases scored the same in all five. The eighteenth got the same answer, word for word, in four of the runs, and the judge scored that text 3, 3, 3 and 4 ([table](docs/evidence/2026-12-14-azure-openai/README.md#five-runs-of-the-prompt-as-shipped)) |

All data in this repository is synthetic. Contoso is a fictitious company.

## Known limits

Not yet fixed. The two rows about the judge and about the regression come from the runs of 2026-12-14; the others were found by two independent reviews on 2026-12-12.

| Limit | Consequence |
|---|---|
| A pull request runs its own copy of the workflow, the gate, the policy and the dataset, and no second person has to review it | Its author can weaken the gate, or replace the job, and the required check still turns green. Azure access is closed off: the sign-in works only from an environment that waits for the approver, so such a run cannot reach the models or spend unless it is approved. Stopping the replacement itself needs a second reviewer or organization-level rules |
| Correctness is a fact check, not a comparison of meaning | An answer must state the fact its golden case names, so a grounded answer with the wrong figure is blocked. A wrong value stated beside the right one passes, and a correct answer that spells a number as a word is blocked. No live run has exercised this check yet |
| The required checks have never been enforced | The pinned releases of the actions have now run: checkout, the .NET and Terraform setup, the artifact upload, and the Azure sign-in as far as Azure's answer. The rules on `main` are not applied, so no merge has yet been refused, and the required checks count only when the GitHub Actions app reports them |
| The policy file accepts weak thresholds | A pass score of 1 loads without complaint. A floor in code would not help: the same pull request can edit the code. The dataset loader does refuse a set with too few answerable or unanswerable cases, a case with no expected fact, and a case that names a passage the corpus lacks |
| The judge's score for one answer is not stable | The pass score is 4. Before the prompt was corrected, one unsupported addition was scored 3 in some runs and 4 in others, so one commit was sometimes blocked and sometimes released. The correction removed that addition and five runs then agreed, but the judge itself is no steadier: in the regressed runs it scored three refusals, each word for word the same in all five runs, differently from run to run: two of them 2, 4, 2, 4, 4 and one 5, 5, 5, 5, 4. The pass score and pass rate are unchanged and still placeholders, and three of the eighteen cases score exactly the pass score in every run of the prompt as shipped |
| The regression shown on Azure OpenAI is caught by wording, not by invented content | For a question the corpus cannot answer the gate passes only the exact refusal sentence. After the prompt was corrected, the regressed prompt refused all four such questions in its own words, in every run, and invented nothing. The gate blocked it five times out of five, on the wording rule alone in three of those runs. A regression that makes the assistant invent an answer has been blocked on Azure OpenAI in one answer of one run |
| The pipeline's model gate has not yet given a decision | Observed in the pipeline: the four jobs that need no sign-in pass, and the gate job waited 15 hours 35 minutes until it was approved, by the account that opened the pull request. Not observed: the pipeline identity signing in (the one approved attempt was refused, and the corrected trust has not been used), the gate's decision on a hosted runner, its report, and a merge refused by the rules ([runs](docs/evidence/2026-12-15-pipeline/README.md)) |
