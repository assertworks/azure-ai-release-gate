# 0004. The live gate's infrastructure is a disposable Terraform environment

Date: 2026-12-12

Status: Accepted

## Context

The gate needs a model resource, two deployments, a pipeline identity and four repository variables. A reviewer has to be able to read what exists and why, and to see that it is tested. The product owner asked for it to be defined in Terraform as an ephemeral environment.

A Bicep template was written first. It compiled, but its only local check was compilation: nothing could be asserted about it without an Azure account.

## Decision

Describe the environment in Terraform and treat it as disposable.

- **One configuration, two providers.** `azurerm` creates the Azure resources and `github` sets the repository variables, so the values the workflow reads cannot drift from the resources they name.
- **Tested without an account.** `terraform test` runs the design's properties against mocked providers on every pull request: key access off, pinned model versions, one federated subject tied to an approved environment, one inference role, four variables and no secret.
- **Created and destroyed by command.** `terraform apply` creates it; `terraform destroy` removes it and purges the AI resource. The ruleset on `main` is applied separately and stays.
- **Fail closed when absent.** With the environment destroyed the workflow cannot sign in, so the required `release gate` check fails and nothing merges.
- **Local state, not committed.** It holds resource ids. The provider also has fields for the AI resource's two keys; whether it fills them when key access is off has not been checked, so the state file is treated as sensitive either way.

## Alternatives

| Option | Why not |
|---|---|
| Bicep, deployed with the Azure CLI | First-party and stateless, with a good preview, but it cannot set the GitHub variables and has no account-free tests |
| A script of `az` and `gh` commands | No preview, no tests, and idempotence written by hand |
| Create the environment inside each pipeline run | Needs a standing identity that can create resources and grant roles, trusted from a public repository's workflow |

## Consequences

- Terraform and its two providers are a build-time dependency; the lock file pins their builds.
- Local state lives on one machine. Losing it leaves resources that must be imported or deleted by hand; the resource group makes that one command.
- The mocked tests prove the configuration, not Azure. `infra/verify.sh` and the live tests still have to pass against a real environment, and neither has yet.
- The configuration has been validated and tested against provider versions azurerm 5.16 and github 6.13. It has never been planned or applied against a subscription.
