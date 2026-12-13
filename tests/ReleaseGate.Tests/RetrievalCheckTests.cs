using System.Text.Json;
using PolicyAssistant;

namespace ReleaseGate.Tests;

/// <summary>
/// The retrieval check: no model, no credential. It asks one question of the retriever for each
/// answerable golden case: is the passage that holds the answer among those the assistant is given?
/// </summary>
public sealed class RetrievalCheckTests
{
    /// <summary>Retriever defects seeded on purpose, each one ranking step switched off.</summary>
    internal static readonly (string Name, RetrieverBehavior Behavior)[] SeededDefects =
    [
        ("no-plural-folding", new RetrieverBehavior(FoldPlurals: false)),
        ("heading-not-indexed", new RetrieverBehavior(IndexHeadings: false)),
        ("stop-words-kept", new RetrieverBehavior(RemoveStopWords: false)),
        ("rarity-weight-dropped", new RetrieverBehavior(WeightByRarity: false)),
        ("weakest-match-first", new RetrieverBehavior(StrongestFirst: false)),
    ];

    /// <summary>The answerable cases of dataset version 2, whose questions repeat their passages' wording.</summary>
    private static readonly string[] OriginalEight =
    [
        "pto-accrual", "pto-carryover", "pto-notice", "health-deductible", "health-start", "expense-deadline", "expense-meals", "remote-days",
    ];

    private static RetrievalRunInputs Inputs(
        RetrieverBehavior? defect = null, GoldenDataset? dataset = null, string? root = null, int minute = 0) =>
        new(
            RepoRoot: root ?? Fixture.Root,
            Commit: "0000000000000000000000000000000000000000",
            Clock: new FixedClock(new DateTimeOffset(2026, 12, 13, 0, minute, 0, TimeSpan.Zero)),
            Retriever: defect is null ? null : corpus => new LexicalRetriever(corpus, defect),
            DatasetOverride: dataset);

    private static GoldenDataset OriginalEightOnly()
    {
        var dataset = Fixture.Dataset;
        return dataset with { Cases = dataset.Cases.Where(c => !c.Answerable || OriginalEight.Contains(c.Id)).ToList() };
    }

    [Fact]
    public void The_shipped_retriever_is_released_with_every_expected_passage_among_those_the_assistant_is_given()
    {
        var dataset = Fixture.Dataset;
        var answerable = dataset.Cases.Count(c => c.Answerable);

        var report = RetrievalCheck.Execute(Inputs());

        Assert.Equal(GateOutcome.Pass, report.Decision);
        Assert.Empty(report.Reasons);
        Assert.Equal(Assistant.DefaultTopK, report.K);
        Assert.Equal(answerable, report.Summary.Total);
        Assert.Equal(answerable, report.Summary.Hits);
        Assert.Equal(1.0, report.Summary.HitRate);
        Assert.All(report.Cases, c =>
        {
            Assert.True(c.WithinK, c.Id);
            Assert.InRange(c.Rank, 1, report.K);
            Assert.Equal(report.K, c.Retrieved.Count);
            Assert.Contains(c.ExpectedPassage, c.Retrieved);
        });
        Assert.Equal(dataset.Sha256, report.Dataset.Sha256);
        Assert.Matches("^[0-9a-f]{64}$", report.CorpusSha256);
        Assert.Equal("2026-12-13T00:00:00Z", report.GeneratedAtUtc);
    }

    [Fact]
    public void A_retriever_that_ranks_the_weakest_match_first_is_blocked_and_every_missed_case_is_named()
    {
        var report = RetrievalCheck.Execute(Inputs(new RetrieverBehavior(StrongestFirst: false)));

        Assert.Equal(GateOutcome.Block, report.Decision);
        Assert.Equal(0, report.Summary.Hits);
        Assert.Contains(report.Reasons, reason => reason.Contains($"0/{report.Summary.Total}", StringComparison.Ordinal));
        Assert.All(report.Cases, c =>
        {
            Assert.False(c.WithinK);
            Assert.True(c.Rank > report.K);
            Assert.DoesNotContain(c.ExpectedPassage, c.Retrieved);
        });
        var markdown = report.ToMarkdown();
        Assert.Contains("| block |", markdown, StringComparison.Ordinal);
        Assert.Contains("### Missed cases", markdown, StringComparison.Ordinal);
        Assert.All(report.Cases, c => Assert.Contains($"| {c.Id} | {c.ExpectedPassage} | {c.Rank} |", markdown, StringComparison.Ordinal));
    }

    [Fact]
    public void A_retriever_that_returns_one_passage_loses_the_cases_whose_passage_ranks_second()
    {
        // The expected passage of four cases ranks second. A retriever that hands back one passage
        // loses them, whatever a full ranking would say.
        var report = RetrievalCheck.Execute(Inputs(new RetrieverBehavior(ReturnAtMost: 1)));

        Assert.Equal(GateOutcome.Block, report.Decision);
        Assert.Equal(10, report.Summary.Hits);
        Assert.Equal(
            ["home-security", "reachable-hours", "economy-flights", "yearly-checkup"],
            report.Cases.Where(c => !c.WithinK).Select(c => c.Id));
        Assert.All(report.Cases, c => Assert.Single(c.Retrieved));
    }

    [Fact]
    public void A_retriever_that_returns_fewer_passages_than_the_assistant_asks_for_is_blocked_even_when_every_expected_passage_is_among_them()
    {
        var report = RetrievalCheck.Execute(Inputs(new RetrieverBehavior(ReturnAtMost: 2)));

        Assert.Equal(report.Summary.Total, report.Summary.Hits);
        Assert.Equal(GateOutcome.Block, report.Decision);
        Assert.Contains(
            report.Reasons,
            reason => reason.Contains($"fewer than the {report.K}", StringComparison.Ordinal)
                && reason.Contains($"{report.Summary.Total} of {report.Summary.Total}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_the_gate_gives_its_model_is_what_the_check_counts_as_retrieved()
    {
        // The gate's own run, with its own assistant: the passages its report records for each
        // answerable case are the ones the retrieval check decided on.
        var gate = await GateRun.ExecuteAsync(Fixture.Inputs());
        var check = RetrievalCheck.Execute(Inputs());

        Assert.NotEmpty(check.Cases);
        foreach (var checkedCase in check.Cases)
        {
            var gateCase = Assert.Single(gate.Cases, c => c.Id == checkedCase.Id);
            Assert.Equal(checkedCase.Retrieved, gateCase.Passages.Select(p => p.Id));
        }
    }

    [Fact]
    public async Task What_the_check_counts_as_retrieved_is_what_the_assistant_sends_the_model()
    {
        var dataset = Fixture.Dataset;
        var corpus = Corpus.LoadFromDirectory(Path.Combine(Fixture.Root, "data", "corpus"));
        var assistant = new Assistant(new ScriptedModel(dataset), new LexicalRetriever(corpus), Fixture.Baseline);
        var report = RetrievalCheck.Execute(Inputs());

        foreach (var checkedCase in report.Cases)
        {
            var answer = await assistant.AskAsync(checkedCase.Question);

            Assert.Equal(checkedCase.Retrieved, answer.Passages.Select(p => p.Id));
            var sent = answer.Messages[^1].Text;
            Assert.All(checkedCase.Retrieved, id => Assert.Contains($"[{id}]", sent, StringComparison.Ordinal));
            Assert.Equal(checkedCase.Retrieved.Count, sent.Split("\n").Count(line => line.StartsWith('[')));
        }
    }

    [Fact]
    public void The_mean_reciprocal_rank_is_one_when_every_expected_passage_ranks_first_and_falls_as_they_sink()
    {
        var first = RetrievalCheck.Execute(Inputs(dataset: OriginalEightOnly()));
        var last = RetrievalCheck.Execute(Inputs(new RetrieverBehavior(StrongestFirst: false), OriginalEightOnly()));

        Assert.Equal(1.0, first.Summary.MeanReciprocalRank);
        Assert.Equal(1.0 / 16, last.Summary.MeanReciprocalRank, precision: 6);
    }

    [Fact]
    public void The_command_exits_zero_for_a_release_and_one_for_a_block_and_writes_both_reports()
    {
        var released = Directory.CreateTempSubdirectory("retrieval-pass-").FullName;
        var blocked = Directory.CreateTempSubdirectory("retrieval-block-").FullName;

        var pass = RetrievalCheck.Run(() => Inputs(), released, new StringWriter());
        var block = RetrievalCheck.Run(() => Inputs(new RetrieverBehavior(StrongestFirst: false)), blocked, new StringWriter());

        Assert.Equal(GateCli.Released, pass);
        Assert.Equal(GateCli.Blocked, block);
        foreach (var directory in new[] { released, blocked })
        {
            Assert.True(File.Exists(Path.Combine(directory, RetrievalReport.MarkdownFileName)));
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, RetrievalReport.JsonFileName)));
            Assert.Equal(RetrievalCheck.SchemaVersion, json.RootElement.GetProperty("schemaVersion").GetString());
        }
    }

    [Fact]
    public void A_policy_with_no_retrieval_criterion_is_not_evaluated_and_leaves_no_report()
    {
        var root = Fixture.CopyOfInputs();
        File.WriteAllText(
            Path.Combine(root, "gate", "policy.json"),
            """{"metric":"groundedness","passScore":4,"minPassRate":1.0,"requiredMode":"live"}""");
        var output = Path.Combine(root, "out");
        var log = new StringWriter();

        var exit = RetrievalCheck.Run(() => Inputs(root: root), output, log);

        Assert.Equal(GateCli.NotEvaluated, exit);
        Assert.Contains("not evaluated", log.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(output, RetrievalReport.JsonFileName)));
    }

    [Fact]
    public void The_check_runs_with_no_provider_settings_at_all()
    {
        var root = Fixture.CopyOfInputs();
        File.Delete(Path.Combine(root, "gate", "provider.json"));
        Directory.Delete(Path.Combine(root, "prompts"), recursive: true);

        var exit = RetrievalCheck.Run(() => Inputs(root: root), Path.Combine(root, "out"), new StringWriter());

        Assert.Equal(GateCli.Released, exit);
    }

    [Fact]
    public void A_golden_case_that_names_a_passage_the_corpus_does_not_have_is_not_evaluated()
    {
        var root = Fixture.CopyOfInputs();
        var datasetPath = GoldenDataset.PathIn(root);
        File.WriteAllText(datasetPath, File.ReadAllText(datasetPath).Replace("pto-policy#accrual", "pto-policy#no-such-section", StringComparison.Ordinal));
        var output = Path.Combine(root, "out");
        var log = new StringWriter();

        var exit = RetrievalCheck.Run(() => Inputs(root: root), output, log);

        Assert.Equal(GateCli.NotEvaluated, exit);
        Assert.Contains("pto-policy#no-such-section", log.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(output, RetrievalReport.JsonFileName)));
    }

    [Fact]
    public void Two_runs_on_one_commit_differ_only_in_the_timestamp()
    {
        var first = RetrievalCheck.Execute(Inputs(minute: 0));
        var second = RetrievalCheck.Execute(Inputs(minute: 7));

        Assert.NotEqual(first.GeneratedAtUtc, second.GeneratedAtUtc);
        Assert.Equal(first.ToJson(), (second with { GeneratedAtUtc = first.GeneratedAtUtc }).ToJson());
    }

    [Fact]
    public void On_the_original_eight_questions_only_one_of_five_seeded_defects_is_blocked()
    {
        // Measured on 2026-12-13 with one-line source changes; the switches must reproduce it.
        // It is why the dataset needed questions that do not repeat their passages' wording.
        var blocked = SeededDefects
            .Where(defect => RetrievalCheck.Execute(Inputs(defect.Behavior, OriginalEightOnly())).Decision == GateOutcome.Block)
            .Select(defect => defect.Name)
            .ToList();

        Assert.Equal(["weakest-match-first"], blocked);
    }

    [Fact]
    public void Every_seeded_defect_is_blocked_on_the_shipped_dataset_and_the_table_is_generated()
    {
        var baseline = RetrievalCheck.Execute(Inputs());
        var rows = SeededDefects
            .Select(defect => (defect.Name, Report: RetrievalCheck.Execute(Inputs(defect.Behavior))))
            .ToList();

        var table = new System.Text.StringBuilder();
        table.AppendLine("## Retrieval check: sensitivity to seeded defects");
        table.AppendLine();
        table.AppendLine("Generated by the test suite. Each row switches off one ranking step of the retriever and runs the retrieval check.");
        table.AppendLine();
        table.AppendLine("| Retriever | Decision | Within top " + baseline.K + " | Cases that noticed |");
        table.AppendLine("|---|---|---|---|");
        table.AppendLine($"| as shipped | {baseline.Decision} | {baseline.Summary.Hits}/{baseline.Summary.Total} | |");
        foreach (var (name, report) in rows)
        {
            var noticed = string.Join(", ", report.Cases.Where(c => !c.WithinK).Select(c => c.Id));
            table.AppendLine($"| {name} | {report.Decision} | {report.Summary.Hits}/{report.Summary.Total} | {noticed} |");
        }

        var blocked = rows.Count(row => row.Report.Decision == GateOutcome.Block);
        table.AppendLine();
        table.AppendLine($"{blocked} of {rows.Count} seeded defects blocked. Dataset v{baseline.Dataset.Version} `{baseline.Dataset.Sha256[..12]}`, corpus `{baseline.CorpusSha256[..12]}`.");
        var directory = Path.Combine(Fixture.Root, "artifacts", "retrieval-sensitivity");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "sensitivity.md"), table.ToString());

        Assert.Equal(GateOutcome.Pass, baseline.Decision);
        Assert.All(rows, row => Assert.True(row.Report.Decision == GateOutcome.Block, $"{row.Name} was not blocked"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1.5")]
    public void A_retrieval_criterion_outside_zero_to_one_is_refused(string minHitRate)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("policy-").FullName, "policy.json");
        File.WriteAllText(
            path,
            """{"metric":"groundedness","passScore":4,"minPassRate":1.0,"requiredMode":"live","retrieval":{"minHitRate":""" + minHitRate + "}}");

        Assert.Throws<InvalidDataException>(() => GatePolicy.Load(path));
    }
}
