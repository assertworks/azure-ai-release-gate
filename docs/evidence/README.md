# Evidence

Each dated folder holds reports written by a run of the gate, with a short description of what was run. The one exception is [`2026-12-15-pipeline`](2026-12-15-pipeline/README.md): a record of every pipeline run, written by hand from GitHub's run records, because no pipeline run has yet reached the step that writes a report.

## Commit ids in the reports

The history of this repository was rewritten once, before it was first published, to change the commit author and tidy the commit messages. No file content changed: each commit below has the same tree as the commit it replaced.

A generated report (`gate-report.json`, `gate-report.md`, `retrieval-report.json`, `retrieval-report.md`) records the commit it ran against. Those files are kept exactly as the run wrote them, so they show the id from before the rewrite. The table maps each one to the commit in this history.

| Id in the reports | Commit in this history | Reports that quote it |
|---|---|---|
| `02f592f` | `d42d7ae` | `2026-12-12-local-models` |
| `d9fc68b` | `d912776` | `2026-12-13-local-models` |
| `57a638a` | `d6d66ee` | `2026-12-13-retrieval` |

The descriptions in each folder's `README.md` use the ids of this history.
