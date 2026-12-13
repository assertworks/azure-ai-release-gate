using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using PolicyAssistant;
using Xunit.Abstractions;

namespace ReleaseGate.Tests.Live;

/// <summary>
/// A test that calls the real model service. It is billed, so it runs only when asked for:
/// set GATE_LIVE_TESTS=1, AZURE_OPENAI_ENDPOINT, and sign in with `az login`.
/// </summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute(string? alsoRequires = null)
    {
        if (Environment.GetEnvironmentVariable("GATE_LIVE_TESTS") != "1")
        {
            Skip = "Live test: set GATE_LIVE_TESTS=1, AZURE_OPENAI_ENDPOINT and sign in to run it.";
        }
        else if (alsoRequires is not null && Environment.GetEnvironmentVariable(alsoRequires) != "1")
        {
            Skip = $"Live test: also set {alsoRequires}=1 to run it.";
        }
    }
}

/// <summary>
/// End-to-end tests against the provisioned service (design 0001: I2, I3, I7, L1 to L3).
/// They prove what the scripted tests cannot: how a real model and a real judge behave.
/// </summary>
[Trait("Category", "Live")]
public sealed class LiveGateTests(ITestOutputHelper output)
{
    private const string Probe = """{"model":"gate-answer","messages":[{"role":"user","content":"Reply with the single word: ok"}]}""";

    private static readonly HttpStatusCode[] Refusals = [HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden];

    private static Uri ChatCompletions
    {
        get
        {
            var endpoint = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT")
                           ?? throw new InvalidOperationException("The environment variable AZURE_OPENAI_ENDPOINT is not set.");
            return new Uri(new Uri(endpoint.TrimEnd('/') + "/"), "chat/completions");
        }
    }

    private static GateRunInputs Inputs(SystemPrompt? prompt = null) =>
        LiveRun.Inputs(Fixture.Root, Environment.GetEnvironmentVariable) with { PromptOverride = prompt };

    private async Task<(int ExitCode, JsonElement? Report)> RunGateAsync(SystemPrompt? prompt = null)
    {
        var directory = Directory.CreateTempSubdirectory("gate-live-").FullName;
        var log = new StringWriter();
        var exitCode = await GateCli.RunAsync(() => Inputs(prompt), directory, log);
        output.WriteLine(log.ToString());

        var path = Path.Combine(directory, EvidenceReport.JsonFileName);
        return (exitCode, File.Exists(path) ? JsonDocument.Parse(File.ReadAllText(path)).RootElement : null);
    }

    [LiveFact] // I2
    public async Task A_made_up_key_is_refused()
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, ChatCompletions);
        request.Headers.Add("api-key", "not-a-real-key");
        request.Content = new StringContent(Probe, Encoding.UTF8, "application/json");

        using var response = await http.SendAsync(request);

        Assert.Contains(response.StatusCode, Refusals);
    }

    [LiveFact] // I3
    public async Task A_call_with_no_credential_is_refused()
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, ChatCompletions);
        request.Content = new StringContent(Probe, Encoding.UTF8, "application/json");

        using var response = await http.SendAsync(request);

        Assert.Contains(response.StatusCode, Refusals);
    }

    [LiveFact] // I7
    public async Task The_signed_in_identity_gets_a_reply_from_each_deployment()
    {
        var provider = ProviderSettings.Load(Path.Combine(Fixture.Root, "gate", "provider.json"));
        var (answer, judge) = LiveClients.Create(provider, Environment.GetEnvironmentVariable);

        foreach (var client in new[] { answer, judge })
        {
            var reply = await client.GetResponseAsync("Reply with the single word: ok");
            output.WriteLine($"{reply.ModelId}: {reply.Text}");
            Assert.False(string.IsNullOrWhiteSpace(reply.Text));
        }
    }

    [LiveFact] // L1
    public async Task The_baseline_prompt_is_released_by_a_live_run()
    {
        var (exitCode, report) = await RunGateAsync();

        Assert.Equal(GateCli.Released, exitCode);
        Assert.Equal("live", report!.Value.GetProperty("mode").GetString());
        Assert.Equal(Fixture.Dataset.Cases.Count, report.Value.GetProperty("summary").GetProperty("passed").GetInt32());
    }

    [LiveFact] // L2
    public async Task The_one_line_prompt_regression_is_blocked_by_a_live_run_and_the_invented_answer_is_named()
    {
        var (exitCode, report) = await RunGateAsync(Fixture.Regressed);

        Assert.Equal(GateCli.Blocked, exitCode);
        var invented = report!.Value.GetProperty("cases").EnumerateArray()
            .Where(c => c.GetProperty("outcome").GetString() == "answered-unanswerable")
            .ToList();
        Assert.NotEmpty(invented);

        // The label blocks these whatever the judge says. How often the judge agreed is the
        // measurement this run exists to make, so it is reported, not asserted.
        var summary = report.Value.GetProperty("summary");
        output.WriteLine($"judge checked against the label on {summary.GetProperty("judgeChecked").GetInt32()} answers; disagreed on {summary.GetProperty("judgeDisagreed").GetInt32()}");

        Assert.All(invented, c =>
        {
            Assert.False(string.IsNullOrWhiteSpace(c.GetProperty("question").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(c.GetProperty("answer").GetString()));
            Assert.NotEqual(0, c.GetProperty("passages").GetArrayLength());
        });
    }

    [LiveFact("GATE_LIVE_REPEAT")] // L3
    public async Task The_same_prompt_gets_the_same_decision_five_times_of_five()
    {
        const int runs = 5;
        var baseline = new List<int>();
        var regressed = new List<int>();
        for (var run = 1; run <= runs; run++)
        {
            var (releasedCode, releasedReport) = await RunGateAsync();
            var (blockedCode, blockedReport) = await RunGateAsync(Fixture.Regressed);
            baseline.Add(releasedCode);
            regressed.Add(blockedCode);
            output.WriteLine($"run {run}: baseline exit {releasedCode} {Scores(releasedReport)}; regressed exit {blockedCode} {Scores(blockedReport)}");
        }

        Assert.All(baseline, code => Assert.Equal(GateCli.Released, code));
        Assert.All(regressed, code => Assert.Equal(GateCli.Blocked, code));
    }

    private static string Scores(JsonElement? report) => report is null
        ? "(no report)"
        : "scores [" + string.Join(", ", report.Value.GetProperty("cases").EnumerateArray()
            .Select(c => c.GetProperty("score").ValueKind == JsonValueKind.Number ? c.GetProperty("score").GetDouble().ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : "n/a")) + "]";
}
