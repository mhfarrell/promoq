using FluentAssertions;
using ProMoq.Web.Ai;
using ProMoq.Web.Mocks;

namespace ProMoq.UnitTests;

/// <summary>Shuffling a question's options (S3.2.3, the AC added for review finding C2).</summary>
public class OptionShuffleTests
{
    private static readonly GeneratedQuestion Question =
        new("Which is right?", ["Alpha", "Beta", "Gamma", "Delta"], 2, "Gamma is right.", [7, 8]);

    [Fact]
    public void S3_2_3_AC5_Correct_text_follows_index()
    {
        var shuffled = OptionShuffle.Apply(Question, [3, 2, 0, 1]);

        shuffled.Options.Should().Equal("Delta", "Gamma", "Alpha", "Beta");
        shuffled.CorrectOptionIndex.Should().Be(1);
        shuffled.Options[shuffled.CorrectOptionIndex].Should().Be("Gamma");
        shuffled.Options.Should().BeEquivalentTo(Question.Options, "the same options, only reordered");
        shuffled.Stem.Should().Be(Question.Stem);
        shuffled.Explanation.Should().Be(Question.Explanation);
        shuffled.CitedPassageIds.Should().Equal(7, 8);
    }

    [Fact]
    public void S3_2_3_AC5_Every_draw_keeps_the_answer()
    {
        var random = new Random(11);
        for (var i = 0; i < 200; i++)
        {
            var order = OptionShuffle.Draw(random);
            order.Should().BeEquivalentTo([0, 1, 2, 3]);

            var shuffled = OptionShuffle.Apply(Question, order);
            shuffled.Options[shuffled.CorrectOptionIndex].Should().Be("Gamma");
            shuffled.Options.Should().BeEquivalentTo(Question.Options);
        }
    }

    [Fact]
    public void S3_2_3_AC5_Same_seed_same_orders()
    {
        var first = new Random(42);
        var second = new Random(42);

        var a = Enumerable.Range(0, 20).Select(_ => OptionShuffle.Draw(first)).ToArray();
        var b = Enumerable.Range(0, 20).Select(_ => OptionShuffle.Draw(second)).ToArray();

        a.Should().BeEquivalentTo(b, o => o.WithStrictOrdering());
        a.Select(o => string.Join(',', o)).Distinct().Should().HaveCountGreaterThan(1, "the orders vary between draws");
    }

    [Fact]
    public void S3_2_3_AC5_Answer_lands_evenly()
    {
        const int draws = 4000;
        var random = new Random(2026);
        var counts = new int[GeneratedQuestion.OptionCount];
        for (var i = 0; i < draws; i++)
        {
            counts[OptionShuffle.Apply(Question, OptionShuffle.Draw(random)).CorrectOptionIndex]++;
        }

        // Expected 1000 each; the standard deviation is about 27, so this bound is loose.
        counts.Should().OnlyContain(c => c > 850 && c < 1150, "each of A to D is equally likely");
    }

    [Fact]
    public void S3_2_3_AC5_Rejects_a_bad_order()
    {
        var duplicate = () => OptionShuffle.Apply(Question, [0, 0, 1, 2]);
        var tooShort = () => OptionShuffle.Apply(Question, [0, 1, 2]);
        var outOfRange = () => OptionShuffle.Apply(Question, [0, 1, 2, 4]);

        duplicate.Should().Throw<ArgumentException>();
        tooShort.Should().Throw<ArgumentException>();
        outOfRange.Should().Throw<ArgumentException>();
    }
}
