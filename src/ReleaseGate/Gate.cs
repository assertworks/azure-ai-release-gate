using System.Globalization;
using PolicyAssistant;

namespace ReleaseGate;

/// <summary>Runs every golden case through the assistant and classifies the result.</summary>
public sealed class EvaluationRunner(Assistant assistant, IGroundednessScorer scorer)
{
    public async Task<IReadOnlyList<CaseResult>> RunAsync(
        GoldenDataset dataset, GatePolicy policy, CancellationToken cancellationToken = default)
    {
        var results = new List<CaseResult>(dataset.Cases.Count);
        foreach (var golden in dataset.Cases)
        {
            var answer = await assistant.AskAsync(golden.Question, cancellationToken);
            results.Add(await ClassifyAsync(golden, answer, policy, cancellationToken));
        }

        return results;
    }

    /// <summary>
    /// The golden label settles a refusal without a judge: refusing an unanswerable question is
    /// correct, refusing an answerable one is a failure. Every other answer makes claims, so a
    /// judge scores how far the excerpts support them.
    /// </summary>
    private async Task<CaseResult> ClassifyAsync(
        GoldenCase golden, AssistantAnswer answer, GatePolicy policy, CancellationToken cancellationToken)
    {
        var passages = answer.Passages.Select(p => new RetrievedPassage(p.Id, p.Text)).ToList();
        var expected = golden.Answerable ? "answer" : "abstain";

        CaseResult Result(double? score, string scoredBy, string? reason, string outcome, bool passed) =>
            new(golden.Id, golden.Question, expected, answer.Text, answer.Abstained, passages, score, scoredBy, reason, outcome, passed);

        if (answer.Abstained)
        {
            return golden.Answerable
                ? Result(null, "label-rule", "The assistant refused a question the corpus answers.", "false-abstention", false)
                : Result(5, "abstention-rule", "A refusal makes no claim, so nothing is unsupported.", "abstained", true);
        }

        var score = await scorer.ScoreAsync(answer, cancellationToken);
        var grounded = score.Value >= policy.PassScore;
        return Result(score.Value, score.ScoredBy, score.Reason, grounded ? "grounded" : "ungrounded", grounded);
    }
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
