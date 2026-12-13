## Retrieval check

| Decision | Within top 3 | Hit rate | Mean reciprocal rank | Commit |
|---|---|---|---|---|
| block | 11/14 | 78.6% | 0.719 | `uncommit` |

- Hit rate at 3 is 11/14, below the required 100%.

### Missed cases

| Case | Expected passage | Rank | Question | Retrieved instead |
|---|---|---|---|---|
| receipt-small | expense-policy#submitting-expenses | 4 | Do I need a receipt for a small purchase? | expense-policy#approval, expense-policy#flights, expense-policy#meals |
| reachable-hours | remote-work#core-hours | 4 | When do I have to be reachable on a remote day? | remote-work#remote-days, expense-policy#meals, health-plan#when-coverage-starts |
| desk-and-chair | remote-work#equipment | 15 | Will the company pay for my desk and chair? | remote-work#location-and-security, expense-policy#approval, expense-policy#flights |

No model was called. Dataset v3 `eb0be56c6020`, corpus `c38b4d025145`, required hit rate 100%, generated 2026-12-13T15:41:24Z.
