namespace ProMoq.Web.Mocks;

/// <summary>
/// Supplies the <see cref="Random"/> handed to seed selection (S3.1.2). Replaced in tests with a seeded source, so a
/// selection is repeatable (AC3).
/// </summary>
public interface IRandomSource
{
    /// <summary>A generator for one mock's seed selection. Used by one caller at a time.</summary>
    Random Create();
}

/// <summary>An unseeded <see cref="Random"/> per mock.</summary>
public sealed class SystemRandomSource : IRandomSource
{
    public Random Create() => new();
}
