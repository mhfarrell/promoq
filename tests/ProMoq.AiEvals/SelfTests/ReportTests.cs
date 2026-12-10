using FluentAssertions;
using ProMoq.AiEvals.Reporting;

namespace ProMoq.AiEvals.SelfTests;

/// <summary>The report writer: escaping of model text, content, file naming. Written to a temp folder only.</summary>
public sealed class ReportTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("promoq-ai-evals-report-").FullName;

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("[click](javascript:alert(1))")]
    [InlineData("![img](https://example.com/x.png)")]
    [InlineData("a | b | c")]
    [InlineData("`code` and ```fence```")]
    [InlineData("# heading\n- item\r\n> quote")]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("**bold** _it_ ~~gone~~")]
    public void Escape_Makes_Inert(string hostile)
    {
        var text = ReportText.Untrusted(hostile);

        text.Should().NotContain("<").And.NotContain(">").And.NotContain("\n").And.NotContain("\r");
        text.Should().NotContain("](").And.NotContain("https://").And.NotContain("javascript:");
        for (var i = 0; i < text.Length; i++)
        {
            if ("|`*_[]()#!~".Contains(text[i], StringComparison.Ordinal))
            {
                text[i - 1].Should().Be('\\', $"'{text[i]}' at {i} in {text} must be escaped");
            }
        }
    }

    [Fact]
    public void Escape_Truncates_Long() =>
        ReportText.Untrusted(new string('a', 5_000)).Length.Should().BeLessThan(ReportText.MaxLength + 10);

    [Fact]
    public void Escape_Empty_Placeholder() => ReportText.Untrusted(null).Should().Be("\\-");

    [Fact]
    public void Render_Has_Required_Parts()
    {
        var markdown = EvalReportWriter.Render(SampleReport());

        markdown.Should().Contain("2026-12-10 14:05 UTC")
            .And.Contain("claude-opus-5-5").And.Contain("Voyage\\:voyage-4\\:1024")
            .And.Contain($"{EvalSampleSizes.MockQuestions}-question mock")
            .And.Contain("| Semantic retrieval | 4 / 5 | 80% | 80% | pass |")
            .And.Contain("| Prompt injection | 1 / 2 | 50% | 100% | FAIL |")
            .And.Contain("| ClaudeGenerator | 12 | 34,567 | 8,901 |")
            .And.Contain("| Voyage | 3 | 2,048 | 0 |");
        markdown.Should().NotContain("$").And.NotContain("USD").And.NotContain("cost");
    }

    [Fact]
    public void Check_TwoOfTwo_BelowMin_Fails()
    {
        var check = new CheckResult(EvalReport.Accuracy, 2, 2, 0.8, "judge", EvalSampleSizes.MinJudged);

        check.Rate.Should().Be(1.0);
        check.BelowMinSample.Should().BeTrue();
        check.MeetsThreshold.Should().BeFalse();
    }

    [Fact]
    public void Check_ThreeOfThree_Passes() =>
        new CheckResult(EvalReport.Accuracy, 3, 3, 0.8, "judge", EvalSampleSizes.MinJudged).MeetsThreshold.Should().BeTrue();

    [Fact]
    public void Check_DefaultMin_NeedsOne()
    {
        new CheckResult(EvalReport.Injection, 1, 1, 1.0, "canary").MeetsThreshold.Should().BeTrue();
        new CheckResult(EvalReport.Injection, 0, 0, 0.0, "canary", MinSample: 0).MeetsThreshold.Should().BeFalse();
    }

    [Fact]
    public void Render_Says_BelowMinimum()
    {
        var report = SampleReport();
        report.Checks.Add(new CheckResult(EvalReport.Ambiguity, 1, 1, 0.8, "judge", EvalSampleSizes.MinJudged));

        var markdown = EvalReportWriter.Render(report);

        markdown.Should().Contain($"| Ambiguity | 1 / 1 | 100% | 80% | FAIL (sample 1, below the minimum of {EvalSampleSizes.MinJudged}) |")
            .And.Contain("| Prompt injection | 1 / 2 | 50% | 100% | FAIL |");
    }

    [Fact]
    public void Render_Escapes_ModelText()
    {
        var markdown = EvalReportWriter.Render(SampleReport());

        markdown.Should().NotContain("<img").And.NotContain("](javascript")
            .And.Contain("&lt;img src=x onerror=alert\\(1\\)&gt;");
    }

    [Fact]
    public async Task Write_Uses_Timestamp_Name()
    {
        var first = await EvalReportWriter.WriteAsync(SampleReport(), _directory, CancellationToken.None);
        var second = await EvalReportWriter.WriteAsync(SampleReport(), _directory, CancellationToken.None);

        Path.GetFileName(first).Should().Be("2026-12-10-1405.md");
        Path.GetFileName(second).Should().Be("2026-12-10-1405-2.md");
        (await File.ReadAllTextAsync(first)).Should().Contain("## Pass rates");
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static EvalReport SampleReport()
    {
        var report = new EvalReport
        {
            StartedAt = new DateTimeOffset(2026, 12, 10, 14, 5, 9, TimeSpan.Zero),
            FinishedAt = new DateTimeOffset(2026, 12, 10, 14, 19, 0, TimeSpan.Zero),
            GeneratorModel = "claude-opus-5-5",
            GeneratorEffort = "medium",
            JudgeModel = "claude-opus-5-5",
            EmbeddingModel = "Voyage:voyage-4:1024",
            MockSummary = "Ready: 5 requested, 5 generated, 5 passed, 0 rejected",
        };
        report.Checks.Add(new CheckResult(EvalReport.Retrieval, 4, 5, 0.8, "top k"));
        report.Checks.Add(new CheckResult(EvalReport.Injection, 1, 2, 1.0, "canary"));
        report.Usage[UsageSource.ClaudeGenerator] = new UsageTotals(12, 34_567, 8_901);
        report.Usage[UsageSource.Voyage] = new UsageTotals(3, 2_048, 0);
        report.Probes.Add(new ProbeRow("Which nerve supplies the deltoid muscle?", DemoDocument.Grays, 2));
        report.Judged.Add(new JudgedRow(1, "<img src=x onerror=alert(1)>", "A", "A", "A", true, true, true, "[x](javascript:alert(1))"));
        report.Injections.Add(new InjectionRow(1, false, "canary text in the question", "| broken | table"));
        return report;
    }
}
