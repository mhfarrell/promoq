using FluentAssertions;
using ProMoq.Web.Ai;

namespace ProMoq.UnitTests;

/// <summary>The stored embedding key (S3.1.1 AC4): retrieval compares it exactly, so it must be canonical.</summary>
public class EmbeddingOptionsTests
{
    [Theory]
    [InlineData("Fake")]
    [InlineData("fake")]
    [InlineData(" FAKE ")]
    public void Fake_key_ignores_casing(string provider)
    {
        new EmbeddingOptions { Provider = provider }.ModelKey.Should().Be("Fake");
    }

    [Theory]
    [InlineData("Voyage")]
    [InlineData("voyage")]
    [InlineData(" VOYAGE ")]
    public void Voyage_key_ignores_casing(string provider)
    {
        var options = new EmbeddingOptions { Provider = provider, Model = " voyage-4 ", Dimensions = 1024 };

        options.ModelKey.Should().Be("Voyage:voyage-4:1024");
    }

    [Fact]
    public void Model_or_size_changes_key()
    {
        var key = new EmbeddingOptions { Provider = "Voyage", Model = "voyage-4", Dimensions = 1024 }.ModelKey;

        new EmbeddingOptions { Provider = "Voyage", Model = "voyage-4-large", Dimensions = 1024 }.ModelKey
            .Should().NotBe(key);
        new EmbeddingOptions { Provider = "Voyage", Model = "voyage-4", Dimensions = 512 }.ModelKey
            .Should().NotBe(key);
    }
}
