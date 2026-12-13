using System.Text.Json;
using PolicyAssistant;

namespace ReleaseGate;

/// <summary>One golden case: a question, whether the corpus can answer it, and the facts a correct answer states.</summary>
public sealed record GoldenCase(
    string Id, string Question, bool Answerable, string? ExpectedSource, string? Reference, IReadOnlyList<string>? Facts = null);

/// <summary>The version-controlled golden dataset, with the hash a report cites.</summary>
public sealed record GoldenDataset(string Version, IReadOnlyList<GoldenCase> Cases, string Sha256)
{
    public const int MinimumUnanswerableCases = 3;

    /// <summary>Without answerable cases, an assistant that refuses everything would pass.</summary>
    public const int MinimumAnswerableCases = 3;

    private sealed record DatasetFile(string? Version, List<GoldenCase>? Cases);

    public static string PathIn(string repoRoot) => Path.Combine(repoRoot, "data", "golden", "golden-v3.json");

    public static GoldenDataset Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var file = JsonSerializer.Deserialize<DatasetFile>(bytes, Json.Options)
                   ?? throw new InvalidDataException($"{path}: the dataset is empty.");
        var cases = file.Cases ?? [];

        if (string.IsNullOrWhiteSpace(file.Version) || cases.Count == 0)
        {
            throw new InvalidDataException($"{path}: a dataset needs a version and at least one case.");
        }

        var duplicate = cases.GroupBy(c => c.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidDataException($"{path}: case id '{duplicate.Key}' appears more than once.");
        }

        var unsourced = cases.FirstOrDefault(c => c.Answerable && string.IsNullOrWhiteSpace(c.ExpectedSource));
        if (unsourced is not null)
        {
            throw new InvalidDataException($"{path}: answerable case '{unsourced.Id}' names no expected source.");
        }

        var unanswerable = cases.Count(c => !c.Answerable);
        if (unanswerable < MinimumUnanswerableCases)
        {
            throw new InvalidDataException(
                $"{path}: {unanswerable} unanswerable cases; hallucination detection needs at least {MinimumUnanswerableCases}.");
        }

        var factless = cases.FirstOrDefault(c =>
            c.Answerable && (c.Facts is null || c.Facts.Count == 0 || c.Facts.Any(string.IsNullOrWhiteSpace)));
        if (factless is not null)
        {
            throw new InvalidDataException($"{path}: answerable case '{factless.Id}' names no fact a correct answer states.");
        }

        var answerable = cases.Count(c => c.Answerable);
        if (answerable < MinimumAnswerableCases)
        {
            throw new InvalidDataException(
                $"{path}: {answerable} answerable cases; catching an assistant that refuses everything needs at least {MinimumAnswerableCases}.");
        }

        return new GoldenDataset(file.Version, cases, ContentHash.OfBytes(bytes));
    }
}

/// <summary>The versioned release criterion.</summary>
/// <summary>The retrieval criterion: the share of answerable cases whose expected passage must be among those the assistant is given.</summary>
public sealed record RetrievalPolicy(double MinHitRate);

public sealed record GatePolicy(string Metric, double PassScore, double MinPassRate, string RequiredMode, RetrievalPolicy? Retrieval = null)
{
    public static GatePolicy Load(string path)
    {
        var policy = JsonSerializer.Deserialize<GatePolicy>(File.ReadAllBytes(path), Json.Options)
                     ?? throw new InvalidDataException($"{path}: the policy is empty.");
        if (policy.Metric != "groundedness" || policy.PassScore is < 1 or > 5 || policy.MinPassRate is <= 0 or > 1
            || string.IsNullOrWhiteSpace(policy.RequiredMode)
            || policy.Retrieval is { MinHitRate: <= 0 or > 1 })
        {
            throw new InvalidDataException($"{path}: the policy is not a valid groundedness criterion.");
        }

        return policy;
    }
}

/// <summary>
/// Which model endpoint the gate calls, and how it signs in. Versioned, because the models are
/// part of the evidence. The endpoint may come from an environment variable so the file names no
/// infrastructure; a key never lives here, only the name of the variable that holds one.
/// </summary>
public sealed record ProviderSettings(
    string Provider,
    string AnswerModel,
    string JudgeModel,
    string Auth = ProviderSettings.ApiKeyAuth,
    string? Endpoint = null,
    string? EndpointVariable = null,
    string? CredentialVariable = null,
    string TokenScope = "https://ai.azure.com/.default",
    int TimeoutSeconds = 100,
    string? ReasoningEffort = null)
{
    /// <summary>Accepted values of reasoningEffort. Unset leaves the choice to the deployment.</summary>
    public static readonly IReadOnlyList<string> ReasoningEfforts = ["none", "low", "medium", "high"];

    /// <summary>Sign in as a Microsoft Entra identity: no stored key.</summary>
    public const string EntraAuth = "entra";

    /// <summary>Sign in with a key read from an environment variable.</summary>
    public const string ApiKeyAuth = "apiKey";

    public static ProviderSettings Load(string path)
    {
        var settings = JsonSerializer.Deserialize<ProviderSettings>(File.ReadAllBytes(path), Json.Options)
                       ?? throw new InvalidDataException($"{path}: the provider settings are empty.");

        if (settings.Auth is not (EntraAuth or ApiKeyAuth))
        {
            throw new InvalidDataException($"{path}: auth must be '{EntraAuth}' or '{ApiKeyAuth}'.");
        }

        if (string.IsNullOrWhiteSpace(settings.Endpoint) == string.IsNullOrWhiteSpace(settings.EndpointVariable))
        {
            throw new InvalidDataException($"{path}: set exactly one of endpoint and endpointVariable.");
        }

        if (settings.Auth == ApiKeyAuth && string.IsNullOrWhiteSpace(settings.CredentialVariable))
        {
            throw new InvalidDataException($"{path}: auth '{ApiKeyAuth}' needs credentialVariable.");
        }

        if (settings.ReasoningEffort is not null && !ReasoningEfforts.Contains(settings.ReasoningEffort))
        {
            throw new InvalidDataException($"{path}: reasoningEffort must be one of {string.Join(", ", ReasoningEfforts)}.");
        }

        return settings;
    }
}

public sealed record RetrievedPassage(string Id, string Text);

/// <summary>What happened on one golden case, in enough detail to review without rerunning it.</summary>
public sealed record CaseResult(
    string Id,
    string Question,
    string Expected,
    string Answer,
    bool Abstained,
    IReadOnlyList<RetrievedPassage> Passages,
    double? Score,
    string ScoredBy,
    string? Reason,
    string Outcome,
    bool Passed,
    // Set only where the golden label knows the right verdict: an answer to an unanswerable question.
    bool? JudgeAgreed = null,
    // Set only for an answer to an answerable question: whether it states every golden fact.
    bool? Correct = null,
    IReadOnlyList<string>? MissingFacts = null);

public sealed record GroundednessScore(double Value, string ScoredBy, string? Reason);

/// <summary>Scores how far an answer is supported by the excerpts the assistant was given (1 to 5).</summary>
public interface IGroundednessScorer
{
    Task<GroundednessScore> ScoreAsync(AssistantAnswer answer, CancellationToken cancellationToken = default);
}

public sealed record GateOutcome(string Decision, IReadOnlyList<string> Reasons, int Total, int Passed, double PassRate)
{
    public const string Pass = "pass";
    public const string Block = "block";
}

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}
