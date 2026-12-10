using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProMoq.AiEvals.Judge;
using ProMoq.AiEvals.Reporting;
using ProMoq.Web.Ai;
using Testcontainers.PostgreSql;

namespace ProMoq.AiEvals;

/// <summary>
/// The real app with the real providers (Claude, Voyage AI) on a throwaway pgvector Postgres, like the integration
/// tests' <c>PostgresAppFactory</c>. Adds a token meter on both providers' HTTP clients and registers the judge. Only
/// ever created after <see cref="AiEvalGate"/> opened.
/// </summary>
public sealed class AiEvalAppFactory(AiEvalKeys keys) : WebApplicationFactory<Program>
{
    /// <summary>Optional overrides read from the environment, with the names compose.yaml and the README use.</summary>
    private static readonly (string Variable, string Setting)[] Optional =
    [
        ("LLM_MODEL", "Llm:Model"),
        ("LLM_EFFORT", "Llm:Effort"),
        ("VOYAGE_MODEL", "Embedding:Model"),
        ("VOYAGE_REQUESTS_PER_MINUTE", "Embedding:RequestsPerMinute"),
        ("VOYAGE_TOKENS_PER_MINUTE", "Embedding:TokensPerMinute"),
    ];

    /// <summary>Overrides the judge's model; by default it uses the generator's.</summary>
    public const string JudgeModelVariable = "PROMOQ_AI_EVALS_JUDGE_MODEL";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();

    public UsageMeter Meter { get; } = new();

    public string UploadDirectory { get; } = Directory.CreateTempSubdirectory("promoq-ai-evals-").FullName;

    public async Task StartAsync()
    {
        await _postgres.StartAsync();
        _ = Server; // Starts the app: validates the AI configuration and applies migrations.
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString());
        builder.UseSetting("Llm:Provider", AiProviderNames.Anthropic);
        builder.UseSetting("Llm:ApiKey", keys.LlmApiKey);
        builder.UseSetting("Embedding:Provider", AiProviderNames.Voyage);
        builder.UseSetting("Embedding:ApiKey", keys.VoyageApiKey);
        builder.UseSetting("Documents:UploadDirectory", UploadDirectory);
        foreach (var (variable, setting) in Optional)
        {
            var value = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(value))
            {
                builder.UseSetting(setting, value);
            }
        }

        builder.ConfigureTestServices(services =>
        {
            AddUsageMetering(services, Meter);
            services.AddSingleton(sp =>
            {
                var llm = sp.GetRequiredService<IOptions<LlmOptions>>().Value;
                var judgeModel = Environment.GetEnvironmentVariable(JudgeModelVariable);
                return new JudgeSettings(llm.ApiKey!, string.IsNullOrWhiteSpace(judgeModel) ? llm.Model.Trim() : judgeModel.Trim());
            });
            services.AddSingleton<IJudgeModel, AnthropicJudgeModel>();
            services.AddSingleton<ClaudeJudge>();
        });
    }

    /// <summary>
    /// Puts a <see cref="UsageMeteringHandler"/> on the Claude generator's named client, the Voyage typed client
    /// (whose name is its type name) and the judge's client. Public so a unit test can prove each one is metered.
    /// </summary>
    public static void AddUsageMetering(IServiceCollection services, UsageMeter meter)
    {
        services.AddHttpClient(AnthropicQuestionGenerator.HttpClientName)
            .AddHttpMessageHandler(() => new UsageMeteringHandler(meter, UsageSource.ClaudeGenerator));
        services.AddHttpClient(nameof(VoyageEmbeddingProvider))
            .AddHttpMessageHandler(() => new UsageMeteringHandler(meter, UsageSource.Voyage));
        services.AddHttpClient(AnthropicJudgeModel.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .AddHttpMessageHandler(() => new UsageMeteringHandler(meter, UsageSource.ClaudeJudge));
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        try
        {
            Directory.Delete(UploadDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: it's under the system temp directory.
        }
    }
}
