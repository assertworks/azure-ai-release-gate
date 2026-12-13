# AI release gate

A defective AI change should not reach production because nobody measured it. This repository shows one enforceable control: a pull request that changes an assistant's prompt is evaluated against a version-controlled golden dataset, and it merges only if every answer is supported by the documents the assistant was given.

## What is here

| Path | Purpose |
|---|---|
| `src/PolicyAssistant` | The application under test: a small retrieval assistant over synthetic policy documents |
| `src/ReleaseGate` | The gate: runs the golden dataset, scores groundedness, applies the policy, writes the evidence report |
| `data/golden/golden-v1.json` | 12 golden cases; 4 have no answer in the corpus |
| `prompts/answer.system.md` | The prompt under test |
| `gate/policy.json` | The release criterion |
| `.github/workflows/gate.yml` | The pipeline: build and test, infrastructure tests, secret scan, then the live gate |
| `infra` | The live gate's environment as Terraform, created and destroyed by command, with its tests and checks |
| `docs/design` | What is built, why, and the end-to-end tests that prove it |
| `docs/adr` | Decision records |

## Run it

```bash
dotnet test AiReleaseGate.slnx
```

Needs the .NET 11 SDK and no credentials. The tests drive the gate with a scripted model: they prove the gate's decisions, its evidence and its exit codes, not how a real model behaves.

```bash
az login
AZURE_OPENAI_ENDPOINT=https://<resource>.openai.azure.com/openai/v1/ dotnet run --project src/ReleaseGate -- run
```

Runs the live gate and writes `artifacts/gate/gate-report.json` and `gate-report.md`. Exit code 0 releases, 1 blocks, 2 means the run could not be scored; anything but 0 blocks.

The gate signs in to Azure OpenAI as your identity; no key is stored. It expects two deployments on the resource, named `gate-answer` and `gate-judge`, and the role *Cognitive Services OpenAI User* on it. `docs/adr/0003-model-provider.md` explains the choice and how the pipeline signs in.

## Status

| Claim | State |
|---|---|
| Gate logic, evidence report and exit codes | Verified by 39 automated tests |
| Infrastructure (Terraform) | 10 of 10 design tests pass against mocked providers. Never planned or applied against a subscription; the live checks fail as expected with nothing provisioned |
| Live evaluation against a model | Run end to end on local open-weight models: the baseline prompt was released (12 of 12, exit 0) and the one-line regression was blocked (8 of 12, exit 1). The judge scored the blocked answers at or above the pass score, so the golden labels are what blocked them ([reports](docs/evidence/2026-12-12-local-models)). Not yet run on Azure OpenAI, and never in the pipeline |
| Pipeline blocks a regressed prompt and releases the fix | Not yet run |
| Same commit, same decision, five runs out of five | Not yet measured |

All data in this repository is synthetic. Contoso is a fictitious company.
