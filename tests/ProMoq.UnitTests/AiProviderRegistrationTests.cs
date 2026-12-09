using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using ProMoq.Web.Ai;

namespace ProMoq.UnitTests;

public class AiProviderRegistrationTests
{
    private static ServiceProvider Build(Dictionary<string, string?> settings) =>
        new ServiceCollection()
            .AddAiProviders(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider();

    [Fact]
    public void S1_2_1_AC1_AC2_Given_Fake_providers_then_the_Fakes_are_registered_behind_separate_interfaces()
    {
        using var provider = Build(new() { ["Llm:Provider"] = "Fake", ["Embedding:Provider"] = "fake" });

        provider.GetRequiredService<IQuestionGenerator>().Should().BeOfType<FakeQuestionGenerator>();
        provider.GetRequiredService<IEmbeddingProvider>().Should().BeOfType<FakeEmbeddingProvider>();
    }

    [Fact]
    public void S1_2_1_Config_Given_Anthropic_then_resolving_the_generator_throws_instead_of_falling_back_to_Fake()
    {
        using var provider = Build(new() { ["Llm:Provider"] = "Anthropic", ["Llm:ApiKey"] = Guid.NewGuid().ToString("N") });

        var act = () => provider.GetRequiredService<IQuestionGenerator>();

        act.Should().Throw<AiConfigurationException>().Which.Message.Should().NotContain("Anthropic");
        provider.GetRequiredService<IEmbeddingProvider>().Should().BeOfType<FakeEmbeddingProvider>(
            "the embedding provider is chosen independently of the generator");
    }

    [Fact]
    public void Generator_error_never_echoes_the_provider_value()
    {
        var pasted = Guid.NewGuid().ToString("N");
        using var provider = Build(new() { ["Llm:Provider"] = pasted });

        var act = () => provider.GetRequiredService<IQuestionGenerator>();

        act.Should().Throw<AiConfigurationException>()
            .Which.Message.Should().Contain("LLM_PROVIDER").And.NotContain(pasted);
    }

    [Fact]
    public void S1_2_1_Config_Given_Voyage_then_getting_the_embedder_fails_rather_than_returning_a_fake_one()
    {
        using var provider = Build(new() { ["Embedding:Provider"] = "Voyage", ["Embedding:ApiKey"] = Guid.NewGuid().ToString("N") });

        var act = () => provider.GetRequiredService<IEmbeddingProvider>();

        act.Should().Throw<AiConfigurationException>().Which.Message.Should().NotContain("Voyage");
        provider.GetRequiredService<IQuestionGenerator>().Should().BeOfType<FakeQuestionGenerator>();
    }

    [Fact]
    public void Embedder_error_never_echoes_the_provider_value()
    {
        var pasted = Guid.NewGuid().ToString("N");
        using var provider = Build(new() { ["Embedding:Provider"] = pasted });

        var act = () => provider.GetRequiredService<IEmbeddingProvider>();

        act.Should().Throw<AiConfigurationException>()
            .Which.Message.Should().Contain("EMBEDDING_PROVIDER").And.NotContain(pasted);
    }

    [Fact]
    public void S1_1_1_AC3_The_startup_line_names_the_providers_and_models_but_not_the_keys()
    {
        var sampleKey = Guid.NewGuid().ToString("N");
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var messages = new List<string>();
        logger.Setup(l => l.Log(
                It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(invocation =>
            {
                var state = invocation.Arguments[2]!;
                var exception = invocation.Arguments[3] as Exception;
                var formatter = (Delegate)invocation.Arguments[4]!;
                messages.Add((string)formatter.DynamicInvoke(state, exception)!);
                messages.Add(string.Join(" ", ((IEnumerable<KeyValuePair<string, object?>>)state).Select(kv => kv.Value)));
            }));

        AiServiceCollectionExtensions.LogActiveProviders(
            logger.Object,
            new LlmOptions { ApiKey = sampleKey, Model = "llm-model-name" },
            new EmbeddingOptions { ApiKey = sampleKey, Model = "embedding-model-name" });

        messages.Should().NotBeEmpty();
        var logged = string.Join(Environment.NewLine, messages);
        logged.Should().Contain("generation Fake").And.Contain("embeddings Fake")
            .And.Contain("llm-model-name").And.Contain("embedding-model-name")
            .And.NotContain(sampleKey);
    }
}
