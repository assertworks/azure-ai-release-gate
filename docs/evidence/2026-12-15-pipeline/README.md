# Pipeline runs, 2026-12-15

Every run of the `gate` workflow on this repository up to commit `c3489b5`: seven runs, none of which reached a model. The build, the infrastructure tests, the secret scan and the retrieval check now pass in the pipeline. The model gate has been approved once and was refused at the Azure sign-in, so the pipeline has not yet released or blocked anything.

This page is written by hand from GitHub's run records and from Azure. GitHub keeps a run's log for 90 days, so the lines that decided each run are quoted here. A run cannot be recorded in the commit it runs against; each run is added to this page by the next change.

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
| 7 | [49583637559](https://github.com/assertworks/azure-ai-release-gate/actions/runs/49583637559) | Pull request 4 | `c3489b5` | 16:01:23 | passed | passed | passed | passed | never approved; cancelled when the next commit replaced this one |

## Three causes

### The secret scan needed a license (runs 1 to 5)

The workflow called the scanner through its GitHub action, and that action refuses to run for an organization without a paid license:

```
[assertworks] is an organization. License key is required.
🛑 missing gitleaks license.
```

Commit `a7e58e8` replaced the action with the scanner's own release, downloaded and checked against a SHA-256 pinned in the workflow before it runs. The scan has passed in every run since (6 and 7). `main` still carries the old step until pull request 4 merges, which is why the three Dependabot pull requests stay red.

### The gate ran before its settings existed (runs 1 to 5, and the first attempt of run 6)

The workflow reached the repository before the infrastructure was applied. Six times the gate job got as far as the sign-in step and stopped there, because the four repository variables that name the Azure identity did not exist yet:

```
Login failed with Error: Using auth-type: SERVICE_PRINCIPAL. Not all values are present.
Ensure 'client-id' and 'tenant-id' are supplied.
```

That line is from runs 1 to 5. The log of run 6's first attempt was not read; its job failed at the same step, at 00:15:11, before the variables existed.

| Event | Time | Read from |
|---|---|---|
| The `release-gate` environment is created, as the first run names it. The attempts that follow are not held for approval | 00:05:05 | GitHub, the environment's record |
| The six unapproved attempts fail at sign-in | 00:05 to 00:15 | GitHub, the runs above |
| The environment last changes; Terraform had set its required reviewer | 00:17:40 | GitHub, the environment's record |
| The four repository variables are created | 00:18:55 to 00:18:59 | GitHub, the variables' records |
| Azure first holds a trust for the pipeline identity | 00:18:56 | Azure activity log, the credential's first write |

Those six attempts had no approval in front of them, and none could have signed in: Azure held no trust until 00:18:56, after the reviewer was required. The Terraform creates the trust only after the environment and its reviewer rule, so the order holds on a fresh setup as well. The lesson for a fresh setup is the order of work: apply the infrastructure, then push the workflow.

### Azure did not recognize the subject GitHub presented (run 6, second attempt)

This was the first attempt with an approval in front of it. It was queued at 00:19:37 and started at 15:54:47, when the approver allowed it: 15 hours 35 minutes later. That wait is the control working: nothing in the job ran until a person approved it.

The job ended 17 seconds after it started, refused by Azure at the sign-in:

```
AADSTS700213: No matching federated identity record found for presented assertion subject
'repo:assertworks@369171218/azure-ai-release-gate@1497050921:environment:release-gate'.
```

The trust in Azure named the subject `repo:assertworks/azure-ai-release-gate:environment:release-gate`. For a repository created since 2026-07-15, GitHub puts the owner's and the repository's numeric ids in the subject ([GitHub's OpenID Connect reference](https://docs.github.com/en/actions/reference/security/oidc)), so a trust written from the name alone matches no token. The design had named the risk: "Step 3 may show that the federated subjects need a different form."

The step that evaluates the golden dataset was skipped, so no model was called and no report was written.

The correction is in two commits. `c3489b5` makes the Terraform read the subject's prefix from GitHub. The commit that adds this page makes it refuse a prefix that does not name this repository, after an independent review found that the first version would have trusted whatever repository GitHub resolved the name to.

| Check | Result |
|---|---|
| `terraform test` before `c3489b5`, with the tests written first | 3 passed, 3 failed, 12 skipped |
| `terraform test` at the commit that adds this page | 20 passed, 0 failed |
| Each of the three safeguards removed in turn (subject from the name; customized template accepted; another repository's prefix accepted) | A test fails each time |
| `terraform plan` against the live environment | 0 to add, 1 to change, 0 to destroy: the subject |
| The trust read back from Azure after the apply | One credential, with exactly the subject quoted in the error above |
| `terraform plan` again | Nothing to change |

## What the pipeline has and has not shown

| Claim | State |
|---|---|
| The four jobs that need no sign-in pass on a hosted runner | Shown in runs 6 and 7; the retrieval check also in run 5 |
| The gate job waits for the approver | Shown once: run 6, second attempt |
| The pipeline identity can sign in from the approved environment | Not shown. The one approved attempt was refused; the trust has been corrected in Azure and not yet used |
| The gate releases the prompt as shipped, from the pipeline | Not shown. It has done so from a developer machine in [5 of 5 runs](../2026-12-14-azure-openai-corrected-prompt/README.md) |
| The gate blocks a regressed prompt and GitHub refuses the merge | Not shown. The rules on `main` are not applied; they are held until the gate has passed once, so that a failing required check cannot lock the branch |
| A run leaves a generated report | Not shown for the gate. The retrieval check's report is attached to runs 5, 6 and 7 |
