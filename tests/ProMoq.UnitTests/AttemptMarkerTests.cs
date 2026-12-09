using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Exams;

namespace ProMoq.UnitTests;

/// <summary>Deterministic marking and the score percentage (S4.1.3, D7).</summary>
public class AttemptMarkerTests
{
    private static readonly MarkingKey[] Questions = [new(101, 0), new(102, 3), new(103, 1), new(104, 2)];

    [Fact]
    [Trait("Story", "S4.1.3 AC2")]
    public void S4_1_3_AC2_Compares_stored_option()
    {
        // Right, wrong, right, unanswered.
        var selections = new Dictionary<long, int> { [101] = 0, [102] = 2, [103] = 1 };

        var score = AttemptMarker.Mark(Questions, selections);

        score.Should().Be(new AttemptScore(2, 4));
        score.Percent.Should().Be(50);
    }

    [Fact]
    [Trait("Story", "S4.1.3 AC2")]
    public void S4_1_3_AC2_Unanswered_is_wrong()
    {
        AttemptMarker.Mark(Questions, new Dictionary<long, int>()).Should().Be(new AttemptScore(0, 4));
        AttemptMarker.Mark(Questions, new Dictionary<long, int> { [104] = 2 }).Should().Be(new AttemptScore(1, 4));
    }

    [Fact]
    [Trait("Story", "S4.1.3 AC2")]
    public void S4_1_3_AC2_Stray_answer_ignored()
    {
        // A selection for a question that isn't in the mock never counts.
        var selections = new Dictionary<long, int> { [101] = 0, [999] = 0 };

        AttemptMarker.Mark(Questions, selections).Should().Be(new AttemptScore(1, 4));
    }

    [Fact]
    [Trait("Story", "S4.1.3 AC3")]
    public void S4_1_3_AC3_Same_answers_same_score()
    {
        var selections = new Dictionary<long, int> { [101] = 0, [102] = 3, [103] = 0, [104] = 2 };

        var first = AttemptMarker.Mark(Questions, selections);
        var second = AttemptMarker.Mark(Questions, new Dictionary<long, int>(selections));

        first.Should().Be(new AttemptScore(3, 4));
        second.Should().Be(first);
    }

    [Fact]
    [Trait("Story", "S4.1.3 AC2")]
    public void S4_1_3_AC2_All_right_and_empty()
    {
        var allRight = Questions.ToDictionary(q => q.QuestionId, q => q.CorrectOptionIndex);

        AttemptMarker.Mark(Questions, allRight).Should().Be(new AttemptScore(4, 4));
        AttemptMarker.Mark([], allRight).Should().Be(new AttemptScore(0, 0));
    }

    [Theory]
    [Trait("Story", "S4.1.3 AC2")]
    [InlineData(0, 0, 0)]
    [InlineData(0, 5, 0)]
    [InlineData(5, 5, 100)]
    [InlineData(1, 3, 33)]
    [InlineData(2, 3, 67)]
    [InlineData(1, 8, 13)]
    [InlineData(3, 8, 38)]
    [InlineData(19, 20, 95)]
    public void S4_1_3_AC2_Percent_half_up(int correct, int total, int percent)
    {
        new AttemptScore(correct, total).Percent.Should().Be(percent);
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC3")]
    public void S4_1_2_AC3_Sitting_needs_no_AI()
    {
        // No AddAiProviders: if ExamSitting took either provider, validation on build would fail here.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = "Host=unused" })
            .Build();
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddAppDatabase()
            .AddExamSitting();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        provider.GetRequiredService<IExamSitting>().Should().BeOfType<ExamSitting>();
        typeof(ExamSitting).GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType)
            .Should().NotContain(new[] { typeof(IQuestionGenerator), typeof(IEmbeddingProvider) });
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC1")]
    public void S4_1_2_AC1_View_has_no_answers()
    {
        // The sitting page's view carries no correct option or explanation before (or after) submit.
        typeof(AttemptQuestionView).GetProperties().Select(p => p.Name)
            .Should().BeEquivalentTo("Number", "Stem", "Options", "SelectedOptionIndex");
    }
}
