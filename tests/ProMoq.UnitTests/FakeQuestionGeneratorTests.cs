using FluentAssertions;
using ProMoq.Web.Ai;

namespace ProMoq.UnitTests;

public class FakeQuestionGeneratorTests
{
    private static readonly SourcePassage[] Passages =
    [
        new(41, "The femur is the longest bone in the body."),
        new(7, "The thigh bone, or femur, articulates with the hip."),
        new(99, "The tibia lies below the knee."),
    ];

    [Fact]
    public async Task S1_2_1_AC1_Given_Fake_when_a_question_is_requested_then_it_is_schema_valid()
    {
        var question = await new FakeQuestionGenerator().GenerateAsync(Passages, CancellationToken.None);

        question.Stem.Should().NotBeNullOrWhiteSpace();
        question.Explanation.Should().NotBeNullOrWhiteSpace();
        question.Options.Should().HaveCount(GeneratedQuestion.OptionCount)
            .And.OnlyHaveUniqueItems()
            .And.AllSatisfy(option => option.Should().NotBeNullOrWhiteSpace());
        question.CorrectOptionIndex.Should().BeInRange(0, GeneratedQuestion.OptionCount - 1);
    }

    [Fact]
    public async Task S1_2_1_AC1_Given_Fake_when_a_question_is_requested_then_it_cites_passage_ids_from_its_input()
    {
        var question = await new FakeQuestionGenerator().GenerateAsync(Passages, CancellationToken.None);

        question.CitedPassageIds.Should().NotBeEmpty()
            .And.OnlyHaveUniqueItems()
            .And.BeSubsetOf(Passages.Select(p => p.Id))
            .And.Contain(Passages[0].Id, "the seed passage comes first and is always cited");
    }

    [Fact]
    public async Task S1_2_1_AC1_Given_a_single_passage_then_the_question_cites_exactly_that_passage()
    {
        var question = await new FakeQuestionGenerator().GenerateAsync([new SourcePassage(5, "Only one.")], CancellationToken.None);

        question.CitedPassageIds.Should().Equal(5L);
    }

    [Fact]
    public async Task S1_2_1_AC1_Given_a_repeated_passage_then_each_id_is_cited_once()
    {
        var question = await new FakeQuestionGenerator().GenerateAsync(
            [new SourcePassage(5, "First."), new SourcePassage(5, "First again."), new SourcePassage(7, "Second.")],
            CancellationToken.None);

        question.CitedPassageIds.Should().Equal(5L, 7L);
    }

    [Fact]
    public async Task S1_2_1_AC1_Given_no_passages_then_it_refuses_rather_than_citing_nothing()
    {
        var act = () => new FakeQuestionGenerator().GenerateAsync([], CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task Honours_a_cancelled_token()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = () => new FakeQuestionGenerator().GenerateAsync(Passages, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
