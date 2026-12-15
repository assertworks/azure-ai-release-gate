# Pipeline runs, 2026-12-15

The first seven runs of the `gate` workflow on this repository, through commit `c3489b5`. None of them reached a model. In runs 6 and 7 the build, the infrastructure tests, the secret scan and the retrieval check pass. The model gate was approved once and refused at the Azure sign-in, so in these seven runs the pipeline released nothing and blocked nothing.

This page is written by hand from GitHub's run records and from Azure. GitHub keeps a run's log for 90 days, so the lines that decided each run are quoted here; `…` marks where a quoted line is cut. A run cannot be recorded in the commit it runs against, so each run is added to this page by a later change.

To read the same records: `gh run list --workflow gate`, then `gh run view <run> --log-failed`.

## The seven runs

Times are UTC. "Gate" is the `release gate` job, the only job that signs in to Azure and calls a model.

| # | Run | Started by | Commit | Created | Build and test | Infrastructure tests | Secret scan | Retrieval check | Gate |
|---|---|---|---|---|---|---|---|---|---|
| 1 | [49425591817](https://github.com/assertworks/azure-ai-release-gate/actions/runs/49425591817) | First push to `main` | `6fd9bdb` | 00:04:37 | passed | passed | failed | not in this workflow | failed at sign-in |
| 2 | [49425859459](https://github.com/assertworks/azure-ai-release-gate/actions/runs/49425859459) | Pull request 1 (Dependabot) | `ca2944e` | 00:06:13 | passed | passed | failed | not in this workflow | failed at sign-in |
| 3 | [49425889023](https://github.com/assertworks/azure-ai-release-gate/actions/runs/49425889023) | Pull request 2 (Dependabot) | `46f2db8` | 00:06:23 | passed | passed | failed | not in this workflow | failed at sign-in |
| 4 | [49425899314](https://github.com/assertworks/azure-ai-release-gate/actions/runs/49425899314) | Pull request 3 (Dependabot) | `4433e37` | 00:06:27 | passed | passed | failed | not in this workflow | failed at sign-in |
| 5 | [49426087407](https://github.com/assertworks/azure-ai-release-gate/actions/runs/49426087407) | [Pull request 4](https://github.com/assertworks/azure-ai-release-gate/pull/4) | `945597d` | 00:07:36 | passed | passed | failed | passed | failed at sign-in |
| 6 | [49427196016](https://github.com/assertworks/azure-ai-release-gate/actions/runs/49427196016) | Pull request 4 | `a7e58e8` | 00:14:32 | passed | passed | passed | passed | first attempt failed at sign-in; second attempt approved, then refused by Azure |
| 7 | [49583637559](https://github.com/assertworks/azure-ai-release-gate/actions/runs/49583637559) | Pull request 4 | `c3489b5` | 16:01:23 | passed | passed | passed | passed | never approved, so no step of it ran; the run was cancelled by hand at 16:11:27 |

Run 7 was cancelled by hand because an independent review of `c3489b5` had found a gap in the correction it carried (below), and a run on that commit was no longer worth an approval.

## Three causes

### The secret scan needed a license (runs 1 to 5)

The workflow called the scanner through its GitHub action, and that action refuses to run for an organization without a paid license:

```
[assertworks] is an organization. License key is required.
##[error]🛑 missing gitleaks license. Go grab one at gitleaks.io and store it as a GitHub Secret named GITLEAKS_LICENSE. …
```

Commit `a7e58e8` replaced the action with the scanner's own release, downloaded and checked against a SHA-256 pinned in the workflow before it runs. The scan passed in runs 6 and 7. `main` still carries the old step until pull request 4 merges. That is one of the two reasons the three Dependabot pull requests are red; the other is the next cause.

### The gate ran before its settings existed (runs 1 to 5, and the first attempt of run 6)

The workflow reached the repository before the infrastructure was applied. Six times the gate job got as far as the sign-in step and stopped there. The four repository variables that name the Azure identity did not exist yet:

```
##[error]Login failed with Error: Using auth-type: SERVICE_PRINCIPAL. Not all values are present. Ensure 'client-id' and 'tenant-id' are supplied.. …
```

That line is from runs 1 to 5. The log of run 6's first attempt was not read; its job failed at the same step, at 00:15:11, before the variables existed.

| Event | Time | Read from |
|---|---|---|
| The `release-gate` environment is created, as the first run names it | 00:05:05 | GitHub, the environment's record |
| Six attempts start with no approval and fail at sign-in | 00:05 to 00:15 | GitHub, runs 1 to 6 |
| The environment's record last changes | 00:17:40 | GitHub, the environment's record |
| The four repository variables are created | 00:18:55 to 00:18:59 | GitHub, the variables' records |
| Azure first holds a trust for the pipeline identity | 00:18:56 | Azure activity log, the credential's first write |
| The next attempt is held for approval | 00:19:37 | GitHub, run 6, second attempt |

Those six attempts had no approval in front of them. The record shows two things about that window: the variables that name the identity did not exist, and Azure held no trust for the identity until 00:18:56. GitHub's record does not say what changed on the environment at 00:17:40. The Terraform sets the required reviewer on the environment and creates the trust only after it, and the times agree with that order.

For a fresh setup the order of work is: apply the infrastructure, then push the workflow.

### Azure did not recognize the subject GitHub presented (run 6, second attempt)

This was the first attempt held for approval. It was queued at 00:19:37 and started at 15:54:47, when the approver allowed it: 15 hours 35 minutes later. Nothing in the job ran until it was approved. The approver is the account that opened the pull request, which the environment allows because the repository has one maintainer. So this shows the wait, not an independent review.

The job ended 17 seconds after it started, refused by Azure at the sign-in:

```
##[error]AADSTS700213: No matching federated identity record found for presented assertion subject 'repo:assertworks@369171218/azure-ai-release-gate@1497050921:environment:release-gate'. Check your federated identity credential Subject, Audience and Issuer against the presented assertion. …
```

The trust in Azure named the subject `repo:assertworks/azure-ai-release-gate:environment:release-gate`. For a repository created after 2026-07-15, GitHub puts the owner's and the repository's numeric ids in the subject ([GitHub's OpenID Connect reference](https://docs.github.com/en/actions/reference/security/oidc)), and GitHub's record for this repository shows that form in use. A trust written from the name alone matches no such token. The design had named the risk: "Step 3 may show that the federated subjects need a different form."

The step that evaluates the golden dataset was skipped, so no model was called and no report was written.

The correction is in two commits. `c3489b5` makes the Terraform read the subject's prefix from GitHub. An independent review of that commit found that it trusted whatever repository GitHub resolved the name to. Commit `5702104` refuses a prefix that does not name this repository.

| Check | Result |
|---|---|
| `terraform test` with the first commit's tests written and the configuration unchanged | Of the 6 tests that ran, 3 passed and 3 failed; 12 were skipped after the failures |
| `terraform test` with the second commit's test written and the configuration at `c3489b5` | The test for another repository's prefix failed |
| `terraform test` at `5702104` | 20 passed, 0 failed |
| Each of the three safeguards removed in turn: the subject built from the name, a customized template accepted, another repository's prefix accepted | A test fails each time |
| `terraform plan` against the live environment, before the correction was applied | 0 to add, 1 to change, 0 to destroy: the subject |
| The trust read back from Azure after the apply | One credential, with exactly the subject quoted in the error above |
| `terraform plan` at `5702104` | Nothing to change |

The safeguard-removal runs, the plans and the read-back were made by hand from one developer machine and leave no file in this repository.

## What these seven runs show and do not show

| Claim | State |
|---|---|
| The four jobs that need no sign-in pass on a hosted runner | Shown in runs 6 and 7; the retrieval check also in run 5 |
| The gate job waits for an approval | Shown once: run 6, second attempt. The approver was the pull request's author |
| The pipeline identity can sign in from the approved environment | Not shown. The one approved attempt was refused; the trust has been corrected in Azure and not yet used |
| The gate releases the prompt as shipped, from the pipeline | Not shown. It has done so from a developer machine in [5 of 5 runs](../2026-12-14-azure-openai-corrected-prompt/README.md) |
| The gate blocks a regressed prompt and GitHub refuses the merge | Not shown. The rules on `main` are not applied; they are held until the gate has passed once, so that a failing required check cannot lock the branch |
| A run leaves a generated report | Not shown for the gate. The retrieval check's report is attached to runs 5, 6 and 7 |
