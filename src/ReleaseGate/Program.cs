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

return await GateCli.RunAsync(() => LiveRun.Inputs(repoRoot, Environment.GetEnvironmentVariable), output, Console.Out);
