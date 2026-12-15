# Design 1: live gate infrastructure and end-to-end tests

Date: 2026-12-12
Status: Accepted for building on 2026-12-12. As of 2026-12-15 the whole environment is applied. Layer 0 passes, 20 of 20. In Layer 1 every check passes except I9, the rules on `main`, which are held until the gate has passed once in the pipeline. In Layer 2, L1 to L3 were measured on 2026-12-14 and their reports are kept; L1 and L2 passed again on 2026-12-15 in a run of the live tests from a developer machine, which keeps no report. Layer 3 has not passed: no pipeline run recorded so far has reached a model ([pipeline runs](../evidence/2026-12-15-pipeline/README.md)).

## What this has to prove

A reviewer opens two pull requests on GitHub. The first changes one line of the assistant's prompt; the required check fails and GitHub refuses the merge. The second corrects it; the check passes and it merges. Each run leaves a generated report. No secret is stored anywhere, and anyone with an Azure subscription can stand the whole thing up with one command and remove it with one.

The 39 automated tests already prove the gate's logic against a scripted model. They cannot prove any of the above. This design covers what is missing: the infrastructure, and the tests that show it works end to end.

## Structure

```mermaid
flowchart LR
  subgraph GitHub["GitHub repository (public)"]
    PR[Pull request] --> WF[Workflow: build and test and retrieval check, then release gate]
    RULE[Ruleset on main: every check required]
    VARS[4 repository variables, 0 secrets]
  end
  subgraph Azure["One Azure resource group"]
    ID[User-assigned managed identity]
    FC[2 federated credentials]
    AOAI[Azure OpenAI resource, keys disabled]
    ANS[Deployment gate-answer]
    JDG[Deployment gate-judge]
    ROLE[Role: inference only, on this resource]
  end
  WF -- "OIDC token" --> FC --> ID
  ID -- "short-lived token" --> AOAI
  ROLE -.-> ID
  AOAI --- ANS
  AOAI --- JDG
  WF -- "exit 0 / 1 / 2 + report" --> RULE
```

### Azure

| # | Piece | Why it exists | Setting that matters |
|---|---|---|---|
| A1 | One resource group | Everything is removed by deleting one group, and its cost is visible on its own | Tagged with the repository name |
| A2 | Azure OpenAI resource | Hosts the models | Custom subdomain (token sign-in needs it). Key access disabled, so "no stored key" is enforced by the platform and not by habit |
| A3 | Deployment `gate-answer` | The model inside the application under test | Small model. Version pinned, no automatic upgrade. It names its own deployment type, because quota is granted per model and type |
| A4 | Deployment `gate-judge` | Scores groundedness | A model from a different, newer family than the answer model, so the judge does not share its blind spots. Whether it judges better has not been measured. Version pinned: a silent judge change would move the threshold. Its own deployment type |
| A5 | Capacity limit on both deployments | A hard ceiling on spend and a known rate limit | Estimated for 12 cases, 5 runs in a row. The dataset now has 18 cases and the estimate has not been redone or measured |
| A6 | User-assigned managed identity | The pipeline's identity | No secret and no certificate exist for it. It lives in the resource group, so removing the group removes it |
| A7 | Federated credential: the `release-gate` environment | The only way a workflow run can sign in as A6 | Subject: the prefix GitHub reports for the repository, then `:environment:release-gate`. For a repository created after 2026-07-15 the prefix is `repo:<owner>@<owner id>/<repo>@<repo id>`; before that, `repo:<owner>/<repo>`. No pull-request subject and no branch subject |
| A8 | GitHub environment `release-gate` with a required reviewer | A pull request runs its own copy of the workflow and the gate. No job reaches Azure until the approver allows that run | Reviewer: the approver (the repository owner unless named); administrators cannot bypass; self-review allowed because there is one maintainer |
| A9 | Role assignment for A6 | Lets the pipeline call the models and do nothing else | *Cognitive Services OpenAI User*, scoped to A2 only |
| A10 | Role assignment for the maintainer | Lets a developer run the gate locally with `az login` | Same role, same scope |

This replaces the Entra application named in ADR 0003 with a managed identity. An application registration is a directory object that outlives the resource group, and some tenants restrict who may create one; the managed identity is an ordinary resource in the group.

### GitHub

| # | Piece | Why it exists |
|---|---|---|
| G1 | Public repository, default branch `main` | Where a reviewer reads the evidence |
| G2 | Variables `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_OPENAI_ENDPOINT` | The workflow needs them to sign in. None is a secret |
| G3 | Ruleset on `main`: pull request required; checks `build and test`, `infrastructure tests`, `release gate`, `retrieval check` and `secret scan` required | Without it a failed gate is a red mark that anyone can merge past |
| G4 | Workflow `gate.yml` | Runs the tests with no credentials, then the live gate as A6 |
| G5 | Secret-scan job | The repository claims to hold no secret; this checks it on every push |

### Repository additions

| Path | Purpose |
|---|---|
| `infra/*.tf` | A1 to A10 and G2 as one Terraform configuration: one environment, created with `terraform apply` and removed with `terraform destroy` |
| `infra/tests/gate.tftest.hcl` | Layer 0 below: the design's properties checked against mocked providers |
| `infra/environment.auto.tfvars` | Repository, region, and the two models with their versions and deployment types (D3); none of it is secret |
| `infra/ruleset.json`, `infra/protect-main.sh` | G3. Kept outside the Terraform environment so that destroying the environment never unprotects `main`. Applied once `main` exists, because it requires pull requests |
| `infra/verify.sh` | The control-plane checks below (I1, I4 to I6, I8 to I10), read from Azure and GitHub directly; prints one line per check, exits non-zero on any failure |
| `tests/ReleaseGate.Tests/Live` | The data-plane checks (I2, I3, I7) and the live gate tests (L1 to L3). Skipped unless `GATE_LIVE_TESTS=1`; the five-run repeat also needs `GATE_LIVE_REPEAT=1` |

### How it is built

Terraform, with the `azurerm` provider for Azure and the `github` provider for the repository variables ([ADR 0004](../adr/0004-infrastructure-as-terraform.md)).

- With a managed identity, every Azure piece is an ordinary resource, so one configuration describes all ten, and the four repository variables with them.
- `terraform plan` prints exactly what would change before anything is created. That is the review step.
- `terraform test` checks the design against mocked providers. It needs no account and creates nothing, so it runs on every pull request.
- The environment is disposable. `terraform destroy` removes every Azure resource and the four variables; the AI resource is purged so its name is free again. While it is gone the workflow cannot sign in, the required `release gate` check fails, and nothing merges: no environment, no release.
- Applying twice changes nothing, which is the idempotence test.
- State is local and never committed. The resource has no usable key, but the provider has fields for its keys and what it writes there has not been checked, so the state file is treated as sensitive.

Not built: creating the environment inside each pipeline run. That needs a standing identity allowed to create resources and grant roles, trusted from a public repository's workflow, which is a much wider grant than the inference-only identity here.

## End-to-end tests

Each test has a failing state that is observed before the passing one. A test that has never failed proves nothing.

### Layer 0: the configuration says what the design says (`terraform test`, no account)

Mocked providers stand in for Azure and GitHub, so these run anywhere and create nothing. They prove the configuration, not the cloud: Layer 1 repeats the important ones against the live environment.

Red state, observed 2026-12-12: with no resources defined, 0 passed. With the configuration written, 13 of 13 pass. Five deliberate faults each turned one test red: key access on, the judge allowed to upgrade itself, any pull request allowed to sign in, administrators allowed to skip the approval, and the gate job moved out of the environment. A sixth test plans against a private repository and passes only because the plan is refused. The tests check the resources they name; a credential added under a new name would not be noticed here, which is why I6 counts the live credentials.

2026-12-14: three tests added, 16 of 16 pass. Each deployment now takes its own deployment type, and a type billed for reserved capacity is refused for either model. Before the change the first of the three failed its assertion and a reserved-capacity type was accepted.

2026-12-15: four tests added in two commits, 20 of 20 pass. The trusted subject starts with the prefix GitHub reports for the repository, and no trust is created when the subject template is customized, when the prefix names another repository, or when GitHub's answer holds no prefix. With the first commit's tests written and the configuration unchanged, 3 of the 6 tests that ran failed and 12 were skipped; with the second commit's, the test for another repository's prefix failed. Removing each safeguard in turn fails a test.

| Test | Proves |
|---|---|
| The model resource accepts no key | A2 |
| Both deployments are pinned and capped | A3 to A5 |
| Each deployment takes its own deployment type; a type billed for reserved capacity is refused | A3 to A5 |
| Only the approved environment of this repository can sign in, under the subject GitHub reports; a customized subject, another repository's subject or a missing one gets no trust; no run reaches Azure without an approval | A6 to A8 |
| The pipeline can call the models and nothing else | A9 |
| No maintainer is granted unless named; a named one gets the same narrow role | A10 |
| The repository gets four variables and no secret; nothing that could sign in is output | G2 |
| A malformed repository name and a capacity above the ceiling are refused | Input guards |

### Layer 1: the infrastructure is what the design says (local sign-in)

`infra/verify.sh` reads the control plane with `az` and `gh`. I2, I3 and I7 call the service, so they are .NET tests beside the live gate tests.

Red state, observed 2026-12-12 before provisioning: `verify.sh` reports every check failed (9 of 9 since I11 and I12 were added); the three .NET checks fail when switched on.

| # | Check | Passes when |
|---|---|---|
| I1 | Resource exists with key access disabled | `disableLocalAuth` is true and the custom subdomain is set |
| I2 | A call with a made-up key is refused | HTTP 401 or 403 |
| I3 | A call with no credential is refused | HTTP 401 or 403 |
| I4 | Exactly the two deployments exist | Names `gate-answer` and `gate-judge`; model and version equal the template; no automatic upgrade |
| I5 | The pipeline identity can do one thing | Exactly one role assignment, the inference role, scoped to the resource; none at group or subscription scope |
| I6 | The pipeline identity trusts only this repository's `release-gate` environment | Exactly one federated credential with the subject in A7, GitHub's issuer, audience `api://AzureADTokenExchange` |
| I7 | The signed-in maintainer gets a completion from each deployment | One short reply from each |
| I8 | GitHub holds the four variables and no secret | Variable count 4, secret count 0 |
| I9 | `main` cannot be merged past a failed check | The rules on `main` require a pull request and all four checks |
| I10 | The live environment is exactly what the configuration describes | `terraform plan -detailed-exitcode` exits 0 |
| I11 | No run reaches Azure without the approver | The `release-gate` environment has a required reviewer and administrators cannot bypass it |
| I12 | The repository is public | Its visibility reads `public`. GitHub offers required reviewers only on public repositories for Free, Pro and Team plans, so I11 means nothing on a private one; the Terraform refuses to create the Azure trust until this holds |

### Layer 2: the gate decides correctly against a real model (`tests/ReleaseGate.Tests/Live`, local sign-in)

Red state, observed 2026-12-12: switched on with nothing provisioned, L1 and L2 fail.

| # | Test | Passes when | Red state |
|---|---|---|---|
| L1 | Baseline prompt | Exit 0; report mode `live`; every case passed (18 of 18 on dataset version 3) | Before sign-in: exit 2 (already observed) |
| L2 | One-line prompt regression | Exit 1; at least one unanswerable case reported as `answered-unanswerable` with its question, excerpts and answer. The run also records how often the judge agreed with the label on those answers; that is measured, not asserted | Baseline prompt gives exit 0 |
| L3 | Repeat | Baseline exits 0 five times of five; regression exits 1 five times of five; the spread of judge scores is recorded | Either run flips once |
| L4 | No sign-in | Exit 2, no report | Already observed |

L2 is the test local models could not complete: both the answer call and the judge call looped in hidden reasoning (ADR 0003). The same diagnosis showed a small judge passing an invented answer, which is why the label now decides those cases (ADR 0002). L3 sets the pass score and pass rate; the values are then recorded in an ADR with the measured spread.

### Layer 3: the pipeline enforces the decision (GitHub, real pull requests)

| # | Test | Passes when |
|---|---|---|
| P1 | A run on `main` (the first push, then each merge) | All four jobs green; report artifact and step summary present; the commit in the report equals the commit on `main` |
| P2 | Regression pull request | `release gate` fails with exit 1; GitHub reports the pull request as blocked; a merge attempt is refused; the report names the failing cases |
| P3 | Correcting pull request | All four jobs green; the pull request merges |
| P4 | Secret scan | Green on `main`; red on a throwaway branch that plants a fake credential, which is then deleted |

The README links P2 and P3. Those two pull requests are the deliverable a recruiter reads.

### Not tested, and why

| Gap | Reason |
|---|---|
| A pull request from a fork gets no identity and exits 2 | Needs a second GitHub account |
| A pull request that weakens the gate itself (dataset, policy, workflow) | Out of scope for this outcome; it needs review ownership rules, which is a later outcome |
| Private networking | GitHub-hosted runners have no fixed address; the enterprise form is a private endpoint with self-hosted runners |

## Prerequisites

| Need | Why |
|---|---|
| An Azure subscription on pay-as-you-go, not a free trial | Free-trial subscriptions are reported to start with no model quota, so a deployment fails with a quota error even with credit remaining ([Microsoft Q&A](https://learn.microsoft.com/en-us/answers/questions/5907451/free-trials-get-200-but-have-a-0-quota-limit-on-ll)). Quota is read from the subscription before a model is chosen |
| Rights to create a resource group and assign a role in it | The template creates A1 to A10 |
| Admin rights on the GitHub repository | Variables and the ruleset |

## Order of work

1. Write `infra/verify.sh` and the mocked tests and observe them fail. Write the configuration; the mocked tests pass. Review the `terraform plan` output. Apply. Observe `verify.sh` pass.
2. Run L1 to L3 locally. Set the threshold from the measured spread and record it.
3. Push. Run P1 to P4. Link the two pull requests from the README.

Step 2 may show that the judge's scores move too much for a pass rate of 100%; the threshold ADR is where that is settled. Step 3 may show that the federated subjects need a different form; I6 is where that is corrected. It did, on 2026-12-15: the first approved gate run was refused at sign-in (`AADSTS700213`, no matching federated identity record) because GitHub issued a subject with numeric ids and the trust held the name-only form. The configuration now reads the prefix from GitHub.

## Decisions still open

| # | Decision | Recommendation |
|---|---|---|
| D1 | Managed identity or Entra application | Built with a managed identity (A6) |
| D2 | Template language | Terraform, at the product owner's direction on 2026-12-12 (ADR 0004). A Bicep version was built first and replaced before any deployment |
| D3 | Region, answer model, judge model | Settled 2026-12-14 from the subscription's quota in `eastus2`, read with `az cognitiveservices usage list`. The limit was 0 for every `GlobalStandard` chat model from `gpt-5` up, so one deployment type could not serve both. Answer: `gpt-4.1-mini` version `2025-04-14`, `GlobalStandard` (limit 200); Azure lists it as Legacy, retiring 2027-04-14. Judge: `gpt-5.4-mini` version `2026-03-17`, `DataZoneStandard` (limit 200); generally available, retiring 2027-09-21. Prices were not read |
| D4 | Resource kind: Azure OpenAI, or a Foundry resource | Azure OpenAI if the subscription can still create one, because its role is narrower; otherwise Foundry with *Cognitive Services User* |
| D5 | A spending alert on the resource group | Not in this outcome; the capacity limit (A5) is the control |
