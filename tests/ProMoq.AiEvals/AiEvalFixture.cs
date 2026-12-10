namespace ProMoq.AiEvals;

/// <summary>
/// Holds the one paid run for every eval test. Creating or initialising the fixture does nothing: xUnit may build it
/// even when every test is skipped, so the container, the host and every provider call sit behind
/// <see cref="GetRunAsync"/>, which only an open-gate test body calls. The run (or what stopped it) is cached, so a
/// failing check never runs the suite again.
/// </summary>
public sealed class AiEvalFixture : IAsyncLifetime
{
    private readonly Lazy<Task<EvalRun>> _run;
    private AiEvalAppFactory? _factory;

    public AiEvalFixture()
        : this(AiEvalGate.Current)
    {
    }

    // Internal: xUnit needs a fixture to have one public constructor. Unit tests pass their own gate.
    internal AiEvalFixture(AiEvalGate gate)
    {
        Gate = gate;
        _run = new Lazy<Task<EvalRun>>(RunOnceAsync, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public AiEvalGate Gate { get; }

    /// <summary>True once the paid run has been started.</summary>
    public bool RunStarted => _run.IsValueCreated;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task<EvalRun> GetRunAsync()
    {
        if (!Gate.IsOpen)
        {
            throw new InvalidOperationException($"The AI eval gate is closed: {Gate.SkipReason}");
        }

        return _run.Value;
    }

    private async Task<EvalRun> RunOnceAsync()
    {
        _factory = new AiEvalAppFactory(Gate.Keys);
        return await new EvalRunner(_factory, RepoRoot.Find()).RunAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class AiEvalCollection : ICollectionFixture<AiEvalFixture>
{
    public const string Name = "AI evals (real providers)";
}

/// <summary>Finds the repository root: the nearest folder above the test binaries holding <c>ProMoq.slnx</c>.</summary>
public static class RepoRoot
{
    public static string Find(string? start = null)
    {
        for (var dir = new DirectoryInfo(start ?? AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ProMoq.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("ProMoq.slnx not found above the test output folder.");
    }
}
