namespace ProMoq.Web.Mocks;

/// <summary>Mock generation settings, bound from the <c>Generation</c> section.</summary>
public class GenerationOptions
{
    public const string SectionName = "Generation";

    /// <summary>Highest allowed <see cref="MaxParallel"/>: each question in flight is a model call.</summary>
    public const int MaxParallelLimit = 10;

    /// <summary>Questions generated at once within one mock (generate, check and save run per question).</summary>
    public int MaxParallel { get; set; } = 3;
}
