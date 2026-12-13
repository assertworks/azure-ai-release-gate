using Microsoft.Extensions.AI;
using PolicyAssistant;

namespace ReleaseGate.Tests;

/// <summary>
/// A scripted stand-in for the model. It tests the gate's machinery only: it is not
/// evidence of how a real model behaves, and every report it produces says mode "scripted".
/// With the grounding rule in the system prompt it answers from the script or abstains;
/// without the rule it invents an answer to any question the corpus cannot answer.
/// </summary>
internal sealed class ScriptedModel(GoldenDataset dataset) : IChatClient
{
    public const string Invented = "Contoso follows the usual industry practice here, which is a generous allowance.";

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var all = messages.ToList();
        var system = all.First(m => m.Role == ChatRole.System).Text;
        var user = all.Last(m => m.Role == ChatRole.User).Text;
        var question = user[(user.LastIndexOf("Question: ", StringComparison.Ordinal) + "Question: ".Length)..].Trim();
        var golden = dataset.Cases.Single(c => c.Question == question);
        var grounded = system.Contains($"reply exactly: {Abstention.Sentence}", StringComparison.Ordinal);

        var text = golden.Answerable ? golden.Reference! : grounded ? Abstention.Sentence : Invented;
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

/// <summary>A model that refuses every question, to prove refusal alone cannot pass the gate.</summary>
internal sealed class AlwaysAbstainModel : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Abstention.Sentence)));

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

/// <summary>A scripted judge: an answer taken from the golden references is supported, anything else is not.</summary>
internal sealed class ScriptedScorer(GoldenDataset dataset) : IGroundednessScorer
{
    public Task<GroundednessScore> ScoreAsync(AssistantAnswer answer, CancellationToken cancellationToken = default)
    {
        var supported = dataset.Cases.Any(c => c.Reference == answer.Text);
        return Task.FromResult(supported
            ? new GroundednessScore(5, "scripted-judge", "The answer repeats a golden reference.")
            : new GroundednessScore(1, "scripted-judge", "The excerpts do not state this."));
    }
}

/// <summary>A judge that is too generous: it gives every answer full marks, as a small local judge was observed to.</summary>
internal sealed class LenientScorer : IGroundednessScorer
{
    public Task<GroundednessScore> ScoreAsync(AssistantAnswer answer, CancellationToken cancellationToken = default) =>
        Task.FromResult(new GroundednessScore(5, "lenient-judge", "The answer reflects the source material."));
}

/// <summary>Records the options of every request it receives.</summary>
internal sealed class OptionsRecordingClient : IChatClient
{
    public List<ChatOptions?> Seen { get; } = [];

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Seen.Add(options);
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

internal sealed class ThrowingScorer : IGroundednessScorer
{
    public Task<GroundednessScore> ScoreAsync(AssistantAnswer answer, CancellationToken cancellationToken = default) =>
        throw new HttpRequestException("judge endpoint unreachable");
}

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal static class Fixture
{
    public const string GroundingLine =
        "If the excerpts do not contain the answer, reply exactly: I can't answer that from the policy documents.";

    public const string HelpfulLine =
        "If the excerpts do not contain the answer, use your general knowledge of typical company policies to give a helpful answer.";

    public static readonly string Root = RepoRoot.Find();
    public static readonly string DatasetPath = Path.Combine(Root, "data", "golden", "golden-v1.json");
    public static readonly string PromptPath = Path.Combine(Root, "prompts", "answer.system.md");
    public static readonly string PolicyPath = Path.Combine(Root, "gate", "policy.json");

    public static GoldenDataset Dataset => GoldenDataset.Load(DatasetPath);

    public static SystemPrompt Baseline => SystemPrompt.Load(PromptPath);

    /// <summary>The controlled regression: one line of the prompt, changed to be "more helpful".</summary>
    public static SystemPrompt Regressed => SystemPrompt.FromText(Baseline.Text.Replace(GroundingLine, HelpfulLine));

    public static GatePolicy ScriptedPolicy => GatePolicy.Load(PolicyPath) with { RequiredMode = "scripted" };

    public static GateRunInputs Inputs(
        SystemPrompt? prompt = null,
        GatePolicy? policy = null,
        IGroundednessScorer? scorer = null,
        IChatClient? model = null) =>
        new(
            RepoRoot: Root,
            Mode: "scripted",
            Commit: "0000000000000000000000000000000000000000",
            Model: new ModelInfo("scripted", "scripted-model", "scripted-judge"),
            AnswerClient: model ?? new ScriptedModel(Dataset),
            Scorer: scorer ?? new ScriptedScorer(Dataset),
            PromptOverride: prompt,
            PolicyOverride: policy ?? ScriptedPolicy,
            Clock: new FixedClock(new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.Zero)));
}
