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
| `.github/workflows/gate.yml` | The pipeline: build and test, then the live gate |
| `docs/adr` | Decision records |

## Run it

```bash
dotnet test AiReleaseGate.slnx
```

Needs the .NET 11 SDK and no credentials. The tests drive the gate with a scripted model: they prove the gate's decisions, its evidence and its exit codes, not how a real model behaves.

```bash
<CREDENTIAL_VARIABLE>=<key> dotnet run --project src/ReleaseGate -- run
```

Runs the live gate against the endpoint in `gate/provider.json` and writes `artifacts/gate/gate-report.json` and `gate-report.md`. Exit code 0 releases, 1 blocks, 2 means the run could not be scored; anything but 0 blocks. The model provider is not settled yet: see `docs/adr/0003-model-provider.md`.

## Status

| Claim | State |
|---|---|
| Gate logic, evidence report and exit codes | Verified by 23 automated tests |
| Live evaluation against a model | The baseline prompt passed 12 of 12 on local open-weight models. The regressed prompt has not been scored live. No provider of record yet |
| Pipeline blocks a regressed prompt and releases the fix | Not yet run |
| Same commit, same decision, five runs out of five | Not yet measured |

All data in this repository is synthetic. Contoso is a fictitious company.
