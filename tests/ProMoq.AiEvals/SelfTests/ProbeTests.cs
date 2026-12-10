using FluentAssertions;
using ProMoq.Web.Documents;
using Xunit;

namespace ProMoq.AiEvals.SelfTests;

/// <summary>
/// C3: every retrieval probe can be passed at all. Both demo PDFs go through the app's own ingestion text path
/// (<see cref="PdfTextReader"/>, <see cref="TextCleaner"/>, <see cref="PassageChunker"/>, as
/// <c>DocumentProcessor</c> calls them), and each probe must match at least one passage of its expected document. No
/// Docker, no keys and no provider calls.
/// </summary>
public sealed class ProbeTests
{
    public static TheoryData<int> ProbeIndexes()
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < RetrievalProbes.All.Count; i++)
        {
            data.Add(i);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ProbeIndexes))]
    public void Probe_MatchesAPassage(int index)
    {
        var probe = RetrievalProbes.All[index];

        var passages = Passages(probe.Document);

        passages.Should().NotBeEmpty();
        passages.Count(p => ProbeMatcher.Matches(p, probe.Terms)).Should().BeGreaterThan(0,
            "probe {0} ({1}) needs a {2} passage holding all of [{3}]",
            index + 1, probe.Question, probe.Document, string.Join(", ", probe.Terms));
    }

    private static List<string> Passages(DemoDocument document)
    {
        var relative = document == DemoDocument.Grays ? EvalRunner.GraysPath : EvalRunner.WikipediaPath;
        using var reader = PdfTextReader.Open(Path.Combine(RepoRoot.Find(), relative));
        var passages = new List<string>();
        for (var page = 1; page <= reader.PageCount; page++)
        {
            passages.AddRange(PassageChunker.Split(TextCleaner.Clean(reader.ReadPage(page))));
        }

        return passages;
    }
}
