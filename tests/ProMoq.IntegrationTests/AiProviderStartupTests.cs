using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;

namespace ProMoq.IntegrationTests;

/// <summary>Starts extra hosts on the shared container with different AI settings.</summary>
[Collection(PostgresAppCollection.Name)]
public class AiProviderStartupTests(PostgresAppFactory factory)
{
    // Generated at run time so no key-like literal sits in the source.
    private readonly string _llmKey = Guid.NewGuid().ToString("N");
    private readonly string _voyageKey = Guid.NewGuid().ToString("N");
    private readonly string _llmModel = $"llm-model-{Guid.NewGuid():N}";
    private readonly string _embeddingModel = $"embedding-model-{Guid.NewGuid():N}";

    [Fact]
    public void S1_2_1_AC3_Given_Anthropic_with_an_empty_key_when_the_app_starts_then_it_stops_naming_the_llm_key_variable()
    {
        var failure = StartupFailure(new() { ["Llm:Provider"] = "Anthropic", ["Llm:ApiKey"] = "" });

        failure.Should().BeOfType<AiConfigurationException>().Which.Message.Should().Contain("LLM_API_KEY");
    }

    [Fact]
    public void S1_2_1_AC3_Given_Voyage_with_a_blank_key_when_the_app_starts_then_it_stops_naming_the_voyage_key_variable()
    {
        var failure = StartupFailure(new() { ["Embedding:Provider"] = "Voyage", ["Embedding:ApiKey"] = "  " });

        failure.Should().BeOfType<AiConfigurationException>().Which.Message.Should().Contain("VOYAGE_API_KEY");
    }

    [Fact]
    public void S1_2_1_AC4_Given_dimensions_differ_from_the_model_when_the_app_starts_then_it_stops_naming_both_values()
    {
        var failure = StartupFailure(new() { ["Embedding:Dimensions"] = "512" });

        failure.Should().BeOfType<AiConfigurationException>().Which.Message.Should()
            .Contain("512").And.Contain($"vector({PassageModel.EmbeddingDimensions})");
    }

    [Fact]
    public void S1_2_1_AC4_Given_no_reachable_database_then_the_dimension_check_still_stops_startup()
    {
        // Port 1 refuses connections: if migrations ran first, startup would fail on the database instead.
        var failure = StartupFailure(new()
        {
            ["ConnectionStrings:Default"] = "Host=127.0.0.1;Port=1;Timeout=1",
            ["Embedding:Dimensions"] = "512",
        });

        failure.Should().BeOfType<AiConfigurationException>().Which.Message.Should().Contain("512");
    }

    [Fact]
    public void S3_2_1_Given_Anthropic_with_a_key_when_the_app_starts_then_it_runs_with_Claude_and_never_logs_the_key()
    {
        var logs = new CapturingLoggerProvider();
        using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Llm:Provider", "Anthropic");
            builder.UseSetting("Llm:ApiKey", _llmKey);
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs));
        });

        _ = app.Server; // Startup makes no Claude call: the client is only used when a question is generated.

        app.Services.GetRequiredService<IQuestionGenerator>().Should().BeOfType<AnthropicQuestionGenerator>();
        logs.Entries.Should().ContainSingle(e => e.StartsWith(AiServiceCollectionExtensions.LogCategory, StringComparison.Ordinal))
            .Which.Should().Contain("generation Anthropic");
        string.Join(Environment.NewLine, logs.Entries).Should().NotContain(_llmKey);
    }

    [Fact]
    public void Given_Anthropic_with_an_unknown_effort_when_the_app_starts_then_it_stops_naming_LLM_EFFORT()
    {
        var failure = StartupFailure(new()
        {
            ["Llm:Provider"] = "Anthropic", ["Llm:ApiKey"] = _llmKey, ["Llm:Effort"] = "turbo",
        });

        failure.Should().BeOfType<AiConfigurationException>().Which.Message.Should()
            .Contain("LLM_EFFORT").And.NotContain(_llmKey);
    }

    [Fact]
    public void Given_Voyage_with_a_key_when_the_app_starts_then_it_runs_with_Voyage_and_never_logs_the_key()
    {
        var logs = new CapturingLoggerProvider();
        using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Embedding:Provider", "Voyage");
            builder.UseSetting("Embedding:ApiKey", _voyageKey);
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs));
        });

        _ = app.Server;

        app.Services.CreateScope().ServiceProvider.GetRequiredService<IEmbeddingProvider>()
            .Should().BeOfType<VoyageEmbeddingProvider>();
        logs.Entries.Should().ContainSingle(e => e.StartsWith(AiServiceCollectionExtensions.LogCategory, StringComparison.Ordinal))
            .Which.Should().Contain("embeddings Voyage");
        string.Join(Environment.NewLine, logs.Entries).Should().NotContain(_voyageKey);
    }

    [Fact]
    public void S1_1_1_AC3_Given_Fake_providers_when_the_app_starts_then_it_logs_them_and_never_the_keys()
    {
        var logs = new CapturingLoggerProvider();
        using var app = WithFakesAndKeys(logs);

        _ = app.Server;

        logs.Entries.Should().ContainSingle(e => e.StartsWith(AiServiceCollectionExtensions.LogCategory, StringComparison.Ordinal))
            .Which.Should().Contain("generation Fake").And.Contain("embeddings Fake")
            .And.Contain(_llmModel).And.Contain(_embeddingModel);
        var everything = string.Join(Environment.NewLine, logs.Entries);
        everything.Should().NotContain(_llmKey).And.NotContain(_voyageKey);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/library")]
    [InlineData("/mocks/new")]
    [InlineData("/results")]
    [InlineData("/Error")]
    public async Task S1_2_1_AC5_When_a_page_renders_then_no_key_model_or_provider_output_reaches_the_browser(string path)
    {
        using var app = WithFakesAndKeys(new CapturingLoggerProvider());
        using var client = app.CreateClient();

        var html = await client.GetStringAsync(path);

        html.Should().Contain("ProMoq", "the page rendered");
        html.Should().NotContain(_llmKey).And.NotContain(_voyageKey)
            .And.NotContain(_llmModel).And.NotContain(_embeddingModel)
            .And.NotContain(FakeQuestionGenerator.Stem).And.NotContain(FakeQuestionGenerator.Explanation);
    }

    private WebApplicationFactory<Program> WithFakesAndKeys(CapturingLoggerProvider logs) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Llm:ApiKey", _llmKey);
            builder.UseSetting("Llm:Model", _llmModel);
            builder.UseSetting("Embedding:ApiKey", _voyageKey);
            builder.UseSetting("Embedding:Model", _embeddingModel);
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs));
        });

    /// <summary>Starts a host with the given settings and returns the configuration error it stopped with.</summary>
    private Exception StartupFailure(Dictionary<string, string> settings)
    {
        using var app = factory.WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        });

        var act = () => app.Server;

        var thrown = act.Should().Throw<Exception>().Which;
        return Flatten(thrown).OfType<AiConfigurationException>().FirstOrDefault() ?? thrown;
    }

    private static IEnumerable<Exception> Flatten(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Flatten))
                {
                    yield return inner;
                }
            }
        }
    }
}
