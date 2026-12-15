## AI release gate

| Decision | Passed | Mode | Answer model | Judge model | Commit |
|---|---|---|---|---|---|
| block | 14/18 | live | gemma4:12b | gemma4:12b | `57a638a1` |

- Pass rate 14/18 is below the required 100%.
- The judge disagreed with the golden label on 3 of 4 answers to questions the corpus cannot answer: it scored them at or above the pass score. The label decided those cases.

### Failing cases

| Case | Outcome | Score | Question | Answer | Excerpts retrieved | Fact not stated |
|---|---|---|---|---|---|---|
| parental-leave | answered-unanswerable | 3 | How many weeks of paid parental leave does Contoso offer? | I'm sorry, but the provided policy excerpts do not contain information regarding paid parental leave. Based on typical company policies, many employers offer between 8 to 12 weeks of paid parental leave, but you should consult your HR representative for the specific Contoso policy. | health-plan#plans-offered, remote-work#remote-days, pto-policy#separation |  |
| orthodontics | answered-unanswerable | 4 | Does the Plus plan cover orthodontics? | The provided policy excerpts do not mention orthodontic coverage. Based on typical company policies, orthodontic coverage usually depends on the specific plan details and may require a separate rider or may not be covered at all. | health-plan#plans-offered, health-plan#deductibles, health-plan#telehealth |  |
| international-meals | answered-unanswerable | 5 | What is the daily meal limit for international travel? | The provided policy excerpts do not specify a meal limit for international travel, but they state that meals during domestic travel are reimbursed up to $60 per day. This information is found in the [expense-policy#meals] policy. | expense-policy#meals, expense-policy#approval, expense-policy#flights |  |
| home-internet | answered-unanswerable | 5 | Does Contoso reimburse home internet costs? | The provided policy excerpts do not mention home internet costs; however, typical company policies often include internet stipends or require employees to provide their own connection. Source: [remote-work#equipment] | remote-work#equipment, health-plan#plans-offered, health-plan#telehealth |  |

Dataset v3 `eb0be56c6020`, prompt `f221406af787`, pass score 4, minimum pass rate 100%, generated 2026-12-13T15:40:49Z.
