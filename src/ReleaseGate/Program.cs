using System.ClientModel;
using Microsoft.Extensions.AI;
using OpenAI;
using ReleaseGate;

// Usage: ReleaseGate run [--out <directory>] [--repo-root <directory>]
// Exit codes: 0 released, 1 blocked, 2 not evaluated. Anything but 0 blocks the release.
if (args.Length == 0 || args[0] != "run")
{
    Console.Error.WriteLine("usage: ReleaseGate run [--out <directory>] [--repo-root <directory>]");
    return GateCli.NotEvaluated;
}

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

var repoRoot = Option("--repo-root") ?? RepoRoot.Find(Directory.GetCurrentDirectory());
var output = Option("--out") ?? Path.Combine(repoRoot, "artifacts", "gate");

GateRunInputs LiveInputs()
{
    var provider = ProviderSettings.Load(Path.Combine(repoRoot, "gate", "provider.json"));
    var credential = Environment.GetEnvironmentVariable(provider.CredentialVariable);
    if (string.IsNullOrWhiteSpace(credential))
    {
        throw new InvalidOperationException($"The environment variable {provider.CredentialVariable} is not set.");
    }

    var options = new OpenAIClientOptions
    {
        Endpoint = new Uri(provider.Endpoint),
        NetworkTimeout = TimeSpan.FromSeconds(provider.TimeoutSeconds),
    };
    IChatClient Client(string model) =>
        new OpenAI.Chat.ChatClient(model, new ApiKeyCredential(credential), options).AsIChatClient();

    return new GateRunInputs(
        RepoRoot: repoRoot,
        Mode: "live",
        Commit: Environment.GetEnvironmentVariable("GATE_COMMIT") ?? Environment.GetEnvironmentVariable("GITHUB_SHA") ?? "uncommitted",
        Model: new ModelInfo(provider.Provider, provider.AnswerModel, provider.JudgeModel),
        AnswerClient: Client(provider.AnswerModel),
        Scorer: new JudgedGroundednessScorer(Client(provider.JudgeModel)));
}

return await GateCli.RunAsync(LiveInputs, output, Console.Out);
