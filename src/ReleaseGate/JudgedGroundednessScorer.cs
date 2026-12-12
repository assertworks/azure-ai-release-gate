using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.AI.Evaluation.Quality;
using PolicyAssistant;

namespace ReleaseGate;

/// <summary>
/// Scores groundedness with the evaluator from Microsoft.Extensions.AI.Evaluation.Quality:
/// a judge model reads the answer and the excerpts and returns a score from 1 to 5.
/// </summary>
public sealed class JudgedGroundednessScorer(IChatClient judge) : IGroundednessScorer
{
    private readonly GroundednessEvaluator _evaluator = new();
    private readonly ChatConfiguration _configuration = new(judge);

    public async Task<GroundednessScore> ScoreAsync(AssistantAnswer answer, CancellationToken cancellationToken = default)
    {
        var context = new GroundednessEvaluatorContext(Assistant.FormatExcerpts(answer.Passages));
        var result = await _evaluator.EvaluateAsync(answer.Messages, answer.Response, _configuration, [context], cancellationToken);
        var metric = result.Get<NumericMetric>(GroundednessEvaluator.GroundednessMetricName);

        if (metric.Value is not { } value)
        {
            var diagnostics = string.Join("; ", metric.Diagnostics?.Select(d => d.Message) ?? []);
            throw new InvalidOperationException($"The judge returned no groundedness score. {diagnostics}".Trim());
        }

        return new GroundednessScore(value, "llm-judge", metric.Reason);
    }
}
