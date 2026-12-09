namespace ProMoq.Web.Mocks;

/// <summary>
/// Supplies the <see cref="Random"/> for one mock: seed selection (S3.1.2), then each seed's option order (S3.2.3).
/// Replaced in tests with a seeded source, so a selection and its option orders are repeatable (S3.1.2 AC3).
/// </summary>
public interface IRandomSource
{
    /// <summary>A generator for one mock's seed selection and option orders. Used by one caller at a time.</summary>
    Random Create();
}

/// <summary>An unseeded <see cref="Random"/> per mock.</summary>
public sealed class SystemRandomSource : IRandomSource
{
    public Random Create() => new();
}
