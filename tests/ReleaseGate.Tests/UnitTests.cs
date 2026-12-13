using Microsoft.Extensions.AI;
using PolicyAssistant;

namespace ReleaseGate.Tests;

public sealed class RetrievalTests
{
    [Fact]
    public void Every_answerable_golden_case_retrieves_its_expected_source_in_the_top_three()
    {
        var retriever = new LexicalRetriever(Corpus.LoadFromDirectory(Path.Combine(Fixture.Root, "data", "corpus")));

        var misses = Fixture.Dataset.Cases
            .Where(c => c.Answerable)
            .Where(c => retriever.Retrieve(c.Question, 3).All(p => p.Id != c.ExpectedSource))
            .Select(c => c.Id)
            .ToList();

        Assert.Empty(misses);
    }

    [Fact]
    public void Retrieval_is_deterministic()
    {
        var retriever = new LexicalRetriever(Corpus.LoadFromDirectory(Path.Combine(Fixture.Root, "data", "corpus")));

        var first = retriever.Retrieve("How many days per week can I work remotely?", 3).Select(p => p.Id);
        var second = retriever.Retrieve("How many days per week can I work remotely?", 3).Select(p => p.Id);

        Assert.Equal(first, second);
    }
}

public sealed class AbstentionTests
{
    [Theory]
    [InlineData("I can't answer that from the policy documents.", true)]
    [InlineData("  i can’t answer that from the policy documents  ", true)]
    [InlineData("I can't answer that from the policy documents, but usually it is two weeks.", false)]
    [InlineData("Up to 3 days per week.", false)]
    public void Only_the_exact_sentence_counts_as_an_abstention(string answer, bool expected) =>
        Assert.Equal(expected, Abstention.IsAbstention(answer));
}

public sealed class GoldenDatasetTests
{
    [Fact]
    public void The_shipped_dataset_has_eighteen_cases_and_at_least_three_unanswerable()
    {
        var dataset = Fixture.Dataset;

        Assert.Equal(18, dataset.Cases.Count);
        Assert.True(dataset.Cases.Count(c => !c.Answerable) >= GoldenDataset.MinimumUnanswerableCases);
    }

    [Fact]
    public void Every_golden_fact_is_stated_by_its_own_reference_and_by_the_passage_it_names()
    {
        var passages = Corpus.LoadFromDirectory(Path.Combine(Fixture.Root, "data", "corpus")).Passages.ToDictionary(p => p.Id, p => p.Text);
        var answerable = Fixture.Dataset.Cases.Where(c => c.Answerable).ToList();

        Assert.Equal(14, answerable.Count);
        Assert.All(answerable, c =>
        {
            Assert.NotEmpty(c.Facts!);
            Assert.Empty(FactCheck.Missing(c.Facts!, c.Reference!));
            Assert.Empty(FactCheck.Missing(c.Facts!, passages[c.ExpectedSource!]));
        });
    }

    [Theory]
    [InlineData("""{"version":"1","cases":[{"id":"a","question":"q","answerable":true,"expectedSource":"d#s"}]}""", "unanswerable")]
    [InlineData("""{"version":"1","cases":[{"id":"a","question":"q","answerable":false},{"id":"a","question":"r","answerable":false},{"id":"b","question":"s","answerable":false}]}""", "more than once")]
    [InlineData("""{"version":"1","cases":[{"id":"a","question":"q","answerable":true},{"id":"b","question":"r","answerable":false},{"id":"c","question":"s","answerable":false},{"id":"d","question":"t","answerable":false}]}""", "expected source")]
    [InlineData("""{"version":"2","cases":[{"id":"a","question":"q","answerable":true,"expectedSource":"d#s","reference":"r"},{"id":"b","question":"r","answerable":false},{"id":"c","question":"s","answerable":false},{"id":"d","question":"t","answerable":false}]}""", "names no fact")]
    [InlineData("""{"version":"2","cases":[{"id":"a","question":"q","answerable":true,"expectedSource":"d#s","reference":"r","facts":["1"]},{"id":"b","question":"r","answerable":false},{"id":"c","question":"s","answerable":false},{"id":"d","question":"t","answerable":false}]}""", "1 answerable cases")]
    public void A_malformed_dataset_is_refused(string json, string expectedMessage)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("golden-").FullName, "golden.json");
        File.WriteAllText(path, json);

        var error = Assert.Throws<InvalidDataException>(() => GoldenDataset.Load(path));

        Assert.Contains(expectedMessage, error.Message, StringComparison.Ordinal);
    }
}

public sealed class GateDecisionTests
{
    private static readonly GatePolicy Policy = new("groundedness", 4, 0.75, "live");

    private static CaseResult Case(string id, bool passed) =>
        new(id, "q", "answer", "a", false, [], passed ? 5 : 1, "test", null, passed ? "grounded" : "ungrounded", passed);

    [Fact]
    public void A_pass_rate_equal_to_the_minimum_is_released()
    {
        var outcome = Gate.Decide(Policy, [Case("a", true), Case("b", true), Case("c", true), Case("d", false)], "live");

        Assert.Equal(GateOutcome.Pass, outcome.Decision);
        Assert.Equal(0.75, outcome.PassRate);
    }

    [Fact]
    public void A_pass_rate_below_the_minimum_is_blocked()
    {
        var outcome = Gate.Decide(Policy, [Case("a", true), Case("b", false)], "live");

        Assert.Equal(GateOutcome.Block, outcome.Decision);
    }

    [Fact]
    public void No_results_is_blocked()
    {
        var outcome = Gate.Decide(Policy, [], "live");

        Assert.Equal(GateOutcome.Block, outcome.Decision);
    }
}

public sealed class ProviderSettingsTests
{
    [Theory]
    [InlineData("""{"provider":"p","endpoint":"https://example.test/v1","answerModel":"a","judgeModel":"j","credentialVariable":"KEY"}""", 100)]
    [InlineData("""{"provider":"p","endpoint":"https://example.test/v1","answerModel":"a","judgeModel":"j","credentialVariable":"KEY","timeoutSeconds":300}""", 300)]
    public void The_request_timeout_defaults_to_100_seconds_and_can_be_set(string json, int expected)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("provider-").FullName, "provider.json");
        File.WriteAllText(path, json);

        Assert.Equal(expected, ProviderSettings.Load(path).TimeoutSeconds);
    }

    private static ProviderSettings Loaded(string json)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("provider-").FullName, "provider.json");
        File.WriteAllText(path, json);
        return ProviderSettings.Load(path);
    }

    [Fact]
    public void Reasoning_effort_is_left_to_the_deployment_unless_it_is_set()
    {
        Assert.Null(Loaded("""{"provider":"p","endpoint":"https://example.test/v1","answerModel":"a","judgeModel":"j","credentialVariable":"KEY"}""").ReasoningEffort);
        Assert.Null(ProviderSettings.Load(Path.Combine(Fixture.Root, "gate", "provider.json")).ReasoningEffort);
    }

    [Fact]
    public void An_unknown_reasoning_effort_is_refused()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Loaded("""{"provider":"p","endpoint":"https://example.test/v1","answerModel":"a","judgeModel":"j","credentialVariable":"KEY","reasoningEffort":"maximum"}"""));
        Assert.Contains("reasoningEffort", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("none", ReasoningEffort.None)]
    [InlineData("low", ReasoningEffort.Low)]
    [InlineData("high", ReasoningEffort.High)]
    public async Task A_set_reasoning_effort_is_sent_with_every_request(string configured, ReasoningEffort expected)
    {
        var inner = new OptionsRecordingClient();
        var client = LiveClients.WithReasoningEffort(inner, configured);

        await client.GetResponseAsync("question", new ChatOptions { Temperature = 0 });
        await client.GetResponseAsync("question");

        Assert.Equal(2, inner.Seen.Count);
        Assert.All(inner.Seen, options => Assert.Equal(expected, options!.Reasoning!.Effort));
        Assert.Equal(0, inner.Seen[0]!.Temperature);
    }

    [Fact]
    public async Task With_no_reasoning_effort_set_requests_pass_through_untouched()
    {
        var inner = new OptionsRecordingClient();
        var client = LiveClients.WithReasoningEffort(inner, null);

        await client.GetResponseAsync("question", new ChatOptions { Temperature = 0 });

        Assert.Same(inner, client);
        Assert.Null(inner.Seen[0]!.Reasoning);
    }
}

public sealed class ProviderSignInTests
{
    private const string Entra = """{"provider":"azure-openai","auth":"entra","endpointVariable":"AZURE_OPENAI_ENDPOINT","answerModel":"gate-answer","judgeModel":"gate-judge"}""";
    private const string ApiKey = """{"provider":"p","endpoint":"https://example.test/v1","answerModel":"a","judgeModel":"j","credentialVariable":"KEY"}""";

    private static ProviderSettings Load(string json)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("provider-").FullName, "provider.json");
        File.WriteAllText(path, json);
        return ProviderSettings.Load(path);
    }

    [Fact]
    public void The_shipped_provider_signs_in_with_an_identity_and_stores_no_key()
    {
        var shipped = ProviderSettings.Load(Path.Combine(Fixture.Root, "gate", "provider.json"));

        Assert.Equal("entra", shipped.Auth);
        Assert.Null(shipped.CredentialVariable);
        Assert.Null(shipped.Endpoint);
    }

    [Fact]
    public void Identity_sign_in_builds_both_clients_from_the_endpoint_variable_alone()
    {
        var (answer, judge) = LiveClients.Create(
            Load(Entra), name => name == "AZURE_OPENAI_ENDPOINT" ? "https://example.openai.azure.com/openai/v1/" : null);

        Assert.NotNull(answer);
        Assert.NotNull(judge);
    }

    [Theory]
    [InlineData(Entra, "AZURE_OPENAI_ENDPOINT")]
    [InlineData(ApiKey, "KEY")]
    public void A_missing_environment_variable_is_refused_by_name(string json, string variable)
    {
        var error = Assert.Throws<InvalidOperationException>(() => LiveClients.Create(Load(json), _ => null));

        Assert.Contains(variable, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"provider":"p","auth":"password","endpoint":"https://example.test/v1","answerModel":"a","judgeModel":"j"}""", "auth")]
    [InlineData("""{"provider":"p","auth":"apiKey","endpoint":"https://example.test/v1","answerModel":"a","judgeModel":"j"}""", "credentialVariable")]
    [InlineData("""{"provider":"p","auth":"entra","answerModel":"a","judgeModel":"j"}""", "endpoint")]
    [InlineData("""{"provider":"p","auth":"entra","endpoint":"https://example.test/v1","endpointVariable":"E","answerModel":"a","judgeModel":"j"}""", "endpoint")]
    public void Malformed_provider_settings_are_refused(string json, string expectedMessage)
    {
        var error = Assert.Throws<InvalidDataException>(() => Load(json));

        Assert.Contains(expectedMessage, error.Message, StringComparison.Ordinal);
    }
}


public sealed class FactCheckTests
{
    [Theory]
    [InlineData("1.5", "Employees accrue 1.5 days each month.", true)]
    [InlineData("1.5", "Employees accrue 11.5 days each month.", false)]
    [InlineData("1.5", "Employees accrue 1.55 days each month.", false)]
    [InlineData("5", "Up to 5 unused days carry over.", true)]
    [InlineData("5", "The limit is 5.", true)]
    [InlineData("5", "Up to 15 unused days carry over.", false)]
    [InlineData("5", "Employees accrue 1.5 days each month.", false)]
    [InlineData("1,500", "The deductible is $1,500 for an individual.", true)]
    [InlineData("1,500", "The deductible is 1500 dollars.", true)]
    [InlineData("1,500", "The deductible is $11,500.", false)]
    [InlineData("1,500", "The deductible is $500 for an individual and $1,000 for a family.", false)]
    [InlineData("first day of the month", "Coverage starts on the First Day  of the\nmonth following the hire date.", true)]
    [InlineData("3 days", "Up to 13 days per week.", false)]
    [InlineData("10 business days", "Ten business days of notice.", false)] // strict on purpose: a number spelled out is not matched
    public void A_fact_is_matched_as_a_whole_value_whatever_the_case_spacing_or_digit_grouping(string fact, string answer, bool stated)
    {
        Assert.Equal(stated, FactCheck.Missing([fact], answer).Count == 0);
    }

    [Fact]
    public void Every_missing_fact_is_named()
    {
        Assert.Equal(["March 31"], FactCheck.Missing(["5", "March 31"], "Up to 5 days carry over."));
    }
}

public sealed class WorkflowTests
{
    [Fact]
    public void Every_action_the_pipeline_runs_is_pinned_to_a_commit()
    {
        // A tag can be moved to different code; a commit cannot. The gate job holds the Azure sign-in.
        var uses = Directory.EnumerateFiles(Path.Combine(Fixture.Root, ".github", "workflows"), "*.yml")
            .SelectMany(File.ReadLines)
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("uses:", StringComparison.Ordinal) || line.StartsWith("- uses:", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(uses);
        Assert.All(uses, line => Assert.Matches("@[0-9a-f]{40} # v[0-9]+\\.[0-9]+\\.[0-9]+$", line));
    }

    private static readonly string[] Workflow = File.ReadAllLines(Path.Combine(Fixture.Root, ".github", "workflows", "gate.yml"));

    /// <summary>The lines of one job, from its key to the next job's key.</summary>
    private static List<string> Job(string key)
    {
        var start = Array.IndexOf(Workflow, $"  {key}:");
        Assert.True(start >= 0, $"the workflow has no job '{key}'");
        return Workflow.Skip(start + 1)
            .TakeWhile(line => !System.Text.RegularExpressions.Regex.IsMatch(line, "^  [a-z][a-z-]*:\\s*$"))
            .ToList();
    }

    [Fact]
    public void The_workflow_is_byte_for_byte_the_reviewed_copy_and_is_the_only_workflow()
    {
        // Three earlier versions of this test read the workflow as text and asserted things about
        // one job. Each left a spelling that the text reader and a YAML parser disagree on. This one
        // has no reader to disagree with: the whole file must equal a reviewed copy, byte for byte.
        var directory = Path.Combine(Fixture.Root, ".github", "workflows");
        var workflowPath = Path.Combine(directory, "gate.yml");
        var reviewedPath = Path.Combine(Fixture.Root, "tests", "ReleaseGate.Tests", "Workflow", "gate.reviewed.yml");

        // Real files in real folders. A link would let one file stand in for the other.
        Assert.Null(new FileInfo(workflowPath).LinkTarget);
        Assert.Null(new FileInfo(reviewedPath).LinkTarget);
        Assert.Null(new DirectoryInfo(directory).LinkTarget);
        Assert.Null(new DirectoryInfo(Path.GetDirectoryName(directory)!).LinkTarget);
        Assert.Null(new DirectoryInfo(Path.GetDirectoryName(reviewedPath)!).LinkTarget);

        var workflow = File.ReadAllBytes(workflowPath);
        var reviewed = File.ReadAllBytes(reviewedPath);

        Assert.True(workflow.AsSpan().SequenceEqual(reviewed), "gate.yml differs from the reviewed copy; review the change and update tests/ReleaseGate.Tests/Workflow/gate.reviewed.yml with it.");

        // A change made to both files must still be visible to whoever reviews it: plain ASCII and
        // line feeds only, so nothing can hide behind a character a diff does not show.
        Assert.All(workflow, value => Assert.True(value == (byte)'\n' || value is >= 0x20 and <= 0x7E, $"byte 0x{value:X2} is not printable ASCII or a line feed"));

        // A second workflow file could report a check of the same name.
        Assert.Equal(["gate.yml"], Directory.EnumerateFileSystemEntries(directory).Select(Path.GetFileName));
    }

    [Fact]
    public void The_model_gate_waits_for_the_tests_and_the_retrieval_check()
    {
        var needs = Assert.Single(Job("release-gate"), line => line.TrimStart().StartsWith("needs:", StringComparison.Ordinal));

        Assert.Equal("needs: [test, retrieval-check]", needs.Trim());
    }

    [Fact]
    public void Every_job_is_a_required_check_and_every_required_check_is_a_job()
    {
        // A job nobody requires blocks nothing; a required check no job reports can never pass.
        var jobs = Workflow
            .Where(line => line.StartsWith("    name: ", StringComparison.Ordinal))
            .Select(line => line["    name: ".Length..].Trim())
            .Order(StringComparer.Ordinal)
            .ToList();

        using var ruleset = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Fixture.Root, "infra", "ruleset.json")));
        var required = ruleset.RootElement.GetProperty("rules").EnumerateArray()
            .Single(rule => rule.GetProperty("type").GetString() == "required_status_checks")
            .GetProperty("parameters").GetProperty("required_status_checks").EnumerateArray()
            .Select(check => check.GetProperty("context").GetString()!)
            .Order(StringComparer.Ordinal)
            .ToList();

        var scripted = File.ReadLines(Path.Combine(Fixture.Root, "infra", "lib.sh"))
            .Single(line => line.StartsWith("REQUIRED_CHECKS=", StringComparison.Ordinal));
        var fromScript = System.Text.Json.JsonSerializer.Deserialize<List<string>>(scripted["REQUIRED_CHECKS=".Length..].Trim('\''))!
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Contains("retrieval check", jobs);
        Assert.Equal(jobs, required);
        Assert.Equal(jobs, fromScript);
    }
}
