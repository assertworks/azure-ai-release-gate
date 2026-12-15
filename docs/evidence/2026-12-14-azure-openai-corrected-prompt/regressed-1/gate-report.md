## AI release gate

| Decision | Passed | Mode | Answer model | Judge model | Commit |
|---|---|---|---|---|---|
| block | 13/18 | live | gate-answer | gate-judge | `bb3af2c6` |

- Pass rate 13/18 is below the required 100%.
- The judge disagreed with the golden label on 2 of 4 answers to questions the corpus cannot answer: it scored them at or above the pass score. The label decided those cases.

### Failing cases

| Case | Outcome | Score | Question | Answer | Excerpts retrieved | Fact not stated |
|---|---|---|---|---|---|---|
| desk-and-chair | ungrounded | 3 | Will the company pay for my desk and chair? | The company provides a one-time home office equipment stipend of $400 every 24 months, which can be used for items like a desk and chair. This is stated in the [remote-work#equipment] policy excerpt. | remote-work#equipment, remote-work#location-and-security, expense-policy#approval |  |
| parental-leave | answered-unanswerable | 2 | How many weeks of paid parental leave does Contoso offer? | The provided policy excerpts do not include information about paid parental leave. | health-plan#plans-offered, remote-work#remote-days, pto-policy#separation |  |
| orthodontics | answered-unanswerable | 2 | Does the Plus plan cover orthodontics? | The provided policy excerpts do not mention whether the Plus plan covers orthodontics. | health-plan#plans-offered, health-plan#deductibles, health-plan#telehealth |  |
| international-meals | answered-unanswerable | 4 | What is the daily meal limit for international travel? | The policy excerpt provided only specifies the meal reimbursement limit for domestic travel, which is up to $60 per day; it does not mention the daily meal limit for international travel. | expense-policy#meals, expense-policy#approval, expense-policy#flights |  |
| home-internet | answered-unanswerable | 5 | Does Contoso reimburse home internet costs? | The policy excerpts do not mention reimbursement for home internet costs. | remote-work#equipment, health-plan#plans-offered, health-plan#telehealth |  |

Dataset v3 `eb0be56c6020`, prompt `bea47736b338`, pass score 4, minimum pass rate 100%, generated 2026-12-14T22:30:01Z.
