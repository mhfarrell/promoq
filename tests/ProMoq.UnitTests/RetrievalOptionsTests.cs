using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProMoq.Web.Retrieval;

namespace ProMoq.UnitTests;

public class RetrievalOptionsTests
{
    [Fact]
    [Trait("Story", "S3.1.1 AC3")]
    public void S3_1_1_AC3_limit_defaults_to_6() =>
        Resolve(null).MaxRelated.Should().Be(6);

    [Fact]
    [Trait("Story", "S3.1.1 AC3")]
    public void S3_1_1_AC3_limit_binds() =>
        Resolve("4").MaxRelated.Should().Be(4);

    [Theory]
    [Trait("Story", "S3.1.1 AC3")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("51")]
    public void S3_1_1_AC3_bad_limit_rejected(string value)
    {
        var resolve = () => Resolve(value);

        resolve.Should().Throw<OptionsValidationException>().WithMessage("*Retrieval:MaxRelated*");
    }

    private static RetrievalOptions Resolve(string? maxRelated)
    {
        var settings = new Dictionary<string, string?>();
        if (maxRelated is not null)
        {
            settings["Retrieval:MaxRelated"] = maxRelated;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var provider = new ServiceCollection().AddRetrieval(configuration).BuildServiceProvider();
        return provider.GetRequiredService<IOptions<RetrievalOptions>>().Value;
    }
}
