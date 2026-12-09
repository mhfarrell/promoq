namespace ProMoq.Web.Ai;

/// <summary>Checks embedding output before it's stored: provider output is untrusted.</summary>
public static class EmbeddingChecks
{
    /// <exception cref="InvalidDataException">The wrong number of vectors, a wrong length, or a non-finite value.</exception>
    public static void EnsureValid(IReadOnlyList<float[]>? vectors, int expectedCount, int dimensions)
    {
        if (vectors is null)
        {
            throw new InvalidDataException("The embedding provider returned no vectors.");
        }

        if (vectors.Count != expectedCount)
        {
            throw new InvalidDataException(
                $"The embedding provider returned {vectors.Count} vectors for {expectedCount} texts.");
        }

        for (var i = 0; i < vectors.Count; i++)
        {
            var vector = vectors[i];
            if (vector is null || vector.Length != dimensions)
            {
                throw new InvalidDataException(
                    $"Vector {i} has {vector?.Length ?? 0} dimensions; expected {dimensions}.");
            }

            foreach (var value in vector)
            {
                if (!float.IsFinite(value))
                {
                    throw new InvalidDataException($"Vector {i} contains a value that isn't a finite number.");
                }
            }
        }
    }
}
