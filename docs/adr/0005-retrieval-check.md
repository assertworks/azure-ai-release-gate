# 0005. Retrieval is checked without a model, and the check's sensitivity is measured

Date: 2026-12-13

Status: Accepted

## Context

When a retrieval assistant gets worse, the cause is often retrieval: the passage that holds the answer no longer reaches the model. The model gate (decision record 0002) sees that late and indirectly. It needs a model endpoint and a sign-in, costs money for each run, and reports a retrieval fault as an ungrounded or wrong answer without saying where the fault is.

Each answerable golden case already names the passage that answers it. That label was written down and never used to score anything.

A retrieval metric can also be decoration. Measured on 2026-12-13: on the eight answerable questions of dataset version 2, four of five one-line retriever defects left every expected passage ranked first. A check on those questions would have passed all four.

## Decision

1. **A second command, `ReleaseGate retrieval`, checks retrieval and calls no model.** For each answerable golden case it asks for passages through the assistant's own retrieval step (`Assistant.PassagesFor`) and decides on whether the expected passage is among them. It also ranks the whole corpus, for the report only: rank 0 means the retriever did not return the passage at all. It takes no chat client and reads no provider setting or credential.
2. **The criterion is hit rate at k**, the share of cases whose expected passage is among the k passages the assistant is given. k is the assistant's one number (`Assistant.DefaultTopK`, 3); no caller can pass another, the gate included. The check and the assistant share one retrieval step, so a change to that step or to how many passages the retriever returns is seen by the check. What the command does not see is anything between retrieval and the model: the assistant ceasing to use the shared step, or the prompt showing the model fewer excerpts, cut text, extra text or another order. One test holds the messages instead. It runs the gate with a model that keeps what it is sent and compares each whole message with one built from the corpus and the check's passages, in order. It does not check the request options, and it loads the prompt and the corpus through the same code the gate uses, so a change inside those loaders is not seen by it. Each of those changes was tried with a one-line edit ([evidence](../evidence/2026-12-13-retrieval/README.md)).
3. **A retriever that does not return exactly the number of distinct passages the assistant asks for is blocked**, even when every expected passage is among them: too few, too many, or the right count with one repeated. The assistant would not be getting what it is built to get, and fourteen questions may not show the harm. Where the corpus is smaller than that number, the corpus size is what is expected.
4. **The threshold is in `gate/policy.json`** as `retrieval.minHitRate`, set to 1.0 because the shipped retriever measures 14 of 14. A policy without that entry is not evaluated.
5. **Mean reciprocal rank is reported and not gated.** It shows a passage sinking inside the top k before the hit rate moves. The shipped retriever's is 0.857: four of fourteen expected passages rank second.
6. **The exit codes are the gate's**: 0 released, 1 blocked, 2 not evaluated. A golden case that names a passage the corpus does not hold is not evaluated.
7. **The check's sensitivity is measured by seeding defects.** Each ranking step of the retriever can be switched off from the test project only: plural folding, heading indexing, stop-word removal, rarity weighting, strongest-first ordering. A test switches off one at a time, runs the check, requires every one to be blocked on the shipped dataset, and writes the table. A sixth switch caps how many passages the retriever returns; it has its own tests and is not in the table.
8. **The dataset was changed to make the check sensitive, and the report says how.** Six questions phrased unlike their passages were added as dataset version 3. They were picked from twenty candidates because they separate the shipped retriever from a defect.

Hit rate at k and mean reciprocal rank are the standard retrieval measures; seeding defects to measure a test's sensitivity is mutation testing. Nothing here is a new metric. The report's timestamp is ISO 8601 UTC, like the gate report's.

## Alternatives

- **The model-judged `RetrievalEvaluator` in `Microsoft.Extensions.AI.Evaluation.Quality`.** It scores whether retrieved passages are relevant, with a model. Not used here: the golden label already names the right passage, so a judge would add cost, a credential and run-to-run variation to a question that has an exact answer. It becomes the right tool when no label exists.
- **Gate mean reciprocal rank.** It would block a passage moving from first to second, which does not change what the assistant is given.
- **Change the retriever's source file for each defect, as a mutation tool does.** Truer to a real defect, but it needs a rebuild for each one. The switches reproduce the 1 of 5 measured with real source changes on version 2, and a test holds them to it. One real one-line change was also run through the command and blocked ([evidence](../evidence/2026-12-13-retrieval/README.md)).

## Consequences

- A retrieval regression is blocked in a job that needs no secret and no approval, so it can run before the model gate and on a fork.
- The six switches are internal and visible only to the test project. They are still code in the shipped retriever that exists for testing.
- The sensitivity table covers five defects chosen in advance and questions chosen to expose them. It does not estimate retrieval quality on unseen questions, and a defect of another kind may pass.
- A minimum hit rate of 1.0 on fourteen cases means one missed passage blocks. That is deliberate at this size and will need revisiting when the dataset grows or the retriever is replaced by one that is not deterministic.
- The workflow runs this command as its own job, `retrieval check`, which the model gate waits for, and the ruleset file lists it as a required check. A test holds the whole workflow file equal to a reviewed copy, byte for byte, holds it to printable ASCII and line feeds, holds it to be the only workflow file, and requires both files and their folders to be real, not links. The tests take the repository from the path of their own source file, because a search upward for the solution file was sent to a decoy by a second solution file placed nearer. The pipeline's test job then reads the results file and fails unless at least 84 tests passed and the workflow test is among them, because `dotnet test` exits 0 when a build setting filters a test out or drops its file. The floor of 84 is a number in the workflow, raised by hand when tests are added; removing one test while adding another keeps the count, and only the workflow test is named. Three earlier versions of that test read the file as text and asserted things about this one job; a reviewer got a secret or a sign-in past each, the last time behind a Unicode line break that the text reader took for a space and YAML parsers take for a new line. A byte comparison has no reader to disagree with a parser. It does not stop anyone changing the workflow and the copy together; it makes that change deliberate, and the ASCII rule keeps it visible in a diff. Whether the job is free of secrets when it runs rests on the reviewed file's content and on GitHub's rules, and no run has shown it. Other tests hold that the model gate waits for this job and that the job names equal the required checks. No pipeline has run it: that waits on a repository.
