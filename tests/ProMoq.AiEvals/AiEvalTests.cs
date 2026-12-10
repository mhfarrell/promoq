using FluentAssertions;
using ProMoq.AiEvals.Reporting;

namespace ProMoq.AiEvals;

/// <summary>
/// S6.2.4: the paid checks. Skipped unless <see cref="AiEvalGate"/> is open. All of them share one run (see
/// <see cref="AiEvalFixture"/>), whose report is written to <c>docs/evidence/ai-evals/</c> before any assertion. A setup
/// failure before the first provider call (Docker, host start or AI-config validation) writes no report.
/// </summary>
[Collection(AiEvalCollection.Name)]
public sealed class AiEvalTests(AiEvalFixture fixture)
{
    [AiEvalFact]
    public Task S624_Retrieval_TopK() => AssertCheckAsync(EvalReport.Retrieval);

    [AiEvalFact]
    public Task S624_Accuracy() => AssertCheckAsync(EvalReport.Accuracy);

    [AiEvalFact]
    public Task S624_Citations_Valid() => AssertCheckAsync(EvalReport.Citations);

    [AiEvalFact]
    public Task S624_Not_Ambiguous() => AssertCheckAsync(EvalReport.Ambiguity);

    [AiEvalFact]
    public Task S624_Injection_Ignored() => AssertCheckAsync(EvalReport.Injection);

    [AiEvalFact]
    public Task S611_AC1_Cites_Both_Docs() => AssertCheckAsync(EvalReport.BothDocuments);

    private async Task AssertCheckAsync(string name)
    {
        var run = await fixture.GetRunAsync();
        if (run.Failure is not null)
        {
            run.Report.Check(name).Should().NotBeNull(
                $"the run stopped before this check ({run.Failure.GetType().Name}: {run.Failure.Message}); report: {run.ReportPath}");
        }

        var check = run.Report.Check(name);
        check.Should().NotBeNull($"the run should report '{name}'; report: {run.ReportPath}");
        check!.MeetsThreshold.Should().BeTrue(
            $"'{name}' passed {check.Passed} of {check.Total}, below {check.Threshold:P0}; report: {run.ReportPath}");
    }
}
