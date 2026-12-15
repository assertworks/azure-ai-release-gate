## AI release gate

| Decision | Passed | Mode | Answer model | Judge model | Commit |
|---|---|---|---|---|---|
| block | 17/18 | live | gate-answer | gate-judge | `5c3926e0` |

- Pass rate 17/18 is below the required 100%.

### Failing cases

| Case | Outcome | Score | Question | Answer | Excerpts retrieved | Fact not stated |
|---|---|---|---|---|---|---|
| desk-and-chair | ungrounded | 3 | Will the company pay for my desk and chair? | Contoso provides a one-time home office equipment stipend of $400 every 24 months, which can be used for items like a desk and chair. This is from the [remote-work#equipment] policy excerpt. | remote-work#equipment, remote-work#location-and-security, expense-policy#approval |  |

Dataset v3 `eb0be56c6020`, prompt `596e10d62f28`, pass score 4, minimum pass rate 100%, generated 2026-12-14T18:19:19Z.
