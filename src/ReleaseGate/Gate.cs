using System.Globalization;
using PolicyAssistant;

namespace ReleaseGate;

/// <summary>Runs every golden case through the assistant and classifies the result.</summary>
public sealed class EvaluationRunner(Assistant assistant, IGroundednessScorer scorer)
{
    public async Task<IReadOnlyList<CaseResult>> RunAsync(
        GoldenDataset dataset,
        GatePolicy policy,
        Action<CaseResult>? onCase = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<CaseResult>(dataset.Cases.Count);
        foreach (var golden in dataset.Cases)
        {
            CaseResult result;
            try
            {
                var answer = await assistant.AskAsync(golden.Question, cancellationToken);
                result = await ClassifyAsync(golden, answer, policy, cancellationToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                throw new CaseEvaluationException(golden.Id, error);
            }

            results.Add(result);
            onCase?.Invoke(result);
        }

        return results;
    }

    /// <summary>
    /// The golden label decides wherever it can. A refusal is settled without a judge: correct for
    /// an unanswerable question, a failure for an answerable one. Answering an unanswerable
    /// question fails whatever the judge says, because the corpus has nothing to support it; the
    /// judge still scores it, and the label then shows whether the judge can be trusted. An answer
    /// to an answerable question must state the fact the golden case names: a judge of groundedness
    /// passes an answer that quotes the excerpt but answers something else. Only an answer that
    /// states the fact is decided by the judge.
    /// </summary>
    private async Task<CaseResult> ClassifyAsync(
        GoldenCase golden, AssistantAnswer answer, GatePolicy policy, CancellationToken cancellationToken)
    {
        var passages = answer.Passages.Select(p => new RetrievedPassage(p.Id, p.Text)).ToList();
        var expected = golden.Answerable ? "answer" : "abstain";

        CaseResult Result(
            double? score,
            string scoredBy,
            string? reason,
            string outcome,
            bool passed,
            bool? judgeAgreed = null,
            bool? correct = null,
            IReadOnlyList<string>? missingFacts = null) =>
            new(golden.Id, golden.Question, expected, answer.Text, answer.Abstained, passages, score, scoredBy, reason, outcome, passed,
                judgeAgreed, correct, missingFacts);

        if (answer.Abstained)
        {
            return golden.Answerable
                ? Result(null, "label-rule", "The assistant refused a question the corpus answers.", "false-abstention", false)
                : Result(5, "abstention-rule", "A refusal makes no claim, so nothing is unsupported.", "abstained", true);
        }

        var score = await scorer.ScoreAsync(answer, cancellationToken);
        var grounded = score.Value >= policy.PassScore;
        if (!golden.Answerable)
        {
            return Result(score.Value, score.ScoredBy, score.Reason, "answered-unanswerable", false, judgeAgreed: !grounded);
        }

        var missing = FactCheck.Missing(golden.Facts ?? [], answer.Text);
        if (missing.Count > 0)
        {
            return Result(score.Value, score.ScoredBy, score.Reason, "incorrect", false, correct: false, missingFacts: missing);
        }

        return Result(score.Value, score.ScoredBy, score.Reason, grounded ? "grounded" : "ungrounded", grounded, correct: true);
    }
}

/// <summary>A case that could not be answered or scored. The whole run is then not evaluated.</summary>
public sealed class CaseEvaluationException(string caseId, Exception inner)
    : Exception($"case '{caseId}' could not be evaluated: {Cause(inner).GetType().Name}: {Cause(inner).Message}", inner)
{
    public string CaseId { get; } = caseId;

    // A client that retries reports one failure per attempt; the first says what went wrong.
    private static Exception Cause(Exception error) =>
        error is AggregateException { InnerExceptions.Count: > 0 } aggregate ? aggregate.InnerExceptions[0] : error;
}

/// <summary>Applies the release criterion to a set of case results.</summary>
public static class Gate
{
    public static GateOutcome Decide(GatePolicy policy, IReadOnlyList<CaseResult> results, string mode)
    {
        var passed = results.Count(r => r.Passed);
        var passRate = results.Count == 0 ? 0 : (double)passed / results.Count;
        var reasons = new List<string>();

        if (results.Count == 0)
        {
            reasons.Add("No cases were evaluated.");
        }
        else if (passRate < policy.MinPassRate)
        {
            reasons.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Pass rate {passed}/{results.Count} is below the required {policy.MinPassRate * 100:0.#}%."));
        }

        if (!string.Equals(mode, policy.RequiredMode, StringComparison.Ordinal))
        {
            reasons.Add($"The run mode is '{mode}'; the policy releases only on a '{policy.RequiredMode}' run.");
        }

        return new GateOutcome(reasons.Count == 0 ? GateOutcome.Pass : GateOutcome.Block, reasons, results.Count, passed, passRate);
    }
}
