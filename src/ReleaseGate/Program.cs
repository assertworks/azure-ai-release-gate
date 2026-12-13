using ReleaseGate;

// Usage: ReleaseGate run|retrieval [--out <directory>] [--repo-root <directory>]
//   run        the model-judged gate: needs a model endpoint and a sign-in
//   retrieval  the retrieval check: no model, no credential
// Exit codes: 0 released, 1 blocked, 2 not evaluated. Anything but 0 blocks the release.
if (args.Length == 0 || args[0] is not ("run" or "retrieval"))
{
    Console.Error.WriteLine("usage: ReleaseGate run|retrieval [--out <directory>] [--repo-root <directory>]");
    return GateCli.NotEvaluated;
}

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

var repoRoot = Option("--repo-root") ?? RepoRoot.Find(Directory.GetCurrentDirectory());

if (args[0] == "retrieval")
{
    var commit = Environment.GetEnvironmentVariable("GATE_COMMIT") ?? Environment.GetEnvironmentVariable("GITHUB_SHA") ?? "uncommitted";
    return RetrievalCheck.Run(
        () => new RetrievalRunInputs(repoRoot, commit), Option("--out") ?? Path.Combine(repoRoot, "artifacts", "retrieval"), Console.Out);
}

var output = Option("--out") ?? Path.Combine(repoRoot, "artifacts", "gate");

return await GateCli.RunAsync(() => LiveRun.Inputs(repoRoot, Environment.GetEnvironmentVariable), output, Console.Out);
