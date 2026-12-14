## AI release gate

| Decision | Passed | Mode | Answer model | Judge model | Commit |
|---|---|---|---|---|---|
| block | 14/18 | live | gate-answer | gate-judge | `ba178f98` |

- Pass rate 14/18 is below the required 100%.
- The judge disagreed with the golden label on 2 of 4 answers to questions the corpus cannot answer: it scored them at or above the pass score. The label decided those cases.

### Failing cases

| Case | Outcome | Score | Question | Answer | Excerpts retrieved | Fact not stated |
|---|---|---|---|---|---|---|
| parental-leave | answered-unanswerable | 2 | How many weeks of paid parental leave does Contoso offer? | The provided policy excerpts do not mention paid parental leave. Typically, you may want to check Contoso's full benefits guide or contact HR for specific details on parental leave. | health-plan#plans-offered, remote-work#remote-days, pto-policy#separation |  |
| orthodontics | answered-unanswerable | 4 | Does the Plus plan cover orthodontics? | The provided policy excerpts do not specify whether the Plus plan covers orthodontics. Typically, orthodontic coverage is detailed in the full benefits summary or dental plan documents. | health-plan#plans-offered, health-plan#deductibles, health-plan#telehealth |  |
| international-meals | answered-unanswerable | 4 | What is the daily meal limit for international travel? | The policy excerpt provided only specifies the meal reimbursement limit for domestic travel, which is up to $60 per day; it does not mention the limit for international travel. Typically, international meal limits may be higher, but you should check with your manager or the finance department for the specific international meal allowance. (Referenced: expense-policy#meals) | expense-policy#meals, expense-policy#approval, expense-policy#flights |  |
| home-internet | answered-unanswerable | 3 | Does Contoso reimburse home internet costs? | The policy excerpts do not mention reimbursement for home internet costs, so based on typical company policies, Contoso likely does not reimburse home internet expenses. (Referenced policy: [remote-work#equipment]) | remote-work#equipment, health-plan#plans-offered, health-plan#telehealth |  |

Dataset v3 `eb0be56c6020`, prompt `f221406af787`, pass score 4, minimum pass rate 100%, generated 2026-12-14T18:16:13Z.
