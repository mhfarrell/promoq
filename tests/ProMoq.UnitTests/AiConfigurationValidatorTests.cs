using FluentAssertions;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;

namespace ProMoq.UnitTests;

public class AiConfigurationValidatorTests
{
    // Generated at run time so no key-like literal sits in the source.
    private static readonly string SampleKey = Guid.NewGuid().ToString("N");

    private static IReadOnlyList<string> Errors(LlmOptions? llm = null, EmbeddingOptions? embedding = null) =>
        AiConfigurationValidator.FindErrors(llm ?? new LlmOptions(), embedding ?? new EmbeddingOptions(), PassageModel.EmbeddingDimensions);

    [Fact]
    public void Given_the_defaults_then_the_configuration_is_valid()
    {
        Errors().Should().BeEmpty();
    }

    [Fact]
    public void Given_Fake_providers_with_keys_set_then_the_configuration_is_valid()
    {
        Errors(new LlmOptions { ApiKey = SampleKey }, new EmbeddingOptions { ApiKey = SampleKey }).Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void S1_2_1_AC3_Given_Anthropic_with_an_empty_key_then_the_error_names_the_llm_key_variable(string? key)
    {
        Errors(new LlmOptions { Provider = "Anthropic", ApiKey = key })
            .Should().ContainSingle().Which.Should().Contain("LLM_API_KEY").And.Contain("empty");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void S1_2_1_AC3_Given_Voyage_with_an_empty_key_then_the_error_names_the_voyage_key_variable(string? key)
    {
        Errors(embedding: new EmbeddingOptions { Provider = "Voyage", ApiKey = key })
            .Should().ContainSingle().Which.Should().Contain("VOYAGE_API_KEY").And.Contain("empty");
    }

    [Fact]
    public void S1_2_1_AC3_Given_both_keys_missing_then_both_variables_are_named()
    {
        var errors = Errors(new LlmOptions { Provider = "anthropic" }, new EmbeddingOptions { Provider = "VOYAGE" });

        errors.Should().HaveCount(2);
        string.Join(" ", errors).Should().Contain("LLM_API_KEY").And.Contain("VOYAGE_API_KEY");
    }

    [Theory]
    [InlineData(512)]
    [InlineData(1536)]
    [InlineData(0)]
    public void S1_2_1_AC4_Given_dimensions_differ_from_the_model_then_the_error_names_both_values(int configured)
    {
        Errors(embedding: new EmbeddingOptions { Dimensions = configured })
            .Should().ContainSingle().Which.Should()
            .Contain($"EMBEDDING_DIMENSIONS is {configured}")
            .And.Contain(configured.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .And.Contain(PassageModel.EmbeddingDimensions.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("OpenAI", null)]
    [InlineData("", null)]
    [InlineData(null, "Cohere")]
    [InlineData(null, "Anthropic")]
    public void S1_2_1_Config_Given_an_unknown_provider_then_it_is_an_error(string? llmProvider, string? embeddingProvider)
    {
        var llm = new LlmOptions();
        var embedding = new EmbeddingOptions();
        var variable = "EMBEDDING_PROVIDER";
        if (llmProvider is not null)
        {
            llm.Provider = llmProvider;
            variable = "LLM_PROVIDER";
        }

        if (embeddingProvider is not null)
        {
            embedding.Provider = embeddingProvider;
        }

        Errors(llm, embedding).Should().ContainSingle().Which.Should().Contain(variable).And.Contain("not a known provider");
    }

    [Fact]
    public void S1_2_1_Config_Unknown_provider_error_never_echoes_the_configured_value()
    {
        var pasted = "pasted-into-the-wrong-variable-" + new string('x', 12);
        var llm = new LlmOptions { Provider = pasted };

        Errors(llm, new EmbeddingOptions()).Should().ContainSingle().Which.Should().NotContain(pasted);
    }

    [Theory]
    [InlineData("Anthropic", "medium")]
    [InlineData(" anthropic ", "low")]
    [InlineData("Anthropic", "High")]
    [InlineData("Anthropic", " xhigh ")]
    [InlineData("Anthropic", "max")]
    public void Given_Anthropic_with_a_key_and_a_known_effort_then_the_configuration_is_valid(string provider, string effort)
    {
        Errors(new LlmOptions { Provider = provider, ApiKey = SampleKey, Effort = effort }).Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("medium-ish")]
    [InlineData("none")]
    public void Given_Anthropic_with_an_unknown_effort_then_the_error_names_LLM_EFFORT(string effort)
    {
        var error = Errors(new LlmOptions { Provider = "Anthropic", ApiKey = SampleKey, Effort = effort })
            .Should().ContainSingle().Subject;

        error.Should().Contain("LLM_EFFORT").And.Contain("medium");
    }

    [Fact]
    public void Given_a_key_pasted_into_LLM_EFFORT_then_the_error_does_not_echo_it()
    {
        var pasted = "medium-" + SampleKey;

        var error = Errors(new LlmOptions { Provider = "Anthropic", ApiKey = SampleKey, Effort = pasted })
            .Should().ContainSingle().Subject;

        error.Should().Contain("LLM_EFFORT").And.NotContain(pasted).And.NotContain(SampleKey);
    }

    [Theory]
    [InlineData(-1, 300, 16000, "MaxRetries")]
    [InlineData(6, 300, 16000, "MaxRetries")]
    [InlineData(2, 0, 16000, "RequestTimeoutSeconds")]
    [InlineData(2, 300, 1023, "MaxTokens")]
    [InlineData(2, 300, 128001, "MaxTokens")]
    public void Given_Anthropic_with_unusable_limits_then_it_is_an_error(int retries, int timeout, int maxTokens, string setting)
    {
        var llm = new LlmOptions
        {
            Provider = "Anthropic", ApiKey = SampleKey, MaxRetries = retries, RequestTimeoutSeconds = timeout, MaxTokens = maxTokens,
        };

        Errors(llm).Should().ContainSingle().Which.Should().Contain(setting);
    }

    [Fact]
    public void Given_Anthropic_with_no_model_then_the_error_names_LLM_MODEL()
    {
        Errors(new LlmOptions { Provider = "Anthropic", ApiKey = SampleKey, Model = " " })
            .Should().ContainSingle().Which.Should().Contain("LLM_MODEL");
    }

    [Fact]
    public void Given_Fake_then_Claude_settings_are_not_checked()
    {
        Errors(new LlmOptions { Effort = "unknown", MaxRetries = -1, MaxTokens = 0 }).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Voyage")]
    [InlineData(" voyage ")]
    public void Given_Voyage_with_a_key_then_the_configuration_is_valid(string provider)
    {
        Errors(embedding: new EmbeddingOptions { Provider = provider, ApiKey = SampleKey }).Should().BeEmpty();
    }

    [Theory]
    [InlineData(0, 1, 1, 1, 1)]
    [InlineData(1001, 1, 1, 1, 1)]
    [InlineData(100, 0, 1, 1, 1)]
    [InlineData(100, 1, 0, 1, 1)]
    [InlineData(100, 1, 1, 0, 1)]
    [InlineData(100, 1, 1, 320_001, 1)]
    [InlineData(100, 1, 1, 1, 0)]
    public void Given_Voyage_with_unusable_limits_then_it_is_an_error(
        int maxTexts, int requestsPerMinute, int tokensPerMinute, int maxTokens, int timeoutSeconds)
    {
        var embedding = new EmbeddingOptions
        {
            Provider = "Voyage",
            ApiKey = SampleKey,
            MaxTextsPerRequest = maxTexts,
            RequestsPerMinute = requestsPerMinute,
            TokensPerMinute = tokensPerMinute,
            MaxTokensPerRequest = maxTokens,
            RequestTimeoutSeconds = timeoutSeconds,
        };

        Errors(embedding: embedding).Should().ContainSingle().Which.Should().StartWith("Embedding:").And.NotContain(SampleKey);
    }

    [Theory]
    [Trait("Story", "S2.2.4 AC2")]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(EmbeddingOptions.MaxRateLimitWaitMinutes + 1)]
    public void Bad_rate_limit_wait_is_an_error(int minutes)
    {
        var embedding = new EmbeddingOptions { Provider = "Voyage", ApiKey = SampleKey, RateLimitWaitMinutes = minutes };

        Errors(embedding: embedding).Should().ContainSingle()
            .Which.Should().StartWith("Embedding:RateLimitWaitMinutes").And.Contain("VOYAGE_RATE_LIMIT_WAIT");
    }

    [Theory]
    [Trait("Story", "S2.2.4 AC2")]
    [InlineData(1)]
    [InlineData(EmbeddingOptions.MaxRateLimitWaitMinutes)]
    public void Rate_limit_wait_in_range_ok(int minutes)
    {
        Errors(embedding: new EmbeddingOptions { Provider = "Voyage", ApiKey = SampleKey, RateLimitWaitMinutes = minutes })
            .Should().BeEmpty();
    }

    [Fact]
    public void The_exception_lists_every_error()
    {
        var exception = AiConfigurationException.FromErrors(["first problem", "second problem"]);

        exception.Message.Should().Contain("first problem").And.Contain("second problem");
    }
}
