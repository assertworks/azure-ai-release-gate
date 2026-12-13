# 3. Model provider for the gate

Date: 2026-12-12
Status: Open. The first proposal, GitHub Models, is rejected.

## Context

A changed prompt cannot be judged from recorded responses, so the gate calls a live model in CI. The provider decides three things a reviewer cares about: whether a secret is stored, whether a fork can rerun the gate, and how much the judge's score moves between runs.

## Rejected: GitHub Models

The first proposal was GitHub Models through its OpenAI-compatible endpoint, authenticated by the workflow's built-in token. GitHub retired the service on 2026-07-30 ([changelog](https://github.blog/changelog/2026-07-30-github-models-is-now-retired/)).

Measured on 2026-12-12: `https://models.github.ai` answers every path with HTTP 200, `Content-Type: text/plain` and the body `OK`, with or without a token. The gate treated that reply as a run it could not score: it exited 2 and wrote no report.

## What the decision has to settle

| Option | Secret stored | A fork can rerun | Notes |
|---|---|---|---|
| Azure OpenAI with a federated identity | No | No | Needs an Azure subscription; the workflow signs in without a stored key |
| A hosted API with a key | Yes | No | Simplest; the key is a repository secret |
| A local open-weight model on the runner | No | Yes | No account needed; a small judge model scores less consistently |

Measured on 2026-12-12 with local open-weight models served by Ollama (answer model `gemma4:12b`):

- Baseline prompt, judge `gemma4:31b`: 12 of 12 passed; the eight judged answers scored 5.
- Regressed prompt: the answer model did invent an answer ("Typically, companies offer between 8 and 16 weeks of paid parental leave"). The judge call on that answer ran for five minutes without returning, with `gemma4:31b` and again with `gemma4:12b`. Ordinary judge calls took 17 to 40 seconds. A first attempt with the client's default 100-second timeout exited 2 after four timed-out tries; the two five-minute attempts were stopped by hand. The cause is not diagnosed.

So the local option cannot yet show a scored block.

The gate depends only on `IChatClient` and an OpenAI-compatible endpoint, so each option is a change to `gate/provider.json` and the workflow's sign-in step.

## Consequences

- `gate/provider.json` and the `release gate` job in the workflow still name GitHub Models. Run as they are, the job exits 2 and blocks.
- The pass score and pass rate in `gate/policy.json` stay placeholders until a baseline is measured on the chosen judge model.
