using FluentAssertions;
using Microsoft.Extensions.Options;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;

namespace ProMoq.UnitTests;

public class FakeEmbeddingProviderTests
{
    private static FakeEmbeddingProvider Create(int dimensions = PassageModel.EmbeddingDimensions) =>
        new(Options.Create(new EmbeddingOptions { Dimensions = dimensions }));

    [Theory]
    [InlineData(PassageModel.EmbeddingDimensions)]
    [InlineData(8)]
    public async Task S1_2_1_AC2_Given_Fake_when_text_is_embedded_then_the_vector_has_the_configured_length(int dimensions)
    {
        var vectors = await Create(dimensions).EmbedAsync(["The femur is the longest bone."], EmbeddingInputType.Document, CancellationToken.None);

        vectors.Should().ContainSingle().Which.Should().HaveCount(dimensions);
    }

    [Fact]
    public async Task S1_2_1_AC2_Given_Fake_when_the_same_text_is_embedded_twice_then_the_vectors_are_identical()
    {
        const string text = "The femur is the longest bone.";

        var first = await Create().EmbedAsync([text], EmbeddingInputType.Document, CancellationToken.None);
        var second = await Create().EmbedAsync([text], EmbeddingInputType.Document, CancellationToken.None);

        second[0].Should().Equal(first[0]);
    }

    [Fact]
    public async Task S1_2_1_AC2_Given_the_same_text_as_document_and_as_query_then_the_vectors_are_identical()
    {
        var vector = (await Create(4).EmbedAsync(["femur"], EmbeddingInputType.Document, CancellationToken.None))[0];
        var again = (await Create(4).EmbedAsync(["femur"], EmbeddingInputType.Query, CancellationToken.None))[0];

        again.Should().Equal(vector, "the input type doesn't change a Fake vector, so a query finds identical text");
    }

    [Fact]
    public async Task S1_2_1_AC2_Given_femur_at_4_dimensions_then_the_vector_matches_the_golden_values()
    {
        // Captured once from the implementation: any change to the hash, seed or generator changes them,
        // which would silently re-key every stored Fake embedding.
        float[] golden = [0.675122917f, -0.414824963f, 0.195422485f, -0.577874839f];

        var vector = (await Create(4).EmbedAsync(["femur"], EmbeddingInputType.Document, CancellationToken.None))[0];

        vector.Should().HaveCount(golden.Length);
        for (var i = 0; i < golden.Length; i++)
        {
            vector[i].Should().BeApproximately(golden[i], 1e-6f, $"component {i}");
        }
    }

    [Fact]
    public async Task Different_texts_give_different_unit_vectors_in_input_order()
    {
        var vectors = await Create().EmbedAsync(["femur", "tibia", "femur"], EmbeddingInputType.Document, CancellationToken.None);

        vectors.Should().HaveCount(3);
        vectors[1].Should().NotEqual(vectors[0]);
        vectors[2].Should().Equal(vectors[0]);
        foreach (var vector in vectors)
        {
            Math.Sqrt(vector.Sum(v => (double)v * v)).Should().BeApproximately(1.0, 1e-5);
        }
    }

    [Fact]
    public void Rejects_a_non_positive_dimension()
    {
        var act = () => Create(0);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task Honours_a_cancelled_token()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = () => Create().EmbedAsync(["femur"], EmbeddingInputType.Query, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
