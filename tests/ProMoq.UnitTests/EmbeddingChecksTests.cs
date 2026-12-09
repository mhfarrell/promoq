using FluentAssertions;
using ProMoq.Web.Ai;

namespace ProMoq.UnitTests;

[Trait("Story", "S2.2.2 AC2")]
public class EmbeddingChecksTests
{
    [Fact]
    public void Matching_vectors_pass()
    {
        var act = () => EmbeddingChecks.EnsureValid([new float[3], new float[3]], expectedCount: 2, dimensions: 3);

        act.Should().NotThrow();
    }

    [Fact]
    public void A_missing_vector_fails()
    {
        var act = () => EmbeddingChecks.EnsureValid([new float[3]], expectedCount: 2, dimensions: 3);

        act.Should().Throw<InvalidDataException>().WithMessage("*1 vectors for 2 texts*");
    }

    [Fact]
    public void A_wrong_length_fails()
    {
        var act = () => EmbeddingChecks.EnsureValid([new float[3], new float[4]], expectedCount: 2, dimensions: 3);

        act.Should().Throw<InvalidDataException>().WithMessage("*4 dimensions*");
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void A_non_finite_value_fails(float value)
    {
        var act = () => EmbeddingChecks.EnsureValid([[0f, value, 0f]], expectedCount: 1, dimensions: 3);

        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void No_output_fails()
    {
        var act = () => EmbeddingChecks.EnsureValid(null, expectedCount: 1, dimensions: 3);

        act.Should().Throw<InvalidDataException>();
    }
}
