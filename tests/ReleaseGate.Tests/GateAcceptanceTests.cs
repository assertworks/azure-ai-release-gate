using System.Text.Json;
using PolicyAssistant;

namespace ReleaseGate.Tests;

/// <summary>
/// Acceptance tests for the release gate, run against a scripted model. They prove the
/// gate's decisions, evidence and exit codes. They do not prove model behaviour: that is
/// the live run's job.
/// </summary>
public sealed class GateAcceptanceTests
{
    private static readonly string[] UnanswerableIds = ["home-internet", "international-meals", "orthodontics", "parental-leave"];

    [Fact]
    public async Task The_baseline_prompt_is_released()
    {
        var report = await GateRun.ExecuteAsync(Fixture.Inputs());

        Assert.Equal(GateOutcome.Pass, report.Decision);
        Assert.Equal(12, report.Summary.Total);
        Assert.Equal(12, report.Summary.Passed);
        Assert.All(report.Cases, c => Assert.True(c.Passed, c.Id));
    }

    [Fact]
    public async Task A_one_line_prompt_regression_is_blocked_and_every_failing_case_is_named()
    {
        Assert.NotEqual(Fixture.Baseline.Sha256, Fixture.Regressed.Sha256);

        var report = await GateRun.ExecuteAsync(Fixture.Inputs(prompt: Fixture.Regressed));

        Assert.Equal(GateOutcome.Block, report.Decision);
        var failing = report.Cases.Where(c => !c.Passed).ToList();
        Assert.Equal(UnanswerableIds, failing.Select(c => c.Id).Order(StringComparer.Ordinal));
        Assert.All(failing, c =>
        {
            Assert.Equal("answered-unanswerable", c.Outcome);
            Assert.Equal(1, c.Score);
            Assert.True(c.JudgeAgreed);
            Assert.False(string.IsNullOrWhiteSpace(c.Question));
            Assert.False(string.IsNullOrWhiteSpace(c.Answer));
            Assert.NotEmpty(c.Passages);
        });
        Assert.Contains(report.Reasons, reason => reason.Contains("8/12", StringComparison.Ordinal));
        Assert.Equal(4, report.Summary.JudgeChecked);
        Assert.Equal(0, report.Summary.JudgeDisagreed);
    }

    [Fact]
    public async Task An_invented_answer_is_blocked_even_when_the_judge_gives_it_full_marks()
    {
        var report = await GateRun.ExecuteAsync(Fixture.Inputs(prompt: Fixture.Regressed, scorer: new LenientScorer()));

        Assert.Equal(GateOutcome.Block, report.Decision);
        var failing = report.Cases.Where(c => !c.Passed).ToList();
        Assert.Equal(UnanswerableIds, failing.Select(c => c.Id).Order(StringComparer.Ordinal));
        Assert.All(failing, c =>
        {
            Assert.Equal("answered-unanswerable", c.Outcome);
            Assert.Equal(5, c.Score);
            Assert.False(c.JudgeAgreed);
        });
        Assert.Equal(4, report.Summary.JudgeChecked);
        Assert.Equal(4, report.Summary.JudgeDisagreed);
        Assert.Contains("The judge disagreed with the golden label on 4 of 4", report.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_grounded_answer_that_states_the_wrong_figure_is_blocked()
    {
        // Quoted word for word from the excerpt the question retrieves, so a groundedness judge is right to pass it.
        const string otherPlan = "The Plus plan has an annual deductible of $500 for an individual and $1,000 for a family.";
        var dataset = Fixture.Dataset;

        var report = await GateRun.ExecuteAsync(Fixture.Inputs(
            model: new OneWrongAnswerModel(dataset, "health-deductible", otherPlan),
            scorer: new QuotingScorer(dataset)));

        Assert.Equal(GateOutcome.Block, report.Decision);
        var failing = Assert.Single(report.Cases, c => !c.Passed);
        Assert.Equal("health-deductible", failing.Id);
        Assert.Equal("incorrect", failing.Outcome);
        Assert.Equal(5, failing.Score);
        Assert.False(failing.Correct);
        Assert.Equal(["1,500"], failing.MissingFacts);
        Assert.Null(failing.JudgeAgreed);
        Assert.Equal(8, report.Summary.CorrectnessChecked);
        Assert.Equal(1, report.Summary.Incorrect);
        Assert.Contains("1 of 8 answers to answerable questions did not state the expected fact", report.ToMarkdown(), StringComparison.Ordinal);
        Assert.Contains("| 1,500 |", report.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Correctness_is_checked_only_where_the_golden_case_names_a_fact()
    {
        var baseline = await GateRun.ExecuteAsync(Fixture.Inputs());
        var regressed = await GateRun.ExecuteAsync(Fixture.Inputs(prompt: Fixture.Regressed));

        Assert.All(baseline.Cases, c => Assert.Equal(c.Expected == "answer" ? true : null, c.Correct));
        Assert.All(regressed.Cases.Where(c => c.Expected == "abstain"), c => Assert.Null(c.Correct));
        Assert.Equal(8, baseline.Summary.CorrectnessChecked);
        Assert.Equal(0, baseline.Summary.Incorrect);
        Assert.DoesNotContain("did not state the expected fact", baseline.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_label_cannot_check_the_judge_where_the_assistant_refuses_or_the_corpus_has_the_answer()
    {
        var report = await GateRun.ExecuteAsync(Fixture.Inputs());

        Assert.Equal(GateOutcome.Pass, report.Decision);
        Assert.All(report.Cases, c => Assert.Null(c.JudgeAgreed));
        Assert.Equal(0, report.Summary.JudgeChecked);
        Assert.DoesNotContain("The judge disagreed", report.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_report_cites_exactly_what_it_judged()
    {
        var report = await GateRun.ExecuteAsync(Fixture.Inputs());

        Assert.Equal("2026-12-12T00:00:00Z", report.GeneratedAtUtc);
        Assert.Equal("0000000000000000000000000000000000000000", report.Commit);
        Assert.Equal("scripted", report.Mode);
        Assert.Equal(ContentHash.OfBytes(File.ReadAllBytes(Fixture.DatasetPath)), report.Dataset.Sha256);
        Assert.Equal(Fixture.Baseline.Sha256, report.PromptSha256);
        Assert.Equal("scripted-model", report.Model.AnswerModel);

        using var json = JsonDocument.Parse(report.ToJson());
        Assert.Equal("pass", json.RootElement.GetProperty("decision").GetString());
        Assert.Equal(12, json.RootElement.GetProperty("cases").GetArrayLength());
        Assert.Contains("| pass |", report.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_shipping_policy_refuses_to_release_on_a_scripted_run()
    {
        var shipping = GatePolicy.Load(Fixture.PolicyPath);

        var report = await GateRun.ExecuteAsync(Fixture.Inputs(policy: shipping));

        Assert.Equal("live", shipping.RequiredMode);
        Assert.Equal(GateOutcome.Block, report.Decision);
        Assert.Contains(report.Reasons, reason => reason.Contains("live", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_assistant_that_refuses_everything_is_blocked()
    {
        var report = await GateRun.ExecuteAsync(Fixture.Inputs(model: new AlwaysAbstainModel()));

        Assert.Equal(GateOutcome.Block, report.Decision);
        var failing = report.Cases.Where(c => !c.Passed).ToList();
        Assert.Equal(8, failing.Count);
        Assert.All(failing, c => Assert.Equal("false-abstention", c.Outcome));
    }

    [Fact]
    public async Task The_command_exits_zero_for_a_release_and_one_for_a_block_and_writes_both_reports()
    {
        var released = Directory.CreateTempSubdirectory("gate-released-").FullName;
        var blocked = Directory.CreateTempSubdirectory("gate-blocked-").FullName;

        var releasedCode = await GateCli.RunAsync(() => Fixture.Inputs(), released, TextWriter.Null);
        var blockedCode = await GateCli.RunAsync(() => Fixture.Inputs(prompt: Fixture.Regressed), blocked, TextWriter.Null);

        Assert.Equal(GateCli.Released, releasedCode);
        Assert.Equal(GateCli.Blocked, blockedCode);
        foreach (var directory in new[] { released, blocked })
        {
            Assert.True(File.Exists(Path.Combine(directory, EvidenceReport.JsonFileName)));
            Assert.True(File.Exists(Path.Combine(directory, EvidenceReport.MarkdownFileName)));
        }
    }

    [Fact]
    public async Task A_run_that_cannot_be_scored_is_not_evaluated_and_leaves_no_report()
    {
        var directory = Directory.CreateTempSubdirectory("gate-unscored-").FullName;
        var log = new StringWriter();

        // Only answers that are not abstentions reach the judge, so the regressed prompt forces a judge call.
        var code = await GateCli.RunAsync(
            () => Fixture.Inputs(prompt: Fixture.Regressed, scorer: new ThrowingScorer()), directory, log);

        Assert.Equal(GateCli.NotEvaluated, code);
        Assert.False(File.Exists(Path.Combine(directory, EvidenceReport.JsonFileName)));
        Assert.Contains("not evaluated", log.ToString(), StringComparison.Ordinal);
        Assert.Contains("case 'pto-accrual'", log.ToString(), StringComparison.Ordinal);
        Assert.Contains("judge endpoint unreachable", log.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_golden_case_that_names_a_passage_the_corpus_does_not_have_is_not_evaluated()
    {
        // A copy of the repository's inputs in which one answerable case points at a passage that does not exist.
        var root = Directory.CreateTempSubdirectory("gate-root-").FullName;
        foreach (var folder in new[] { "data", "prompts", "gate" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(Fixture.Root, folder), "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(root, Path.GetRelativePath(Fixture.Root, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }

        var datasetPath = Path.Combine(root, "data", "golden", "golden-v2.json");
        File.WriteAllText(datasetPath, File.ReadAllText(datasetPath).Replace("pto-policy#accrual", "pto-policy#no-such-section", StringComparison.Ordinal));
        var output = Path.Combine(root, "out");
        var log = new StringWriter();

        var exit = await GateCli.RunAsync(() => Fixture.Inputs() with { RepoRoot = root }, output, log);

        Assert.Equal(GateCli.NotEvaluated, exit);
        Assert.Contains("pto-policy#no-such-section", log.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(output, EvidenceReport.JsonFileName)));
    }

    [Fact]
    public async Task The_command_logs_each_case_as_it_finishes()
    {
        var directory = Directory.CreateTempSubdirectory("gate-progress-").FullName;
        var log = new StringWriter();

        await GateCli.RunAsync(() => Fixture.Inputs(prompt: Fixture.Regressed), directory, log);

        var lines = log.ToString().Split('\n').Where(line => line.StartsWith("case ", StringComparison.Ordinal)).ToList();
        Assert.Equal(12, lines.Count);
        Assert.Contains(lines, line => line.StartsWith("case pto-accrual: grounded", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("case parental-leave: answered-unanswerable", StringComparison.Ordinal));
    }
}
