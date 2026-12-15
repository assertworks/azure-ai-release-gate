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

/// <summary>Keeps every conversation the gate sends its model, then answers as the scripted model does.</summary>
internal sealed class MessageRecordingModel(GoldenDataset dataset) : IChatClient
{
    private readonly ScriptedModel _inner = new(dataset);
    private readonly System.Collections.Concurrent.ConcurrentQueue<IReadOnlyList<ChatMessage>> _received = new();

    public IReadOnlyList<IReadOnlyList<ChatMessage>> Received => [.. _received];

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var all = messages.ToList();
        _received.Enqueue(all);
        return _inner.GetResponseAsync(all, options, cancellationToken);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() => _inner.Dispose();
}

/// <summary>
/// The scripted model, except that one question gets a different answer: the kind of mistake that
/// stays inside the retrieved excerpt, such as quoting the other plan's figure.
/// </summary>
internal sealed class OneWrongAnswerModel(GoldenDataset dataset, string caseId, string wrongAnswer) : IChatClient
{
    private readonly ScriptedModel scripted = new(dataset);
    private readonly string question = dataset.Cases.Single(c => c.Id == caseId).Question;

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var all = messages.ToList();
        return all.Last(m => m.Role == ChatRole.User).Text.TrimEnd().EndsWith(question, StringComparison.Ordinal)
            ? Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, wrongAnswer)))
            : scripted.GetResponseAsync(all, options, cancellationToken);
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

/// <summary>
/// A judge that does its own job correctly: full marks when the answer repeats a golden reference
/// or quotes a retrieved excerpt word for word. It knows nothing about which fact was asked for.
/// </summary>
internal sealed class QuotingScorer(GoldenDataset dataset) : IGroundednessScorer
{
    public Task<GroundednessScore> ScoreAsync(AssistantAnswer answer, CancellationToken cancellationToken = default)
    {
        var supported = dataset.Cases.Any(c => c.Reference == answer.Text)
                        || answer.Passages.Any(p => p.Text.Contains(answer.Text, StringComparison.Ordinal));
        return Task.FromResult(supported
            ? new GroundednessScore(5, "quoting-judge", "The excerpts state this.")
            : new GroundednessScore(1, "quoting-judge", "The excerpts do not state this."));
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

    // The repository these tests were compiled from, taken from this file's own path. A search
    // upward for the solution file can be sent to a decoy by a second solution file placed nearer.
    public static readonly string Root = RootOfThisSourceFile();

    private static string RootOfThisSourceFile([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
    public static readonly string DatasetPath = GoldenDataset.PathIn(Root);
    public static readonly string PromptPath = Path.Combine(Root, "prompts", "answer.system.md");
    public static readonly string PolicyPath = Path.Combine(Root, "gate", "policy.json");

    public static GoldenDataset Dataset => GoldenDataset.Load(DatasetPath);

    /// <summary>A copy of the repository's data, prompts and gate folders that a test may change.</summary>
    public static string CopyOfInputs()
    {
        var root = Directory.CreateTempSubdirectory("gate-root-").FullName;
        foreach (var folder in new[] { "data", "prompts", "gate" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, folder), "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(root, Path.GetRelativePath(Root, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }

        return root;
    }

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
