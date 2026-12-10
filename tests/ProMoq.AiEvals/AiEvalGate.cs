using Microsoft.Extensions.Configuration;

namespace ProMoq.AiEvals;

/// <summary>
/// Decides whether the paid suite may run. It runs only when <see cref="FlagVariable"/> is exactly <c>1</c> in the
/// process environment <b>and</b> both keys are set. Keys alone never open it, so a plain <c>dotnet test</c> of the
/// solution never calls a real provider.
/// </summary>
public sealed record AiEvalGate(bool IsOpen, string? SkipReason, AiEvalKeys Keys)
{
    /// <summary>The opt-in switch. Read from the process environment only, never from config or user-secrets.</summary>
    public const string FlagVariable = "PROMOQ_RUN_AI_EVALS";

    /// <summary>The Claude key, as in <c>compose.yaml</c> and the README.</summary>
    public const string LlmKeyVariable = "LLM_API_KEY";

    /// <summary>The Voyage AI key, as in <c>compose.yaml</c> and the README.</summary>
    public const string VoyageKeyVariable = "VOYAGE_API_KEY";

    private static readonly Lazy<AiEvalGate> CurrentGate = new(() => Evaluate(
        Environment.GetEnvironmentVariable(FlagVariable),
        ReadKeys()));

    /// <summary>The gate for this test process (evaluated once).</summary>
    public static AiEvalGate Current => CurrentGate.Value;

    /// <summary>Pure decision over the flag value and the keys found, so every combination is unit-testable.</summary>
    public static AiEvalGate Evaluate(string? flag, AiEvalKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (!string.Equals(flag?.Trim(), "1", StringComparison.Ordinal))
        {
            return new AiEvalGate(false,
                $"AI evals are opt-in and cost money: set {FlagVariable}=1 plus {LlmKeyVariable} and {VoyageKeyVariable} to run them (see tests/ProMoq.AiEvals/README.md).",
                keys);
        }

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(keys.LlmApiKey))
        {
            missing.Add(LlmKeyVariable);
        }

        if (string.IsNullOrWhiteSpace(keys.VoyageApiKey))
        {
            missing.Add(VoyageKeyVariable);
        }

        return missing.Count == 0
            ? new AiEvalGate(true, null, keys)
            : new AiEvalGate(false,
                $"{FlagVariable}=1 but {string.Join(" and ", missing)} is not set (environment or this project's user-secrets).",
                keys);
    }

    /// <summary>Keys from the environment, then this project's user-secrets. Never logged or written anywhere.</summary>
    private static AiEvalKeys ReadKeys()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(typeof(AiEvalGate).Assembly, optional: true)
            .AddEnvironmentVariables()
            .Build();
        return new AiEvalKeys(configuration[LlmKeyVariable], configuration[VoyageKeyVariable]);
    }
}

/// <summary>The two provider keys. <see cref="ToString"/> never shows them.</summary>
public sealed record AiEvalKeys(string? LlmApiKey, string? VoyageApiKey)
{
    public override string ToString() => "AiEvalKeys { (redacted) }";
}

/// <summary>A fact that is skipped, with the gate's reason, unless <see cref="AiEvalGate.Current"/> is open.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AiEvalFactAttribute : FactAttribute
{
    public AiEvalFactAttribute()
    {
        var gate = AiEvalGate.Current;
        if (!gate.IsOpen)
        {
            Skip = gate.SkipReason;
        }
    }
}
