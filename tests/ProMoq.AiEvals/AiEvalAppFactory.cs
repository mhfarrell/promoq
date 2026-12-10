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
/// The real app on a throwaway pgvector Postgres, like the integration tests' <c>PostgresAppFactory</c>. Adds a token
/// meter on both providers' HTTP clients and registers the judge. The public constructor uses the real providers
/// (Claude, Voyage AI, <see cref="AnthropicJudgeModel"/>) and is only created after <see cref="AiEvalGate"/> opened;
/// <see cref="ForDryRun"/> uses the Fake providers and a given judge, with no keys, so the orchestration can run free.
/// </summary>
public sealed class AiEvalAppFactory : WebApplicationFactory<Program>
{
    private readonly AiEvalKeys _keys;
    private readonly string _llmProvider;
    private readonly string _embeddingProvider;
    private readonly IJudgeModel? _judgeModel;

    /// <summary>The paid run: Claude, Voyage AI and the Claude judge, with the gate's keys.</summary>
    public AiEvalAppFactory(AiEvalKeys keys)
        : this(keys, AiProviderNames.Anthropic, AiProviderNames.Voyage, judgeModel: null)
    {
    }

    private AiEvalAppFactory(AiEvalKeys keys, string llmProvider, string embeddingProvider, IJudgeModel? judgeModel)
    {
        _keys = keys;
        _llmProvider = llmProvider;
        _embeddingProvider = embeddingProvider;
        _judgeModel = judgeModel;
    }

    /// <summary>
    /// The free dry run: both providers Fake, no keys, no environment overrides, and <paramref name="judgeModel"/> in
    /// place of the Claude judge. Nothing it does can reach a paid API.
    /// </summary>
    public static AiEvalAppFactory ForDryRun(IJudgeModel judgeModel)
    {
        ArgumentNullException.ThrowIfNull(judgeModel);
        return new AiEvalAppFactory(new AiEvalKeys(null, null), AiProviderNames.Fake, AiProviderNames.Fake, judgeModel);
    }

    private bool IsDryRun => _judgeModel is not null;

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
        builder.UseSetting("Llm:Provider", _llmProvider);
        builder.UseSetting("Embedding:Provider", _embeddingProvider);
        builder.UseSetting("Documents:UploadDirectory", UploadDirectory);
        if (!IsDryRun)
        {
            builder.UseSetting("Llm:ApiKey", _keys.LlmApiKey);
            builder.UseSetting("Embedding:ApiKey", _keys.VoyageApiKey);
            foreach (var (variable, setting) in Optional)
            {
                var value = Environment.GetEnvironmentVariable(variable);
                if (!string.IsNullOrWhiteSpace(value))
                {
                    builder.UseSetting(setting, value);
                }
            }
        }

        builder.ConfigureTestServices(services =>
        {
            AddUsageMetering(services, Meter);
            if (_judgeModel is not null)
            {
                services.AddSingleton(_judgeModel);
            }
            else
            {
                services.AddSingleton(sp =>
                {
                    var llm = sp.GetRequiredService<IOptions<LlmOptions>>().Value;
                    var judgeModel = Environment.GetEnvironmentVariable(JudgeModelVariable);
                    return new JudgeSettings(llm.ApiKey!, string.IsNullOrWhiteSpace(judgeModel) ? llm.Model.Trim() : judgeModel.Trim());
                });
                services.AddSingleton<IJudgeModel, AnthropicJudgeModel>();
            }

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
