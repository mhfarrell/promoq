using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;

namespace ProMoq.UnitTests;

public class AiOptionsBindingTests
{
    [Fact]
    public void Binds_the_Llm_and_Embedding_sections()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Llm:Provider"] = "Anthropic",
                ["Llm:ApiKey"] = "llm-key",
                ["Llm:Model"] = "claude-test",
                ["Embedding:Provider"] = "Voyage",
                ["Embedding:ApiKey"] = "voyage-key",
                ["Embedding:Model"] = "voyage-test",
                ["Embedding:Dimensions"] = "512",
                ["Embedding:RateLimitWaitMinutes"] = "25",
            })
            .Build();

        using var provider = new ServiceCollection().AddAiProviders(configuration).BuildServiceProvider();

        var llm = provider.GetRequiredService<IOptions<LlmOptions>>().Value;
        var embedding = provider.GetRequiredService<IOptions<EmbeddingOptions>>().Value;
        llm.Provider.Should().Be("Anthropic");
        llm.ApiKey.Should().Be(configuration["Llm:ApiKey"]);
        llm.Model.Should().Be("claude-test");
        embedding.Provider.Should().Be("Voyage");
        embedding.ApiKey.Should().Be(configuration["Embedding:ApiKey"]);
        embedding.Model.Should().Be("voyage-test");
        embedding.Dimensions.Should().Be(512);
        embedding.RateLimitWaitMinutes.Should().Be(25, "compose maps VOYAGE_RATE_LIMIT_WAIT to Embedding__RateLimitWaitMinutes");
    }

    [Fact]
    public void S1_1_1_AC3_Given_no_keys_are_set_then_both_providers_default_to_Fake()
    {
        var configuration = new ConfigurationBuilder().Build();

        using var provider = new ServiceCollection().AddAiProviders(configuration).BuildServiceProvider();

        provider.GetRequiredService<IOptions<LlmOptions>>().Value.Provider.Should().Be("Fake");
        var embedding = provider.GetRequiredService<IOptions<EmbeddingOptions>>().Value;
        embedding.Provider.Should().Be("Fake");
        embedding.ApiKey.Should().BeNull();
        provider.GetRequiredService<IOptions<LlmOptions>>().Value.ApiKey.Should().BeNull();
        embedding.Dimensions.Should().Be(PassageModel.EmbeddingDimensions);
    }
}
