# 3. Azure OpenAI with a federated identity as the gate's model provider

Date: 2026-12-12
Status: Accepted. Exercised on 2026-12-14 from a developer machine signed in with `az login` ([reports](../evidence/2026-12-14-azure-openai/README.md)). The pipeline's federated sign-in was attempted once, on 2026-12-15, and refused: the trust named the repository without the numeric ids GitHub now puts in the subject. The trust was corrected the same day and has not yet been used ([pipeline runs](../evidence/2026-12-15-pipeline/README.md)).

## Context

A changed prompt cannot be judged from recorded responses, so the gate calls a live model in CI. The provider decides three things a reviewer cares about: whether a secret is stored, whether a fork can rerun the gate, and how much the judge's score moves between runs.

## Decision

The gate calls Azure OpenAI through its OpenAI-compatible `/openai/v1/` endpoint and signs in as a Microsoft Entra identity. No key is stored anywhere.

- **In the pipeline:** the workflow asks GitHub for an OpenID Connect token (`id-token: write`) and `azure/login` exchanges it for an Azure sign-in as a user-assigned managed identity. The identity trusts one subject: a job in this repository's `release-gate` environment. That environment requires the approver's review, so no run reaches Azure until a person allows it. GitHub offers that review only on public repositories for this plan, so the Terraform refuses to create the trust while the repository is private. Two credentials, for pull requests and for the default branch, were the first design; a review showed that any pull request could then run its own code with the sign-in. It lives in the same resource group as the models and is removed with it ([ADR 0004](0004-infrastructure-as-terraform.md)).
- **On a developer machine:** `az login`. `DefaultAzureCredential` finds either sign-in.
- **What the identity may do:** call inference on the one Azure OpenAI resource (role *Cognitive Services OpenAI User*, or *Cognitive Services User* for a Foundry resource with other model families). Nothing else.
- **What is versioned:** `gate/provider.json` names the two deployments, `gate-answer` and `gate-judge`, and the sign-in method. The resource endpoint and the three identity ids are repository variables; none is a secret.

The gate depends only on `IChatClient` and an OpenAI-compatible endpoint, so `gate/provider.json` can also point at any such endpoint with a key held in an environment variable.

## Alternatives

| Option | Secret stored | A fork can rerun | Why not |
|---|---|---|---|
| GitHub Models with the workflow token | No | Yes | Retired by GitHub on 2026-07-30 ([changelog](https://github.blog/changelog/2026-07-30-github-models-is-now-retired/)). Measured on 2026-12-12: its endpoint answers every path with HTTP 200 and the plain-text body `OK`; the gate exited 2 and wrote no report |
| A hosted API with a key | Yes | No | A stored secret for no gain over the identity |
| A local open-weight model on the runner | No | Yes | Measured on 2026-12-12 with Ollama (answer `gemma4:12b`). The baseline passed 12 of 12 with judge `gemma4:31b`. The regressed prompt never completed a run: these models reason before answering by default, and on the first unanswerable question both the answer call and the judge call looped in that reasoning and produced no text in 90 seconds, 3 of 3 runs each. With reasoning switched off both returned in seconds, and the 12B judge then scored the invented answer 5 of 5 in 3 of 3 runs, which would have released the regression. The 31B judge was not retested. Once the gate could switch reasoning off and the golden label decided those answers (ADR 0002), a full run on these models released the baseline 12 of 12 and blocked the regression 8 of 12 ([reports](../evidence/2026-12-12-local-models)) |

## Consequences

- A pull request from a fork gets no identity token, so the gate exits 2 and blocks it. A maintainer reruns it from a branch in the repository.
- A branch in the repository can change the workflow and spend inference on the resource. The identity's role limits the exposure to that.
- Each run is billed inference on the resource. The cost per run has not been measured.
- The pass score and pass rate in `gate/policy.json` stay placeholders until a baseline and its run-to-run spread are measured on the judge deployment. The first two runs on the judge deployment scored one unsupported claim 3, which fails, and then 4, which is the pass score, and the prompt as shipped was blocked. Five repeats on one commit then gave 3 blocks and 2 releases: the criterion of five identical decisions was not met on this judge at this pass score. After one line was added to the prompt, five runs released it and five runs blocked the regressed copy ([reports](../evidence/2026-12-14-azure-openai-corrected-prompt/README.md)). The judge is no steadier for that: it scored three refusals, each word for word the same in all five runs, differently from run to run: two of them 2, 4, 2, 4, 4 and one 5, 5, 5, 5, 4.
- The report records the deployment names. Recording the underlying model version the service reports is still to do.
