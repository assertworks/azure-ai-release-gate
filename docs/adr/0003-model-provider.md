# 3. GitHub Models as the gate's model provider

Date: 2026-12-12
Status: Proposed

## Context

A changed prompt cannot be judged from recorded responses, so the gate calls a live model in CI. A stored API key would stop a reviewer from rerunning the gate in a fork.

## Decision

The gate calls GitHub Models through its OpenAI-compatible endpoint, authenticated by the workflow's built-in token with `models: read`. Endpoint, model identifiers and the credential variable are in `gate/provider.json`. The gate depends only on `IChatClient`, so Azure OpenAI is a settings change.

## Consequences

- No secret is stored in the repository.
- Free-tier rate limits apply. Whether they allow the five-run repeat check in one sitting has not been measured.
- The model identifiers in `gate/provider.json` have not yet been exercised against the live catalog.
